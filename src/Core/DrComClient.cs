using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace CampusNetGuard
{
    internal sealed class PortalStatus
    {
        public PortalState State;
        public bool IsOnline { get { return State == PortalState.Online; } }
        public bool IsOffline { get { return State == PortalState.Offline; } }
        public bool IsCampus { get { return IsOffline || IsOnline; } }
        public long ActiveSessionSeconds;
        public string OnlineUser;
        public string ClientIp;
        public string ClientMac;
        public string OnlineMac;
        public string WlanAcIp;
        public string WlanAcName;
        public string VlanId;
        public string RawSummary;
        public string ErrorMessage;

        public PortalStatus()
        {
            ActiveSessionSeconds = -1;
        }
    }

    internal sealed class AuthResult
    {
        public bool Success;
        public bool AlreadyOnline;
        public bool IsCredentialError;
        public int RetCode;
        public string Message;
    }

    internal sealed class DrComClient
    {
        private readonly CancellationToken _cancel;
        private readonly string _host;
        private readonly int _port;
        private readonly Random _rng = new Random();

        private int _loginMethod = 1;
        private int _accountPrefix = 1;
        private string _accountSuffix = "";
        private int _registerMode = 1;
        private int _unBindMac = 1;
        private int _acLogout = 0;
        private bool _configLoaded = false;

        // 从实测离线跳转抓包确认的本校 BRAS/AC 参数兜底值（若动态重定向有新值则优先采用动态值）
        private string _cachedAcIp = SchoolPreset.Cqcai.FallbackAcIp;
        private string _cachedAcName = SchoolPreset.Cqcai.FallbackAcName;

        public DrComClient(string host, int port, CancellationToken cancel)
        {
            _cancel = cancel;
            _host = string.IsNullOrEmpty(host) ? SchoolPreset.Cqcai.PortalHost : host.Trim();
            _port = port > 0 ? port : SchoolPreset.Cqcai.PortalPort;
        }

        private int NextRand()
        {
            lock (_rng)
            {
                return _rng.Next(500, 10500);
            }
        }

        private string HttpGetDirect(string url, int timeoutMs, out int statusCode, out string locationHeader)
        {
            return HttpGetDirect(url, timeoutMs, null, null, false, out statusCode, out locationHeader);
        }

        private string HttpGetDirect(
            string url,
            int timeoutMs,
            string userAgent,
            string referer,
            bool addDnt,
            out int statusCode,
            out string locationHeader)
        {
            _cancel.ThrowIfCancellationRequested();
            statusCode = 0;
            locationHeader = "";

            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.AllowAutoRedirect = false;
            req.KeepAlive = false; // 避免嵌入式 Dr.COM 服务端半开连接复用导致的间歇超时
            req.Proxy = null; // 直连校园内网，不受本机代理干扰
            req.UserAgent = string.IsNullOrEmpty(userAgent) ? DeviceProfile.PcUserAgent : userAgent;
            if (!string.IsNullOrEmpty(referer))
            {
                req.Referer = referer;
            }
            if (addDnt)
            {
                req.Headers["DNT"] = "1";
            }

            HttpWebResponse resp = null;
            using (CancellationTokenRegistration abort = _cancel.Register(req.Abort))
            try
            {
                try
                {
                    _cancel.ThrowIfCancellationRequested();
                    resp = (HttpWebResponse)req.GetResponse();
                }
                catch (WebException wex)
                {
                    if (wex.Response != null)
                    {
                        resp = (HttpWebResponse)wex.Response;
                    }
                    else
                    {
                        throw;
                    }
                }

                statusCode = (int)resp.StatusCode;
                locationHeader = resp.Headers["Location"] ?? "";

                using (MemoryStream ms = new MemoryStream())
                using (Stream st = resp.GetResponseStream())
                {
                    if (st != null)
                    {
                        byte[] buffer = new byte[8192];
                        int count;
                        while ((count = st.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            _cancel.ThrowIfCancellationRequested();
                            if (ms.Length + count > 1024 * 1024) throw new InvalidDataException("响应过大");
                            ms.Write(buffer, 0, count);
                        }
                    }
                    byte[] bytes = ms.ToArray();
                    string ct = resp.ContentType ?? "";
                    if (ct.IndexOf("gb", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return Encoding.GetEncoding("GB18030").GetString(bytes);
                    }
                    string utf8 = Encoding.UTF8.GetString(bytes);
                    if (utf8.IndexOf('\uFFFD') >= 0)
                    {
                        return Encoding.GetEncoding("GB18030").GetString(bytes);
                    }
                    return utf8;
                }
            }
            finally
            {
                if (resp != null) resp.Close();
            }
        }

        private Dictionary<string, object> ParseJsonp(string body)
        {
            if (string.IsNullOrEmpty(body)) return null;
            int start = body.IndexOf('{');
            int end = body.LastIndexOf('}');
            if (start < 0 || end <= start) return null;
            string json = body.Substring(start, end - start + 1);
            JavaScriptSerializer ser = new JavaScriptSerializer();
            return ser.Deserialize<Dictionary<string, object>>(json);
        }

        private static string GetStr(Dictionary<string, object> d, string key)
        {
            if (d == null || !d.ContainsKey(key) || d[key] == null) return "";
            return d[key].ToString().Trim();
        }

        private static int GetInt(Dictionary<string, object> d, string key, int defVal)
        {
            string s = GetStr(d, key);
            int val;
            if (int.TryParse(s, out val)) return val;
            return defVal;
        }

        private static long GetLong(Dictionary<string, object> d, string key, long defVal)
        {
            string s = GetStr(d, key);
            long val;
            if (long.TryParse(s, out val)) return val;
            return defVal;
        }

        private static string GetLocalIPv4Fallback(out string physicalMac)
        {
            physicalMac = "";
            try
            {
                NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < nics.Length; i++)
                {
                    NetworkInterface nic = nics[i];
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType != NetworkInterfaceType.Ethernet &&
                        nic.NetworkInterfaceType != NetworkInterfaceType.Wireless80211) continue;

                    byte[] macBytes = nic.GetPhysicalAddress().GetAddressBytes();
                    if (macBytes == null || macBytes.Length != 6) continue;

                    IPInterfaceProperties props = nic.GetIPProperties();
                    if (props.GatewayAddresses == null || props.GatewayAddresses.Count == 0) continue;

                    foreach (UnicastIPAddressInformation ua in props.UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                        {
                            string ip = ua.Address.ToString();
                            if (!ip.StartsWith("169.254.") && !ip.StartsWith("127.") &&
                                !ip.StartsWith("198.18.") && !ip.StartsWith("198.19."))
                            {
                                StringBuilder sb = new StringBuilder(12);
                                for (int j = 0; j < macBytes.Length; j++)
                                {
                                    sb.Append(macBytes[j].ToString("x2"));
                                }
                                physicalMac = sb.ToString();
                                return ip;
                            }
                        }
                    }
                }
            }
            catch { }
            return "";
        }

        private static void ParseQueryParams(string url, Dictionary<string, string> target)
        {
            if (string.IsNullOrEmpty(url)) return;
            int qIdx = url.IndexOf('?');
            if (qIdx < 0 || qIdx + 1 >= url.Length) return;
            string query = url.Substring(qIdx + 1);
            int hashIdx = query.IndexOf('#');
            if (hashIdx >= 0) query = query.Substring(0, hashIdx);

            string[] pairs = query.Split('&');
            for (int i = 0; i < pairs.Length; i++)
            {
                int eq = pairs[i].IndexOf('=');
                if (eq <= 0) continue;
                string k = Uri.UnescapeDataString(pairs[i].Substring(0, eq)).Trim().ToLowerInvariant();
                string v = Uri.UnescapeDataString(pairs[i].Substring(eq + 1)).Trim();
                if (!string.IsNullOrEmpty(v) && !target.ContainsKey(k))
                {
                    target[k] = v;
                }
            }
        }

        private static string PickQuery(Dictionary<string, string> q, params string[] names)
        {
            for (int i = 0; i < names.Length; i++)
            {
                string key = names[i].ToLowerInvariant();
                string val;
                if (q.TryGetValue(key, out val) && !string.IsNullOrEmpty(val))
                {
                    return val;
                }
            }
            return "";
        }

        internal PortalState QueryPortalState(out int code, out Dictionary<string, object> dict)
        {
            string url = string.Format(
                "http://{0}/drcom/chkstatus?callback=dr1002&jsVersion=4.2.1&v={1}&lang=zh",
                _host, NextRand());
            string loc;
            string body = HttpGetDirect(url, 8000, out code, out loc);
            return CampusNetwork.Classify(code, body, out dict);
        }

        public PortalStatus CheckStatus(bool inspectRedirectWhenOffline)
        {
            PortalStatus st = new PortalStatus();
            st.ClientIp = "";
            st.ClientMac = "000000000000";
            st.OnlineMac = "";
            st.WlanAcIp = _cachedAcIp;
            st.WlanAcName = _cachedAcName;
            st.VlanId = "0";

            if (!NetworkInterface.GetIsNetworkAvailable())
            {
                st.ErrorMessage = "本机物理网络未连接";
                return st;
            }

            try
            {
                int code;
                Dictionary<string, object> dict;
                st.State = QueryPortalState(out code, out dict);
                if (!st.IsCampus)
                {
                    st.ErrorMessage = string.Format("未识别到正常的校园网状态响应 (HTTP {0})", code);
                    return st;
                }

                st.ClientIp = GetStr(dict, "v46ip");
                if (string.IsNullOrEmpty(st.ClientIp)) st.ClientIp = GetStr(dict, "v4ip");
                if (string.IsNullOrEmpty(st.ClientIp)) st.ClientIp = GetStr(dict, "ss5");

                string ss4 = GetStr(dict, "ss4").Replace("-", "").Replace(":", "");
                if (!string.IsNullOrEmpty(ss4) && ss4 != "000000000000") st.ClientMac = ss4;
                st.OnlineMac = GetStr(dict, "olmac").Replace("-", "").Replace(":", "");
                st.OnlineUser = GetStr(dict, "uid");

                string vid = GetStr(dict, "vid");
                if (!string.IsNullOrEmpty(vid)) st.VlanId = vid;
                if (st.IsOnline)
                {
                    long actt = GetLong(dict, "actt", -1);
                    if (actt > 0 && actt < 100000000L)
                    {
                        st.ActiveSessionSeconds = actt;
                    }
                    else
                    {
                        long oltime = GetLong(dict, "oltime", -1);
                        if (oltime > 0 && oltime < 100000000L)
                        {
                            st.ActiveSessionSeconds = oltime;
                        }
                    }
                }
                st.RawSummary = st.IsOnline ? "在线" : "未登录";
            }
            catch (Exception)
            {
                _cancel.ThrowIfCancellationRequested();
                st.State = PortalState.Unreachable;
                st.ErrorMessage = "暂时无法访问认证网关";
                return st;
            }

            if (inspectRedirectWhenOffline && st.IsOffline)
            {
                EnrichFromPortalAndRedirect(st);
            }

            _cancel.ThrowIfCancellationRequested();
            string localMac;
            string localIp = GetLocalIPv4Fallback(out localMac);
            if (string.IsNullOrEmpty(st.ClientIp))
            {
                st.ClientIp = localIp;
            }
            if ((string.IsNullOrEmpty(st.ClientMac) || st.ClientMac == "000000000000") && !string.IsNullOrEmpty(localMac))
            {
                st.ClientMac = localMac;
            }

            return st;
        }

        private void EnrichFromPortalAndRedirect(PortalStatus st)
        {
            Dictionary<string, string> q = new Dictionary<string, string>();

            // 1. 探测直接 HTTP 请求是否被网关重定向并附带 wlanacip / wlanacname / wlanuserip / wlanusermac
            try
            {
                int code;
                string loc;
                string body = HttpGetDirect("http://www.msftconnecttest.com/connecttest.txt", 2500, out code, out loc);
                if (!string.IsNullOrEmpty(loc))
                {
                    ParseQueryParams(loc, q);
                }
                if (!string.IsNullOrEmpty(body) && body.IndexOf("http", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Match m = Regex.Match(body, @"https?://[^\s'""<>]+", RegexOptions.IgnoreCase);
                    if (m.Success)
                    {
                        ParseQueryParams(m.Value, q);
                    }
                }
            }
            catch { }

            // 2. 读取 a79.htm 提取 v46ip / ss5 / ss4 / vlanid
            try
            {
                int code;
                string loc;
                string html = HttpGetDirect(string.Format("http://{0}/a79.htm", _host), 5000, out code, out loc);
                if (!string.IsNullOrEmpty(html))
                {
                    if (string.IsNullOrEmpty(st.ClientIp))
                    {
                        Match mip = Regex.Match(html, @"v46ip\s*=\s*'([^']+)'");
                        if (mip.Success) st.ClientIp = mip.Groups[1].Value.Trim();
                    }
                    if (string.IsNullOrEmpty(st.ClientIp))
                    {
                        Match mss5 = Regex.Match(html, @"ss5\s*=\s*""([^""]+)""");
                        if (mss5.Success) st.ClientIp = mss5.Groups[1].Value.Trim();
                    }
                    Match mss4 = Regex.Match(html, @"ss4\s*=\s*""([^""]+)""");
                    if (mss4.Success)
                    {
                        string v = mss4.Groups[1].Value.Trim().Replace("-", "").Replace(":", "");
                        if (!string.IsNullOrEmpty(v) && v != "000000000000")
                        {
                            st.ClientMac = v;
                        }
                    }
                    Match mvlan = Regex.Match(html, @"vlanid\s*=\s*""([^""]+)""");
                    if (mvlan.Success && !string.IsNullOrEmpty(mvlan.Groups[1].Value.Trim()))
                    {
                        st.VlanId = mvlan.Groups[1].Value.Trim();
                    }
                }
            }
            catch { }

            string qIp = PickQuery(q, "ip", "wlanuserip", "userip", "user-ip", "client_ip", "uip");
            if (!string.IsNullOrEmpty(qIp)) st.ClientIp = qIp;

            string qMac = PickQuery(q, "mac", "usermac", "user-mac", "wlanusermac", "umac", "client_mac")
                .Replace("-", "").Replace(":", "");
            if (!string.IsNullOrEmpty(qMac)) st.ClientMac = qMac;

            string qAcIp = PickQuery(q, "wlanacip", "acip", "switchip", "nasip", "nas-ip");
            if (!string.IsNullOrEmpty(qAcIp))
            {
                st.WlanAcIp = qAcIp;
                _cachedAcIp = qAcIp;
            }

            string qAcName = PickQuery(q, "wlanacname", "sysname", "nasname", "nas-name");
            if (!string.IsNullOrEmpty(qAcName))
            {
                st.WlanAcName = qAcName;
                _cachedAcName = qAcName;
            }

            string qVlan = PickQuery(q, "vlan", "vlanid");
            if (!string.IsNullOrEmpty(qVlan)) st.VlanId = qVlan;
        }

        private void EnsurePortalConfigLoaded(PortalStatus st)
        {
            if (_configLoaded) return;
            try
            {
                string ipB64 = string.IsNullOrEmpty(st.ClientIp)
                    ? ""
                    : Convert.ToBase64String(Encoding.ASCII.GetBytes(st.ClientIp));
                string acB64 = string.IsNullOrEmpty(st.WlanAcIp)
                    ? ""
                    : Convert.ToBase64String(Encoding.ASCII.GetBytes(st.WlanAcIp));
                string url = string.Format(
                    "http://{0}:{1}/eportal/portal/page/loadConfig?callback=dr1001&program_index=&wlan_vlan_id={2}&wlan_user_ip={3}&wlan_user_ipv6=&wlan_user_ssid=&wlan_user_areaid=0&wlan_ac_ip={4}&wlan_ap_mac=000000000000&gw_id=000000000000&jsVersion=4.2.1&v={5}&lang=zh",
                    _host, _port,
                    Uri.EscapeDataString(st.VlanId ?? "0"),
                    Uri.EscapeDataString(ipB64),
                    Uri.EscapeDataString(acB64),
                    NextRand());
                int code;
                string loc;
                string body = HttpGetDirect(url, 6000, out code, out loc);
                Dictionary<string, object> root = ParseJsonp(body);
                if (root != null && root.ContainsKey("data") && root["data"] is Dictionary<string, object>)
                {
                    Dictionary<string, object> data = (Dictionary<string, object>)root["data"];
                    _loginMethod = GetInt(data, "login_method", 1);
                    _accountPrefix = GetInt(data, "account_prefix", 1);
                    _accountSuffix = GetStr(data, "account_suffix");
                    _registerMode = GetInt(data, "register_mode", 1);
                    _unBindMac = GetInt(data, "un_bind_mac", 1);
                    _acLogout = GetInt(data, "ac_logout", 0);
                    _configLoaded = true;
                }
            }
            catch { }
        }

        public AuthResult Login(string username, string password, PortalStatus st, DeviceProfile profile)
        {
            AuthResult res = new AuthResult();
            if (profile == null) profile = DeviceProfile.Pc;
            if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
            {
                res.IsCredentialError = true;
                res.Message = "学号或密码为空";
                return res;
            }

            _cancel.ThrowIfCancellationRequested();
            if (st == null || !st.IsOffline)
                return new AuthResult { Message = "未确认校园网离线，已跳过登录" };

            EnsurePortalConfigLoaded(st);

            if (string.IsNullOrEmpty(st.ClientIp))
            {
                res.Message = "未能获取本机内网 IP，无法登录";
                return res;
            }

            try
            {
                string prefixAccount = (_accountPrefix == 1 ? ("," + profile.AccountPrefixCode + ",") : "") + username.Trim() + _accountSuffix;
                string accB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(prefixAccount));
                string pwdB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(password));
                string mac = string.IsNullOrEmpty(st.ClientMac) ? "000000000000" : st.ClientMac.ToLowerInvariant();

                string url = string.Format(
                    "http://{0}:{1}/eportal/portal/login?callback={2}&login_method={3}&is_base64encode=1&user_account={4}&user_password={5}&wlan_user_ip={6}&wlan_user_ipv6=&wlan_user_mac={7}&wlan_ac_ip={8}&wlan_ac_name={9}&authex_enable=&jsVersion=4.2.1&terminal_type={10}&lang=zh-cn&v={11}",
                    _host,
                    _port,
                    Uri.EscapeDataString(profile.CallbackName),
                    _loginMethod,
                    Uri.EscapeDataString(accB64),
                    Uri.EscapeDataString(pwdB64),
                    Uri.EscapeDataString(st.ClientIp),
                    Uri.EscapeDataString(mac),
                    Uri.EscapeDataString(st.WlanAcIp ?? ""),
                    Uri.EscapeDataString(st.WlanAcName ?? ""),
                    Uri.EscapeDataString(profile.TerminalType),
                    NextRand());

                int code;
                string loc;
                string referer = string.Format("http://{0}/", _host);
                string body = HttpGetDirect(url, 10000, profile.UserAgent, referer, true, out code, out loc);
                Dictionary<string, object> dict = code == 200 ? ParseJsonp(body) : null;
                if (dict == null)
                {
                    res.Message = string.Format("登录响应无法解析 (HTTP {0})", code);
                    return res;
                }

                string resultStr = GetStr(dict, "result");
                int retCode = GetInt(dict, "ret_code", -1);
                string msg = GetStr(dict, "msg");
                res.RetCode = retCode;

                if (resultStr == "1" || string.Equals(resultStr, "ok", StringComparison.OrdinalIgnoreCase))
                {
                    res.Success = true;
                    res.Message = string.IsNullOrEmpty(msg) ? "认证登录成功" : msg;
                    return res;
                }

                if (retCode == 2)
                {
                    res.Success = true;
                    res.AlreadyOnline = true;
                    res.Message = "终端 IP 已经在线";
                    return res;
                }

                if (retCode == 1 || retCode == 4)
                {
                    // Dr.COM ret_code=1/4 通常为账号密码错误、欠费停机或受限
                    res.IsCredentialError = true;
                    res.Message = string.IsNullOrEmpty(msg)
                        ? string.Format("认证被拒绝 (ret_code={0})，请检查学号或密码", retCode)
                        : msg;
                    return res;
                }

                res.Message = string.IsNullOrEmpty(msg)
                    ? string.Format("登录失败 (result={0}, ret_code={1})", resultStr, retCode)
                    : string.Format("{0} (ret_code={1})", msg, retCode);
                return res;
            }
            catch (Exception)
            {
                _cancel.ThrowIfCancellationRequested();
                res.Message = "登录请求异常，请稍后重试";
                return res;
            }
        }

        private static uint IpToUint32(string ip)
        {
            IPAddress addr;
            if (!IPAddress.TryParse(ip, out addr)) return 0;
            byte[] b = addr.GetAddressBytes();
            if (b.Length != 4) return 0;
            return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | (uint)b[3];
        }

        private bool TryUnbindMac(string account, string mac, string clientIp, out string msg)
        {
            msg = "";
            if (string.IsNullOrEmpty(account)) return false;
            try
            {
                string url = string.Format(
                    "http://{0}:{1}/eportal/portal/mac/unbind?callback=dr1005&user_account={2}&wlan_user_mac={3}&wlan_user_ip={4}&jsVersion=4.2.1&v={5}&lang=zh",
                    _host,
                    _port,
                    Uri.EscapeDataString(account.Trim()),
                    Uri.EscapeDataString(mac.ToUpperInvariant()),
                    IpToUint32(clientIp),
                    NextRand());
                int code;
                string loc;
                string body = HttpGetDirect(url, 8000, out code, out loc);
                Dictionary<string, object> dict = code == 200 ? ParseJsonp(body) : null;
                if (dict != null)
                {
                    string r = GetStr(dict, "result");
                    msg = GetStr(dict, "msg");
                    if (r == "1" || string.Equals(r, "ok", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                _cancel.ThrowIfCancellationRequested();
                msg = "mac/unbind 异常: " + ex.Message;
            }
            return false;
        }

        private bool TryPortalLogout(PortalStatus st, string mac, out string msg)
        {
            msg = "";
            try
            {
                string url = string.Format(
                    "http://{0}:{1}/eportal/portal/logout?callback=dr1004&login_method={2}&user_account=drcom&user_password=123&ac_logout={3}&register_mode={4}&wlan_user_ip={5}&wlan_user_ipv6=&wlan_vlan_id={6}&wlan_user_mac={7}&wlan_ac_ip={8}&wlan_ac_name={9}&jsVersion=4.2.1&v={10}&lang=zh",
                    _host,
                    _port,
                    _loginMethod,
                    _acLogout,
                    _registerMode,
                    Uri.EscapeDataString(st.ClientIp),
                    Uri.EscapeDataString(st.VlanId ?? "0"),
                    Uri.EscapeDataString(mac),
                    Uri.EscapeDataString(st.WlanAcIp ?? ""),
                    Uri.EscapeDataString(st.WlanAcName ?? ""),
                    NextRand());
                int code;
                string loc;
                string body = HttpGetDirect(url, 8000, out code, out loc);
                Dictionary<string, object> dict = code == 200 ? ParseJsonp(body) : null;
                if (dict != null)
                {
                    string r = GetStr(dict, "result");
                    msg = GetStr(dict, "msg");
                    if (r == "1" || string.Equals(r, "ok", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                _cancel.ThrowIfCancellationRequested();
                msg = "portal/logout 异常: " + ex.Message;
            }
            return false;
        }

        private bool TryDrcomDirectLogout(out string msg)
        {
            msg = "";
            try
            {
                string url = string.Format(
                    "http://{0}/drcom/logout?callback=dr1004&jsVersion=4.2.1&v={1}&lang=zh",
                    _host,
                    NextRand());
                int code;
                string loc;
                string body = HttpGetDirect(url, 8000, out code, out loc);
                Dictionary<string, object> dict = code == 200 ? ParseJsonp(body) : null;
                if (dict != null)
                {
                    string r = GetStr(dict, "result");
                    msg = GetStr(dict, "msg");
                    if (r == "1" || string.Equals(r, "ok", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                _cancel.ThrowIfCancellationRequested();
                msg = "drcom/logout 异常: " + ex.Message;
            }
            return false;
        }

        private void SleepCancelable(int milliseconds)
        {
            if (milliseconds <= 0) return;
            if (_cancel.CanBeCanceled)
            {
                if (_cancel.WaitHandle.WaitOne(milliseconds))
                {
                    _cancel.ThrowIfCancellationRequested();
                }
            }
            else
            {
                Thread.Sleep(milliseconds);
            }
        }

        public AuthResult Logout(string username, PortalStatus st)
        {
            AuthResult res = new AuthResult();
            _cancel.ThrowIfCancellationRequested();
            if (st == null || !st.IsOnline)
                return new AuthResult { Message = "未确认校园网在线，已跳过注销" };
            EnsurePortalConfigLoaded(st);

            if (string.IsNullOrEmpty(st.ClientIp))
            {
                res.Message = "未能获取本机内网 IP，无法注销";
                return res;
            }

            string mac = !string.IsNullOrEmpty(st.OnlineMac)
                ? st.OnlineMac
                : (string.IsNullOrEmpty(st.ClientMac) ? "000000000000" : st.ClientMac);
            string effectiveUser = !string.IsNullOrEmpty(st.OnlineUser)
                ? st.OnlineUser.Trim()
                : (username ?? "").Trim();

            bool unbindEnabled = (_unBindMac == 1) && (_registerMode == 1 || _registerMode == 3 || _registerMode == 4);
            bool unbindOk = false;
            bool portalLogoutOk = false;
            string lastMsg = "";

            // 1. 与本校官方网页 a40.js wc() 保持一致：开启 un_bind_mac=1 时必须先解绑 MAC，
            //    否则仅调 portal/logout 后会被 MAC 无感知认证立刻自动重登回来
            if (unbindEnabled && !string.IsNullOrEmpty(effectiveUser))
            {
                string m;
                unbindOk = TryUnbindMac(effectiveUser, mac, st.ClientIp, out m);
                if (!string.IsNullOrEmpty(m)) lastMsg = m;
                if (unbindOk)
                {
                    // 等待网关处理解绑并检查是否已离线
                    SleepCancelable(1500);
                    PortalStatus afterUnbind = CheckStatus(false);
                    if (afterUnbind.IsOffline)
                    {
                        res.Success = true;
                        res.Message = "注销并解绑 MAC 成功";
                        return res;
                    }
                }
            }

            // 2. 补充执行标准 portal/logout 与 drcom/logout（兼容未解绑或 BRAS 仍保持会话的场景）
            _cancel.ThrowIfCancellationRequested();
            string pm;
            portalLogoutOk = TryPortalLogout(st, mac, out pm);
            if (!string.IsNullOrEmpty(pm)) lastMsg = pm;

            if (!portalLogoutOk || _acLogout == 0)
            {
                SleepCancelable(400);
                PortalStatus mid = CheckStatus(false);
                if (mid.IsOffline)
                {
                    res.Success = true;
                    res.Message = unbindOk ? "注销并解绑 MAC 成功" : "注销成功";
                    return res;
                }
                string dm;
                if (TryDrcomDirectLogout(out dm))
                {
                    portalLogoutOk = true;
                }
                else if (!string.IsNullOrEmpty(dm))
                {
                    lastMsg = dm;
                }
            }

            // 3. 复核网关是否真正进入离线状态（最多等待约 3.5 秒，避免误报「注销成功」）
            for (int check = 0; check < 2; check++)
            {
                SleepCancelable(check == 0 ? 1200 : 1800);
                PortalStatus verified = CheckStatus(false);
                if (verified.IsOffline)
                {
                    res.Success = true;
                    res.Message = unbindOk ? "注销并解绑 MAC 成功" : "注销成功";
                    return res;
                }
            }

            // 若仍在线但前面未成功解绑 MAC，且有账号信息，做最后一次解绑尝试
            if (!unbindOk && !string.IsNullOrEmpty(effectiveUser))
            {
                string m2;
                if (TryUnbindMac(effectiveUser, mac, st.ClientIp, out m2))
                {
                    SleepCancelable(1500);
                    if (CheckStatus(false).IsOffline)
                    {
                        res.Success = true;
                        res.Message = "注销并解绑 MAC 成功";
                        return res;
                    }
                }
            }

            res.Success = false;
            if (unbindOk || portalLogoutOk)
            {
                res.Message = "已发送注销与解绑请求，但网关仍显示在线（请稍候或检查是否触发自动重连）";
            }
            else
            {
                res.Message = string.IsNullOrEmpty(lastMsg) ? "注销失败" : lastMsg;
            }
            return res;
        }
    }
}

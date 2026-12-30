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
        public string AcSource;
        public string MacSource;
        public string RawSummary;
        public string ErrorMessage;

        public PortalStatus()
        {
            ActiveSessionSeconds = -1;
            AcSource = "未获取";
            MacSource = "未获取";
        }
    }

    internal sealed class AuthResult
    {
        public bool Success;
        public bool AlreadyOnline;
        public bool IsCredentialError;
        public bool LooksLikePasswordError;
        public int HttpStatus;
        public int RetCode;
        public string Message;
        public string ParamSummary;
    }

    internal sealed class RedirectParams
    {
        public string ClientIp;
        public string ClientMac;
        public string WlanAcIp;
        public string WlanAcName;
        public string VlanId;
        public bool HasAc { get { return !string.IsNullOrEmpty(WlanAcIp) || !string.IsNullOrEmpty(WlanAcName); } }
    }

    internal sealed class LocalNicInfo
    {
        public string Name;
        public string Description;
        public string Ip;
        public string Mac;
        public bool HasGateway;
        public bool IsWireless;
        public bool IsVirtual;
        public int Metric;
    }

    internal sealed class DrComClient
    {
        private sealed class AcPair
        {
            public string AcIp;
            public string AcName;
        }

        private static readonly object SubnetAcLock = new object();
        private static readonly Dictionary<string, AcPair> SubnetAcCache = new Dictionary<string, AcPair>(StringComparer.Ordinal);

        private static readonly string[][] CaptiveProbes = new string[][]
        {
            new string[] { "1.1.1.1", "http://1.1.1.1/" },
            new string[] { "223.5.5.5", "http://223.5.5.5/" },
            new string[] { "msftconnecttest", "http://www.msftconnecttest.com/connecttest.txt" },
            new string[] { "apple", "http://captive.apple.com/hotspot-detect.html" }
        };

        private static readonly string[] VirtualNicKeywords = new string[]
        {
            "vpn", "tun", "tap", "wintun", "wireguard", "clash", "sing-box", "mihomo",
            "vmware", "virtual", "vbox", "hyper-v", "docker", "sangfor", "ikuuu",
            "tailscale", "zerotier", "radmin", "hamachi", "loopback"
        };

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

        public DrComClient(string host, int port, CancellationToken cancel)
        {
            _cancel = cancel;
            _host = string.IsNullOrEmpty(host) ? SchoolPreset.Cqcai.PortalHost : host.Trim();
            _port = port > 0 ? port : SchoolPreset.Cqcai.PortalPort;
        }

        internal static void ClearSubnetCache()
        {
            lock (SubnetAcLock)
            {
                SubnetAcCache.Clear();
            }
        }

        internal static string SubnetKey(string ip)
        {
            if (!IsValidUsableIPv4(ip)) return "";
            int lastDot = ip.LastIndexOf('.');
            return lastDot > 0 ? ip.Substring(0, lastDot) : "";
        }

        private static void RememberSubnetAc(string clientIp, string acIp, string acName)
        {
            string key = SubnetKey(clientIp);
            if (string.IsNullOrEmpty(key) || (string.IsNullOrEmpty(acIp) && string.IsNullOrEmpty(acName))) return;
            lock (SubnetAcLock)
            {
                SubnetAcCache[key] = new AcPair { AcIp = acIp ?? "", AcName = acName ?? "" };
            }
        }

        private static bool TryGetSubnetAc(string clientIp, out string acIp, out string acName)
        {
            acIp = "";
            acName = "";
            string key = SubnetKey(clientIp);
            if (string.IsNullOrEmpty(key)) return false;
            lock (SubnetAcLock)
            {
                AcPair pair;
                if (SubnetAcCache.TryGetValue(key, out pair) && pair != null)
                {
                    acIp = pair.AcIp ?? "";
                    acName = pair.AcName ?? "";
                    return !string.IsNullOrEmpty(acIp) || !string.IsNullOrEmpty(acName);
                }
            }
            return false;
        }

        internal static bool IsValidUsableIPv4(string ip)
        {
            if (string.IsNullOrEmpty(ip)) return false;
            IPAddress addr;
            if (!IPAddress.TryParse(ip.Trim(), out addr)) return false;
            if (addr.AddressFamily != AddressFamily.InterNetwork) return false;
            byte[] b = addr.GetAddressBytes();
            if (b[0] == 0 || b[0] == 127 || b[0] >= 224) return false;
            if (b[0] == 169 && b[1] == 254) return false;
            if (b[0] == 198 && (b[1] == 18 || b[1] == 19)) return false;
            return true;
        }

        internal static string NormalizeValidMac(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string cleaned = raw.Trim().Replace("-", "").Replace(":", "").ToLowerInvariant();
            if (cleaned.Length != 12 || cleaned == "000000000000") return "";
            for (int i = 0; i < 12; i++)
            {
                char c = cleaned[i];
                bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f');
                if (!hex) return "";
            }
            return cleaned;
        }

        private static bool IsValidAcName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string s = name.Trim();
            if (s.Length == 0 || s.Length > 64) return false;
            for (int i = 0; i < s.Length; i++)
            {
                if (char.IsControl(s[i]) || char.IsWhiteSpace(s[i])) return false;
            }
            return true;
        }

        private static bool IsVirtualNicName(string name, string desc)
        {
            string combined = ((name ?? "") + " " + (desc ?? "")).ToLowerInvariant();
            for (int i = 0; i < VirtualNicKeywords.Length; i++)
            {
                if (combined.IndexOf(VirtualNicKeywords[i], StringComparison.Ordinal) >= 0) return true;
            }
            return false;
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

        private static List<LocalNicInfo> CollectActiveLocalNics()
        {
            List<LocalNicInfo> list = new List<LocalNicInfo>();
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
                    StringBuilder sb = new StringBuilder(12);
                    for (int j = 0; j < macBytes.Length; j++) sb.Append(macBytes[j].ToString("x2"));
                    string mac = NormalizeValidMac(sb.ToString());
                    if (string.IsNullOrEmpty(mac)) continue;

                    IPInterfaceProperties props = nic.GetIPProperties();
                    bool hasGw = props.GatewayAddresses != null && props.GatewayAddresses.Count > 0;
                    int metric = 1000;
                    try
                    {
                        IPv4InterfaceProperties v4p = props.GetIPv4Properties();
                        if (v4p != null) metric = v4p.Index;
                    }
                    catch { }

                    bool isVirtual = IsVirtualNicName(nic.Name, nic.Description);
                    bool isWireless = nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
                    foreach (UnicastIPAddressInformation ua in props.UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string ip = ua.Address.ToString();
                        if (!IsValidUsableIPv4(ip)) continue;
                        list.Add(new LocalNicInfo
                        {
                            Name = nic.Name ?? "",
                            Description = nic.Description ?? "",
                            Ip = ip,
                            Mac = mac,
                            HasGateway = hasGw,
                            IsWireless = isWireless,
                            IsVirtual = isVirtual,
                            Metric = metric
                        });
                    }
                }
            }
            catch { }
            return list;
        }

        internal static void MatchNicForIp(
            IEnumerable<LocalNicInfo> nics,
            string targetIp,
            out string resolvedIp,
            out string resolvedMac,
            out string macSource)
        {
            resolvedIp = IsValidUsableIPv4(targetIp) ? targetIp.Trim() : "";
            resolvedMac = "";
            macSource = "未获取";
            if (nics == null) return;

            // 1. 已知网关看到的本机 IP 时，必须按精确 IP 匹配对应物理网卡 MAC，禁止拿无关网卡 MAC 顶替。
            if (!string.IsNullOrEmpty(resolvedIp))
            {
                LocalNicInfo exact = null;
                foreach (LocalNicInfo n in nics)
                {
                    if (n == null || !string.Equals(n.Ip, resolvedIp, StringComparison.Ordinal)) continue;
                    string validMac = NormalizeValidMac(n.Mac);
                    if (string.IsNullOrEmpty(validMac)) continue;
                    if (exact == null || (exact.IsVirtual && !n.IsVirtual)) exact = n;
                }
                if (exact != null)
                {
                    resolvedMac = NormalizeValidMac(exact.Mac);
                    macSource = "同IP网卡";
                }
                else
                {
                    macSource = "未匹配网卡";
                }
                return;
            }

            // 2. 仅当网关未返回本机 IP 时，才择优挑选非虚拟、带网关的物理网卡作为回退。
            LocalNicInfo best = null;
            int bestScore = int.MaxValue;
            foreach (LocalNicInfo n in nics)
            {
                if (n == null || !n.HasGateway || !IsValidUsableIPv4(n.Ip)) continue;
                string validMac = NormalizeValidMac(n.Mac);
                if (string.IsNullOrEmpty(validMac)) continue;
                int score = (n.IsVirtual ? 100000 : 0) + (n.IsWireless ? 1000 : 0) + Math.Max(0, n.Metric);
                if (best == null || score < bestScore)
                {
                    best = n;
                    bestScore = score;
                }
            }
            if (best != null)
            {
                resolvedIp = best.Ip.Trim();
                resolvedMac = NormalizeValidMac(best.Mac);
                macSource = "回退网卡";
            }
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
                try
                {
                    string k = Uri.UnescapeDataString(pairs[i].Substring(0, eq)).Trim().ToLowerInvariant();
                    string v = Uri.UnescapeDataString(pairs[i].Substring(eq + 1)).Trim();
                    if (!string.IsNullOrEmpty(v) && !target.ContainsKey(k))
                    {
                        target[k] = v;
                    }
                }
                catch { }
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

        internal static bool TryExtractRedirectParams(string portalHost, string location, string body, out RedirectParams parsed)
        {
            parsed = null;
            List<string> candidates = new List<string>();
            if (!string.IsNullOrEmpty(location)) candidates.Add(location.Trim());
            if (!string.IsNullOrEmpty(body) && body.IndexOf("http", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                MatchCollection matches = Regex.Matches(body, @"https?://[^\s'""<>]+", RegexOptions.IgnoreCase);
                for (int i = 0; i < matches.Count && i < 16; i++)
                {
                    string u = matches[i].Value.Trim();
                    if (!string.IsNullOrEmpty(u)) candidates.Add(u);
                }
            }

            RedirectParams partial = null;
            for (int i = 0; i < candidates.Count; i++)
            {
                string rawUrl = candidates[i];
                Uri uri;
                if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out uri)) continue;
                if (!string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase)) continue;

                Dictionary<string, string> q = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                ParseQueryParams(rawUrl, q);
                if (q.Count == 0) continue;

                bool hostMatchesPortal = !string.IsNullOrEmpty(portalHost) &&
                    string.Equals(uri.Host, portalHost, StringComparison.OrdinalIgnoreCase);

                string qIp = PickQuery(q, "wlanuserip", "userip", "user-ip", "client_ip", "uip", "ip");
                string qMac = NormalizeValidMac(PickQuery(q, "wlanusermac", "usermac", "user-mac", "umac", "client_mac", "mac"));
                string qAcIp = PickQuery(q, "wlanacip", "acip", "switchip", "nasip", "nas-ip");
                string qAcName = PickQuery(q, "wlanacname", "sysname", "nasname", "nas-name");
                string qVlan = PickQuery(q, "vlanid", "vlan");

                if (!IsValidUsableIPv4(qIp)) qIp = "";
                if (!IsValidUsableIPv4(qAcIp)) qAcIp = "";
                if (!IsValidAcName(qAcName)) qAcName = "";
                int vlanNum;
                if (string.IsNullOrEmpty(qVlan) || !int.TryParse(qVlan, out vlanNum) || vlanNum < 0) qVlan = "";

                bool hasPortalKeys = !string.IsNullOrEmpty(qAcIp) || !string.IsNullOrEmpty(qAcName) ||
                    (!string.IsNullOrEmpty(qIp) && !string.IsNullOrEmpty(qMac));
                if (!hostMatchesPortal && !hasPortalKeys) continue;

                RedirectParams item = new RedirectParams
                {
                    ClientIp = qIp,
                    ClientMac = qMac,
                    WlanAcIp = qAcIp,
                    WlanAcName = qAcName,
                    VlanId = qVlan
                };

                if (!string.IsNullOrEmpty(item.WlanAcIp))
                {
                    parsed = item;
                    return true;
                }
                if (partial == null && (item.HasAc || !string.IsNullOrEmpty(item.ClientIp) || !string.IsNullOrEmpty(item.ClientMac)))
                {
                    partial = item;
                }
            }

            if (partial != null)
            {
                parsed = partial;
                return true;
            }
            return false;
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
            st.WlanAcIp = "";
            st.WlanAcName = "";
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

                string ip = GetStr(dict, "v46ip");
                if (string.IsNullOrEmpty(ip)) ip = GetStr(dict, "v4ip");
                if (string.IsNullOrEmpty(ip)) ip = GetStr(dict, "ss5");
                if (IsValidUsableIPv4(ip)) st.ClientIp = ip;

                string ss4 = NormalizeValidMac(GetStr(dict, "ss4"));
                if (!string.IsNullOrEmpty(ss4))
                {
                    st.ClientMac = ss4;
                    st.MacSource = "网关返回";
                }
                st.OnlineMac = NormalizeValidMac(GetStr(dict, "olmac"));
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
            if (string.IsNullOrEmpty(st.ClientIp) || string.IsNullOrEmpty(NormalizeValidMac(st.ClientMac)))
            {
                string resolvedIp, resolvedMac, macSrc;
                MatchNicForIp(CollectActiveLocalNics(), st.ClientIp, out resolvedIp, out resolvedMac, out macSrc);
                if (string.IsNullOrEmpty(st.ClientIp) && !string.IsNullOrEmpty(resolvedIp))
                {
                    st.ClientIp = resolvedIp;
                }
                if (string.IsNullOrEmpty(NormalizeValidMac(st.ClientMac)))
                {
                    if (!string.IsNullOrEmpty(resolvedMac)) st.ClientMac = resolvedMac;
                    st.MacSource = macSrc;
                }
            }

            // 若未从动态跳转拿到 AC 参数，先查当前网段已验证过的缓存，最后才整体回退到预设兜底对（绝不混拼新旧 AC）。
            if (string.IsNullOrEmpty(st.WlanAcIp) && string.IsNullOrEmpty(st.WlanAcName))
            {
                string cachedIp, cachedName;
                if (TryGetSubnetAc(st.ClientIp, out cachedIp, out cachedName))
                {
                    st.WlanAcIp = cachedIp;
                    st.WlanAcName = cachedName;
                    st.AcSource = "同网段缓存";
                }
                else
                {
                    st.WlanAcIp = SchoolPreset.Cqcai.FallbackAcIp;
                    st.WlanAcName = SchoolPreset.Cqcai.FallbackAcName;
                    st.AcSource = "兜底预设";
                }
            }

            return st;
        }

        private void EnrichFromPortalAndRedirect(PortalStatus st)
        {
            // 1. 优先用裸 IPv4 探测（跳过离线 DNS 超时），再回退常见连通性域名，取首个可信校园网跳转参数。
            for (int i = 0; i < CaptiveProbes.Length; i++)
            {
                _cancel.ThrowIfCancellationRequested();
                string probeName = CaptiveProbes[i][0];
                string probeUrl = CaptiveProbes[i][1];
                try
                {
                    int code;
                    string loc;
                    string body = HttpGetDirect(probeUrl, 2200, out code, out loc);
                    RedirectParams parsed;
                    if (TryExtractRedirectParams(_host, loc, body, out parsed))
                    {
                        if (string.IsNullOrEmpty(st.ClientIp) && !string.IsNullOrEmpty(parsed.ClientIp))
                        {
                            st.ClientIp = parsed.ClientIp;
                        }
                        if (string.IsNullOrEmpty(NormalizeValidMac(st.ClientMac)) && !string.IsNullOrEmpty(parsed.ClientMac))
                        {
                            st.ClientMac = parsed.ClientMac;
                            st.MacSource = "动态跳转";
                        }
                        if (!string.IsNullOrEmpty(parsed.VlanId))
                        {
                            st.VlanId = parsed.VlanId;
                        }
                        if (parsed.HasAc)
                        {
                            // 成对覆盖 AC IP 与 AC Name，不与旧兜底值混拼。
                            st.WlanAcIp = parsed.WlanAcIp ?? "";
                            st.WlanAcName = parsed.WlanAcName ?? "";
                            st.AcSource = "动态跳转(" + probeName + ")";
                            RememberSubnetAc(
                                !string.IsNullOrEmpty(st.ClientIp) ? st.ClientIp : parsed.ClientIp,
                                st.WlanAcIp,
                                st.WlanAcName);
                            break;
                        }
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch { }
            }

            // 2. 读取 a79.htm 补充缺失的 v46ip / ss4 / vlanid（不覆盖已从重定向获得的精确参数）
            if (string.IsNullOrEmpty(st.ClientIp) || string.IsNullOrEmpty(NormalizeValidMac(st.ClientMac)) || st.VlanId == "0")
            {
                try
                {
                    int code;
                    string loc;
                    string html = HttpGetDirect(string.Format("http://{0}/a79.htm", _host), 4000, out code, out loc);
                    if (!string.IsNullOrEmpty(html))
                    {
                        if (string.IsNullOrEmpty(st.ClientIp))
                        {
                            Match mip = Regex.Match(html, @"v46ip\s*=\s*'([^']+)'");
                            if (mip.Success && IsValidUsableIPv4(mip.Groups[1].Value))
                                st.ClientIp = mip.Groups[1].Value.Trim();
                        }
                        if (string.IsNullOrEmpty(st.ClientIp))
                        {
                            Match mss5 = Regex.Match(html, @"ss5\s*=\s*""([^""]+)""");
                            if (mss5.Success && IsValidUsableIPv4(mss5.Groups[1].Value))
                                st.ClientIp = mss5.Groups[1].Value.Trim();
                        }
                        if (string.IsNullOrEmpty(NormalizeValidMac(st.ClientMac)))
                        {
                            Match mss4 = Regex.Match(html, @"ss4\s*=\s*""([^""]+)""");
                            if (mss4.Success)
                            {
                                string v = NormalizeValidMac(mss4.Groups[1].Value);
                                if (!string.IsNullOrEmpty(v))
                                {
                                    st.ClientMac = v;
                                    st.MacSource = "a79页面";
                                }
                            }
                        }
                        if (st.VlanId == "0")
                        {
                            Match mvlan = Regex.Match(html, @"vlanid\s*=\s*""([^""]+)""");
                            int vlanNum;
                            if (mvlan.Success && int.TryParse(mvlan.Groups[1].Value.Trim(), out vlanNum) && vlanNum > 0)
                            {
                                st.VlanId = vlanNum.ToString();
                            }
                        }
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch { }
            }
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
                res.HttpStatus = code;
                res.ParamSummary = string.Format("AC={0}, MAC={1}", st.AcSource ?? "未获取", st.MacSource ?? "未获取");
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
                    // Dr.COM ret_code=1/4 可能是账号密码错误，也可能是网关业务拒绝码（如 512）
                    res.IsCredentialError = true;
                    res.LooksLikePasswordError = IsLikelyPasswordMessage(msg);
                    res.Message = string.IsNullOrEmpty(msg)
                        ? string.Format("认证被拒绝 (HTTP {0}, ret_code={1})", code, retCode)
                        : string.Format("{0} (HTTP {1}, ret_code={2})", msg, code, retCode);
                    return res;
                }

                res.Message = string.IsNullOrEmpty(msg)
                    ? string.Format("登录失败 (HTTP {0}, result={1}, ret_code={2})", code, resultStr, retCode)
                    : string.Format("{0} (HTTP {1}, ret_code={2})", msg, code, retCode);
                return res;
            }
            catch (Exception)
            {
                _cancel.ThrowIfCancellationRequested();
                res.ParamSummary = string.Format("AC={0}, MAC={1}", st.AcSource ?? "未获取", st.MacSource ?? "未获取");
                res.Message = "登录请求异常，请稍后重试";
                return res;
            }
        }

        internal static bool IsLikelyPasswordMessage(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return true;
            string s = msg.Trim();
            int pureCode;
            if (int.TryParse(s, out pureCode)) return false;
            string lower = s.ToLowerInvariant();
            if (lower.IndexOf("密码", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("账号", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("帐号", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("用户", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("password", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("passwd", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("account", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("ldap", StringComparison.Ordinal) >= 0)
            {
                return true;
            }
            return false;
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
            try
            {
                return LogoutCore(username, st);
            }
            finally
            {
                // 注销后清除本次实例的 loadConfig 缓存，确保后续离线重登按最新离线参数重新获取配置。
                _configLoaded = false;
            }
        }

        private AuthResult LogoutCore(string username, PortalStatus st)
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

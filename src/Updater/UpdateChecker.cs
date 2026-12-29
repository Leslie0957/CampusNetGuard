using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace CampusNetGuard
{
    internal sealed class UpdateCheckResult
    {
        public bool Success;
        public bool NotModified;
        public bool NetworkError;
        public bool NoReleaseYet;
        public bool HasUpdate;
        public bool HasDirectExeAsset;
        public bool UsedMirror;
        public string SourceLabel;
        public string ETag;
        public string CurrentVersion;
        public string LatestVersion;
        public string ReleaseTitle;
        public string ReleaseNotes;
        public string ReleasePageUrl;
        public string DownloadUrl;
        public string AssetName;
        public string ChecksumUrl;
        public string ExpectedSha256;
        public string ErrorMessage;
    }

    internal static class UpdateChecker
    {
        public static Version ParseSemVer(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            string s = raw.Trim();
            if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s.Substring(1);
            int dash = s.IndexOfAny(new char[] { '-', '+' });
            if (dash >= 0) s = s.Substring(0, dash);
            string[] parts = s.Split('.');
            if (parts.Length < 2) return null;
            int maj, min, pat = 0;
            if (!int.TryParse(parts[0], out maj) || !int.TryParse(parts[1], out min)) return null;
            if (parts.Length >= 3) int.TryParse(parts[2], out pat);
            return new Version(Math.Max(0, maj), Math.Max(0, min), Math.Max(0, pat));
        }

        public static bool IsValidSha256Hex(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            return Regex.IsMatch(s.Trim(), "^[0-9a-fA-F]{64}$");
        }

        public static string ParseAssetDigestSha256(string digest)
        {
            if (string.IsNullOrEmpty(digest)) return "";
            string s = digest.Trim();
            if (s.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(7).Trim();
            }
            return IsValidSha256Hex(s) ? s.ToLowerInvariant() : "";
        }

        internal static bool IsCachedCdnUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            return url.IndexOf("jsdelivr.net", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   url.IndexOf("jsd.onmicrosoft.cn", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static UpdateCheckResult CheckLatest(string cachedETag)
        {
            UpdateCheckResult direct = CheckLatestFromUrl(AppMeta.ReleasesApiUrl, AppMeta.CurrentVersion, cachedETag);
            if (direct.Success)
            {
                return direct;
            }

            // GitHub 直连超时、网络错误或触发频率限制时，自动切换国内免代理加速通道（仅读取本仓库云端构建的 latest.json）
            UpdateCheckResult mirror = CheckLatestFromManifestUrls(AppMeta.ManifestFallbackUrls, AppMeta.CurrentVersion);
            if (mirror.Success)
            {
                return mirror;
            }

            direct.ErrorMessage = "访问 GitHub 及加速通道均失败，请检查网络连接或开启代理后重试。";
            return direct;
        }

        public static UpdateCheckResult CheckLatestFromUrl(string apiUrl, string currentVersionStr)
        {
            return CheckLatestFromUrl(apiUrl, currentVersionStr, null);
        }

        public static UpdateCheckResult CheckLatestFromUrl(string apiUrl, string currentVersionStr, string cachedETag)
        {
            UpdateCheckResult res = new UpdateCheckResult();
            res.CurrentVersion = string.IsNullOrEmpty(currentVersionStr) ? AppMeta.CurrentVersion : currentVersionStr.Trim();
            res.ReleasePageUrl = AppMeta.ReleasesPageUrl;
            res.SourceLabel = "GitHub";

            try
            {
                EnableModernTls();

                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(apiUrl);
                req.Method = "GET";
                req.Timeout = 7000;
                req.ReadWriteTimeout = 8000;
                req.KeepAlive = false;
                req.UserAgent = "CampusNetGuard/" + res.CurrentVersion;
                req.Accept = "application/vnd.github+json";
                if (!string.IsNullOrEmpty(cachedETag))
                {
                    req.Headers["If-None-Match"] = cachedETag;
                }
                req.Proxy = WebRequest.DefaultWebProxy;
                if (req.Proxy != null)
                {
                    req.Proxy.Credentials = CredentialCache.DefaultCredentials;
                }

                HttpWebResponse resp = null;
                try
                {
                    try
                    {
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
                            res.NetworkError = true;
                            res.ErrorMessage = "访问 GitHub 失败，可能需要开启代理。";
                            return res;
                        }
                    }

                    int statusCode = (int)resp.StatusCode;
                    res.ETag = resp.Headers["ETag"] ?? cachedETag;

                    if (statusCode == 304)
                    {
                        res.Success = true;
                        res.NotModified = true;
                        return res;
                    }

                    string body = ReadResponseText(resp);

                    if (statusCode == 404)
                    {
                        res.Success = true;
                        res.NoReleaseYet = true;
                        return res;
                    }
                    if (statusCode == 403 || statusCode == 429)
                    {
                        res.ErrorMessage = "GitHub 请求频率受限，请稍后再试。";
                        return res;
                    }
                    if (statusCode < 200 || statusCode >= 300)
                    {
                        res.NetworkError = true;
                        res.ErrorMessage = string.Format("访问 GitHub 失败（HTTP {0}），可能需要开启代理。", statusCode);
                        return res;
                    }

                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    Dictionary<string, object> dict = ser.Deserialize<Dictionary<string, object>>(body);
                    if (dict == null)
                    {
                        res.ErrorMessage = "更新信息解析失败。";
                        return res;
                    }

                    string tag = GetDictStr(dict, "tag_name");
                    string name = GetDictStr(dict, "name");
                    if (string.IsNullOrEmpty(name)) name = tag;
                    string notes = GetDictStr(dict, "body");
                    string htmlUrl = GetDictStr(dict, "html_url");
                    if (string.IsNullOrEmpty(htmlUrl)) htmlUrl = AppMeta.ReleasesPageUrl;

                    string downloadUrl = "";
                    string assetName = "";
                    string assetSha256 = "";
                    string checksumUrl = "";
                    if (dict.ContainsKey("assets") && dict["assets"] is IEnumerable)
                    {
                        foreach (object item in (IEnumerable)dict["assets"])
                        {
                            Dictionary<string, object> a = item as Dictionary<string, object>;
                            if (a == null) continue;
                            string aname = GetDictStr(a, "name");
                            string aurl = GetDictStr(a, "browser_download_url");
                            if (string.IsNullOrEmpty(aname) || string.IsNullOrEmpty(aurl)) continue;
                            if (string.IsNullOrEmpty(downloadUrl) && aname.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                            {
                                downloadUrl = aurl;
                                assetName = aname;
                                assetSha256 = ParseAssetDigestSha256(GetDictStr(a, "digest"));
                            }
                            else if (string.IsNullOrEmpty(checksumUrl) && string.Equals(aname, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                            {
                                checksumUrl = aurl;
                            }
                        }
                    }

                    Version curV = ParseSemVer(res.CurrentVersion);
                    Version latV = ParseSemVer(tag);

                    res.Success = true;
                    res.LatestVersion = tag.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? tag.Substring(1) : tag;
                    res.ReleaseTitle = string.IsNullOrEmpty(name) ? ("v" + res.LatestVersion) : name;
                    res.ReleaseNotes = notes;
                    res.ReleasePageUrl = htmlUrl;
                    res.HasDirectExeAsset = !string.IsNullOrEmpty(downloadUrl);
                    res.AssetName = assetName;
                    res.ChecksumUrl = checksumUrl;
                    res.ExpectedSha256 = assetSha256;
                    res.DownloadUrl = res.HasDirectExeAsset ? downloadUrl : res.ReleasePageUrl;
                    res.HasUpdate = (curV != null && latV != null && latV > curV);
                    return res;
                }
                finally
                {
                    if (resp != null) resp.Close();
                }
            }
            catch
            {
                res.NetworkError = true;
                res.ErrorMessage = "访问 GitHub 失败，可能需要开启代理。";
                return res;
            }
        }

        public static UpdateCheckResult CheckLatestFromManifestUrls(string[] manifestUrls, string currentVersionStr)
        {
            UpdateCheckResult last = new UpdateCheckResult();
            last.CurrentVersion = string.IsNullOrEmpty(currentVersionStr) ? AppMeta.CurrentVersion : currentVersionStr.Trim();
            last.NetworkError = true;
            last.ErrorMessage = "加速通道暂不可用。";

            if (manifestUrls == null) return last;
            UpdateCheckResult cachedFallback = null;
            for (int i = 0; i < manifestUrls.Length; i++)
            {
                UpdateCheckResult r = CheckLatestFromManifestUrl(manifestUrls[i], last.CurrentVersion, false);
                if (r.Success)
                {
                    if (r.HasUpdate || !IsCachedCdnUrl(manifestUrls[i]))
                    {
                        return r;
                    }
                    if (cachedFallback == null)
                    {
                        cachedFallback = r;
                    }
                }
                else
                {
                    last = r;
                }
            }
            return cachedFallback != null ? cachedFallback : last;
        }

        public static string FindExpectedSha256FromManifestUrls(string[] manifestUrls, string assetName, bool allowAnyOriginForTest)
        {
            if (manifestUrls == null) return "";
            for (int i = 0; i < manifestUrls.Length; i++)
            {
                UpdateCheckResult r = CheckLatestFromManifestUrl(manifestUrls[i], AppMeta.CurrentVersion, allowAnyOriginForTest);
                if (r.Success && IsValidSha256Hex(r.ExpectedSha256) &&
                    (string.IsNullOrEmpty(assetName) || string.Equals(r.AssetName, assetName, StringComparison.OrdinalIgnoreCase)))
                {
                    return r.ExpectedSha256.Trim().ToLowerInvariant();
                }
            }
            return "";
        }

        public static UpdateCheckResult CheckLatestFromManifestUrl(string manifestUrl, string currentVersionStr, bool allowAnyOriginForTest)
        {
            UpdateCheckResult res = new UpdateCheckResult();
            res.CurrentVersion = string.IsNullOrEmpty(currentVersionStr) ? AppMeta.CurrentVersion : currentVersionStr.Trim();
            res.ReleasePageUrl = AppMeta.ReleasesPageUrl;
            res.UsedMirror = true;
            res.SourceLabel = "加速通道";

            try
            {
                EnableModernTls();

                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(manifestUrl);
                req.Method = "GET";
                req.Timeout = 6000;
                req.ReadWriteTimeout = 7000;
                req.KeepAlive = false;
                req.UserAgent = "CampusNetGuard/" + res.CurrentVersion;
                req.Proxy = WebRequest.DefaultWebProxy;
                if (req.Proxy != null)
                {
                    req.Proxy.Credentials = CredentialCache.DefaultCredentials;
                }

                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    int code = (int)resp.StatusCode;
                    if (code < 200 || code >= 300)
                    {
                        res.NetworkError = true;
                        res.ErrorMessage = "加速通道返回 HTTP " + code;
                        return res;
                    }

                    string body = ReadResponseText(resp);
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    Dictionary<string, object> dict = ser.Deserialize<Dictionary<string, object>>(body);
                    if (dict == null)
                    {
                        res.ErrorMessage = "加速通道元数据格式无效。";
                        return res;
                    }

                    string verStr = GetDictStr(dict, "version");
                    string tag = GetDictStr(dict, "tag");
                    if (string.IsNullOrEmpty(verStr) && !string.IsNullOrEmpty(tag))
                    {
                        verStr = tag.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? tag.Substring(1) : tag;
                    }
                    Version curV = ParseSemVer(res.CurrentVersion);
                    Version latV = ParseSemVer(verStr);
                    if (latV == null)
                    {
                        res.ErrorMessage = "加速通道版本号无效。";
                        return res;
                    }

                    string downloadUrl = GetDictStr(dict, "download_url");
                    string checksumUrl = GetDictStr(dict, "checksum_url");
                    string releaseUrl = GetDictStr(dict, "release_url");
                    string assetName = GetDictStr(dict, "asset_name");
                    string sha256 = GetDictStr(dict, "sha256").ToLowerInvariant();
                    string notes = GetDictStr(dict, "notes");
                    string title = GetDictStr(dict, "name");

                    // 严格限定下载地址必须归属官方 GitHub 仓库，防止清单被篡改重定向
                    string expectedPrefix = "https://github.com/" + AppMeta.GitHubRepo + "/";
                    if (!allowAnyOriginForTest)
                    {
                        if (!string.IsNullOrEmpty(downloadUrl) && !downloadUrl.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase))
                        {
                            res.ErrorMessage = "加速通道下载地址不受信任。";
                            return res;
                        }
                        if (!string.IsNullOrEmpty(checksumUrl) && !checksumUrl.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase))
                        {
                            checksumUrl = "";
                        }
                        if (string.IsNullOrEmpty(releaseUrl) || !releaseUrl.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase))
                        {
                            releaseUrl = AppMeta.ReleasesPageUrl;
                        }
                    }

                    res.Success = true;
                    res.LatestVersion = verStr;
                    res.ReleaseTitle = string.IsNullOrEmpty(title) ? ("v" + verStr) : title;
                    res.ReleaseNotes = notes;
                    res.ReleasePageUrl = string.IsNullOrEmpty(releaseUrl) ? AppMeta.ReleasesPageUrl : releaseUrl;
                    res.AssetName = assetName;
                    res.HasDirectExeAsset = !string.IsNullOrEmpty(downloadUrl) && !string.IsNullOrEmpty(assetName);
                    res.DownloadUrl = res.HasDirectExeAsset ? downloadUrl : res.ReleasePageUrl;
                    res.ChecksumUrl = checksumUrl;
                    res.ExpectedSha256 = IsValidSha256Hex(sha256) ? sha256 : "";
                    res.HasUpdate = (curV != null && latV > curV);
                    return res;
                }
            }
            catch
            {
                res.NetworkError = true;
                res.ErrorMessage = "访问加速通道失败。";
                return res;
            }
        }

        private static void EnableModernTls()
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)12288; } catch { }
        }

        private static string ReadResponseText(HttpWebResponse resp)
        {
            using (Stream st = resp.GetResponseStream())
            {
                if (st == null) return "";
                using (StreamReader sr = new StreamReader(st, Encoding.UTF8))
                {
                    return sr.ReadToEnd();
                }
            }
        }

        private static string GetDictStr(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return "";
            return dict[key].ToString().Trim();
        }
    }
}

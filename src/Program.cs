using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("校园网登录工具")]
[assembly: AssemblyDescription("重庆人工智能学院校园网登录工具")]
[assembly: AssemblyProduct("校园网登录工具")]

namespace CampusNetGuard
{
    internal static class AppMeta
    {
        public const string GitHubRepo = "Leslie0957/CampusNetGuard";

        public static string ReleasesApiUrl
        {
            get { return "https://api.github.com/repos/" + GitHubRepo + "/releases/latest"; }
        }

        public static string ReleasesPageUrl
        {
            get { return "https://github.com/" + GitHubRepo + "/releases"; }
        }

        public static string CurrentVersion
        {
            get
            {
                object[] attrs = typeof(AppMeta).Assembly.GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), false);
                if (attrs != null && attrs.Length > 0)
                {
                    string v = ((AssemblyInformationalVersionAttribute)attrs[0]).InformationalVersion;
                    if (!string.IsNullOrEmpty(v)) return v.Trim();
                }
                Version ver = typeof(AppMeta).Assembly.GetName().Version;
                return string.Format("{0}.{1}.{2}", ver.Major, ver.Minor, ver.Build);
            }
        }
    }

    internal sealed class UpdateCheckResult
    {
        public bool Success;
        public bool NotModified;
        public bool NetworkError;
        public bool NoReleaseYet;
        public bool HasUpdate;
        public bool HasDirectExeAsset;
        public string ETag;
        public string CurrentVersion;
        public string LatestVersion;
        public string ReleaseTitle;
        public string ReleaseNotes;
        public string ReleasePageUrl;
        public string DownloadUrl;
        public string AssetName;
        public string ChecksumUrl;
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

        public static UpdateCheckResult CheckLatest(string cachedETag)
        {
            return CheckLatestFromUrl(AppMeta.ReleasesApiUrl, AppMeta.CurrentVersion, cachedETag);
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

            try
            {
                try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
                try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)12288; } catch { }

                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(apiUrl);
                req.Method = "GET";
                req.Timeout = 10000;
                req.ReadWriteTimeout = 10000;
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

                    string body = "";
                    using (Stream st = resp.GetResponseStream())
                    {
                        if (st != null)
                        {
                            using (StreamReader sr = new StreamReader(st, Encoding.UTF8))
                            {
                                body = sr.ReadToEnd();
                            }
                        }
                    }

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

                    string tag = dict.ContainsKey("tag_name") && dict["tag_name"] != null ? dict["tag_name"].ToString().Trim() : "";
                    string name = dict.ContainsKey("name") && dict["name"] != null ? dict["name"].ToString().Trim() : tag;
                    string notes = dict.ContainsKey("body") && dict["body"] != null ? dict["body"].ToString().Trim() : "";
                    string htmlUrl = dict.ContainsKey("html_url") && dict["html_url"] != null ? dict["html_url"].ToString().Trim() : AppMeta.ReleasesPageUrl;

                    string downloadUrl = "";
                    string assetName = "";
                    string checksumUrl = "";
                    if (dict.ContainsKey("assets") && dict["assets"] is IEnumerable)
                    {
                        foreach (object item in (IEnumerable)dict["assets"])
                        {
                            Dictionary<string, object> a = item as Dictionary<string, object>;
                            if (a == null) continue;
                            string aname = a.ContainsKey("name") && a["name"] != null ? a["name"].ToString().Trim() : "";
                            string aurl = a.ContainsKey("browser_download_url") && a["browser_download_url"] != null ? a["browser_download_url"].ToString().Trim() : "";
                            if (string.IsNullOrEmpty(aname) || string.IsNullOrEmpty(aurl)) continue;
                            if (string.IsNullOrEmpty(downloadUrl) && aname.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                            {
                                downloadUrl = aurl;
                                assetName = aname;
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
                    res.ReleasePageUrl = string.IsNullOrEmpty(htmlUrl) ? AppMeta.ReleasesPageUrl : htmlUrl;
                    res.HasDirectExeAsset = !string.IsNullOrEmpty(downloadUrl);
                    res.AssetName = assetName;
                    res.ChecksumUrl = checksumUrl;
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
    }

    internal sealed class UpdateDownloadResult
    {
        public bool Success;
        public bool Cancelled;
        public string FilePath;
        public string VerifiedSha256;
        public string ErrorMessage;
    }

    internal static class UpdateDownloader
    {
        private const long MinValidExeBytes = 65536;

        public static bool IsTrustedUpdateUrl(string url, bool allowLocalhost)
        {
            if (string.IsNullOrEmpty(url)) return false;
            if (url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase) ||
                url.StartsWith("https://objects.githubusercontent.com/", StringComparison.OrdinalIgnoreCase) ||
                url.StartsWith("https://release-assets.githubusercontent.com/", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (allowLocalhost &&
                (url.StartsWith("http://127.0.0.1:", StringComparison.OrdinalIgnoreCase) ||
                 url.StartsWith("http://localhost:", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
            return false;
        }

        public static bool CanWriteToDirectory(string exePath, out string errorMessage)
        {
            errorMessage = "";
            try
            {
                string dir = Path.GetDirectoryName(exePath);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                {
                    errorMessage = "当前程序所在目录不可访问，请使用浏览器下载更新。";
                    return false;
                }
                string probe = Path.Combine(dir, ".cng_write_test_" + Guid.NewGuid().ToString("N") + ".tmp");
                using (FileStream fs = File.Create(probe))
                {
                    fs.WriteByte(0);
                }
                File.Delete(probe);
                return true;
            }
            catch
            {
                errorMessage = "当前程序所在目录没有写入权限，请点击「查看发布页」手动下载替换。";
                return false;
            }
        }

        public static string ParseExpectedSha256(string sumsText, string assetName)
        {
            if (string.IsNullOrEmpty(sumsText)) return "";
            string fallbackExeHash = "";
            int exeEntryCount = 0;

            string[] lines = sumsText.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (string.IsNullOrEmpty(line)) continue;
                Match m = Regex.Match(line, @"^([0-9a-fA-F]{64})\s+\*?(.+)$");
                if (!m.Success) continue;

                string hash = m.Groups[1].Value.Trim().ToLowerInvariant();
                string fname = m.Groups[2].Value.Trim();
                string baseName = Path.GetFileName(fname);

                if (!string.IsNullOrEmpty(assetName) &&
                    (string.Equals(fname, assetName, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(baseName, assetName, StringComparison.OrdinalIgnoreCase)))
                {
                    return hash;
                }

                if (baseName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    exeEntryCount++;
                    fallbackExeHash = hash;
                }
            }

            if (string.IsNullOrEmpty(assetName) && exeEntryCount == 1)
            {
                return fallbackExeHash;
            }
            return "";
        }

        public static string ComputeFileSha256(string path)
        {
            using (FileStream fs = File.OpenRead(path))
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                {
                    sb.Append(hash[i].ToString("x2"));
                }
                return sb.ToString();
            }
        }

        public static UpdateDownloadResult DownloadAndVerify(
            UpdateCheckResult info,
            string targetTempPath,
            Action<int, string> onProgress,
            Func<bool> isCancelled)
        {
            if (info == null || !info.HasDirectExeAsset)
            {
                UpdateDownloadResult empty = new UpdateDownloadResult();
                empty.ErrorMessage = "当前发布未附带可直接下载的 EXE 文件，请点击「查看发布页」。";
                return empty;
            }
            return DownloadAndVerifyCore(
                info.DownloadUrl,
                info.AssetName,
                info.ChecksumUrl,
                targetTempPath,
                onProgress,
                isCancelled,
                false);
        }

        public static UpdateDownloadResult DownloadAndVerifyCore(
            string exeUrl,
            string assetName,
            string checksumUrl,
            string targetTempPath,
            Action<int, string> onProgress,
            Func<bool> isCancelled,
            bool allowLocalhostForTest)
        {
            UpdateDownloadResult res = new UpdateDownloadResult();
            res.FilePath = targetTempPath;

            if (!IsTrustedUpdateUrl(exeUrl, allowLocalhostForTest))
            {
                res.ErrorMessage = "下载地址不受信任，已取消更新。";
                return res;
            }
            if (!string.IsNullOrEmpty(checksumUrl) && !IsTrustedUpdateUrl(checksumUrl, allowLocalhostForTest))
            {
                res.ErrorMessage = "校验文件地址不受信任，已取消更新。";
                return res;
            }

            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)12288; } catch { }

            try
            {
                string dir = Path.GetDirectoryName(targetTempPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                TryDeleteFile(targetTempPath);

                if (onProgress != null) onProgress(2, "正在连接 GitHub 下载更新...");

                HttpWebRequest req = CreateDownloadRequest(exeUrl, 20000, 30000);
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    int statusCode = (int)resp.StatusCode;
                    if (statusCode < 200 || statusCode >= 300)
                    {
                        res.ErrorMessage = string.Format("下载失败（HTTP {0}），可能需要开启代理。", statusCode);
                        return res;
                    }

                    long totalBytes = resp.ContentLength;
                    long receivedBytes = 0;
                    int lastReportTick = Environment.TickCount;

                    using (Stream rs = resp.GetResponseStream())
                    using (FileStream fs = new FileStream(targetTempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        byte[] buf = new byte[16384];
                        int n;
                        while (rs != null && (n = rs.Read(buf, 0, buf.Length)) > 0)
                        {
                            if (isCancelled != null && isCancelled())
                            {
                                res.Cancelled = true;
                                res.ErrorMessage = "已取消更新。";
                                break;
                            }
                            fs.Write(buf, 0, n);
                            receivedBytes += n;

                            int nowTick = Environment.TickCount;
                            if (onProgress != null && (nowTick - lastReportTick >= 100 || (totalBytes > 0 && receivedBytes >= totalBytes)))
                            {
                                lastReportTick = nowTick;
                                if (totalBytes > 0)
                                {
                                    int pct = (int)Math.Min(85, Math.Max(4, (receivedBytes * 85L) / totalBytes));
                                    onProgress(pct, string.Format("正在下载更新... {0} KB / {1} KB",
                                        Math.Max(1, receivedBytes / 1024),
                                        Math.Max(1, totalBytes / 1024)));
                                }
                                else
                                {
                                    onProgress(45, string.Format("正在下载更新... {0} KB", Math.Max(1, receivedBytes / 1024)));
                                }
                            }
                        }
                    }
                }

                if (res.Cancelled)
                {
                    TryDeleteFile(targetTempPath);
                    return res;
                }

                // 基本 PE 可执行文件头校验
                FileInfo fi = new FileInfo(targetTempPath);
                if (!fi.Exists || fi.Length < MinValidExeBytes)
                {
                    TryDeleteFile(targetTempPath);
                    res.ErrorMessage = "下载文件异常（体积过小或下载不完整），已取消更新。";
                    return res;
                }

                byte[] header = new byte[2];
                bool isValidPe = false;
                using (FileStream fs = File.OpenRead(targetTempPath))
                {
                    if (fs.Read(header, 0, 2) == 2 && header[0] == 0x4D && header[1] == 0x5A)
                    {
                        isValidPe = true;
                    }
                }
                if (!isValidPe)
                {
                    TryDeleteFile(targetTempPath);
                    res.ErrorMessage = "下载文件校验失败（非有效 Windows 程序），已取消更新。";
                    return res;
                }

                if (isCancelled != null && isCancelled())
                {
                    TryDeleteFile(targetTempPath);
                    res.Cancelled = true;
                    res.ErrorMessage = "已取消更新。";
                    return res;
                }

                // SHA-256 完整性校验（若发布包含 SHA256SUMS.txt）
                if (!string.IsNullOrEmpty(checksumUrl))
                {
                    if (onProgress != null) onProgress(90, "正在校验 SHA-256 完整性...");
                    string sumsText;
                    try
                    {
                        HttpWebRequest sumReq = CreateDownloadRequest(checksumUrl, 12000, 12000);
                        using (HttpWebResponse sumResp = (HttpWebResponse)sumReq.GetResponse())
                        using (Stream s = sumResp.GetResponseStream())
                        using (StreamReader sr = new StreamReader(s, Encoding.UTF8))
                        {
                            sumsText = sr.ReadToEnd();
                        }
                    }
                    catch
                    {
                        TryDeleteFile(targetTempPath);
                        res.ErrorMessage = "校验文件下载失败，已取消更新（可重试或查看发布页）。";
                        return res;
                    }

                    string expectedHash = ParseExpectedSha256(sumsText, assetName);
                    if (string.IsNullOrEmpty(expectedHash))
                    {
                        TryDeleteFile(targetTempPath);
                        res.ErrorMessage = "未能从 SHA256SUMS.txt 匹配校验值，已取消更新。";
                        return res;
                    }

                    string actualHash = ComputeFileSha256(targetTempPath);
                    if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                    {
                        TryDeleteFile(targetTempPath);
                        res.ErrorMessage = "SHA-256 校验未通过，文件可能已损坏，已取消更新。";
                        return res;
                    }
                    res.VerifiedSha256 = actualHash;
                }

                if (onProgress != null) onProgress(100, "校验通过，正在重启并应用更新...");
                res.Success = true;
                return res;
            }
            catch (WebException)
            {
                TryDeleteFile(targetTempPath);
                res.ErrorMessage = "下载失败：访问 GitHub 失败，可能需要开启代理。";
                return res;
            }
            catch (Exception ex)
            {
                TryDeleteFile(targetTempPath);
                res.ErrorMessage = "下载更新失败：" + ex.Message;
                return res;
            }
        }

        private static HttpWebRequest CreateDownloadRequest(string url, int timeoutMs, int readWriteTimeoutMs)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = readWriteTimeoutMs;
            req.AllowAutoRedirect = true;
            req.MaximumAutomaticRedirections = 10;
            req.KeepAlive = false;
            req.UserAgent = "CampusNetGuard/" + AppMeta.CurrentVersion;
            req.Proxy = WebRequest.DefaultWebProxy;
            if (req.Proxy != null)
            {
                req.Proxy.Credentials = CredentialCache.DefaultCredentials;
            }
            return req;
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch { }
        }

        private static string EscapePsSingleQuoted(string s)
        {
            return (s ?? "").Replace("'", "''");
        }

        public static bool LaunchSelfReplaceScript(string downloadedExe, string currentExe, int currentPid, out string errorMessage)
        {
            errorMessage = "";
            try
            {
                string scriptPath = Path.Combine(
                    Path.GetTempPath(),
                    "CampusNetGuard_update_" + Guid.NewGuid().ToString("N") + ".ps1");

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("$ErrorActionPreference = 'SilentlyContinue'");
                sb.AppendLine("$targetPid = " + currentPid);
                sb.AppendLine("$src = '" + EscapePsSingleQuoted(downloadedExe) + "'");
                sb.AppendLine("$dst = '" + EscapePsSingleQuoted(currentExe) + "'");
                sb.AppendLine("$staged = $dst + '.new'");
                sb.AppendLine("$backup = $dst + '.bak'");
                sb.AppendLine("for ($i = 0; $i -lt 60; $i++) {");
                sb.AppendLine("    if (-not (Get-Process -Id $targetPid -ErrorAction SilentlyContinue)) { break }");
                sb.AppendLine("    Start-Sleep -Milliseconds 250");
                sb.AppendLine("}");
                sb.AppendLine("Start-Sleep -Milliseconds 300");
                sb.AppendLine("$replaced = $false");
                sb.AppendLine("for ($try = 0; $try -lt 16; $try++) {");
                sb.AppendLine("    try {");
                sb.AppendLine("        Copy-Item -LiteralPath $src -Destination $staged -Force -ErrorAction Stop");
                sb.AppendLine("        if (Test-Path -LiteralPath $dst) {");
                sb.AppendLine("            [System.IO.File]::Replace($staged, $dst, $backup)");
                sb.AppendLine("        } else {");
                sb.AppendLine("            Move-Item -LiteralPath $staged -Destination $dst -Force -ErrorAction Stop");
                sb.AppendLine("        }");
                sb.AppendLine("        $replaced = $true");
                sb.AppendLine("        break");
                sb.AppendLine("    } catch {");
                sb.AppendLine("        Start-Sleep -Milliseconds 300");
                sb.AppendLine("    }");
                sb.AppendLine("}");
                sb.AppendLine("Remove-Item -LiteralPath $staged -Force -ErrorAction SilentlyContinue");
                sb.AppendLine("if ($replaced) {");
                sb.AppendLine("    Remove-Item -LiteralPath $backup -Force -ErrorAction SilentlyContinue");
                sb.AppendLine("    Remove-Item -LiteralPath $src -Force -ErrorAction SilentlyContinue");
                sb.AppendLine("}");
                sb.AppendLine("if (Test-Path -LiteralPath $dst) {");
                sb.AppendLine("    Start-Process -FilePath $dst");
                sb.AppendLine("}");
                sb.AppendLine("Remove-Item -LiteralPath $PSCommandPath -Force -ErrorAction SilentlyContinue");

                File.WriteAllText(scriptPath, sb.ToString(), new UTF8Encoding(true));

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "powershell.exe";
                psi.Arguments = string.Format("-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{0}\"", scriptPath);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                Process.Start(psi);
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = "启动自动更新脚本失败：" + ex.Message;
                return false;
            }
        }
    }
    internal static class Program
    {
        private const string MutexName = "Local\\CQCAI_CampusNetGuard_SingleInstance_v1";
        private const string ShowEventName = "Local\\CQCAI_CampusNetGuard_ShowWindow_v1";

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static void Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }

            bool startMinimized = false;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--minimized", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(args[i], "-m", StringComparison.OrdinalIgnoreCase))
                    {
                        startMinimized = true;
                    }
                }
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    try
                    {
                        using (EventWaitHandle ev = EventWaitHandle.OpenExisting(ShowEventName))
                        {
                            ev.Set();
                        }
                    }
                    catch { }
                    return;
                }

                ServicePointManager.Expect100Continue = false;
                try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
                try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)12288; } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm(startMinimized, ShowEventName));
            }
        }
    }

    internal sealed class DeviceProfile
    {
        public const string PcId = "PC";
        public const string MobileId = "Mobile";

        public const string PcUserAgent =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/141.0.0.0 Safari/537.36 Edg/141.0.0.0";

        public const string MobileUserAgent =
            "Mozilla/5.0 (Linux; Android 10; K) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/141.0.0.0 Mobile Safari/537.36 EdgA/141.0.0.0";

        public string Id { get; private set; }
        public string ShortName { get; private set; }
        public string AccountPrefixCode { get; private set; }
        public string TerminalType { get; private set; }
        public string CallbackName { get; private set; }
        public string UserAgent { get; private set; }

        public static readonly DeviceProfile Pc = new DeviceProfile
        {
            Id = PcId,
            ShortName = "PC 端",
            AccountPrefixCode = "0",
            TerminalType = "1",
            CallbackName = "dr1020",
            UserAgent = PcUserAgent
        };

        public static readonly DeviceProfile Mobile = new DeviceProfile
        {
            Id = MobileId,
            ShortName = "移动端",
            AccountPrefixCode = "1",
            TerminalType = "2",
            CallbackName = "dr1012",
            UserAgent = MobileUserAgent
        };

        public static string NormalizeId(string raw)
        {
            if (string.Equals(raw, MobileId, StringComparison.OrdinalIgnoreCase))
            {
                return MobileId;
            }
            return PcId;
        }

        public static DeviceProfile FromId(string raw)
        {
            return string.Equals(NormalizeId(raw), MobileId, StringComparison.OrdinalIgnoreCase)
                ? Mobile
                : Pc;
        }
    }

    internal sealed class AppConfig
    {
        public string Username { get; set; }
        public string PasswordEncrypted { get; set; }
        public string DeviceType { get; set; } // "PC" or "Mobile"
        public bool GuardEnabled { get; set; }
        public bool AutoRecoverOnDrop { get; set; }
        public int CheckIntervalSeconds { get; set; }
        public bool ScheduledRefreshEnabled { get; set; }
        public int[] ScheduleDays { get; set; } // 0=Sunday .. 6=Saturday
        public int ScheduleHour { get; set; }
        public int ScheduleMinute { get; set; }
        public string PortalHost { get; set; }
        public int PortalPort { get; set; }
        public bool StartWithWindows { get; set; }
        public bool? ShowReconnectPopup { get; set; }
        public bool? ShowSessionBanner { get; set; }
        public bool? HasStartedGuardOnce { get; set; }
        public long LastLoginUtcTicks { get; set; }

        public static AppConfig CreateDefault()
        {
            AppConfig c = new AppConfig();
            c.Username = "";
            c.PasswordEncrypted = "";
            c.DeviceType = DeviceProfile.PcId;
            c.GuardEnabled = false;
            c.AutoRecoverOnDrop = true;
            c.CheckIntervalSeconds = 60;
            c.ScheduledRefreshEnabled = false;
            c.ScheduleDays = new int[] { 0 }; // 默认周日
            c.ScheduleHour = 4;
            c.ScheduleMinute = 0;
            c.PortalHost = "172.22.184.89";
            c.PortalPort = 801;
            c.StartWithWindows = false;
            c.ShowReconnectPopup = true;
            c.ShowSessionBanner = true;
            c.HasStartedGuardOnce = false;
            c.LastLoginUtcTicks = 0;
            return c;
        }
    }

    internal static class ConfigStore
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("CQCAI-CampusNetGuard-DPAPI-v1");
        private const string AutoStartRegPath = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";
        private const string AutoStartValueName = "CQCAI_CampusNetGuard";

        public static string DataDir
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "CampusNetGuard");
                if (!Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                return dir;
            }
        }

        public static string ConfigPath
        {
            get { return Path.Combine(DataDir, "config.json"); }
        }

        public static string LogPath
        {
            get { return Path.Combine(DataDir, "guard.log"); }
        }

        public static string EncryptPassword(string plain)
        {
            if (string.IsNullOrEmpty(plain)) return "";
            byte[] raw = Encoding.UTF8.GetBytes(plain);
            byte[] enc = ProtectedData.Protect(raw, Entropy, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(enc);
        }

        public static string DecryptPassword(string cipherB64)
        {
            if (string.IsNullOrEmpty(cipherB64)) return "";
            try
            {
                byte[] enc = Convert.FromBase64String(cipherB64);
                byte[] raw = ProtectedData.Unprotect(enc, Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(raw);
            }
            catch
            {
                return "";
            }
        }

        public static AppConfig Load()
        {
            AppConfig cfg = AppConfig.CreateDefault();
            try
            {
                if (File.Exists(ConfigPath))
                {
                    string json = File.ReadAllText(ConfigPath, Encoding.UTF8);
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    AppConfig loaded = ser.Deserialize<AppConfig>(json);
                    if (loaded != null)
                    {
                        cfg = loaded;
                    }
                }
            }
            catch
            {
                cfg = AppConfig.CreateDefault();
            }

            if (string.IsNullOrEmpty(cfg.PortalHost)) cfg.PortalHost = "172.22.184.89";
            if (cfg.PortalPort <= 0) cfg.PortalPort = 801;
            cfg.DeviceType = DeviceProfile.NormalizeId(cfg.DeviceType);
            if (cfg.CheckIntervalSeconds < 15 || cfg.CheckIntervalSeconds > 3600) cfg.CheckIntervalSeconds = 60;
            if (cfg.ScheduleDays == null) cfg.ScheduleDays = new int[] { 0 };
            if (cfg.ScheduleHour < 0 || cfg.ScheduleHour > 23) cfg.ScheduleHour = 4;
            if (cfg.ScheduleMinute < 0 || cfg.ScheduleMinute > 59) cfg.ScheduleMinute = 0;
            if (!cfg.ShowReconnectPopup.HasValue) cfg.ShowReconnectPopup = true;
            if (!cfg.ShowSessionBanner.HasValue) cfg.ShowSessionBanner = true;
            if (!cfg.HasStartedGuardOnce.HasValue) cfg.HasStartedGuardOnce = cfg.GuardEnabled;

            cfg.StartWithWindows = IsAutoStartEnabled();
            return cfg;
        }

        public static void Save(AppConfig cfg)
        {
            JavaScriptSerializer ser = new JavaScriptSerializer();
            string json = ser.Serialize(cfg);
            File.WriteAllText(ConfigPath, json, new UTF8Encoding(false));
        }

        public static bool IsAutoStartEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(AutoStartRegPath, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(AutoStartValueName);
                    return val != null && !string.IsNullOrEmpty(val.ToString());
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool SyncAutoStartPathIfEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(AutoStartRegPath, true))
                {
                    if (key == null) return false;
                    object val = key.GetValue(AutoStartValueName);
                    if (val == null) return false;
                    string current = val.ToString().Trim();
                    if (string.IsNullOrEmpty(current)) return false;

                    string expected = string.Format("\"{0}\" --minimized", Application.ExecutablePath);
                    if (!string.Equals(current, expected, StringComparison.OrdinalIgnoreCase))
                    {
                        key.SetValue(AutoStartValueName, expected);
                        return true;
                    }
                    return false;
                }
            }
            catch
            {
                return false;
            }
        }

        public static void SetAutoStart(bool enable)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(AutoStartRegPath, true))
            {
                if (key == null) return;
                if (enable)
                {
                    string exePath = Application.ExecutablePath;
                    key.SetValue(AutoStartValueName, string.Format("\"{0}\" --minimized", exePath));
                }
                else
                {
                    if (key.GetValue(AutoStartValueName) != null)
                    {
                        key.DeleteValue(AutoStartValueName, false);
                    }
                }
            }
        }

        public static void AppendLog(string line)
        {
            try
            {
                string path = LogPath;
                if (File.Exists(path))
                {
                    FileInfo fi = new FileInfo(path);
                    if (fi.Length > 512 * 1024)
                    {
                        string bak = path + ".old";
                        if (File.Exists(bak)) File.Delete(bak);
                        File.Move(path, bak);
                    }
                }
                File.AppendAllText(path, line + Environment.NewLine, new UTF8Encoding(false));
            }
            catch { }
        }
    }

    internal sealed class PortalStatus
    {
        public bool PortalReachable;
        public bool IsOnline;
        public long ActiveSessionSeconds;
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
        private string _cachedAcIp = "192.168.200.1";
        private string _cachedAcName = "NE40E-X16A";

        public DrComClient(string host, int port)
        {
            _host = string.IsNullOrEmpty(host) ? "172.22.184.89" : host.Trim();
            _port = port > 0 ? port : 801;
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
                        st.CopyTo(ms);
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

            Exception lastEx = null;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    string url = string.Format(
                        "http://{0}/drcom/chkstatus?callback=dr1002&jsVersion=4.2.1&v={1}&lang=zh",
                        _host, NextRand());
                    int code;
                    string loc;
                    string body = HttpGetDirect(url, 8000, out code, out loc);
                    Dictionary<string, object> dict = ParseJsonp(body);
                    if (dict != null)
                    {
                        st.PortalReachable = true;
                        int res = GetInt(dict, "result", 0);
                        st.IsOnline = (res == 1);
                        st.ClientIp = GetStr(dict, "v46ip");
                        if (string.IsNullOrEmpty(st.ClientIp)) st.ClientIp = GetStr(dict, "v4ip");
                        if (string.IsNullOrEmpty(st.ClientIp)) st.ClientIp = GetStr(dict, "ss5");

                        string ss4 = GetStr(dict, "ss4").Replace("-", "").Replace(":", "");
                        if (!string.IsNullOrEmpty(ss4) && ss4 != "000000000000") st.ClientMac = ss4;
                        st.OnlineMac = GetStr(dict, "olmac").Replace("-", "").Replace(":", "");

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
                        lastEx = null;
                        break;
                    }
                    else
                    {
                        st.ErrorMessage = string.Format("状态接口返回异常 (HTTP {0})", code);
                        lastEx = null;
                        break;
                    }
                }
                catch (Exception ex)
                {
                    lastEx = ex;
                    if (attempt == 0) Thread.Sleep(1000);
                }
            }

            if (lastEx != null)
            {
                st.ErrorMessage = "无法访问认证网关: " + lastEx.Message;
                return st;
            }

            if (inspectRedirectWhenOffline && !st.IsOnline)
            {
                EnrichFromPortalAndRedirect(st);
            }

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

            if (st == null) st = CheckStatus(true);
            else if (string.IsNullOrEmpty(st.ClientIp)) EnrichFromPortalAndRedirect(st);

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
                Dictionary<string, object> dict = ParseJsonp(body);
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
            catch (Exception ex)
            {
                res.Message = "登录请求异常: " + ex.Message;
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

        public AuthResult Logout(string username, PortalStatus st)
        {
            AuthResult res = new AuthResult();
            if (st == null) st = CheckStatus(false);
            EnsurePortalConfigLoaded(st);

            if (string.IsNullOrEmpty(st.ClientIp))
            {
                res.Message = "未能获取本机内网 IP，无法注销";
                return res;
            }

            string mac = !string.IsNullOrEmpty(st.OnlineMac)
                ? st.OnlineMac
                : (string.IsNullOrEmpty(st.ClientMac) ? "000000000000" : st.ClientMac);

            // 1. 优先走标准 portal/logout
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
                Dictionary<string, object> dict = ParseJsonp(body);
                if (dict != null)
                {
                    string r = GetStr(dict, "result");
                    if (r == "1" || string.Equals(r, "ok", StringComparison.OrdinalIgnoreCase))
                    {
                        res.Success = true;
                        res.Message = "注销成功";
                        return res;
                    }
                    res.Message = GetStr(dict, "msg");
                }
            }
            catch (Exception ex)
            {
                res.Message = "portal/logout 异常: " + ex.Message;
            }

            // 2. 若配置了 un_bind_mac=1 且标准注销未成功，尝试 mac/unbind（与网页 wc() 一致）
            if (_unBindMac == 1 && !string.IsNullOrEmpty(username))
            {
                try
                {
                    string url = string.Format(
                        "http://{0}:{1}/eportal/portal/mac/unbind?callback=dr1005&user_account={2}&wlan_user_mac={3}&wlan_user_ip={4}&jsVersion=4.2.1&v={5}&lang=zh",
                        _host,
                        _port,
                        Uri.EscapeDataString(username.Trim()),
                        Uri.EscapeDataString(mac.ToUpperInvariant()),
                        IpToUint32(st.ClientIp),
                        NextRand());
                    int code;
                    string loc;
                    string body = HttpGetDirect(url, 8000, out code, out loc);
                    Dictionary<string, object> dict = ParseJsonp(body);
                    if (dict != null)
                    {
                        string r = GetStr(dict, "result");
                        if (r == "1" || string.Equals(r, "ok", StringComparison.OrdinalIgnoreCase))
                        {
                            res.Success = true;
                            res.Message = "已通过解绑 MAC 注销成功";
                            return res;
                        }
                    }
                }
                catch { }
            }

            if (string.IsNullOrEmpty(res.Message)) res.Message = "注销失败";
            return res;
        }
    }

    internal sealed class RapidKickEvaluation
    {
        public bool IsRapidKick;
        public int Count;
        public int MaxCount;
        public int Remaining;
        public bool ShouldFuse;
        public int ElapsedSeconds;
    }

    internal sealed class RapidKickTracker
    {
        public const int MaxRapidKicks = 5;

        private readonly object _lock = new object();
        private bool _armed = false;
        private DateTime _lastLoginSuccessUtc = DateTime.MinValue;
        private int _rapidKickCount = 0;

        public static int ComputeWindowSeconds(int checkIntervalSeconds)
        {
            // 覆盖 30s~5min 检测周期下的同账号设备互踢，同时避免正常数小时/数天掉线误判
            return Math.Max(360, checkIntervalSeconds * 2 + 60);
        }

        public void Reset()
        {
            lock (_lock)
            {
                _armed = false;
                _lastLoginSuccessUtc = DateTime.MinValue;
                _rapidKickCount = 0;
            }
        }

        public void OnLoginSucceeded(DateTime utcNow)
        {
            lock (_lock)
            {
                _lastLoginSuccessUtc = utcNow;
                _armed = true;
            }
        }

        public void OnOnlineObserved(DateTime utcNow, int checkIntervalSeconds)
        {
            lock (_lock)
            {
                if (_rapidKickCount > 0 && _lastLoginSuccessUtc != DateTime.MinValue)
                {
                    int win = ComputeWindowSeconds(checkIntervalSeconds);
                    if ((utcNow - _lastLoginSuccessUtc).TotalSeconds > win)
                    {
                        _rapidKickCount = 0;
                    }
                }
            }
        }

        public RapidKickEvaluation EvaluateOfflineDuringGuard(DateTime utcNow, int checkIntervalSeconds)
        {
            RapidKickEvaluation ev = new RapidKickEvaluation();
            ev.MaxCount = MaxRapidKicks;
            lock (_lock)
            {
                if (!_armed || _lastLoginSuccessUtc == DateTime.MinValue)
                {
                    return ev;
                }

                // 消费本次成功登录的监测，防止重登失败重试时重复计次
                _armed = false;

                double elapsed = (utcNow - _lastLoginSuccessUtc).TotalSeconds;
                int win = ComputeWindowSeconds(checkIntervalSeconds);
                if (elapsed >= 0 && elapsed <= win)
                {
                    _rapidKickCount++;
                    ev.IsRapidKick = true;
                    ev.Count = _rapidKickCount;
                    ev.Remaining = Math.Max(0, MaxRapidKicks - _rapidKickCount);
                    ev.ShouldFuse = (_rapidKickCount >= MaxRapidKicks);
                    ev.ElapsedSeconds = Math.Max(1, (int)Math.Round(elapsed));
                }
                else
                {
                    _rapidKickCount = 0;
                }
            }
            return ev;
        }
    }

    internal static class UiDraw
    {
        public static GraphicsPath CreateRoundedRect(RectangleF rect, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = radius * 2f;
            if (d <= 0.5f)
            {
                path.AddRectangle(rect);
                return path;
            }
            if (d > rect.Width) d = rect.Width;
            if (d > rect.Height) d = rect.Height;
            path.AddArc(rect.X, rect.Y, d, d, 180f, 90f);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270f, 90f);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0f, 90f);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
        }
    }

    internal sealed class RoundedPanel : Panel
    {
        public int CornerRadius { get; set; }
        public Color FillColor { get; set; }
        public Color BorderColor { get; set; }
        public float BorderWidth { get; set; }

        public RoundedPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            CornerRadius = 10;
            FillColor = Color.White;
            BorderColor = Color.FromArgb(228, 232, 238);
            BorderWidth = 1f;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Color bg;
            if (Parent is RoundedPanel)
            {
                bg = ((RoundedPanel)Parent).FillColor;
            }
            else if (Parent != null)
            {
                bg = Parent.BackColor;
            }
            else
            {
                bg = SystemColors.Control;
            }
            if (bg == Color.Transparent) bg = Color.White;
            using (SolidBrush br = new SolidBrush(bg))
            {
                e.Graphics.FillRectangle(br, ClientRectangle);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            RectangleF rect = new RectangleF(0.5f, 0.5f, Math.Max(1f, Width - 1.5f), Math.Max(1f, Height - 1.5f));
            using (GraphicsPath path = UiDraw.CreateRoundedRect(rect, CornerRadius))
            {
                using (SolidBrush br = new SolidBrush(FillColor))
                {
                    e.Graphics.FillPath(br, path);
                }
                if (BorderWidth > 0f && BorderColor != Color.Transparent)
                {
                    using (Pen pen = new Pen(BorderColor, BorderWidth))
                    {
                        e.Graphics.DrawPath(pen, path);
                    }
                }
            }
        }
    }

    internal sealed class RoundedButton : Control
    {
        private bool _hover = false;
        private bool _pressed = false;

        public int CornerRadius { get; set; }
        public Color FillColor { get; set; }
        public Color HoverColor { get; set; }
        public Color PressColor { get; set; }
        public Color BorderColor { get; set; }
        public float BorderWidth { get; set; }
        public bool ShowDot { get; set; }
        public Color DotColor { get; set; }
        public int DotSize { get; set; }

        public RoundedButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            CornerRadius = 8;
            FillColor = Color.White;
            HoverColor = Color.FromArgb(245, 247, 250);
            PressColor = Color.FromArgb(236, 239, 244);
            BorderColor = Color.Transparent;
            BorderWidth = 0f;
            DotSize = 7;
            Cursor = Cursors.Hand;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Color bg = Color.White;
            if (Parent is RoundedPanel)
            {
                bg = ((RoundedPanel)Parent).FillColor;
            }
            else if (Parent != null)
            {
                bg = Parent.BackColor;
            }
            if (bg == Color.Transparent) bg = Color.White;
            using (SolidBrush br = new SolidBrush(bg))
            {
                e.Graphics.FillRectangle(br, ClientRectangle);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

            Color fill = FillColor;
            if (!Enabled) fill = Color.FromArgb(242, 244, 247);
            else if (_pressed) fill = PressColor;
            else if (_hover) fill = HoverColor;

            RectangleF rect = new RectangleF(0.5f, 0.5f, Math.Max(1f, Width - 1.5f), Math.Max(1f, Height - 1.5f));
            using (GraphicsPath path = UiDraw.CreateRoundedRect(rect, CornerRadius))
            {
                if (fill != Color.Transparent)
                {
                    using (SolidBrush br = new SolidBrush(fill))
                    {
                        e.Graphics.FillPath(br, path);
                    }
                }
                if (BorderWidth > 0f && BorderColor != Color.Transparent)
                {
                    using (Pen pen = new Pen(BorderColor, BorderWidth))
                    {
                        e.Graphics.DrawPath(pen, path);
                    }
                }
            }

            Color textCol = Enabled ? ForeColor : Color.FromArgb(160, 168, 178);
            string txt = Text ?? "";
            TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            if (ShowDot)
            {
                Size sz = TextRenderer.MeasureText(e.Graphics, txt, Font, new Size(Width, Height), flags);
                int gap = Math.Max(4, DotSize / 2 + 2);
                int totalW = DotSize + gap + sz.Width;
                int startX = Math.Max(4, (Width - totalW) / 2);
                int dotY = (Height - DotSize) / 2;
                using (SolidBrush dbr = new SolidBrush(DotColor))
                {
                    e.Graphics.FillEllipse(dbr, startX, dotY, DotSize, DotSize);
                }
                Rectangle textRect = new Rectangle(startX + DotSize + gap, 0, Math.Max(1, Width - (startX + DotSize + gap)), Height);
                TextRenderer.DrawText(e.Graphics, txt, Font, textRect, textCol, flags);
            }
            else
            {
                TextRenderer.DrawText(e.Graphics, txt, Font, ClientRectangle, textCol, flags | TextFormatFlags.HorizontalCenter);
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hover = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            _pressed = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                _pressed = true;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_pressed)
            {
                _pressed = false;
                Invalidate();
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                OnClick(EventArgs.Empty);
            }
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            Invalidate();
        }
    }

    internal sealed class ToggleSwitch : Control
    {
        private static readonly Color OnFill = Color.FromArgb(24, 148, 76);
        private static readonly Color OnHover = Color.FromArgb(18, 128, 64);
        private static readonly Color OffFill = Color.FromArgb(203, 210, 220);
        private static readonly Color OffHover = Color.FromArgb(180, 189, 202);

        private bool _checked = false;
        private bool _hover = false;
        public event EventHandler CheckedChanged;

        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked != value)
                {
                    _checked = value;
                    Invalidate();
                    if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
                }
            }
        }

        public ToggleSwitch()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
        }

        protected override void OnClick(EventArgs e)
        {
            if (!Enabled) return;
            Checked = !Checked;
            base.OnClick(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                OnClick(EventArgs.Empty);
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hover = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Color bg = (Parent != null && Parent.BackColor != Color.Transparent) ? Parent.BackColor : Color.White;
            using (SolidBrush br = new SolidBrush(bg))
            {
                e.Graphics.FillRectangle(br, ClientRectangle);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

            float w = Math.Max(10f, Width - 1f);
            float h = Math.Max(8f, Height - 1f);
            RectangleF trackRect = new RectangleF(0.5f, 0.5f, w - 0.5f, h - 0.5f);
            float radius = trackRect.Height / 2f;

            Color trackColor = _checked ? (_hover ? OnHover : OnFill) : (_hover ? OffHover : OffFill);
            using (GraphicsPath path = UiDraw.CreateRoundedRect(trackRect, radius))
            using (SolidBrush br = new SolidBrush(trackColor))
            {
                e.Graphics.FillPath(br, path);
            }

            float pad = Math.Max(2f, trackRect.Height * 0.14f);
            float knobD = Math.Max(4f, trackRect.Height - pad * 2f);
            float knobX = _checked ? (trackRect.Right - pad - knobD) : (trackRect.X + pad);
            float knobY = trackRect.Y + pad;

            using (SolidBrush shadowBr = new SolidBrush(Color.FromArgb(28, 0, 0, 0)))
            {
                e.Graphics.FillEllipse(shadowBr, knobX, knobY + 0.8f, knobD, knobD);
            }
            using (SolidBrush knobBr = new SolidBrush(Color.White))
            {
                e.Graphics.FillEllipse(knobBr, knobX, knobY, knobD, knobD);
            }
        }
    }

    internal sealed class DayPillButton : Control
    {
        private static readonly Color ActiveFill = Color.FromArgb(253, 240, 241);
        private static readonly Color ActiveBorder = Color.FromArgb(196, 26, 33);
        private static readonly Color ActiveText = Color.FromArgb(196, 26, 33);
        private static readonly Color IdleFill = Color.FromArgb(245, 246, 248);
        private static readonly Color IdleHover = Color.FromArgb(236, 239, 244);
        private static readonly Color IdleBorder = Color.FromArgb(228, 232, 238);
        private static readonly Color IdleText = Color.FromArgb(75, 85, 99);
        private static readonly Color DisFill = Color.FromArgb(248, 249, 251);
        private static readonly Color DisActiveFill = Color.FromArgb(250, 238, 239);
        private static readonly Color DisBorder = Color.FromArgb(236, 239, 243);
        private static readonly Color DisText = Color.FromArgb(182, 189, 198);

        private bool _checked = false;
        private bool _hover = false;
        public int CornerRadius { get; set; }
        public event EventHandler CheckedChanged;

        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked != value)
                {
                    _checked = value;
                    Invalidate();
                    if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
                }
            }
        }

        public DayPillButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            CornerRadius = 6;
            Cursor = Cursors.Hand;
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnClick(EventArgs e)
        {
            if (!Enabled) return;
            Checked = !Checked;
            base.OnClick(e);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hover = true;
            if (Enabled) Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Color bg = Parent is RoundedPanel ? ((RoundedPanel)Parent).FillColor : Color.White;
            using (SolidBrush br = new SolidBrush(bg))
            {
                e.Graphics.FillRectangle(br, ClientRectangle);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

            Color fill;
            Color border;
            Color textCol;
            if (!Enabled)
            {
                fill = _checked ? DisActiveFill : DisFill;
                border = DisBorder;
                textCol = _checked ? Color.FromArgb(208, 150, 154) : DisText;
            }
            else if (_checked)
            {
                fill = ActiveFill;
                border = ActiveBorder;
                textCol = ActiveText;
            }
            else
            {
                fill = _hover ? IdleHover : IdleFill;
                border = IdleBorder;
                textCol = IdleText;
            }

            RectangleF rect = new RectangleF(0.5f, 0.5f, Math.Max(1f, Width - 1.5f), Math.Max(1f, Height - 1.5f));
            using (GraphicsPath path = UiDraw.CreateRoundedRect(rect, CornerRadius))
            {
                using (SolidBrush br = new SolidBrush(fill))
                {
                    e.Graphics.FillPath(br, path);
                }
                using (Pen pen = new Pen(border, 1f))
                {
                    e.Graphics.DrawPath(pen, path);
                }
            }

            TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(e.Graphics, Text ?? "", Font, ClientRectangle, textCol, flags);
        }
    }

    internal sealed class StatusPill : Control
    {
        private Color _dotColor = Color.FromArgb(110, 118, 129);
        private Color _pillBg = Color.FromArgb(241, 243, 246);
        private Color _textColor = Color.FromArgb(90, 98, 108);
        private float _dpiScale = 1.0f;

        public StatusPill(float dpiScale)
        {
            _dpiScale = dpiScale > 0 ? dpiScale : 1.0f;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
            Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Bold);
        }

        private int S(int px)
        {
            return (int)Math.Round(px * _dpiScale);
        }

        public void SetState(string text, Color accent)
        {
            Text = text ?? "";
            _dotColor = accent;
            _textColor = accent;
            // 生成低饱和度柔和底色
            int r = (int)Math.Round(accent.R * 0.12 + 255 * 0.88);
            int g = (int)Math.Round(accent.G * 0.12 + 255 * 0.88);
            int b = (int)Math.Round(accent.B * 0.12 + 255 * 0.88);
            _pillBg = Color.FromArgb(Math.Min(255, r), Math.Min(255, g), Math.Min(255, b));

            Size sz = TextRenderer.MeasureText(Text, Font);
            int desiredW = S(10) + S(7) + S(6) + sz.Width + S(8);
            Width = Math.Max(S(72), Math.Min(S(260), desiredW));
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using (SolidBrush bg = new SolidBrush(Color.White))
            {
                e.Graphics.FillRectangle(bg, ClientRectangle);
            }
            RectangleF rect = new RectangleF(0.5f, 0.5f, Math.Max(1f, Width - 1.5f), Math.Max(1f, Height - 1.5f));
            using (GraphicsPath path = UiDraw.CreateRoundedRect(rect, Height / 2f))
            using (SolidBrush br = new SolidBrush(_pillBg))
            {
                e.Graphics.FillPath(br, path);
            }

            int dot = S(7);
            int dotX = S(10);
            int dotY = (Height - dot) / 2;
            using (SolidBrush dbr = new SolidBrush(_dotColor))
            {
                e.Graphics.FillEllipse(dbr, dotX, dotY, dot, dot);
            }
            Rectangle textRect = new Rectangle(dotX + dot + S(5), 0, Math.Max(1, Width - (dotX + dot + S(8))), Height);
            TextRenderer.DrawText(
                e.Graphics,
                Text ?? "",
                Font,
                textRect,
                _textColor,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }

    internal sealed class ConflictAlertForm : Form
    {
        private static readonly Color WarnAmber = Color.FromArgb(212, 136, 6);
        private static readonly Color WarnAmberHover = Color.FromArgb(186, 118, 4);
        private static readonly Color FuseRed = Color.FromArgb(196, 26, 33);
        private static readonly Color FuseRedHover = Color.FromArgb(168, 20, 26);
        private static readonly Color BorderColor = Color.FromArgb(224, 228, 234);

        private readonly float _dpiScale;
        private readonly Action _onOpenMain;
        private readonly Panel _topBar;
        private readonly Panel _badge;
        private readonly Label _lblTitle;
        private readonly Label _lblSub;
        private readonly Label _lblBody;
        private readonly RoundedButton _btnOk;
        private Color _accentColor = WarnAmber;

        private int S(int px)
        {
            return (int)Math.Round(px * _dpiScale);
        }

        public ConflictAlertForm(float dpiScale, Icon appIcon, Action onOpenMain)
        {
            _dpiScale = dpiScale > 0 ? dpiScale : 1.0f;
            _onOpenMain = onOpenMain;

            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Regular);
            BackColor = Color.White;
            ForeColor = Color.FromArgb(36, 41, 47);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ShowInTaskbar = true;
            ClientSize = new Size(S(426), S(226));
            if (appIcon != null) Icon = appIcon;

            _topBar = new Panel();
            _topBar.Location = new Point(0, 0);
            _topBar.Size = new Size(S(426), S(4));
            _topBar.BackColor = WarnAmber;
            Controls.Add(_topBar);

            _badge = new Panel();
            _badge.Location = new Point(S(20), S(20));
            _badge.Size = new Size(S(36), S(36));
            _badge.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.Clear(Color.White);
                using (SolidBrush br = new SolidBrush(_accentColor))
                {
                    e.Graphics.FillEllipse(br, 1, 1, _badge.Width - 3, _badge.Height - 3);
                }
                using (Font f = new Font("Microsoft YaHei UI", 13F, FontStyle.Bold))
                using (SolidBrush tbr = new SolidBrush(Color.White))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    e.Graphics.DrawString("!", f, tbr, new RectangleF(0, 0, _badge.Width, _badge.Height), sf);
                }
            };
            Controls.Add(_badge);

            _lblTitle = new Label();
            _lblTitle.Font = new Font("Microsoft YaHei UI", 10.8F, FontStyle.Bold);
            _lblTitle.ForeColor = Color.FromArgb(28, 32, 38);
            _lblTitle.Location = new Point(S(68), S(17));
            _lblTitle.Size = new Size(S(338), S(24));
            Controls.Add(_lblTitle);

            _lblSub = new Label();
            _lblSub.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
            _lblSub.ForeColor = WarnAmber;
            _lblSub.Location = new Point(S(68), S(43));
            _lblSub.Size = new Size(S(338), S(20));
            Controls.Add(_lblSub);

            _lblBody = new Label();
            _lblBody.Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Regular);
            _lblBody.ForeColor = Color.FromArgb(75, 85, 99);
            _lblBody.Location = new Point(S(20), S(76));
            _lblBody.Size = new Size(S(386), S(86));
            Controls.Add(_lblBody);

            Panel divider = new Panel();
            divider.BackColor = Color.FromArgb(238, 240, 244);
            divider.Location = new Point(0, S(170));
            divider.Size = new Size(S(426), Math.Max(1, S(1)));
            Controls.Add(divider);

            RoundedButton btnOpen = new RoundedButton();
            btnOpen.Text = "打开主界面";
            btnOpen.Location = new Point(S(200), S(182));
            btnOpen.Size = new Size(S(102), S(32));
            btnOpen.CornerRadius = S(6);
            btnOpen.FillColor = Color.FromArgb(245, 247, 250);
            btnOpen.HoverColor = Color.FromArgb(236, 239, 244);
            btnOpen.PressColor = Color.FromArgb(228, 232, 238);
            btnOpen.BorderColor = BorderColor;
            btnOpen.BorderWidth = 1f;
            btnOpen.ForeColor = Color.FromArgb(46, 52, 60);
            btnOpen.Click += delegate
            {
                if (_onOpenMain != null) _onOpenMain();
                Close();
            };
            Controls.Add(btnOpen);

            _btnOk = new RoundedButton();
            _btnOk.Text = "我知道了";
            _btnOk.Location = new Point(S(312), S(182));
            _btnOk.Size = new Size(S(94), S(32));
            _btnOk.CornerRadius = S(6);
            _btnOk.FillColor = WarnAmber;
            _btnOk.HoverColor = WarnAmberHover;
            _btnOk.PressColor = WarnAmberHover;
            _btnOk.ForeColor = Color.White;
            _btnOk.Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Bold);
            _btnOk.Click += delegate { Close(); };
            Controls.Add(_btnOk);
        }

        public void UpdateContent(RapidKickEvaluation ev, DeviceProfile profile)
        {
            string curName = profile != null ? profile.ShortName : DeviceProfile.Pc.ShortName;
            string altName = (profile != null && string.Equals(profile.Id, DeviceProfile.MobileId, StringComparison.OrdinalIgnoreCase))
                ? DeviceProfile.Pc.ShortName
                : DeviceProfile.Mobile.ShortName;

            if (ev.ShouldFuse)
            {
                _accentColor = FuseRed;
                Text = "防冲突熔断 - 已停止自动登录";
                _lblTitle.Text = "疑似设备冲突，已停止自动登录";
                _lblSub.Text = string.Format("连续被挤下线 {0} / {1} 次，已触发熔断", ev.Count, ev.MaxCount);
                _lblBody.Text = string.Format(
                    "登录后约 {0} 秒再次被挤下线（当前：{1}），已自动暂停守护。\r\n\r\n建议将其中一台切换为「{2}」后，再重新开启守护。",
                    ev.ElapsedSeconds, curName, altName);
                _btnOk.FillColor = FuseRed;
                _btnOk.HoverColor = FuseRedHover;
                _btnOk.PressColor = FuseRedHover;
            }
            else
            {
                _accentColor = WarnAmber;
                Text = string.Format("疑似设备冲突（第 {0}/{1} 次）", ev.Count, ev.MaxCount);
                _lblTitle.Text = string.Format("疑似设备冲突（第 {0} / {1} 次）", ev.Count, ev.MaxCount);
                _lblSub.Text = string.Format("还剩 {0} 次将熔断并停止自动登录", ev.Remaining);
                _lblBody.Text = string.Format(
                    "刚登录约 {0} 秒即被挤下线（当前：{1}），本次仍将尝试重登。\r\n\r\n若多台电脑同时上网，建议将其中一台切换为「{2}」。",
                    ev.ElapsedSeconds, curName, altName);
                _btnOk.FillColor = WarnAmber;
                _btnOk.HoverColor = WarnAmberHover;
                _btnOk.PressColor = WarnAmberHover;
            }

            _topBar.BackColor = _accentColor;
            _lblSub.ForeColor = _accentColor;
            _btnOk.Invalidate();
            _badge.Invalidate();
        }
    }

    internal sealed class StartGuardConfirmDialog : Form
    {
        private static readonly Color BrandRed = Color.FromArgb(196, 26, 33);
        private static readonly Color BrandRedHover = Color.FromArgb(168, 20, 26);
        private static readonly Color BorderColor = Color.FromArgb(214, 220, 229);

        private readonly float _dpiScale;
        private readonly string _defaultDeviceType;
        public string SelectedDeviceType { get; private set; }

        private int S(int px)
        {
            return (int)Math.Round(px * _dpiScale);
        }

        public StartGuardConfirmDialog(float dpiScale, Icon appIcon, string currentDeviceType)
        {
            _dpiScale = dpiScale > 0 ? dpiScale : 1.0f;
            _defaultDeviceType = DeviceProfile.NormalizeId(currentDeviceType);
            SelectedDeviceType = null;

            bool isPc = string.Equals(_defaultDeviceType, DeviceProfile.PcId, StringComparison.OrdinalIgnoreCase);

            AutoScaleMode = AutoScaleMode.None;
            Text = "确认上线方式";
            Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Regular);
            BackColor = Color.White;
            ForeColor = Color.FromArgb(31, 35, 41);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ClientSize = new Size(S(404), S(172));
            if (appIcon != null) Icon = appIcon;

            Panel topBar = new Panel();
            topBar.Location = new Point(0, 0);
            topBar.Size = new Size(S(404), S(4));
            topBar.BackColor = BrandRed;
            Controls.Add(topBar);

            Label lblTitle = new Label();
            lblTitle.Text = "确认以哪种设备上线并开启守护？";
            lblTitle.Font = new Font("Microsoft YaHei UI", 10.6F, FontStyle.Bold);
            lblTitle.ForeColor = Color.FromArgb(24, 28, 34);
            lblTitle.Location = new Point(S(20), S(20));
            lblTitle.Size = new Size(S(364), S(24));
            Controls.Add(lblTitle);

            Label lblDesc = new Label();
            lblDesc.Text = "开启后会先刷新一次登录（网络短暂断开数秒）。";
            lblDesc.Font = new Font("Microsoft YaHei UI", 9.0F, FontStyle.Regular);
            lblDesc.ForeColor = Color.FromArgb(107, 114, 128);
            lblDesc.Location = new Point(S(20), S(52));
            lblDesc.Size = new Size(S(364), S(42));
            Controls.Add(lblDesc);

            Panel divider = new Panel();
            divider.BackColor = Color.FromArgb(238, 240, 244);
            divider.Location = new Point(0, S(112));
            divider.Size = new Size(S(404), Math.Max(1, S(1)));
            Controls.Add(divider);

            RoundedButton btnCancel = new RoundedButton();
            btnCancel.Text = "取消";
            btnCancel.Location = new Point(S(20), S(124));
            btnCancel.Size = new Size(S(74), S(34));
            btnCancel.CornerRadius = S(7);
            btnCancel.FillColor = Color.FromArgb(245, 246, 248);
            btnCancel.HoverColor = Color.FromArgb(236, 239, 244);
            btnCancel.PressColor = Color.FromArgb(228, 232, 238);
            btnCancel.BorderColor = BorderColor;
            btnCancel.BorderWidth = 1f;
            btnCancel.ForeColor = Color.FromArgb(75, 85, 99);
            btnCancel.Click += delegate
            {
                SelectedDeviceType = null;
                DialogResult = DialogResult.Cancel;
                Close();
            };
            Controls.Add(btnCancel);

            RoundedButton btnPc = CreateChoiceButton("电脑端上线", isPc, S(150), S(124), S(112), S(34));
            btnPc.Click += delegate { ConfirmChoice(DeviceProfile.PcId); };
            Controls.Add(btnPc);

            RoundedButton btnMobile = CreateChoiceButton("手机端上线", !isPc, S(272), S(124), S(112), S(34));
            btnMobile.Click += delegate { ConfirmChoice(DeviceProfile.MobileId); };
            Controls.Add(btnMobile);
        }

        private RoundedButton CreateChoiceButton(string text, bool primary, int x, int y, int w, int h)
        {
            RoundedButton btn = new RoundedButton();
            btn.Text = text;
            btn.Location = new Point(x, y);
            btn.Size = new Size(w, h);
            btn.CornerRadius = S(7);
            if (primary)
            {
                btn.FillColor = BrandRed;
                btn.HoverColor = BrandRedHover;
                btn.PressColor = BrandRedHover;
                btn.ForeColor = Color.White;
                btn.Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Bold);
            }
            else
            {
                btn.FillColor = Color.White;
                btn.HoverColor = Color.FromArgb(247, 248, 250);
                btn.PressColor = Color.FromArgb(238, 240, 244);
                btn.BorderColor = BorderColor;
                btn.BorderWidth = 1f;
                btn.ForeColor = Color.FromArgb(46, 52, 60);
                btn.Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Regular);
            }
            return btn;
        }

        private void ConfirmChoice(string deviceType)
        {
            SelectedDeviceType = DeviceProfile.NormalizeId(deviceType);
            DialogResult = DialogResult.OK;
            Close();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                SelectedDeviceType = null;
                DialogResult = DialogResult.Cancel;
                Close();
                return true;
            }
            if (keyData == Keys.Enter)
            {
                ConfirmChoice(_defaultDeviceType);
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    internal sealed class UpdateAvailableDialog : Form
    {
        private static readonly Color BrandRed = Color.FromArgb(196, 26, 33);
        private static readonly Color BrandRedHover = Color.FromArgb(168, 20, 26);
        private static readonly Color BorderColor = Color.FromArgb(214, 220, 229);

        private readonly float _dpiScale;
        private readonly UpdateCheckResult _info;
        private readonly Action _onBeginSelfRestart;
        private readonly TextBox _txtNotes;
        private readonly Label _lblToggleDetail;
        private readonly string _briefNotes;
        private readonly string _detailNotes;
        private readonly Panel _progressPanel;
        private readonly Label _lblProgress;
        private readonly Panel _progressTrack;
        private readonly Panel _divider;
        private readonly RoundedButton _btnLater;
        private readonly RoundedButton _btnPage;
        private readonly RoundedButton _btnAction;

        private bool _showingDetail = false;
        private bool _progressVisible = false;
        private int _progressPercent = 0;
        private volatile bool _isUpdating = false;
        private volatile bool _cancelRequested = false;
        private bool _restarting = false;

        private int S(int px)
        {
            return (int)Math.Round(px * _dpiScale);
        }

        public UpdateAvailableDialog(float dpiScale, Icon appIcon, UpdateCheckResult info)
            : this(dpiScale, appIcon, info, null)
        {
        }

        public UpdateAvailableDialog(float dpiScale, Icon appIcon, UpdateCheckResult info, Action onBeginSelfRestart)
        {
            _dpiScale = dpiScale > 0 ? dpiScale : 1.0f;
            _info = info;
            _onBeginSelfRestart = onBeginSelfRestart;
            ParseReleaseNotes(info != null ? info.ReleaseNotes : "", out _briefNotes, out _detailNotes);

            AutoScaleMode = AutoScaleMode.None;
            Text = "软件更新";
            Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Regular);
            BackColor = Color.White;
            ForeColor = Color.FromArgb(31, 35, 41);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ClientSize = new Size(S(440), S(254));
            if (appIcon != null) Icon = appIcon;

            Panel topBar = new Panel();
            topBar.Location = new Point(0, 0);
            topBar.Size = new Size(S(440), S(4));
            topBar.BackColor = BrandRed;
            Controls.Add(topBar);

            Label lblTitle = new Label();
            lblTitle.Text = string.Format("发现新版本 v{0}", info.LatestVersion);
            lblTitle.Font = new Font("Microsoft YaHei UI", 11F, FontStyle.Bold);
            lblTitle.ForeColor = Color.FromArgb(24, 28, 34);
            lblTitle.Location = new Point(S(20), S(18));
            lblTitle.Size = new Size(S(400), S(24));
            Controls.Add(lblTitle);

            Label lblSub = new Label();
            lblSub.Text = string.Format("当前 v{0}  →  最新 v{1}", info.CurrentVersion, info.LatestVersion);
            lblSub.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Regular);
            lblSub.ForeColor = Color.FromArgb(107, 114, 128);
            lblSub.Location = new Point(S(20), S(44));
            lblSub.Size = new Size(S(290), S(20));
            Controls.Add(lblSub);

            bool hasDetailToggle = !string.IsNullOrEmpty(_detailNotes) &&
                !string.Equals(_briefNotes, _detailNotes, StringComparison.Ordinal);

            _lblToggleDetail = new Label();
            _lblToggleDetail.Text = "详细说明 ▸";
            _lblToggleDetail.Font = new Font("Microsoft YaHei UI", 8.4F, FontStyle.Regular);
            _lblToggleDetail.ForeColor = Color.FromArgb(120, 128, 140);
            _lblToggleDetail.Location = new Point(S(328), S(44));
            _lblToggleDetail.Size = new Size(S(92), S(20));
            _lblToggleDetail.TextAlign = ContentAlignment.MiddleRight;
            _lblToggleDetail.Cursor = Cursors.Hand;
            _lblToggleDetail.Visible = hasDetailToggle;
            _lblToggleDetail.MouseEnter += delegate { _lblToggleDetail.ForeColor = BrandRed; };
            _lblToggleDetail.MouseLeave += delegate { _lblToggleDetail.ForeColor = Color.FromArgb(120, 128, 140); };
            _lblToggleDetail.Click += delegate
            {
                _showingDetail = !_showingDetail;
                ApplyNotesText(_showingDetail ? _detailNotes : _briefNotes, _showingDetail);
                _lblToggleDetail.Text = _showingDetail ? "返回简要 ▾" : "详细说明 ▸";
            };
            Controls.Add(_lblToggleDetail);

            RoundedPanel noteBox = new RoundedPanel();
            noteBox.Location = new Point(S(20), S(70));
            noteBox.Size = new Size(S(400), S(116));
            noteBox.CornerRadius = S(7);
            noteBox.FillColor = Color.FromArgb(248, 249, 251);
            noteBox.BorderColor = Color.FromArgb(232, 235, 240);
            noteBox.BorderWidth = 1f;
            Controls.Add(noteBox);

            _txtNotes = new TextBox();
            _txtNotes.Multiline = true;
            _txtNotes.ReadOnly = true;
            _txtNotes.BorderStyle = BorderStyle.None;
            _txtNotes.BackColor = noteBox.FillColor;
            _txtNotes.ForeColor = Color.FromArgb(55, 65, 81);
            _txtNotes.Font = new Font("Microsoft YaHei UI", 8.8F);
            _txtNotes.Location = new Point(S(12), S(10));
            _txtNotes.Size = new Size(S(376), S(96));
            noteBox.Controls.Add(_txtNotes);
            ApplyNotesText(_briefNotes, false);

            _progressPanel = new Panel();
            _progressPanel.Location = new Point(S(20), S(194));
            _progressPanel.Size = new Size(S(400), S(32));
            _progressPanel.BackColor = Color.White;
            _progressPanel.Visible = false;
            Controls.Add(_progressPanel);

            _lblProgress = new Label();
            _lblProgress.Text = "";
            _lblProgress.Font = new Font("Microsoft YaHei UI", 8.4F, FontStyle.Regular);
            _lblProgress.ForeColor = Color.FromArgb(75, 85, 99);
            _lblProgress.Location = new Point(0, 0);
            _lblProgress.Size = new Size(S(400), S(18));
            _lblProgress.AutoEllipsis = true;
            _progressPanel.Controls.Add(_lblProgress);

            _progressTrack = new Panel();
            _progressTrack.Location = new Point(0, S(21));
            _progressTrack.Size = new Size(S(400), S(8));
            _progressTrack.BackColor = Color.White;
            _progressTrack.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                RectangleF fullRect = new RectangleF(0.5f, 0.5f, Math.Max(1f, _progressTrack.Width - 1.5f), Math.Max(1f, _progressTrack.Height - 1.5f));
                float r = Math.Max(2f, fullRect.Height / 2f);
                using (GraphicsPath bgPath = UiDraw.CreateRoundedRect(fullRect, r))
                using (SolidBrush bgBr = new SolidBrush(Color.FromArgb(236, 239, 244)))
                {
                    e.Graphics.FillPath(bgBr, bgPath);
                }
                if (_progressPercent > 0)
                {
                    float fillW = Math.Max(fullRect.Height, (float)(fullRect.Width * (_progressPercent / 100.0)));
                    if (fillW > fullRect.Width) fillW = fullRect.Width;
                    RectangleF fillRect = new RectangleF(fullRect.X, fullRect.Y, fillW, fullRect.Height);
                    using (GraphicsPath fgPath = UiDraw.CreateRoundedRect(fillRect, r))
                    using (SolidBrush fgBr = new SolidBrush(BrandRed))
                    {
                        e.Graphics.FillPath(fgBr, fgPath);
                    }
                }
            };
            _progressPanel.Controls.Add(_progressTrack);

            _divider = new Panel();
            _divider.BackColor = Color.FromArgb(238, 240, 244);
            _divider.Location = new Point(0, S(198));
            _divider.Size = new Size(S(440), Math.Max(1, S(1)));
            Controls.Add(_divider);

            _btnLater = new RoundedButton();
            _btnLater.Text = "稍后再说";
            _btnLater.Location = new Point(S(20), S(210));
            _btnLater.Size = new Size(S(88), S(32));
            _btnLater.CornerRadius = S(7);
            _btnLater.FillColor = Color.FromArgb(245, 246, 248);
            _btnLater.HoverColor = Color.FromArgb(236, 239, 244);
            _btnLater.PressColor = Color.FromArgb(228, 232, 238);
            _btnLater.BorderColor = BorderColor;
            _btnLater.BorderWidth = 1f;
            _btnLater.ForeColor = Color.FromArgb(75, 85, 99);
            _btnLater.Click += delegate
            {
                if (_isUpdating)
                {
                    _cancelRequested = true;
                    SetProgressState(_progressPercent, "正在取消更新...", Color.FromArgb(107, 114, 128));
                    return;
                }
                Close();
            };
            Controls.Add(_btnLater);

            _btnPage = new RoundedButton();
            _btnPage.Text = "查看发布页";
            _btnPage.Location = new Point(S(214), S(210));
            _btnPage.Size = new Size(S(98), S(32));
            _btnPage.CornerRadius = S(7);
            _btnPage.FillColor = Color.White;
            _btnPage.HoverColor = Color.FromArgb(247, 248, 250);
            _btnPage.PressColor = Color.FromArgb(238, 240, 244);
            _btnPage.BorderColor = BorderColor;
            _btnPage.BorderWidth = 1f;
            _btnPage.ForeColor = Color.FromArgb(46, 52, 60);
            _btnPage.Click += delegate
            {
                OpenSafeUrl(info.ReleasePageUrl);
                if (!_isUpdating) Close();
            };
            Controls.Add(_btnPage);

            bool canSelfUpdate = info.HasDirectExeAsset && _onBeginSelfRestart != null;
            _btnAction = new RoundedButton();
            _btnAction.Text = canSelfUpdate ? "一键更新" : "前往下载";
            _btnAction.Location = new Point(S(322), S(210));
            _btnAction.Size = new Size(S(98), S(32));
            _btnAction.CornerRadius = S(7);
            _btnAction.FillColor = BrandRed;
            _btnAction.HoverColor = BrandRedHover;
            _btnAction.PressColor = BrandRedHover;
            _btnAction.ForeColor = Color.White;
            _btnAction.Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Bold);
            _btnAction.Click += delegate
            {
                if (canSelfUpdate)
                {
                    StartInAppUpdate();
                }
                else
                {
                    OpenSafeUrl(info.DownloadUrl);
                    Close();
                }
            };
            Controls.Add(_btnAction);

            Shown += delegate
            {
                _txtNotes.SelectionLength = 0;
                ActiveControl = _btnAction;
            };
        }

        private void ApplyNotesText(string text, bool forceScrollBar)
        {
            if (_txtNotes == null) return;
            string safe = text ?? "";
            int lineCount = safe.Split('\n').Length;
            _txtNotes.ScrollBars = (forceScrollBar || lineCount > 5) ? ScrollBars.Vertical : ScrollBars.None;
            _txtNotes.Text = safe;
            _txtNotes.SelectionStart = 0;
            _txtNotes.SelectionLength = 0;
        }

        private void EnsureProgressPanelVisible()
        {
            if (_progressVisible) return;
            _progressVisible = true;
            _progressPanel.Visible = true;
            int shift = S(36);
            _divider.Top += shift;
            _btnLater.Top += shift;
            _btnPage.Top += shift;
            _btnAction.Top += shift;
            ClientSize = new Size(ClientSize.Width, ClientSize.Height + shift);
        }

        private void SetProgressState(int percent, string message, Color textColor)
        {
            EnsureProgressPanelVisible();
            _progressPercent = Math.Max(0, Math.Min(100, percent));
            _lblProgress.Text = message ?? "";
            _lblProgress.ForeColor = textColor;
            _progressTrack.Invalidate();
        }

        private void StartInAppUpdate()
        {
            if (_isUpdating) return;

            string currentExe = Application.ExecutablePath;
            string writeErr;
            if (!UpdateDownloader.CanWriteToDirectory(currentExe, out writeErr))
            {
                SetProgressState(0, writeErr, BrandRed);
                return;
            }

            _isUpdating = true;
            _cancelRequested = false;
            _btnAction.Enabled = false;
            _btnAction.Text = "更新中...";
            _btnPage.Enabled = false;
            _btnLater.Text = "取消更新";
            SetProgressState(3, "正在准备下载新版本...", Color.FromArgb(75, 85, 99));

            string tempPath = Path.Combine(
                Path.GetTempPath(),
                "CampusNetGuard_v" + (_info.LatestVersion ?? "new") + "_" + Guid.NewGuid().ToString("N") + ".exe");

            ThreadPool.QueueUserWorkItem(delegate
            {
                UpdateDownloadResult dl = UpdateDownloader.DownloadAndVerify(
                    _info,
                    tempPath,
                    delegate(int pct, string msg)
                    {
                        if (IsDisposed || !IsHandleCreated) return;
                        try
                        {
                            BeginInvoke(new Action(delegate
                            {
                                if (!IsDisposed) SetProgressState(pct, msg, Color.FromArgb(75, 85, 99));
                            }));
                        }
                        catch { }
                    },
                    delegate { return _cancelRequested; });

                if (IsDisposed || !IsHandleCreated) return;
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        if (IsDisposed) return;

                        if (!dl.Success)
                        {
                            _isUpdating = false;
                            _btnAction.Enabled = true;
                            _btnAction.Text = dl.Cancelled ? "一键更新" : "重试更新";
                            _btnPage.Enabled = true;
                            _btnLater.Text = "稍后再说";
                            SetProgressState(0, dl.ErrorMessage ?? "下载失败。", dl.Cancelled ? Color.FromArgb(107, 114, 128) : BrandRed);
                            return;
                        }

                        string scriptErr;
                        int pid = Process.GetCurrentProcess().Id;
                        if (!UpdateDownloader.LaunchSelfReplaceScript(dl.FilePath, currentExe, pid, out scriptErr))
                        {
                            try { if (File.Exists(dl.FilePath)) File.Delete(dl.FilePath); } catch { }
                            _isUpdating = false;
                            _btnAction.Enabled = true;
                            _btnAction.Text = "重试更新";
                            _btnPage.Enabled = true;
                            _btnLater.Text = "稍后再说";
                            SetProgressState(0, scriptErr, BrandRed);
                            return;
                        }

                        _restarting = true;
                        _isUpdating = false;
                        Close();
                        if (_onBeginSelfRestart != null)
                        {
                            _onBeginSelfRestart();
                        }
                    }));
                }
                catch { }
            });
        }

        public static void ParseReleaseNotes(string raw, out string brief, out string detail)
        {
            const string fallback = "• 包含功能改进与问题修复。";
            if (string.IsNullOrEmpty(raw))
            {
                brief = fallback;
                detail = fallback;
                return;
            }

            // 1. 去掉 GitHub Actions 自动附加的文件校验页脚（--- + ### 文件校验...）
            string normalized = raw.Replace("\r\n", "\n").Trim();
            Match footerMatch = Regex.Match(normalized, @"(?m)^\s*---\s*\n+\s*#{1,4}\s*文件校验[\s\S]*$");
            if (footerMatch.Success)
            {
                normalized = normalized.Substring(0, footerMatch.Index).Trim();
            }
            else
            {
                Match footerOnly = Regex.Match(normalized, @"(?m)^\s*#{1,4}\s*文件校验[\s\S]*$");
                if (footerOnly.Success)
                {
                    normalized = normalized.Substring(0, footerOnly.Index).Trim();
                }
            }

            if (string.IsNullOrEmpty(normalized))
            {
                brief = fallback;
                detail = fallback;
                return;
            }

            string[] lines = normalized.Split('\n');
            List<string> explicitBrief = new List<string>();
            List<string> explicitDetail = new List<string>();
            bool inBriefSection = false;
            bool foundBriefSection = false;

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                Match hdr = Regex.Match(line, @"^#{1,4}\s*(.+)$");
                if (hdr.Success)
                {
                    string h = hdr.Groups[1].Value.Trim();
                    if (h == "更新摘要" || h == "简要更新" || h == "摘要" || h == "更新简介")
                    {
                        inBriefSection = true;
                        foundBriefSection = true;
                        continue;
                    }
                    inBriefSection = false;
                    explicitDetail.Add("【" + h + "】");
                    continue;
                }

                if (string.IsNullOrEmpty(line))
                {
                    if (!inBriefSection && explicitDetail.Count > 0 && explicitDetail[explicitDetail.Count - 1] != "")
                    {
                        explicitDetail.Add("");
                    }
                    continue;
                }

                string clean = CleanMarkdownInline(line);
                if (Regex.IsMatch(clean, @"^[-*•]\s+"))
                {
                    clean = "• " + Regex.Replace(clean, @"^[-*•]\s+", "").Trim();
                }

                if (inBriefSection)
                {
                    explicitBrief.Add(clean);
                }
                else
                {
                    explicitDetail.Add(clean);
                }
            }

            string detailStr = string.Join("\r\n", explicitDetail.ToArray()).Trim();
            string briefStr;

            if (foundBriefSection && explicitBrief.Count > 0)
            {
                briefStr = string.Join("\r\n", explicitBrief.ToArray()).Trim();
                if (string.IsNullOrEmpty(detailStr)) detailStr = briefStr;
            }
            else
            {
                // 旧版或未写「更新摘要」的 Release：自动提炼每条更新的短标题作为简洁版
                List<string> autoBrief = new List<string>();
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (!Regex.IsMatch(line, @"^[-*•]\s+")) continue;
                    string item = CleanMarkdownInline(Regex.Replace(line, @"^[-*•]\s+", "").Trim());
                    if (string.IsNullOrEmpty(item)) continue;

                    int colon = item.IndexOf('：');
                    if (colon < 0) colon = item.IndexOf(':');
                    if (colon > 1 && colon <= 26)
                    {
                        item = item.Substring(0, colon).Trim();
                    }
                    else
                    {
                        int stop = item.IndexOf('。');
                        if (stop > 4 && stop <= 32)
                        {
                            item = item.Substring(0, stop).Trim();
                        }
                        else if (item.Length > 30)
                        {
                            item = item.Substring(0, 29).Trim() + "…";
                        }
                    }
                    autoBrief.Add("• " + item);
                }

                briefStr = autoBrief.Count > 0
                    ? string.Join("\r\n", autoBrief.ToArray()).Trim()
                    : (string.IsNullOrEmpty(detailStr) ? fallback : detailStr);
                if (string.IsNullOrEmpty(detailStr)) detailStr = briefStr;
            }

            brief = string.IsNullOrEmpty(briefStr) ? fallback : briefStr;
            detail = string.IsNullOrEmpty(detailStr) ? brief : detailStr;
        }

        private static string CleanMarkdownInline(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("**", "").Replace("`", "").Trim();
        }

        private static void OpenSafeUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return;
            if (!url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://objects.githubusercontent.com/", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://release-assets.githubusercontent.com/", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_isUpdating && !_restarting)
            {
                _cancelRequested = true;
            }
            base.OnFormClosing(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                if (_isUpdating)
                {
                    _cancelRequested = true;
                    SetProgressState(_progressPercent, "正在取消更新...", Color.FromArgb(107, 114, 128));
                }
                else
                {
                    Close();
                }
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    internal static class FullscreenHelper
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FLASHWINFO
        {
            public uint cbSize;
            public IntPtr hwnd;
            public uint dwFlags;
            public uint uCount;
            public uint dwTimeout;
        }

        private const uint FLASHW_STOP = 0;
        private const uint FLASHW_TRAY = 2;
        private const uint FLASHW_TIMERNOFG = 12;
        private const int SW_SHOWMINNOACTIVE = 7;

        [DllImport("shell32.dll")]
        private static extern int SHQueryUserNotificationState(out int pquns);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern IntPtr GetDesktopWindow();

        [DllImport("user32.dll")]
        private static extern IntPtr GetShellWindow();

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern bool FlashWindowEx(ref FLASHWINFO pwfi);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr hIcon);

        public static bool IsUserInFullscreen(IntPtr selfHandle)
        {
            try
            {
                int state;
                if (SHQueryUserNotificationState(out state) == 0)
                {
                    // 2=QUNS_BUSY, 3=QUNS_RUNNING_D3D_FULL_SCREEN, 4=QUNS_PRESENTATION_MODE
                    if (state == 2 || state == 3 || state == 4)
                    {
                        return true;
                    }
                }
            }
            catch { }

            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg == IntPtr.Zero || fg == selfHandle || fg == GetDesktopWindow() || fg == GetShellWindow())
                {
                    return false;
                }

                uint pid;
                GetWindowThreadProcessId(fg, out pid);
                if (pid == (uint)Process.GetCurrentProcess().Id)
                {
                    return false;
                }

                StringBuilder cls = new StringBuilder(64);
                GetClassName(fg, cls, cls.Capacity);
                string clsName = cls.ToString();
                if (string.Equals(clsName, "Progman", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(clsName, "WorkerW", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(clsName, "Shell_TrayWnd", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(clsName, "Shell_SecondaryTrayWnd", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                RECT r;
                if (GetWindowRect(fg, out r))
                {
                    Rectangle mon = Screen.FromHandle(fg).Bounds;
                    if (r.Left <= mon.Left && r.Top <= mon.Top && r.Right >= mon.Right && r.Bottom >= mon.Bottom)
                    {
                        return true;
                    }
                }
            }
            catch { }

            return false;
        }

        public static void ShowMinimizedNoActivate(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            try { ShowWindow(hwnd, SW_SHOWMINNOACTIVE); } catch { }
        }

        public static void FlashTaskbar(IntPtr hwnd, bool start)
        {
            if (hwnd == IntPtr.Zero) return;
            try
            {
                FLASHWINFO fi = new FLASHWINFO();
                fi.cbSize = (uint)Marshal.SizeOf(typeof(FLASHWINFO));
                fi.hwnd = hwnd;
                fi.dwFlags = start ? (FLASHW_TRAY | FLASHW_TIMERNOFG) : FLASHW_STOP;
                fi.uCount = 0;
                fi.dwTimeout = 0;
                FlashWindowEx(ref fi);
            }
            catch { }
        }
    }

    internal static class ScheduleHelper
    {
        private static string GetChineseDayName(DayOfWeek dow)
        {
            switch (dow)
            {
                case DayOfWeek.Monday: return "周一";
                case DayOfWeek.Tuesday: return "周二";
                case DayOfWeek.Wednesday: return "周三";
                case DayOfWeek.Thursday: return "周四";
                case DayOfWeek.Friday: return "周五";
                case DayOfWeek.Saturday: return "周六";
                default: return "周日";
            }
        }

        private static string FormatInterval(int seconds)
        {
            if (seconds >= 120 && seconds % 60 == 0)
            {
                return (seconds / 60) + " 分钟";
            }
            return seconds + " 秒";
        }

        public static string ComputeNextReconnectText(AppConfig cfg, DateTime nowLocal)
        {
            if (cfg == null || !cfg.GuardEnabled)
            {
                return "未开启自动守护";
            }

            if (cfg.ScheduledRefreshEnabled && cfg.ScheduleDays != null && cfg.ScheduleDays.Length > 0)
            {
                HashSet<int> daySet = new HashSet<int>(cfg.ScheduleDays);
                for (int offset = 0; offset <= 7; offset++)
                {
                    DateTime cand = nowLocal.Date.AddDays(offset)
                        .AddHours(cfg.ScheduleHour)
                        .AddMinutes(cfg.ScheduleMinute);
                    if (cand <= nowLocal) continue;
                    if (!daySet.Contains((int)cand.DayOfWeek)) continue;

                    string dayLabel;
                    if (offset == 0) dayLabel = "今天";
                    else if (offset == 1) dayLabel = "明天";
                    else dayLabel = string.Format("{0:MM-dd}（{1}）", cand, GetChineseDayName(cand.DayOfWeek));

                    string suffix = cfg.AutoRecoverOnDrop ? "定时刷新 / 断网重连" : "定时刷新";
                    string sep = (offset <= 1) ? " " : "";
                    return string.Format("{0}{1}{2:HH:mm}（{3}）", dayLabel, sep, cand, suffix);
                }
            }

            if (cfg.AutoRecoverOnDrop)
            {
                DateTime nextCheck = nowLocal.AddSeconds(cfg.CheckIntervalSeconds);
                return string.Format("随断网自动重连（下次检测 {0:HH:mm:ss}，每 {1}）", nextCheck, FormatInterval(cfg.CheckIntervalSeconds));
            }

            return "未配置自动重连";
        }

        public static string ComputeBannerNextReconnectText(AppConfig cfg, DateTime nowLocal, DateTime lastDropCheckUtc)
        {
            if (cfg == null || !cfg.GuardEnabled)
            {
                return "未开启自动守护";
            }

            if (cfg.ScheduledRefreshEnabled && cfg.ScheduleDays != null && cfg.ScheduleDays.Length > 0)
            {
                HashSet<int> daySet = new HashSet<int>(cfg.ScheduleDays);
                for (int offset = 0; offset <= 7; offset++)
                {
                    DateTime cand = nowLocal.Date.AddDays(offset)
                        .AddHours(cfg.ScheduleHour)
                        .AddMinutes(cfg.ScheduleMinute);
                    if (cand <= nowLocal) continue;
                    if (!daySet.Contains((int)cand.DayOfWeek)) continue;

                    string dayLabel;
                    if (offset == 0) dayLabel = "今天";
                    else if (offset == 1) dayLabel = "明天";
                    else dayLabel = string.Format("{0:MM-dd}（{1}）", cand, GetChineseDayName(cand.DayOfWeek));

                    string suffix = cfg.AutoRecoverOnDrop ? "定时刷新 / 断网自动重登" : "定时刷新";
                    string sep = (offset <= 1) ? " " : "";
                    return string.Format("{0}{1}{2:HH:mm}（{3}）", dayLabel, sep, cand, suffix);
                }
            }

            if (cfg.AutoRecoverOnDrop)
            {
                if (lastDropCheckUtc != DateTime.MinValue)
                {
                    DateTime nextCheck = lastDropCheckUtc.ToLocalTime().AddSeconds(cfg.CheckIntervalSeconds);
                    if (nextCheck < nowLocal) nextCheck = nowLocal.AddSeconds(cfg.CheckIntervalSeconds);
                    return string.Format("断网自动重登（下次检测 {0:HH:mm:ss} · 每 {1}）", nextCheck, FormatInterval(cfg.CheckIntervalSeconds));
                }
                return string.Format("断网自动重登（每 {0} 检测）", FormatInterval(cfg.CheckIntervalSeconds));
            }

            return "未配置自动重连";
        }

        public static string FormatDuration(TimeSpan elapsed)
        {
            if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;
            int totalDays = (int)elapsed.TotalDays;
            if (totalDays >= 1)
            {
                return string.Format("{0} 天 {1} 小时 {2:D2} 分 {3:D2} 秒", totalDays, elapsed.Hours, elapsed.Minutes, elapsed.Seconds);
            }
            int totalHours = (int)elapsed.TotalHours;
            if (totalHours >= 1)
            {
                return string.Format("{0} 小时 {1:D2} 分 {2:D2} 秒", totalHours, elapsed.Minutes, elapsed.Seconds);
            }
            int totalMins = (int)elapsed.TotalMinutes;
            if (totalMins >= 1)
            {
                return string.Format("{0} 分 {1:D2} 秒", totalMins, elapsed.Seconds);
            }
            return string.Format("{0} 秒", elapsed.Seconds);
        }
    }

    internal sealed class ReconnectNoticeForm : Form
    {
        private static readonly Color OkGreen = Color.FromArgb(24, 148, 76);
        private static readonly Color OkGreenHover = Color.FromArgb(18, 124, 62);
        private static readonly Color BorderColor = Color.FromArgb(214, 220, 229);

        private readonly float _dpiScale;
        private readonly Action _onOpenMain;
        private readonly Action<bool> _onQuietChanged;
        private readonly Label _lblSub;
        private readonly Label _lblTimeVal;
        private readonly Label _lblNextVal;
        private readonly CheckBox _chkNoPopup;

        private Icon _iconGreen;
        private Icon _iconDim;
        private IntPtr _hIconGreen = IntPtr.Zero;
        private IntPtr _hIconDim = IntPtr.Zero;
        private NotifyIcon _flashTrayIcon;
        private System.Windows.Forms.Timer _blinkTimer;
        private bool _blinkPhase = false;
        private bool _silentShowMode = false;
        private bool _suppressQuietEvent = false;
        private string _lastTimeShort = "";

        private int S(int px)
        {
            return (int)Math.Round(px * _dpiScale);
        }

        protected override bool ShowWithoutActivation
        {
            get { return _silentShowMode; }
        }

        public ReconnectNoticeForm(float dpiScale, Action onOpenMain)
            : this(dpiScale, onOpenMain, null, true)
        {
        }

        public ReconnectNoticeForm(float dpiScale, Action onOpenMain, Action<bool> onQuietChanged, bool initialShowPopup)
        {
            _dpiScale = dpiScale > 0 ? dpiScale : 1.0f;
            _onOpenMain = onOpenMain;
            _onQuietChanged = onQuietChanged;

            CreateBadgeIcons();

            AutoScaleMode = AutoScaleMode.None;
            Text = "校园网重连成功";
            Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Regular);
            BackColor = Color.White;
            ForeColor = Color.FromArgb(31, 35, 41);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = true;
            ClientSize = new Size(S(436), S(226));
            if (_iconGreen != null) Icon = _iconGreen;

            Panel topBar = new Panel();
            topBar.Location = new Point(0, 0);
            topBar.Size = new Size(S(436), S(4));
            topBar.BackColor = OkGreen;
            Controls.Add(topBar);

            Panel badge = new Panel();
            badge.Location = new Point(S(20), S(18));
            badge.Size = new Size(S(36), S(36));
            badge.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.Clear(Color.White);
                using (SolidBrush br = new SolidBrush(OkGreen))
                {
                    e.Graphics.FillEllipse(br, 1, 1, badge.Width - 3, badge.Height - 3);
                }
                using (Pen pen = new Pen(Color.White, Math.Max(2f, 2.2f * _dpiScale)))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    float w = badge.Width;
                    float h = badge.Height;
                    e.Graphics.DrawLines(pen, new PointF[]
                    {
                        new PointF(w * 0.28f, h * 0.52f),
                        new PointF(w * 0.44f, h * 0.67f),
                        new PointF(w * 0.73f, h * 0.34f)
                    });
                }
            };
            Controls.Add(badge);

            Label lblTitle = new Label();
            lblTitle.Text = "校园网已重新连接";
            lblTitle.Font = new Font("Microsoft YaHei UI", 10.8F, FontStyle.Bold);
            lblTitle.ForeColor = Color.FromArgb(24, 28, 34);
            lblTitle.Location = new Point(S(68), S(16));
            lblTitle.Size = new Size(S(348), S(24));
            Controls.Add(lblTitle);

            _lblSub = new Label();
            _lblSub.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Bold);
            _lblSub.ForeColor = OkGreen;
            _lblSub.Location = new Point(S(68), S(40));
            _lblSub.Size = new Size(S(348), S(20));
            Controls.Add(_lblSub);

            RoundedPanel infoCard = new RoundedPanel();
            infoCard.Location = new Point(S(20), S(70));
            infoCard.Size = new Size(S(396), S(86));
            infoCard.CornerRadius = S(8);
            infoCard.FillColor = Color.FromArgb(246, 250, 248);
            infoCard.BorderColor = Color.FromArgb(220, 236, 226);
            infoCard.BorderWidth = 1f;
            Controls.Add(infoCard);

            Label lblTimeKey = new Label();
            lblTimeKey.Text = "重连时间";
            lblTimeKey.ForeColor = Color.FromArgb(107, 114, 128);
            lblTimeKey.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Regular);
            lblTimeKey.Location = new Point(S(14), S(13));
            lblTimeKey.Size = new Size(S(68), S(22));
            lblTimeKey.BackColor = infoCard.FillColor;
            infoCard.Controls.Add(lblTimeKey);

            _lblTimeVal = new Label();
            _lblTimeVal.ForeColor = Color.FromArgb(31, 35, 41);
            _lblTimeVal.Font = new Font("Microsoft YaHei UI", 9.0F, FontStyle.Bold);
            _lblTimeVal.Location = new Point(S(84), S(13));
            _lblTimeVal.Size = new Size(S(298), S(22));
            _lblTimeVal.BackColor = infoCard.FillColor;
            infoCard.Controls.Add(_lblTimeVal);

            Label lblNextKey = new Label();
            lblNextKey.Text = "预计下次";
            lblNextKey.ForeColor = Color.FromArgb(107, 114, 128);
            lblNextKey.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Regular);
            lblNextKey.Location = new Point(S(14), S(44));
            lblNextKey.Size = new Size(S(68), S(32));
            lblNextKey.BackColor = infoCard.FillColor;
            infoCard.Controls.Add(lblNextKey);

            _lblNextVal = new Label();
            _lblNextVal.ForeColor = Color.FromArgb(55, 65, 81);
            _lblNextVal.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Regular);
            _lblNextVal.Location = new Point(S(84), S(44));
            _lblNextVal.Size = new Size(S(298), S(34));
            _lblNextVal.BackColor = infoCard.FillColor;
            infoCard.Controls.Add(_lblNextVal);

            Panel divider = new Panel();
            divider.BackColor = Color.FromArgb(238, 240, 244);
            divider.Location = new Point(0, S(168));
            divider.Size = new Size(S(436), Math.Max(1, S(1)));
            Controls.Add(divider);

            _chkNoPopup = new CheckBox();
            _chkNoPopup.Text = "不再弹出此框";
            _chkNoPopup.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular);
            _chkNoPopup.ForeColor = Color.FromArgb(107, 114, 128);
            _chkNoPopup.AutoSize = true;
            _chkNoPopup.Location = new Point(S(20), S(186));
            _chkNoPopup.Checked = !initialShowPopup;
            _chkNoPopup.CheckedChanged += delegate
            {
                if (_suppressQuietEvent) return;
                if (_onQuietChanged != null) _onQuietChanged(_chkNoPopup.Checked);
            };
            Controls.Add(_chkNoPopup);

            RoundedButton btnOpen = new RoundedButton();
            btnOpen.Text = "打开主界面";
            btnOpen.Location = new Point(S(210), S(180));
            btnOpen.Size = new Size(S(102), S(32));
            btnOpen.CornerRadius = S(7);
            btnOpen.FillColor = Color.FromArgb(245, 246, 248);
            btnOpen.HoverColor = Color.FromArgb(236, 239, 244);
            btnOpen.PressColor = Color.FromArgb(228, 232, 238);
            btnOpen.BorderColor = BorderColor;
            btnOpen.BorderWidth = 1f;
            btnOpen.ForeColor = Color.FromArgb(46, 52, 60);
            btnOpen.Click += delegate
            {
                StopFlashingArtifacts();
                if (_onOpenMain != null) _onOpenMain();
                Hide();
            };
            Controls.Add(btnOpen);

            RoundedButton btnOk = new RoundedButton();
            btnOk.Text = "我知道了";
            btnOk.Location = new Point(S(322), S(180));
            btnOk.Size = new Size(S(94), S(32));
            btnOk.CornerRadius = S(7);
            btnOk.FillColor = OkGreen;
            btnOk.HoverColor = OkGreenHover;
            btnOk.PressColor = OkGreenHover;
            btnOk.ForeColor = Color.White;
            btnOk.Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Bold);
            btnOk.Click += delegate
            {
                StopFlashingArtifacts();
                Hide();
            };
            Controls.Add(btnOk);

            _blinkTimer = new System.Windows.Forms.Timer();
            _blinkTimer.Interval = 550;
            _blinkTimer.Tick += delegate
            {
                if (_flashTrayIcon == null || !_flashTrayIcon.Visible) return;
                _blinkPhase = !_blinkPhase;
                _flashTrayIcon.Icon = _blinkPhase ? _iconGreen : _iconDim;
            };
        }

        private void CreateBadgeIcons()
        {
            _iconGreen = BuildCircleCheckIcon(OkGreen, Color.White, out _hIconGreen);
            _iconDim = BuildCircleCheckIcon(Color.FromArgb(168, 224, 190), Color.White, out _hIconDim);
        }

        private static Icon BuildCircleCheckIcon(Color bg, Color fg, out IntPtr rawHicon)
        {
            rawHicon = IntPtr.Zero;
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (SolidBrush br = new SolidBrush(bg))
                {
                    g.FillEllipse(br, 2, 2, 28, 28);
                }
                using (Pen pen = new Pen(fg, 3.2f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    g.DrawLines(pen, new PointF[]
                    {
                        new PointF(9f, 16.5f),
                        new PointF(14f, 21.5f),
                        new PointF(23.5f, 11f)
                    });
                }
                rawHicon = bmp.GetHicon();
                return Icon.FromHandle(rawHicon);
            }
        }

        public void SyncPopupSetting(bool showPopup)
        {
            if (_chkNoPopup == null || _chkNoPopup.IsDisposed) return;
            _suppressQuietEvent = true;
            try
            {
                _chkNoPopup.Checked = !showPopup;
            }
            finally
            {
                _suppressQuietEvent = false;
            }
        }

        public void UpdateContent(DateTime reconnectLocal, string nextReconnectText, string scene, DeviceProfile profile)
        {
            string modeLabel = profile != null ? profile.ShortName : DeviceProfile.Pc.ShortName;
            _lastTimeShort = reconnectLocal.ToString("HH:mm:ss");
            Text = string.Format("校园网已重连 ({0})", _lastTimeShort);
            _lblSub.Text = string.Format("{0} · {1}", scene, modeLabel);
            _lblTimeVal.Text = reconnectLocal.ToString("yyyy-MM-dd HH:mm:ss");
            _lblNextVal.Text = nextReconnectText ?? "";
        }

        public void ShowNormalPopup()
        {
            StopFlashingArtifacts();
            _silentShowMode = false;
            TopMost = true;
            WindowState = FormWindowState.Normal;
            if (!Visible)
            {
                Show();
            }
            CenterToScreen();
            BringToFront();
            Activate();
        }

        public void ShowFlashingInTaskbarOnly()
        {
            _silentShowMode = true;
            TopMost = false;
            if (!IsHandleCreated) CreateHandle();
            WindowState = FormWindowState.Minimized;
            FullscreenHelper.ShowMinimizedNoActivate(Handle);
            FullscreenHelper.FlashTaskbar(Handle, true);
            StartExtraTrayBlink();
        }

        private void StartExtraTrayBlink()
        {
            try
            {
                if (_flashTrayIcon == null)
                {
                    _flashTrayIcon = new NotifyIcon();
                    _flashTrayIcon.Icon = _iconGreen;
                    _flashTrayIcon.Click += delegate { ShowNormalPopup(); };
                    _flashTrayIcon.DoubleClick += delegate { ShowNormalPopup(); };
                }
                string tip = string.Format("校园网已重连 ({0})，点击查看", _lastTimeShort);
                if (tip.Length > 63) tip = tip.Substring(0, 63);
                _flashTrayIcon.Text = tip;
                _flashTrayIcon.Visible = true;
                _blinkPhase = true;
                _blinkTimer.Start();
            }
            catch { }
        }

        public void StopFlashingArtifacts()
        {
            if (IsHandleCreated)
            {
                FullscreenHelper.FlashTaskbar(Handle, false);
            }
            if (_blinkTimer != null) _blinkTimer.Stop();
            if (_flashTrayIcon != null)
            {
                _flashTrayIcon.Visible = false;
                _flashTrayIcon.Dispose();
                _flashTrayIcon = null;
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_silentShowMode && WindowState == FormWindowState.Normal && Visible)
            {
                _silentShowMode = false;
                TopMost = true;
                StopFlashingArtifacts();
                CenterToScreen();
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                StopFlashingArtifacts();
                Hide();
                return;
            }
            StopFlashingArtifacts();
            base.OnFormClosing(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                StopFlashingArtifacts();
                Hide();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                StopFlashingArtifacts();
                if (_blinkTimer != null) _blinkTimer.Dispose();
                if (_iconGreen != null) _iconGreen.Dispose();
                if (_iconDim != null) _iconDim.Dispose();
            }
            if (_hIconGreen != IntPtr.Zero)
            {
                FullscreenHelper.DestroyIcon(_hIconGreen);
                _hIconGreen = IntPtr.Zero;
            }
            if (_hIconDim != IntPtr.Zero)
            {
                FullscreenHelper.DestroyIcon(_hIconDim);
                _hIconDim = IntPtr.Zero;
            }
            base.Dispose(disposing);
        }
    }

    internal sealed class ConfirmDialog : Form
    {
        private static readonly Color BrandRed = Color.FromArgb(196, 26, 33);
        private static readonly Color BrandRedHover = Color.FromArgb(168, 20, 26);
        private static readonly Color BorderColor = Color.FromArgb(214, 220, 229);

        private readonly float _dpiScale;

        private int S(int px)
        {
            return (int)Math.Round(px * _dpiScale);
        }

        public ConfirmDialog(float dpiScale, Icon appIcon, string windowTitle, string heading, string detail, string confirmText)
        {
            _dpiScale = dpiScale > 0 ? dpiScale : 1.0f;

            AutoScaleMode = AutoScaleMode.None;
            Text = windowTitle ?? "确认";
            Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Regular);
            BackColor = Color.White;
            ForeColor = Color.FromArgb(31, 35, 41);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ControlBox = true;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ClientSize = new Size(S(380), S(162));
            if (appIcon != null) Icon = appIcon;

            Panel topBar = new Panel();
            topBar.Location = new Point(0, 0);
            topBar.Size = new Size(S(380), S(4));
            topBar.BackColor = BrandRed;
            Controls.Add(topBar);

            Label lblTitle = new Label();
            lblTitle.Text = heading ?? "";
            lblTitle.Font = new Font("Microsoft YaHei UI", 10.4F, FontStyle.Bold);
            lblTitle.ForeColor = Color.FromArgb(24, 28, 34);
            lblTitle.Location = new Point(S(20), S(20));
            lblTitle.Size = new Size(S(340), S(24));
            Controls.Add(lblTitle);

            Label lblDesc = new Label();
            lblDesc.Text = detail ?? "";
            lblDesc.Font = new Font("Microsoft YaHei UI", 9.0F, FontStyle.Regular);
            lblDesc.ForeColor = Color.FromArgb(107, 114, 128);
            lblDesc.Location = new Point(S(20), S(50));
            lblDesc.Size = new Size(S(340), S(38));
            Controls.Add(lblDesc);

            Panel divider = new Panel();
            divider.BackColor = Color.FromArgb(238, 240, 244);
            divider.Location = new Point(0, S(102));
            divider.Size = new Size(S(380), Math.Max(1, S(1)));
            Controls.Add(divider);

            RoundedButton btnCancel = new RoundedButton();
            btnCancel.Text = "取消";
            btnCancel.Location = new Point(S(172), S(114));
            btnCancel.Size = new Size(S(88), S(34));
            btnCancel.CornerRadius = S(7);
            btnCancel.FillColor = Color.FromArgb(245, 246, 248);
            btnCancel.HoverColor = Color.FromArgb(236, 239, 244);
            btnCancel.PressColor = Color.FromArgb(228, 232, 238);
            btnCancel.BorderColor = BorderColor;
            btnCancel.BorderWidth = 1f;
            btnCancel.ForeColor = Color.FromArgb(75, 85, 99);
            btnCancel.Click += delegate
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };
            Controls.Add(btnCancel);

            RoundedButton btnOk = new RoundedButton();
            btnOk.Text = string.IsNullOrEmpty(confirmText) ? "确认" : confirmText;
            btnOk.Location = new Point(S(270), S(114));
            btnOk.Size = new Size(S(90), S(34));
            btnOk.CornerRadius = S(7);
            btnOk.FillColor = BrandRed;
            btnOk.HoverColor = BrandRedHover;
            btnOk.PressColor = BrandRedHover;
            btnOk.ForeColor = Color.White;
            btnOk.Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Bold);
            btnOk.Click += delegate
            {
                DialogResult = DialogResult.OK;
                Close();
            };
            Controls.Add(btnOk);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return true;
            }
            if (keyData == Keys.Enter)
            {
                DialogResult = DialogResult.OK;
                Close();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    internal sealed class MainForm : Form
    {
        private static readonly Color BrandRed = Color.FromArgb(196, 26, 33);
        private static readonly Color BrandRedHover = Color.FromArgb(168, 20, 26);
        private static readonly Color OkGreen = Color.FromArgb(24, 148, 76);
        private static readonly Color OkGreenHover = Color.FromArgb(18, 124, 62);
        private static readonly Color WarnAmber = Color.FromArgb(212, 136, 6);
        private static readonly Color IdleGray = Color.FromArgb(110, 118, 129);
        private static readonly Color BgPage = Color.FromArgb(245, 246, 248);
        private static readonly Color BorderColor = Color.FromArgb(228, 232, 238);
        private static readonly Color InputBorder = Color.FromArgb(214, 220, 229);

        private AppConfig _cfg;
        private DrComClient _client;
        private readonly bool _startMinimized;
        private readonly EventWaitHandle _showEvent;
        private Thread _showListenerThread;
        private volatile bool _exiting = false;
        private volatile bool _isBusy = false;
        private volatile bool _isCheckingUpdate = false;
        private bool _uiReady = false;
        private bool _hasShownTrayTip = false;
        private string _selectedDeviceType = DeviceProfile.PcId;

        private int _consecutiveCredErrors = 0;
        private int _backoffUntilTick = 0;
        private int _consecutiveNetErrors = 0;
        private DateTime _lastDropCheckUtc = DateTime.MinValue;
        private DateTime _nextAutoUpdateCheckUtc = DateTime.MaxValue;
        private readonly DateTime _appStartUtc = DateTime.UtcNow;
        private DateTime _sessionStartUtc = DateTime.MinValue;
        private bool _sessionFromGateway = false;
        private bool _isCurrentlyOnline = false;
        private bool _hasStatusCheckedOnce = false;
        private bool _guardSettingsExpanded = true;
        private string _lastScheduleMinuteKey = "";
        private string _cachedUpdateETag = "";
        private string _notifiedUpdateVersion = "";
        private UpdateCheckResult _pendingUpdate;
        private readonly RapidKickTracker _kickTracker = new RapidKickTracker();
        private ConflictAlertForm _conflictAlertForm;
        private ReconnectNoticeForm _reconnectNoticeForm;

        // UI Controls
        private Panel _updateBanner;
        private Label _lblBannerText;
        private Panel _contentHost;
        private Panel _headerPanel;
        private Panel _sessionBanner;
        private Label _lblSessionDuration;
        private Label _lblSessionNext;
        private RoundedButton _btnCloseSessionBanner;
        private StatusPill _statusPill;
        private Label _lblSubStatus;
        private RoundedButton _btnCheckUpdate;
        private RoundedPanel _cardCred;
        private TextBox _txtUser;
        private TextBox _txtPass;
        private RoundedButton _btnTogglePass;
        private RoundedButton _btnUaPc;
        private RoundedButton _btnUaMobile;
        private ToolTip _toolTip;
        private Font _fontToggleNormal;
        private Font _fontToggleBold;

        private RoundedPanel _cardMode;
        private Panel _panelModeHeader;
        private Label _lblModeSummary;
        private Label _lblModeChevron;
        private Panel _divModeHeader;
        private Panel _panelModeBody;
        private CheckBox _chkAutoRecover;
        private ComboBox _cboInterval;
        private CheckBox _chkScheduled;
        private DayPillButton[] _chkDays;
        private DateTimePicker _dtpTime;
        private ToggleSwitch _chkAutoStart;
        private ToggleSwitch _chkReconnectPopup;
        private ToggleSwitch _chkShowSessionBanner;
        private bool _suppressPrefCheckEvents = false;

        private RoundedButton _btnToggleGuard;
        private RoundedButton _btnCheckNow;
        private RoundedPanel _cardLog;
        private TextBox _txtLog;

        private NotifyIcon _trayIcon;
        private System.Windows.Forms.Timer _tickTimer;
        private System.Windows.Forms.Timer _sessionUiTimer;
        private System.Windows.Forms.Timer _quickCheckTimer;
        private string _quickCheckReason = "";
        private bool _lastTrayTipWasUpdate = false;

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        private static extern int GetDeviceCaps(IntPtr hdc, int nIndex);

        private float _dpiScale = 1.0f;

        private float DetectDpiScale()
        {
            IntPtr hdc = IntPtr.Zero;
            try
            {
                hdc = GetDC(IntPtr.Zero);
                if (hdc != IntPtr.Zero)
                {
                    int dpiX = GetDeviceCaps(hdc, 88);
                    if (dpiX >= 96 && dpiX <= 480)
                    {
                        return dpiX / 96.0f;
                    }
                }
            }
            catch { }
            finally
            {
                if (hdc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, hdc);
            }
            return 1.0f;
        }

        private int S(int px)
        {
            return (int)Math.Round(px * _dpiScale);
        }

        private Image LoadEmbeddedLogo()
        {
            try
            {
                Stream st = typeof(MainForm).Assembly.GetManifestResourceStream("cqcai_logo.png");
                if (st != null)
                {
                    return Image.FromStream(st);
                }
            }
            catch { }
            return null;
        }

        public MainForm(bool startMinimized, string showEventName)
        {
            _startMinimized = startMinimized;
            _dpiScale = DetectDpiScale();
            _cfg = ConfigStore.Load();
            _client = new DrComClient(_cfg.PortalHost, _cfg.PortalPort);

            bool created;
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, showEventName, out created);

            InitializeUi();
            ApplyConfigToUi();
            _uiReady = true;
            StartShowEventListener();

            if (ConfigStore.SyncAutoStartPathIfEnabled())
            {
                AppendLog("已自动修复开机自启动路径为当前程序位置。");
            }

            Shown += delegate
            {
                if (_txtUser != null) _txtUser.SelectionLength = 0;
                if (_btnToggleGuard != null) ActiveControl = _btnToggleGuard;
            };

            _quickCheckTimer = new System.Windows.Forms.Timer();
            _quickCheckTimer.Interval = 3500;
            _quickCheckTimer.Tick += OnQuickCheckTimerTick;

            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;

            _tickTimer = new System.Windows.Forms.Timer();
            _tickTimer.Interval = 5000;
            _tickTimer.Tick += OnTimerTick;
            _tickTimer.Start();

            _sessionUiTimer = new System.Windows.Forms.Timer();
            _sessionUiTimer.Interval = 1000;
            _sessionUiTimer.Tick += delegate
            {
                if (Visible && IsSessionBannerEnabled())
                {
                    UpdateSessionBannerText();
                }
            };
            _sessionUiTimer.Start();

            // 启动 5 秒后静默检查一次 GitHub 新版本，之后每 4 小时自动轮询一次
            _nextAutoUpdateCheckUtc = DateTime.UtcNow.AddSeconds(5);

            bool shouldStartExpanded = !(_cfg.GuardEnabled || (_cfg.HasStartedGuardOnce.HasValue && _cfg.HasStartedGuardOnce.Value));
            SetGuardSettingsExpanded(shouldStartExpanded, true);

            if (_cfg.GuardEnabled && !string.IsNullOrEmpty(_cfg.Username) && !string.IsNullOrEmpty(ConfigStore.DecryptPassword(_cfg.PasswordEncrypted)))
            {
                AppendLog("自动守护已启动。");
                UpdateGuardButtonVisual();
                UpdateSessionBannerText();
                TriggerCheckAsync(true, false);
            }
            else
            {
                _cfg.GuardEnabled = false;
                UpdateGuardButtonVisual();
                SetStatus("未开启守护", "", IdleGray);
                UpdateSessionBannerText();
                AppendLog("就绪。");
                // 只读探测当前是否已在线，以便横幅立即同步真实在线时长（绝不自动登录）
                TriggerCheckAsync(false, true);
            }
        }

        private RoundedPanel CreateInputWrap(int x, int y, int w, int h, out TextBox inner)
        {
            RoundedPanel wrap = new RoundedPanel();
            wrap.Location = new Point(x, y);
            wrap.Size = new Size(w, h);
            wrap.CornerRadius = S(7);
            wrap.FillColor = Color.FromArgb(250, 251, 252);
            wrap.BorderColor = InputBorder;
            wrap.BorderWidth = 1f;
            wrap.Cursor = Cursors.IBeam;

            TextBox tb = new TextBox();
            tb.BorderStyle = BorderStyle.None;
            tb.BackColor = wrap.FillColor;
            tb.ForeColor = Color.FromArgb(31, 35, 41);
            tb.Font = new Font("Microsoft YaHei UI", 9.6F, FontStyle.Regular);
            tb.Location = new Point(S(10), Math.Max(2, (h - tb.PreferredHeight) / 2));
            tb.Width = Math.Max(S(40), w - S(20));
            tb.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            wrap.Controls.Add(tb);

            wrap.Resize += delegate
            {
                tb.Location = new Point(S(10), Math.Max(2, (wrap.Height - tb.PreferredHeight) / 2));
                tb.Width = Math.Max(S(40), wrap.Width - S(20));
            };
            wrap.Click += delegate { tb.Focus(); };
            tb.Enter += delegate
            {
                wrap.FillColor = Color.White;
                tb.BackColor = Color.White;
                wrap.BorderColor = BrandRed;
                wrap.Invalidate();
            };
            tb.Leave += delegate
            {
                wrap.FillColor = Color.FromArgb(250, 251, 252);
                tb.BackColor = wrap.FillColor;
                wrap.BorderColor = InputBorder;
                wrap.Invalidate();
            };

            inner = tb;
            return wrap;
        }

        private void InitializeUi()
        {
            AutoScaleMode = AutoScaleMode.None;
            Text = "校园网登录工具";
            Font = new Font("Microsoft YaHei UI", 9.4F, FontStyle.Regular);
            BackColor = BgPage;
            ForeColor = Color.FromArgb(31, 35, 41);
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(S(500), S(606));
            MinimumSize = new Size(S(476), S(540));

            _fontToggleNormal = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Regular);
            _fontToggleBold = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Bold);
            _toolTip = new ToolTip();
            _toolTip.AutoPopDelay = 10000;
            _toolTip.InitialDelay = 400;
            _toolTip.ReshowDelay = 100;

            Icon appIcon = null;
            try
            {
                appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch { }
            if (appIcon != null)
            {
                Icon = appIcon;
            }

            // Top Update Notification Banner (hidden until a newer GitHub Release is detected)
            _updateBanner = new Panel();
            _updateBanner.BackColor = Color.FromArgb(254, 242, 242);
            _updateBanner.Location = new Point(0, 0);
            _updateBanner.Size = new Size(S(500), S(36));
            _updateBanner.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _updateBanner.Visible = false;
            _updateBanner.Resize += delegate { _updateBanner.Invalidate(); };
            _updateBanner.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                int dot = S(7);
                using (SolidBrush br = new SolidBrush(BrandRed))
                {
                    e.Graphics.FillEllipse(br, S(16), (_updateBanner.Height - dot) / 2, dot, dot);
                }
                using (Pen p = new Pen(Color.FromArgb(254, 202, 202)))
                {
                    e.Graphics.DrawLine(p, 0, _updateBanner.Height - 1, _updateBanner.Width, _updateBanner.Height - 1);
                }
            };
            Controls.Add(_updateBanner);

            _lblBannerText = new Label();
            _lblBannerText.Text = "";
            _lblBannerText.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Bold);
            _lblBannerText.ForeColor = BrandRed;
            _lblBannerText.BackColor = _updateBanner.BackColor;
            _lblBannerText.Location = new Point(S(30), 0);
            _lblBannerText.Size = new Size(S(348), S(35));
            _lblBannerText.TextAlign = ContentAlignment.MiddleLeft;
            _lblBannerText.AutoEllipsis = true;
            _lblBannerText.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _lblBannerText.Cursor = Cursors.Hand;
            _lblBannerText.Click += delegate { OpenPendingUpdateDialog(); };
            _updateBanner.Controls.Add(_lblBannerText);

            RoundedButton btnBannerOpen = new RoundedButton();
            btnBannerOpen.Text = "查看更新";
            btnBannerOpen.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Bold);
            btnBannerOpen.Location = new Point(S(386), S(6));
            btnBannerOpen.Size = new Size(S(68), S(24));
            btnBannerOpen.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnBannerOpen.CornerRadius = S(6);
            btnBannerOpen.FillColor = BrandRed;
            btnBannerOpen.HoverColor = BrandRedHover;
            btnBannerOpen.PressColor = BrandRedHover;
            btnBannerOpen.ForeColor = Color.White;
            btnBannerOpen.Click += delegate { OpenPendingUpdateDialog(); };
            _updateBanner.Controls.Add(btnBannerOpen);

            RoundedButton btnBannerClose = new RoundedButton();
            btnBannerClose.Text = "×";
            btnBannerClose.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
            btnBannerClose.Location = new Point(S(462), S(6));
            btnBannerClose.Size = new Size(S(24), S(24));
            btnBannerClose.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnBannerClose.CornerRadius = S(6);
            btnBannerClose.FillColor = _updateBanner.BackColor;
            btnBannerClose.HoverColor = Color.FromArgb(254, 226, 226);
            btnBannerClose.PressColor = Color.FromArgb(254, 202, 202);
            btnBannerClose.ForeColor = Color.FromArgb(180, 60, 66);
            btnBannerClose.Click += delegate { HideUpdateBanner(); };
            _updateBanner.Controls.Add(btnBannerClose);

            _contentHost = new Panel();
            _contentHost.BackColor = BgPage;
            _contentHost.Location = new Point(0, 0);
            _contentHost.Size = ClientSize;
            _contentHost.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(_contentHost);

            // Header Banner
            _headerPanel = new Panel();
            _headerPanel.BackColor = Color.White;
            _headerPanel.Location = new Point(0, 0);
            _headerPanel.Size = new Size(S(500), S(76));
            _headerPanel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _headerPanel.Resize += delegate { _headerPanel.Invalidate(); };
            _headerPanel.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Color.FromArgb(232, 235, 240)))
                {
                    e.Graphics.DrawLine(p, 0, _headerPanel.Height - 1, _headerPanel.Width, _headerPanel.Height - 1);
                }
            };
            _contentHost.Controls.Add(_headerPanel);

            PictureBox picLogo = new PictureBox();
            picLogo.Location = new Point(S(20), S(16));
            picLogo.Size = new Size(S(44), S(44));
            picLogo.SizeMode = PictureBoxSizeMode.Zoom;
            Image embeddedLogo = LoadEmbeddedLogo();
            if (embeddedLogo != null)
            {
                picLogo.Image = embeddedLogo;
            }
            else if (appIcon != null)
            {
                picLogo.Image = appIcon.ToBitmap();
            }
            _headerPanel.Controls.Add(picLogo);

            Label lblTitle = new Label();
            lblTitle.Text = "校园网登录工具";
            lblTitle.Font = new Font("Microsoft YaHei UI", 12F, FontStyle.Bold);
            lblTitle.ForeColor = Color.FromArgb(24, 28, 34);
            lblTitle.AutoSize = true;
            lblTitle.Location = new Point(S(76), S(13));
            _headerPanel.Controls.Add(lblTitle);

            Label lblVer = new Label();
            lblVer.Text = "v" + AppMeta.CurrentVersion;
            lblVer.Font = new Font("Microsoft YaHei UI", 8.4F, FontStyle.Regular);
            lblVer.ForeColor = Color.FromArgb(148, 156, 168);
            lblVer.AutoSize = true;
            lblVer.Location = new Point(lblTitle.Left + lblTitle.PreferredWidth + S(4), S(18));
            _headerPanel.Controls.Add(lblVer);

            _btnCheckUpdate = new RoundedButton();
            _btnCheckUpdate.Text = "检查更新";
            _btnCheckUpdate.Font = new Font("Microsoft YaHei UI", 8.3F, FontStyle.Regular);
            _btnCheckUpdate.Location = new Point(S(410), S(13));
            _btnCheckUpdate.Size = new Size(S(70), S(24));
            _btnCheckUpdate.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnCheckUpdate.CornerRadius = S(6);
            _btnCheckUpdate.FillColor = Color.FromArgb(245, 246, 248);
            _btnCheckUpdate.HoverColor = Color.FromArgb(236, 239, 244);
            _btnCheckUpdate.PressColor = Color.FromArgb(228, 232, 238);
            _btnCheckUpdate.BorderColor = BorderColor;
            _btnCheckUpdate.BorderWidth = 1f;
            _btnCheckUpdate.ForeColor = Color.FromArgb(75, 85, 99);
            _btnCheckUpdate.DotSize = S(5);
            _btnCheckUpdate.Click += delegate { TriggerUpdateCheckAsync(false); };
            _headerPanel.Controls.Add(_btnCheckUpdate);

            _statusPill = new StatusPill(_dpiScale);
            _statusPill.Location = new Point(S(76), S(42));
            _statusPill.Size = new Size(S(110), S(22));
            _statusPill.SetState("未开启守护", IdleGray);
            _headerPanel.Controls.Add(_statusPill);

            _lblSubStatus = new Label();
            _lblSubStatus.Text = "";
            _lblSubStatus.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular);
            _lblSubStatus.ForeColor = Color.FromArgb(107, 114, 128);
            _lblSubStatus.AutoSize = false;
            _lblSubStatus.Size = new Size(S(210), S(22));
            _lblSubStatus.Location = new Point(S(270), S(42));
            _lblSubStatus.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _lblSubStatus.TextAlign = ContentAlignment.MiddleRight;
            _headerPanel.Controls.Add(_lblSubStatus);

            // Dismissible Session Duration & Next Reconnect Banner
            _sessionBanner = new Panel();
            _sessionBanner.BackColor = Color.FromArgb(248, 249, 251);
            _sessionBanner.Location = new Point(0, S(76));
            _sessionBanner.Size = new Size(S(500), S(46));
            _sessionBanner.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _sessionBanner.Resize += delegate { _sessionBanner.Invalidate(); };
            _sessionBanner.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                int dot = S(7);
                Color dotCol = _isCurrentlyOnline ? OkGreen : IdleGray;
                using (SolidBrush br = new SolidBrush(dotCol))
                {
                    e.Graphics.FillEllipse(br, S(18), S(11), dot, dot);
                }
                Color lineCol = _isCurrentlyOnline ? Color.FromArgb(218, 236, 224) : Color.FromArgb(232, 235, 240);
                using (Pen p = new Pen(lineCol))
                {
                    e.Graphics.DrawLine(p, 0, _sessionBanner.Height - 1, _sessionBanner.Width, _sessionBanner.Height - 1);
                }
            };
            _contentHost.Controls.Add(_sessionBanner);

            _lblSessionDuration = new Label();
            _lblSessionDuration.Text = "本次登录持续：正在同步...";
            _lblSessionDuration.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Bold);
            _lblSessionDuration.ForeColor = Color.FromArgb(75, 85, 99);
            _lblSessionDuration.BackColor = Color.Transparent;
            _lblSessionDuration.Location = new Point(S(32), S(5));
            _lblSessionDuration.Size = new Size(S(426), S(19));
            _lblSessionDuration.AutoEllipsis = true;
            _lblSessionDuration.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _sessionBanner.Controls.Add(_lblSessionDuration);

            _lblSessionNext = new Label();
            _lblSessionNext.Text = "预计下次重登：未开启自动守护";
            _lblSessionNext.Font = new Font("Microsoft YaHei UI", 8.0F, FontStyle.Regular);
            _lblSessionNext.ForeColor = Color.FromArgb(107, 114, 128);
            _lblSessionNext.BackColor = Color.Transparent;
            _lblSessionNext.Location = new Point(S(32), S(24));
            _lblSessionNext.Size = new Size(S(426), S(17));
            _lblSessionNext.AutoEllipsis = true;
            _lblSessionNext.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _sessionBanner.Controls.Add(_lblSessionNext);

            _btnCloseSessionBanner = new RoundedButton();
            _btnCloseSessionBanner.Text = "×";
            _btnCloseSessionBanner.Font = new Font("Microsoft YaHei UI", 9.6F, FontStyle.Bold);
            _btnCloseSessionBanner.Location = new Point(S(462), S(11));
            _btnCloseSessionBanner.Size = new Size(S(24), S(24));
            _btnCloseSessionBanner.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnCloseSessionBanner.CornerRadius = S(6);
            _btnCloseSessionBanner.FillColor = _sessionBanner.BackColor;
            _btnCloseSessionBanner.HoverColor = Color.FromArgb(232, 236, 240);
            _btnCloseSessionBanner.PressColor = Color.FromArgb(220, 225, 232);
            _btnCloseSessionBanner.ForeColor = Color.FromArgb(130, 140, 152);
            _btnCloseSessionBanner.Click += delegate { SetSessionBannerVisible(false); };
            _sessionBanner.Controls.Add(_btnCloseSessionBanner);
            _toolTip.SetToolTip(_btnCloseSessionBanner, "隐藏时间横幅（可在「守护设置」重新开启）");

            // Card 1: 账号与设备类型
            _cardCred = CreateCard(S(18), S(134), S(464), S(152));
            _cardCred.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _contentHost.Controls.Add(_cardCred);

            Label lblUser = new Label();
            lblUser.Text = "学号 / 工号";
            lblUser.ForeColor = Color.FromArgb(75, 85, 99);
            lblUser.Location = new Point(S(18), S(16));
            lblUser.Size = new Size(S(84), S(34));
            lblUser.TextAlign = ContentAlignment.MiddleLeft;
            _cardCred.Controls.Add(lblUser);

            RoundedPanel userWrap = CreateInputWrap(S(106), S(16), S(340), S(34), out _txtUser);
            userWrap.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _cardCred.Controls.Add(userWrap);

            Label lblPass = new Label();
            lblPass.Text = "校园网密码";
            lblPass.ForeColor = Color.FromArgb(75, 85, 99);
            lblPass.Location = new Point(S(18), S(60));
            lblPass.Size = new Size(S(84), S(34));
            lblPass.TextAlign = ContentAlignment.MiddleLeft;
            _cardCred.Controls.Add(lblPass);

            RoundedPanel passWrap = CreateInputWrap(S(106), S(60), S(274), S(34), out _txtPass);
            passWrap.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _txtPass.UseSystemPasswordChar = true;
            _cardCred.Controls.Add(passWrap);

            _btnTogglePass = new RoundedButton();
            _btnTogglePass.Text = "显示";
            _btnTogglePass.Location = new Point(S(388), S(60));
            _btnTogglePass.Size = new Size(S(58), S(34));
            _btnTogglePass.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnTogglePass.CornerRadius = S(7);
            _btnTogglePass.FillColor = Color.FromArgb(245, 246, 248);
            _btnTogglePass.HoverColor = Color.FromArgb(236, 239, 244);
            _btnTogglePass.PressColor = Color.FromArgb(228, 232, 238);
            _btnTogglePass.BorderColor = BorderColor;
            _btnTogglePass.BorderWidth = 1f;
            _btnTogglePass.ForeColor = Color.FromArgb(75, 85, 99);
            _btnTogglePass.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Regular);
            _btnTogglePass.Click += delegate
            {
                _txtPass.UseSystemPasswordChar = !_txtPass.UseSystemPasswordChar;
                _btnTogglePass.Text = _txtPass.UseSystemPasswordChar ? "显示" : "隐藏";
            };
            _cardCred.Controls.Add(_btnTogglePass);

            Label lblDevice = new Label();
            lblDevice.Text = "设备类型";
            lblDevice.ForeColor = Color.FromArgb(75, 85, 99);
            lblDevice.Location = new Point(S(18), S(104));
            lblDevice.Size = new Size(S(84), S(34));
            lblDevice.TextAlign = ContentAlignment.MiddleLeft;
            _cardCred.Controls.Add(lblDevice);

            RoundedPanel segTrack = new RoundedPanel();
            segTrack.Location = new Point(S(106), S(104));
            segTrack.Size = new Size(S(340), S(34));
            segTrack.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            segTrack.CornerRadius = S(8);
            segTrack.FillColor = Color.FromArgb(241, 243, 246);
            segTrack.BorderColor = Color.Transparent;
            segTrack.BorderWidth = 0f;
            _cardCred.Controls.Add(segTrack);

            _btnUaPc = new RoundedButton();
            _btnUaPc.CornerRadius = S(6);
            _btnUaPc.DotSize = S(6);
            _btnUaPc.Click += delegate { SelectDeviceType(DeviceProfile.PcId, true); };
            segTrack.Controls.Add(_btnUaPc);

            _btnUaMobile = new RoundedButton();
            _btnUaMobile.CornerRadius = S(6);
            _btnUaMobile.DotSize = S(6);
            _btnUaMobile.Click += delegate { SelectDeviceType(DeviceProfile.MobileId, true); };
            segTrack.Controls.Add(_btnUaMobile);

            Action layoutSegments = delegate
            {
                int pad = S(3);
                int gap = S(3);
                int avail = Math.Max(S(120), segTrack.Width - pad * 2);
                int half = (avail - gap) / 2;
                int h = Math.Max(S(20), segTrack.Height - pad * 2);
                _btnUaPc.Location = new Point(pad, pad);
                _btnUaPc.Size = new Size(half, h);
                _btnUaMobile.Location = new Point(pad + half + gap, pad);
                _btnUaMobile.Size = new Size(avail - half - gap, h);
            };
            layoutSegments();
            segTrack.Resize += delegate { layoutSegments(); };

            _toolTip.SetToolTip(_btnUaPc, "PC 端\n" + DeviceProfile.PcUserAgent);
            _toolTip.SetToolTip(_btnUaMobile, "移动端\n" + DeviceProfile.MobileUserAgent);

            // Card 2: 守护设置（可收缩）
            _cardMode = CreateCard(S(18), S(298), S(464), S(198));
            _cardMode.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _contentHost.Controls.Add(_cardMode);

            _panelModeHeader = new Panel();
            _panelModeHeader.BackColor = Color.White;
            _panelModeHeader.Location = new Point(S(8), S(2));
            _panelModeHeader.Size = new Size(S(448), S(36));
            _panelModeHeader.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _panelModeHeader.Cursor = Cursors.Hand;
            _cardMode.Controls.Add(_panelModeHeader);

            Label lblModeTitle = new Label();
            lblModeTitle.Text = "守护设置";
            lblModeTitle.Font = new Font("Microsoft YaHei UI", 9.3F, FontStyle.Bold);
            lblModeTitle.ForeColor = Color.FromArgb(31, 35, 41);
            lblModeTitle.BackColor = Color.White;
            lblModeTitle.Location = new Point(S(10), 0);
            lblModeTitle.Size = new Size(S(64), S(36));
            lblModeTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblModeTitle.Cursor = Cursors.Hand;
            _panelModeHeader.Controls.Add(lblModeTitle);

            _lblModeSummary = new Label();
            _lblModeSummary.Text = "";
            _lblModeSummary.Font = new Font("Microsoft YaHei UI", 8.3F, FontStyle.Regular);
            _lblModeSummary.ForeColor = Color.FromArgb(120, 128, 140);
            _lblModeSummary.BackColor = Color.White;
            _lblModeSummary.Location = new Point(S(76), 0);
            _lblModeSummary.Size = new Size(S(304), S(36));
            _lblModeSummary.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _lblModeSummary.TextAlign = ContentAlignment.MiddleLeft;
            _lblModeSummary.AutoEllipsis = true;
            _lblModeSummary.Cursor = Cursors.Hand;
            _panelModeHeader.Controls.Add(_lblModeSummary);

            _lblModeChevron = new Label();
            _lblModeChevron.Text = "收起 ▴";
            _lblModeChevron.Font = new Font("Microsoft YaHei UI", 8.4F, FontStyle.Regular);
            _lblModeChevron.ForeColor = Color.FromArgb(107, 114, 128);
            _lblModeChevron.BackColor = Color.White;
            _lblModeChevron.Location = new Point(S(384), 0);
            _lblModeChevron.Size = new Size(S(54), S(36));
            _lblModeChevron.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _lblModeChevron.TextAlign = ContentAlignment.MiddleRight;
            _lblModeChevron.Cursor = Cursors.Hand;
            _panelModeHeader.Controls.Add(_lblModeChevron);

            EventHandler toggleModeHandler = delegate
            {
                SetGuardSettingsExpanded(!_guardSettingsExpanded, true);
            };
            EventHandler modeEnter = delegate { _lblModeChevron.ForeColor = BrandRed; };
            EventHandler modeLeave = delegate { _lblModeChevron.ForeColor = Color.FromArgb(107, 114, 128); };
            Control[] modeHeaderParts = new Control[] { _panelModeHeader, lblModeTitle, _lblModeSummary, _lblModeChevron };
            for (int i = 0; i < modeHeaderParts.Length; i++)
            {
                modeHeaderParts[i].Click += toggleModeHandler;
                modeHeaderParts[i].MouseEnter += modeEnter;
                modeHeaderParts[i].MouseLeave += modeLeave;
            }

            _divModeHeader = new Panel();
            _divModeHeader.BackColor = Color.FromArgb(238, 240, 244);
            _divModeHeader.Location = new Point(S(18), S(39));
            _divModeHeader.Size = new Size(S(428), Math.Max(1, S(1)));
            _divModeHeader.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _cardMode.Controls.Add(_divModeHeader);

            _panelModeBody = new Panel();
            _panelModeBody.BackColor = Color.White;
            _panelModeBody.Location = new Point(S(8), S(40));
            _panelModeBody.Size = new Size(S(448), S(214));
            _panelModeBody.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _cardMode.Controls.Add(_panelModeBody);

            _chkAutoRecover = new CheckBox();
            _chkAutoRecover.Text = "断网自动重登";
            _chkAutoRecover.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
            _chkAutoRecover.Location = new Point(S(10), S(12));
            _chkAutoRecover.AutoSize = true;
            _chkAutoRecover.Checked = true;
            _chkAutoRecover.CheckedChanged += OnModeSettingChanged;
            _panelModeBody.Controls.Add(_chkAutoRecover);

            _cboInterval = new ComboBox();
            _cboInterval.DropDownStyle = ComboBoxStyle.DropDownList;
            _cboInterval.Location = new Point(S(346), S(10));
            _cboInterval.Size = new Size(S(92), S(28));
            _cboInterval.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _cboInterval.Items.AddRange(new object[] { "30 秒", "60 秒", "2 分钟", "5 分钟" });
            _cboInterval.SelectedIndex = 1;
            _cboInterval.SelectedIndexChanged += OnModeSettingChanged;
            _panelModeBody.Controls.Add(_cboInterval);

            Label lblInt = new Label();
            lblInt.Text = "检测周期";
            lblInt.ForeColor = Color.FromArgb(107, 114, 128);
            lblInt.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Regular);
            lblInt.Location = new Point(S(276), _cboInterval.Top);
            lblInt.Size = new Size(S(64), _cboInterval.Height);
            lblInt.TextAlign = ContentAlignment.MiddleRight;
            lblInt.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _panelModeBody.Controls.Add(lblInt);

            Panel div1 = new Panel();
            div1.BackColor = Color.FromArgb(238, 240, 244);
            div1.Location = new Point(S(10), S(46));
            div1.Size = new Size(S(428), Math.Max(1, S(1)));
            div1.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _panelModeBody.Controls.Add(div1);

            _chkScheduled = new CheckBox();
            _chkScheduled.Text = "定时刷新重登";
            _chkScheduled.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
            _chkScheduled.Location = new Point(S(10), S(57));
            _chkScheduled.AutoSize = true;
            _chkScheduled.CheckedChanged += delegate(object s, EventArgs ev)
            {
                UpdateScheduleControlsEnabled();
                OnModeSettingChanged(s, ev);
            };
            _panelModeBody.Controls.Add(_chkScheduled);

            _dtpTime = new DateTimePicker();
            _dtpTime.Format = DateTimePickerFormat.Custom;
            _dtpTime.CustomFormat = "HH:mm";
            _dtpTime.ShowUpDown = true;
            _dtpTime.Location = new Point(S(346), S(54));
            _dtpTime.Size = new Size(S(92), S(28));
            _dtpTime.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _dtpTime.ValueChanged += OnModeSettingChanged;
            _panelModeBody.Controls.Add(_dtpTime);

            string[] dayLabels = new string[] { "一", "二", "三", "四", "五", "六", "日" };
            int[] dayValues = new int[] { 1, 2, 3, 4, 5, 6, 0 };
            _chkDays = new DayPillButton[7];
            Font dayFont = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Bold);
            for (int i = 0; i < 7; i++)
            {
                DayPillButton dp = new DayPillButton();
                dp.Text = dayLabels[i];
                dp.Tag = dayValues[i];
                dp.Font = dayFont;
                dp.CornerRadius = S(6);
                dp.CheckedChanged += OnModeSettingChanged;
                _panelModeBody.Controls.Add(dp);
                _chkDays[i] = dp;
            }

            Action layoutDays = delegate
            {
                int left = S(10);
                int avail = Math.Max(S(240), _panelModeBody.Width - left * 2);
                int gap = S(7);
                int w = (avail - gap * 6) / 7;
                int y = S(89);
                int h = S(26);
                for (int i = 0; i < 7; i++)
                {
                    int x = left + i * (w + gap);
                    int cw = (i == 6) ? (avail - i * (w + gap)) : w;
                    _chkDays[i].Location = new Point(x, y);
                    _chkDays[i].Size = new Size(cw, h);
                }
            };
            layoutDays();
            _panelModeBody.Resize += delegate { layoutDays(); };

            Panel div2 = new Panel();
            div2.BackColor = Color.FromArgb(238, 240, 244);
            div2.Location = new Point(S(10), S(121));
            div2.Size = new Size(S(428), Math.Max(1, S(1)));
            div2.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _panelModeBody.Controls.Add(div2);

            _chkAutoStart = AddToggleSettingRow(_panelModeBody, "开机自启动", S(129), OnAutoStartCheckedChanged);
            _chkReconnectPopup = AddToggleSettingRow(_panelModeBody, "重连成功弹窗", S(157), OnReconnectPopupCheckChanged);
            _chkShowSessionBanner = AddToggleSettingRow(_panelModeBody, "显示在线时长横幅", S(185), OnShowSessionBannerCheckChanged);

            // Action Buttons
            _btnToggleGuard = new RoundedButton();
            _btnToggleGuard.Text = "开启守护";
            _btnToggleGuard.Font = new Font("Microsoft YaHei UI", 10.2F, FontStyle.Bold);
            _btnToggleGuard.Location = new Point(S(18), S(508));
            _btnToggleGuard.Size = new Size(S(338), S(42));
            _btnToggleGuard.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _btnToggleGuard.CornerRadius = S(9);
            _btnToggleGuard.FillColor = BrandRed;
            _btnToggleGuard.HoverColor = BrandRedHover;
            _btnToggleGuard.PressColor = BrandRedHover;
            _btnToggleGuard.ForeColor = Color.White;
            _btnToggleGuard.Click += OnToggleGuardClick;
            _contentHost.Controls.Add(_btnToggleGuard);

            _btnCheckNow = new RoundedButton();
            _btnCheckNow.Text = "立即检测";
            _btnCheckNow.Font = new Font("Microsoft YaHei UI", 9.4F, FontStyle.Regular);
            _btnCheckNow.Location = new Point(S(366), S(508));
            _btnCheckNow.Size = new Size(S(116), S(42));
            _btnCheckNow.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnCheckNow.CornerRadius = S(9);
            _btnCheckNow.FillColor = Color.White;
            _btnCheckNow.HoverColor = Color.FromArgb(247, 248, 250);
            _btnCheckNow.PressColor = Color.FromArgb(238, 240, 244);
            _btnCheckNow.BorderColor = InputBorder;
            _btnCheckNow.BorderWidth = 1f;
            _btnCheckNow.ForeColor = Color.FromArgb(46, 52, 60);
            _btnCheckNow.Click += delegate
            {
                SaveUiToConfig(false);
                TriggerCheckAsync(true, false);
            };
            _contentHost.Controls.Add(_btnCheckNow);

            // Log Card
            _cardLog = CreateCard(S(18), S(562), S(464), S(108));
            _cardLog.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _contentHost.Controls.Add(_cardLog);

            Label lblLogTitle = new Label();
            lblLogTitle.Text = "运行日志";
            lblLogTitle.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Bold);
            lblLogTitle.ForeColor = Color.FromArgb(107, 114, 128);
            lblLogTitle.Location = new Point(S(14), S(10));
            lblLogTitle.AutoSize = true;
            _cardLog.Controls.Add(lblLogTitle);

            RoundedButton btnClearLog = new RoundedButton();
            btnClearLog.Text = "清空";
            btnClearLog.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular);
            btnClearLog.Location = new Point(S(410), S(7));
            btnClearLog.Size = new Size(S(42), S(22));
            btnClearLog.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnClearLog.CornerRadius = S(5);
            btnClearLog.FillColor = Color.White;
            btnClearLog.HoverColor = Color.FromArgb(243, 244, 246);
            btnClearLog.PressColor = Color.FromArgb(232, 235, 240);
            btnClearLog.ForeColor = Color.FromArgb(140, 148, 158);
            btnClearLog.Click += delegate
            {
                if (_txtLog != null && !_txtLog.IsDisposed) _txtLog.Clear();
            };
            _cardLog.Controls.Add(btnClearLog);

            _txtLog = new TextBox();
            _txtLog.Multiline = true;
            _txtLog.ReadOnly = true;
            _txtLog.ScrollBars = ScrollBars.Vertical;
            _txtLog.BackColor = Color.White;
            _txtLog.ForeColor = Color.FromArgb(75, 85, 99);
            _txtLog.BorderStyle = BorderStyle.None;
            _txtLog.Font = new Font("Microsoft YaHei UI", 8.4F);
            _txtLog.Location = new Point(S(14), S(32));
            _txtLog.Size = new Size(S(436), S(66));
            _txtLog.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _cardLog.Controls.Add(_txtLog);

            Rectangle workArea = Screen.PrimaryScreen.WorkingArea;
            int maxClientH = workArea.Height - S(64);
            if (maxClientH >= S(520) && ClientSize.Height > maxClientH)
            {
                ClientSize = new Size(ClientSize.Width, maxClientH);
            }

            // System Tray Icon & Context Menu（仅保留打开主界面与退出）
            ContextMenuStrip trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add("打开主界面", null, delegate { RestoreFromTray(); });
            trayMenu.Items.Add("退出", null, delegate { ExitApplication(); });

            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = appIcon != null ? appIcon : SystemIcons.Application;
            _trayIcon.Text = "校园网登录工具";
            _trayIcon.ContextMenuStrip = trayMenu;
            _trayIcon.Visible = true;
            _trayIcon.DoubleClick += delegate { RestoreFromTray(); };
            _trayIcon.BalloonTipClicked += delegate
            {
                if (_lastTrayTipWasUpdate && _pendingUpdate != null && _pendingUpdate.HasUpdate)
                {
                    _lastTrayTipWasUpdate = false;
                    RestoreFromTray();
                    OpenPendingUpdateDialog();
                }
            };
        }

        private ToggleSwitch AddToggleSettingRow(Panel parent, string labelText, int y, EventHandler onChanged)
        {
            Label lbl = new Label();
            lbl.Text = labelText;
            lbl.Font = new Font("Microsoft YaHei UI", 9.0F, FontStyle.Regular);
            lbl.ForeColor = Color.FromArgb(55, 65, 81);
            lbl.BackColor = Color.White;
            lbl.Location = new Point(S(10), y);
            lbl.Size = new Size(S(220), S(24));
            lbl.TextAlign = ContentAlignment.MiddleLeft;
            lbl.Cursor = Cursors.Hand;
            parent.Controls.Add(lbl);

            ToggleSwitch sw = new ToggleSwitch();
            sw.Location = new Point(S(402), y + S(2));
            sw.Size = new Size(S(36), S(20));
            sw.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            if (onChanged != null) sw.CheckedChanged += onChanged;
            parent.Controls.Add(sw);

            lbl.Click += delegate { sw.Checked = !sw.Checked; };
            return sw;
        }

        private RoundedPanel CreateCard(int x, int y, int w, int h)
        {
            RoundedPanel p = new RoundedPanel();
            p.Location = new Point(x, y);
            p.Size = new Size(w, h);
            p.CornerRadius = S(10);
            p.FillColor = Color.White;
            p.BorderColor = BorderColor;
            p.BorderWidth = 1f;
            return p;
        }

        protected override void SetVisibleCore(bool value)
        {
            if (_startMinimized && !IsHandleCreated)
            {
                CreateHandle();
                value = false;
            }
            base.SetVisibleCore(value);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_exiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HideToTray();
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized)
            {
                HideToTray();
            }
        }

        private void HideToTray()
        {
            Hide();
            if (!_hasShownTrayTip)
            {
                _hasShownTrayTip = true;
                ShowTrayTip("校园网登录工具", "程序已最小化到右下角系统托盘默默运行，右键图标可打开界面或彻底退出。", ToolTipIcon.Info);
            }
        }

        private void RestoreFromTray()
        {
            Show();
            WindowState = FormWindowState.Normal;
            if (IsSessionBannerEnabled())
            {
                UpdateSessionBannerText();
            }
            Activate();
            BringToFront();
        }

        private void ExitApplication()
        {
            _exiting = true;
            try { SystemEvents.PowerModeChanged -= OnPowerModeChanged; } catch { }
            try { NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged; } catch { }
            try { _showEvent.Set(); } catch { }
            if (_tickTimer != null) _tickTimer.Stop();
            if (_sessionUiTimer != null)
            {
                _sessionUiTimer.Stop();
                _sessionUiTimer.Dispose();
                _sessionUiTimer = null;
            }
            if (_quickCheckTimer != null)
            {
                _quickCheckTimer.Stop();
                _quickCheckTimer.Dispose();
                _quickCheckTimer = null;
            }
            if (_conflictAlertForm != null && !_conflictAlertForm.IsDisposed)
            {
                try { _conflictAlertForm.Close(); } catch { }
            }
            if (_reconnectNoticeForm != null && !_reconnectNoticeForm.IsDisposed)
            {
                try
                {
                    _reconnectNoticeForm.StopFlashingArtifacts();
                    _reconnectNoticeForm.Dispose();
                }
                catch { }
            }
            if (_toolTip != null) _toolTip.Dispose();
            if (_fontToggleNormal != null) _fontToggleNormal.Dispose();
            if (_fontToggleBold != null) _fontToggleBold.Dispose();
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
            Application.Exit();
        }

        private void StartShowEventListener()
        {
            _showListenerThread = new Thread(delegate()
            {
                while (!_exiting)
                {
                    try
                    {
                        _showEvent.WaitOne();
                        if (_exiting) break;
                        if (IsHandleCreated)
                        {
                            BeginInvoke(new Action(RestoreFromTray));
                        }
                    }
                    catch
                    {
                        break;
                    }
                }
            });
            _showListenerThread.IsBackground = true;
            _showListenerThread.Start();
        }

        private void ApplyConfigToUi()
        {
            _txtUser.Text = _cfg.Username ?? "";
            _txtPass.Text = ConfigStore.DecryptPassword(_cfg.PasswordEncrypted);
            SelectDeviceType(_cfg.DeviceType, false);
            _chkAutoRecover.Checked = _cfg.AutoRecoverOnDrop;

            if (_cfg.CheckIntervalSeconds <= 30) _cboInterval.SelectedIndex = 0;
            else if (_cfg.CheckIntervalSeconds <= 60) _cboInterval.SelectedIndex = 1;
            else if (_cfg.CheckIntervalSeconds <= 120) _cboInterval.SelectedIndex = 2;
            else _cboInterval.SelectedIndex = 3;

            _chkScheduled.Checked = _cfg.ScheduledRefreshEnabled;
            HashSet<int> selectedDays = new HashSet<int>(_cfg.ScheduleDays ?? new int[] { 0 });
            for (int i = 0; i < _chkDays.Length; i++)
            {
                int dayVal = (int)_chkDays[i].Tag;
                _chkDays[i].Checked = selectedDays.Contains(dayVal);
            }

            _dtpTime.Value = new DateTime(2026, 1, 1, _cfg.ScheduleHour, _cfg.ScheduleMinute, 0);

            _chkAutoStart.CheckedChanged -= OnAutoStartCheckedChanged;
            _chkAutoStart.Checked = _cfg.StartWithWindows;
            _chkAutoStart.CheckedChanged += OnAutoStartCheckedChanged;

            SyncPreferenceCheckboxes();
            UpdateScheduleControlsEnabled();
            UpdateGuardModeSummary();
        }

        private bool IsSessionBannerEnabled()
        {
            return !_cfg.ShowSessionBanner.HasValue || _cfg.ShowSessionBanner.Value;
        }

        private void SyncPreferenceCheckboxes()
        {
            _suppressPrefCheckEvents = true;
            try
            {
                if (_chkReconnectPopup != null)
                {
                    _chkReconnectPopup.Checked = IsReconnectPopupEnabled();
                }
                if (_chkShowSessionBanner != null)
                {
                    _chkShowSessionBanner.Checked = IsSessionBannerEnabled();
                }
            }
            finally
            {
                _suppressPrefCheckEvents = false;
            }
        }

        private void OnReconnectPopupCheckChanged(object sender, EventArgs e)
        {
            if (!_uiReady || _suppressPrefCheckEvents || _chkReconnectPopup == null) return;
            bool showPopup = _chkReconnectPopup.Checked;
            _cfg.ShowReconnectPopup = showPopup;
            ConfigStore.Save(_cfg);
            if (_reconnectNoticeForm != null && !_reconnectNoticeForm.IsDisposed)
            {
                _reconnectNoticeForm.SyncPopupSetting(showPopup);
            }
            AppendLog(showPopup ? "已开启重连成功弹窗提醒。" : "已关闭重连成功弹窗提醒。");
        }

        private void OnShowSessionBannerCheckChanged(object sender, EventArgs e)
        {
            if (!_uiReady || _suppressPrefCheckEvents || _chkShowSessionBanner == null) return;
            SetSessionBannerVisible(_chkShowSessionBanner.Checked);
        }

        private void SetSessionBannerVisible(bool visible)
        {
            _cfg.ShowSessionBanner = visible;
            ConfigStore.Save(_cfg);
            SyncPreferenceCheckboxes();
            if (visible)
            {
                UpdateSessionBannerText();
            }
            RelayoutMainContent(true);
            AppendLog(visible ? "已显示在线时长横幅。" : "已隐藏在线时长横幅（可在「守护设置」重新开启）。");
        }

        private void SetGuardSettingsExpanded(bool expanded, bool adjustWindowHeight)
        {
            _guardSettingsExpanded = expanded;
            if (_divModeHeader != null) _divModeHeader.Visible = expanded;
            if (_panelModeBody != null) _panelModeBody.Visible = expanded;
            if (_lblModeChevron != null) _lblModeChevron.Text = expanded ? "收起 ▴" : "展开 ▾";
            if (_lblModeSummary != null) _lblModeSummary.Visible = !expanded;
            UpdateGuardModeSummary();
            RelayoutMainContent(adjustWindowHeight);
        }

        private void UpdateGuardModeSummary()
        {
            if (_lblModeSummary == null) return;
            List<string> parts = new List<string>();
            if (_chkAutoRecover != null && _chkAutoRecover.Checked)
            {
                int sec = GetSelectedIntervalSeconds();
                string iv = (sec >= 120 && sec % 60 == 0) ? ((sec / 60) + " 分钟") : (sec + " 秒");
                parts.Add("断网重登 " + iv);
            }
            if (_chkScheduled != null && _chkScheduled.Checked && _dtpTime != null)
            {
                parts.Add("定时 " + _dtpTime.Value.ToString("HH:mm"));
            }
            if (_chkAutoStart != null && _chkAutoStart.Checked)
            {
                parts.Add("开机自启");
            }
            _lblModeSummary.Text = parts.Count > 0 ? string.Join(" · ", parts.ToArray()) : "未启用守护项";
        }

        private void RelayoutMainContent(bool adjustWindowHeight)
        {
            if (_contentHost == null || _headerPanel == null || _cardCred == null || _cardMode == null || _cardLog == null) return;

            SuspendLayout();
            _contentHost.SuspendLayout();
            try
            {
                int topBannerH = (_updateBanner != null && _updateBanner.Visible) ? _updateBanner.Height : 0;
                if (_updateBanner != null && _updateBanner.Visible)
                {
                    _updateBanner.Width = ClientSize.Width;
                }

                int y = _headerPanel.Height;
                bool showSession = IsSessionBannerEnabled();
                if (_sessionBanner != null)
                {
                    _sessionBanner.Visible = showSession;
                    if (showSession)
                    {
                        _sessionBanner.Location = new Point(0, y);
                        _sessionBanner.Width = _contentHost.Width;
                        y += _sessionBanner.Height;
                    }
                }

                y += S(12);
                _cardCred.Top = y;
                y += _cardCred.Height + S(12);

                int modeH = _guardSettingsExpanded ? S(258) : S(40);
                _cardMode.Top = y;
                _cardMode.Height = modeH;
                y += modeH + S(12);

                _btnToggleGuard.Top = y;
                _btnCheckNow.Top = y;
                y += _btnToggleGuard.Height + S(12);

                int logTop = y;
                int idealLogH = S(108);
                int bottomPad = S(14);
                int minLogH = S(74);

                int frameChromeH = Height - ClientSize.Height;
                if (frameChromeH < S(24)) frameChromeH = S(39);

                int minClientH = topBannerH + logTop + minLogH + bottomPad;
                int targetClientH = topBannerH + logTop + idealLogH + bottomPad;

                Rectangle workArea = Screen.PrimaryScreen.WorkingArea;
                int maxClientH = workArea.Height - S(64);
                if (maxClientH >= S(420))
                {
                    if (targetClientH > maxClientH) targetClientH = maxClientH;
                    if (minClientH > maxClientH) minClientH = maxClientH;
                }

                _cardLog.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
                MinimumSize = new Size(S(476), Math.Max(S(380), minClientH + frameChromeH));

                if (adjustWindowHeight)
                {
                    ClientSize = new Size(ClientSize.Width, targetClientH);
                }
                else if (ClientSize.Height < minClientH)
                {
                    ClientSize = new Size(ClientSize.Width, minClientH);
                }

                _contentHost.Location = new Point(0, topBannerH);
                _contentHost.Size = new Size(ClientSize.Width, Math.Max(S(200), ClientSize.Height - topBannerH));

                _cardLog.Top = logTop;
                _cardLog.Height = Math.Max(minLogH, _contentHost.Height - logTop - bottomPad);
                _cardLog.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            }
            finally
            {
                _contentHost.ResumeLayout(true);
                ResumeLayout(true);
            }
        }

        private void UpdateSessionBannerText()
        {
            if (_sessionBanner == null || _lblSessionDuration == null || _lblSessionNext == null) return;

            Color bg = _isCurrentlyOnline ? Color.FromArgb(244, 250, 246) : Color.FromArgb(248, 249, 251);
            if (_sessionBanner.BackColor != bg)
            {
                _sessionBanner.BackColor = bg;
                _lblSessionDuration.BackColor = bg;
                _lblSessionNext.BackColor = bg;
                if (_btnCloseSessionBanner != null)
                {
                    _btnCloseSessionBanner.FillColor = bg;
                    _btnCloseSessionBanner.Invalidate();
                }
                _sessionBanner.Invalidate(true);
            }

            if (_isCurrentlyOnline && _sessionStartUtc != DateTime.MinValue)
            {
                TimeSpan dur = DateTime.UtcNow - _sessionStartUtc;
                _lblSessionDuration.Text = "本次登录持续：" + ScheduleHelper.FormatDuration(dur);
                _lblSessionDuration.ForeColor = Color.FromArgb(24, 28, 34);
                if (_toolTip != null)
                {
                    string srcLabel = _sessionFromGateway ? "网关实时同步 · 登录于 " : "自登录/启动起计时 · 起始于 ";
                    _toolTip.SetToolTip(_lblSessionDuration, srcLabel + _sessionStartUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"));
                }
            }
            else if (_hasStatusCheckedOnce)
            {
                _lblSessionDuration.Text = "本次登录持续：当前未在线";
                _lblSessionDuration.ForeColor = Color.FromArgb(107, 114, 128);
                if (_toolTip != null) _toolTip.SetToolTip(_lblSessionDuration, "");
            }
            else
            {
                _lblSessionDuration.Text = "本次登录持续：正在同步...";
                _lblSessionDuration.ForeColor = Color.FromArgb(107, 114, 128);
            }

            _lblSessionNext.Text = "预计下次重登：" + ScheduleHelper.ComputeBannerNextReconnectText(_cfg, DateTime.Now, _lastDropCheckUtc);
        }

        private void SyncSessionOnOnline(PortalStatus st)
        {
            _isCurrentlyOnline = true;
            _hasStatusCheckedOnce = true;

            if (st != null && st.ActiveSessionSeconds > 0)
            {
                DateTime gwStart = DateTime.UtcNow.AddSeconds(-st.ActiveSessionSeconds);
                if (_sessionStartUtc == DateTime.MinValue || Math.Abs((gwStart - _sessionStartUtc).TotalSeconds) > 5)
                {
                    _sessionStartUtc = gwStart;
                }
                _sessionFromGateway = true;
            }
            else if (_sessionStartUtc == DateTime.MinValue)
            {
                if (_cfg.LastLoginUtcTicks > 0)
                {
                    try
                    {
                        DateTime persisted = new DateTime(_cfg.LastLoginUtcTicks, DateTimeKind.Utc);
                        if (persisted <= DateTime.UtcNow && (DateTime.UtcNow - persisted).TotalDays < 30)
                        {
                            _sessionStartUtc = persisted;
                        }
                        else
                        {
                            _sessionStartUtc = _appStartUtc;
                        }
                    }
                    catch
                    {
                        _sessionStartUtc = _appStartUtc;
                    }
                }
                else
                {
                    _sessionStartUtc = _appStartUtc;
                }
                _sessionFromGateway = false;
            }

            UpdateSessionBannerText();
        }

        private void MarkSessionOffline()
        {
            _isCurrentlyOnline = false;
            _hasStatusCheckedOnce = true;
            _sessionStartUtc = DateTime.MinValue;
            _sessionFromGateway = false;
            UpdateSessionBannerText();
        }

        private bool IsReconnectPopupEnabled()
        {
            return !_cfg.ShowReconnectPopup.HasValue || _cfg.ShowReconnectPopup.Value;
        }

        private void OnReconnectPopupQuietChanged(bool quiet)
        {
            bool showPopup = !quiet;
            _cfg.ShowReconnectPopup = showPopup;
            ConfigStore.Save(_cfg);
            SyncPreferenceCheckboxes();
            AppendLog(showPopup ? "已开启重连成功弹窗提醒。" : "已关闭重连成功弹窗提醒（可在「守护设置」重新开启）。");
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e != null && e.Mode == PowerModes.Resume)
            {
                ScheduleQuickReconnect("系统从休眠唤醒");
            }
        }

        private void OnNetworkAddressChanged(object sender, EventArgs e)
        {
            ScheduleQuickReconnect("网络状态变化");
        }

        private void ScheduleQuickReconnect(string reason)
        {
            if (_exiting) return;
            SafeUi(delegate
            {
                if (_exiting || !_cfg.GuardEnabled || !_cfg.AutoRecoverOnDrop || _quickCheckTimer == null) return;
                if (string.IsNullOrEmpty(_quickCheckReason) ||
                    string.Equals(reason, "系统从休眠唤醒", StringComparison.Ordinal))
                {
                    _quickCheckReason = reason;
                }
                _quickCheckTimer.Stop();
                _quickCheckTimer.Start();
            });
        }

        private void OnQuickCheckTimerTick(object sender, EventArgs e)
        {
            if (_quickCheckTimer != null) _quickCheckTimer.Stop();
            string reason = _quickCheckReason;
            _quickCheckReason = "";
            if (_exiting || !_cfg.GuardEnabled || !_cfg.AutoRecoverOnDrop || _isBusy) return;
            _backoffUntilTick = 0;
            TriggerCheckAsync(true, true, reason);
        }

        private void UpdateScheduleControlsEnabled()
        {
            bool en = _chkScheduled.Checked;
            for (int i = 0; i < _chkDays.Length; i++)
            {
                _chkDays[i].Enabled = en;
            }
            _dtpTime.Enabled = en;
        }

        private int GetSelectedIntervalSeconds()
        {
            switch (_cboInterval.SelectedIndex)
            {
                case 0: return 30;
                case 1: return 60;
                case 2: return 120;
                default: return 300;
            }
        }

        private void SelectDeviceType(string deviceType, bool userInitiated)
        {
            string normalized = DeviceProfile.NormalizeId(deviceType);
            bool changed = !string.Equals(_selectedDeviceType, normalized, StringComparison.OrdinalIgnoreCase);

            if (userInitiated && _uiReady)
            {
                if (!changed) return;

                if (_isBusy)
                {
                    MessageBox.Show(
                        this,
                        "当前正在执行网络检测或认证，请稍后再切换设备类型。",
                        "提示",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }

                DeviceProfile targetProf = DeviceProfile.FromId(normalized);
                bool hasCred = !string.IsNullOrEmpty(_txtUser.Text.Trim()) && !string.IsNullOrEmpty(_txtPass.Text);
                string heading = hasCred
                    ? string.Format("切换为「{0}」并重新登录？", targetProf.ShortName)
                    : string.Format("确定切换为「{0}」？", targetProf.ShortName);
                string detail = hasCred ? "网络可能会短暂断开数秒。" : "后续登录将使用该设备类型。";

                if (!ShowConfirm("确认切换", heading, detail, "确认切换"))
                {
                    return;
                }

                _selectedDeviceType = normalized;
                _kickTracker.Reset();
                UpdateDeviceTypeVisual();
                SaveUiToConfig(false);

                AppendLog(string.Format("已切换设备类型为 {0}。", targetProf.ShortName));

                if (hasCred)
                {
                    TriggerRefreshNowAsync("切换" + targetProf.ShortName);
                }
                return;
            }

            _selectedDeviceType = normalized;
            UpdateDeviceTypeVisual();
        }

        private void UpdateDeviceTypeVisual()
        {
            DeviceProfile prof = DeviceProfile.FromId(_selectedDeviceType);
            bool isPc = string.Equals(prof.Id, DeviceProfile.PcId, StringComparison.OrdinalIgnoreCase);

            StyleSegmentButton(_btnUaPc, isPc, "PC 端");
            StyleSegmentButton(_btnUaMobile, !isPc, "移动端");
        }

        private void StyleSegmentButton(RoundedButton btn, bool selected, string label)
        {
            if (btn == null) return;
            btn.Text = label;
            if (selected)
            {
                btn.FillColor = Color.White;
                btn.HoverColor = Color.White;
                btn.PressColor = Color.FromArgb(250, 250, 252);
                btn.BorderColor = Color.FromArgb(226, 230, 236);
                btn.BorderWidth = 1f;
                btn.ForeColor = BrandRed;
                btn.Font = _fontToggleBold;
                btn.ShowDot = true;
                btn.DotColor = BrandRed;
            }
            else
            {
                btn.FillColor = Color.Transparent;
                btn.HoverColor = Color.FromArgb(232, 235, 240);
                btn.PressColor = Color.FromArgb(224, 228, 234);
                btn.BorderColor = Color.Transparent;
                btn.BorderWidth = 0f;
                btn.ForeColor = Color.FromArgb(95, 104, 116);
                btn.Font = _fontToggleNormal;
                btn.ShowDot = false;
            }
            btn.Invalidate();
        }

        private bool SaveUiToConfig(bool requireCredentials)
        {
            return SaveUiToConfig(requireCredentials, requireCredentials);
        }

        private bool SaveUiToConfig(bool requireCredentials, bool requireGuardMode)
        {
            string user = _txtUser.Text.Trim();
            string pass = _txtPass.Text;

            if (requireCredentials && (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(pass)))
            {
                MessageBox.Show("请先输入学号和密码。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }

            if (requireGuardMode && !_chkAutoRecover.Checked && !_chkScheduled.Checked)
            {
                MessageBox.Show("请至少勾选一种模式（断网自动重登 或 定时主动刷新）。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }

            List<int> days = new List<int>();
            for (int i = 0; i < _chkDays.Length; i++)
            {
                if (_chkDays[i].Checked)
                {
                    days.Add((int)_chkDays[i].Tag);
                }
            }
            if (requireGuardMode && _chkScheduled.Checked && days.Count == 0)
            {
                MessageBox.Show("定时刷新已开启，请至少勾选一个星期几。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }

            _cfg.Username = user;
            _cfg.PasswordEncrypted = ConfigStore.EncryptPassword(pass);
            _cfg.DeviceType = DeviceProfile.NormalizeId(_selectedDeviceType);
            _cfg.AutoRecoverOnDrop = _chkAutoRecover.Checked;
            _cfg.CheckIntervalSeconds = GetSelectedIntervalSeconds();
            _cfg.ScheduledRefreshEnabled = _chkScheduled.Checked;
            _cfg.ScheduleDays = days.ToArray();
            _cfg.ScheduleHour = _dtpTime.Value.Hour;
            _cfg.ScheduleMinute = _dtpTime.Value.Minute;
            _cfg.StartWithWindows = _chkAutoStart.Checked;

            ConfigStore.Save(_cfg);
            return true;
        }

        private void OnModeSettingChanged(object sender, EventArgs e)
        {
            if (!_uiReady) return;
            SaveUiToConfig(false);
            UpdateGuardModeSummary();
            UpdateSessionBannerText();
        }

        private void OnAutoStartCheckedChanged(object sender, EventArgs e)
        {
            try
            {
                ConfigStore.SetAutoStart(_chkAutoStart.Checked);
                _cfg.StartWithWindows = _chkAutoStart.Checked;
                ConfigStore.Save(_cfg);
                UpdateGuardModeSummary();
                AppendLog(_chkAutoStart.Checked ? "已开启开机自启动（静默托盘启动）。" : "已取消开机自启动。");
            }
            catch (Exception ex)
            {
                MessageBox.Show("设置开机自启动失败: " + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OnToggleGuardClick(object sender, EventArgs e)
        {
            if (_cfg.GuardEnabled)
            {
                _cfg.GuardEnabled = false;
                _kickTracker.Reset();
                ConfigStore.Save(_cfg);
                UpdateGuardButtonVisual();
                SetStatus("守护已暂停", "", IdleGray);
                UpdateSessionBannerText();
                AppendLog("已暂停守护。");
            }
            else
            {
                if (_isBusy)
                {
                    MessageBox.Show(this, "当前正在执行检测或登录，请稍候。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                if (!SaveUiToConfig(true)) return;

                string chosenDevice = null;
                using (StartGuardConfirmDialog dlg = new StartGuardConfirmDialog(_dpiScale, Icon, _selectedDeviceType))
                {
                    DialogResult dr = Visible ? dlg.ShowDialog(this) : dlg.ShowDialog();
                    if (dr != DialogResult.OK || string.IsNullOrEmpty(dlg.SelectedDeviceType))
                    {
                        return;
                    }
                    chosenDevice = dlg.SelectedDeviceType;
                }

                _selectedDeviceType = chosenDevice;
                UpdateDeviceTypeVisual();
                _consecutiveCredErrors = 0;
                _consecutiveNetErrors = 0;
                _backoffUntilTick = 0;
                _kickTracker.Reset();
                _cfg.GuardEnabled = true;
                _cfg.HasStartedGuardOnce = true;
                SaveUiToConfig(false);
                UpdateGuardButtonVisual();
                SetGuardSettingsExpanded(false, true);
                UpdateSessionBannerText();

                DeviceProfile prof = DeviceProfile.FromId(_cfg.DeviceType);
                AppendLog(string.Format("已开启守护（{0}），正在刷新登录...", prof.ShortName));
                TriggerRefreshNowAsync("开启守护(" + prof.ShortName + ")");
            }
        }

        private void UpdateGuardButtonVisual()
        {
            if (_cfg.GuardEnabled)
            {
                _btnToggleGuard.Text = "停止守护";
                _btnToggleGuard.FillColor = OkGreen;
                _btnToggleGuard.HoverColor = OkGreenHover;
                _btnToggleGuard.PressColor = OkGreenHover;
            }
            else
            {
                _btnToggleGuard.Text = "开启守护";
                _btnToggleGuard.FillColor = BrandRed;
                _btnToggleGuard.HoverColor = BrandRedHover;
                _btnToggleGuard.PressColor = BrandRedHover;
            }
            _btnToggleGuard.Invalidate();
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            if (!_isCheckingUpdate && DateTime.UtcNow >= _nextAutoUpdateCheckUtc)
            {
                _nextAutoUpdateCheckUtc = DateTime.UtcNow.AddHours(4);
                TriggerUpdateCheckAsync(true);
            }

            if (!_cfg.GuardEnabled || _isBusy) return;

            DateTime nowLocal = DateTime.Now;

            // 1. 检查闹钟式定时刷新
            if (_cfg.ScheduledRefreshEnabled && _cfg.ScheduleDays != null && _cfg.ScheduleDays.Length > 0)
            {
                int dow = (int)nowLocal.DayOfWeek;
                bool matchDay = false;
                for (int i = 0; i < _cfg.ScheduleDays.Length; i++)
                {
                    if (_cfg.ScheduleDays[i] == dow)
                    {
                        matchDay = true;
                        break;
                    }
                }

                if (matchDay && nowLocal.Hour == _cfg.ScheduleHour && nowLocal.Minute == _cfg.ScheduleMinute)
                {
                    string key = nowLocal.ToString("yyyy-MM-dd HH:mm");
                    if (_lastScheduleMinuteKey != key)
                    {
                        _lastScheduleMinuteKey = key;
                        TriggerRefreshNowAsync("定时刷新闹钟");
                        return;
                    }
                }
            }

            // 2. 检查断网自动恢复周期
            if (_cfg.AutoRecoverOnDrop)
            {
                if (_backoffUntilTick != 0 && Environment.TickCount < _backoffUntilTick)
                {
                    return;
                }
                double elapsed = (DateTime.UtcNow - _lastDropCheckUtc).TotalSeconds;
                if (elapsed >= _cfg.CheckIntervalSeconds)
                {
                    TriggerCheckAsync(true, true);
                }
            }
        }

        private void TriggerCheckAsync(bool loginIfOffline, bool silentWhenOnline)
        {
            TriggerCheckAsync(loginIfOffline, silentWhenOnline, null);
        }

        private void TriggerCheckAsync(bool loginIfOffline, bool silentWhenOnline, string triggerReason)
        {
            if (_isBusy) return;
            _isBusy = true;
            _lastDropCheckUtc = DateTime.UtcNow;

            string user = _cfg.Username;
            string pass = ConfigStore.DecryptPassword(_cfg.PasswordEncrypted);
            DeviceProfile profile = DeviceProfile.FromId(_cfg.DeviceType);

            if (!silentWhenOnline)
            {
                SetStatus("正在检测网络...", "", WarnAmber);
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    PortalStatus st = _client.CheckStatus(loginIfOffline);
                    if (!st.PortalReachable)
                    {
                        _consecutiveNetErrors++;
                        SafeUi(delegate
                        {
                            SetStatus("网关暂不可达", st.ErrorMessage ?? "", WarnAmber);
                            if (!silentWhenOnline || _consecutiveNetErrors == 1)
                            {
                                AppendLog("检测提示: " + (st.ErrorMessage ?? "认证网关不可达"));
                            }
                        });
                        return;
                    }

                    bool recoveredFromNetErr = (_consecutiveNetErrors > 0);
                    _consecutiveNetErrors = 0;

                    if (st.IsOnline)
                    {
                        _consecutiveCredErrors = 0;
                        _kickTracker.OnOnlineObserved(DateTime.UtcNow, _cfg.CheckIntervalSeconds);
                        string ipInfo = string.IsNullOrEmpty(st.ClientIp)
                            ? profile.ShortName
                            : ("IP: " + st.ClientIp + " · " + profile.ShortName);
                        SafeUi(delegate
                        {
                            SyncSessionOnOnline(st);
                            SetStatus(_cfg.GuardEnabled ? "在线 · 守护中" : "校园网在线", ipInfo, OkGreen);
                            if (!silentWhenOnline)
                            {
                                AppendLog("检测结果: 校园网在线 (" + ipInfo + ")，无需重登。");
                            }
                            else if (recoveredFromNetErr)
                            {
                                AppendLog("与认证网关通信已恢复，当前在线 (" + ipInfo + ")。");
                            }
                        });
                        return;
                    }

                    // 离线状态
                    if (!loginIfOffline || string.IsNullOrEmpty(user) || string.IsNullOrEmpty(pass))
                    {
                        SafeUi(delegate
                        {
                            MarkSessionOffline();
                            if (!silentWhenOnline)
                            {
                                SetStatus("当前未登录校园网", "请先保存账号密码并开启守护", WarnAmber);
                                AppendLog("检测到校园网已掉线（未配置账号密码或未开启自动登录）。");
                            }
                        });
                        return;
                    }

                    // 检测是否刚登录成功不久即被挤下线（防多设备同端抢占熔断）
                    if (_cfg.GuardEnabled)
                    {
                        RapidKickEvaluation kickEv = _kickTracker.EvaluateOfflineDuringGuard(DateTime.UtcNow, _cfg.CheckIntervalSeconds);
                        if (kickEv.IsRapidKick)
                        {
                            if (kickEv.ShouldFuse)
                            {
                                _cfg.GuardEnabled = false;
                                ConfigStore.Save(_cfg);
                                SafeUi(delegate
                                {
                                    UpdateGuardButtonVisual();
                                    SetStatus("疑似设备冲突，已熔断停止守护", "连续 5 次短时掉线，建议切换设备类型", BrandRed);
                                    AppendLog(string.Format(
                                        "防冲突熔断触发（第 {0}/{1} 次，距上次登录约 {2} 秒）：疑似同账号设备抢占，已完全停止自动登录。",
                                        kickEv.Count, kickEv.MaxCount, kickEv.ElapsedSeconds));
                                    ShowTrayTip(
                                        "已触发防冲突熔断",
                                        string.Format("连续 {0} 次短时被挤下线，已自动停止守护，建议切换设备类型 (UA)。", kickEv.MaxCount),
                                        ToolTipIcon.Error);
                                    ShowConflictAlert(kickEv, profile);
                                });
                                return;
                            }

                            SafeUi(delegate
                            {
                                AppendLog(string.Format(
                                    "警告：疑似设备冲突（第 {0}/{1} 次，距上次登录约 {2} 秒被挤下线），再发生 {3} 次将熔断并停止自动登录。",
                                    kickEv.Count, kickEv.MaxCount, kickEv.ElapsedSeconds, kickEv.Remaining));
                                ShowTrayTip(
                                    string.Format("疑似设备冲突（第 {0}/{1} 次）", kickEv.Count, kickEv.MaxCount),
                                    string.Format("刚登录约 {0} 秒即被挤下线，还剩 {1} 次将停止自动登录，建议切换为另一设备类型。", kickEv.ElapsedSeconds, kickEv.Remaining),
                                    ToolTipIcon.Warning);
                                ShowConflictAlert(kickEv, profile);
                            });
                        }
                    }

                    string reconnectScene = string.IsNullOrEmpty(triggerReason) ? "断网自动恢复" : (triggerReason + "重连");
                    SafeUi(delegate
                    {
                        MarkSessionOffline();
                        SetStatus("检测到断网，正在重登...", st.ClientIp + " · " + profile.ShortName, WarnAmber);
                        string prefix = string.IsNullOrEmpty(triggerReason) ? "检测到校园网掉线" : (triggerReason + "后检测到校园网掉线");
                        AppendLog(prefix + "，正在以 [" + profile.ShortName + "] 标识自动重新登录...");
                    });

                    AuthResult ar = _client.Login(user, pass, st, profile);
                    HandleAuthResult(ar, reconnectScene, profile);
                }
                catch (Exception ex)
                {
                    SafeUi(delegate
                    {
                        SetStatus("检测异常", ex.Message, WarnAmber);
                        AppendLog("检测异常: " + ex.Message);
                    });
                }
                finally
                {
                    _isBusy = false;
                }
            });
        }

        private void TriggerLogoutOnlyAsync()
        {
            if (_isBusy) return;

            _cfg.GuardEnabled = false;
            _kickTracker.Reset();
            ConfigStore.Save(_cfg);
            UpdateGuardButtonVisual();

            _isBusy = true;
            string user = !string.IsNullOrEmpty(_cfg.Username) ? _cfg.Username : _txtUser.Text.Trim();
            SetStatus("正在注销校园网...", "守护已暂停", WarnAmber);
            AppendLog("已暂停守护，正在执行校园网注销下线...");

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    PortalStatus st = _client.CheckStatus(false);
                    if (!st.PortalReachable)
                    {
                        SafeUi(delegate
                        {
                            SetStatus("守护已暂停", "网关暂不可达", IdleGray);
                            AppendLog("注销提示: " + (st.ErrorMessage ?? "认证网关不可达") + "，守护已保持暂停。");
                        });
                        return;
                    }

                    if (!st.IsOnline)
                    {
                        SafeUi(delegate
                        {
                            MarkSessionOffline();
                            SetStatus("已注销 · 守护已暂停", "", IdleGray);
                            AppendLog("当前校园网已处于离线状态，守护已暂停。");
                        });
                        return;
                    }

                    AuthResult lo = _client.Logout(user, st);
                    SafeUi(delegate
                    {
                        if (lo.Success)
                        {
                            MarkSessionOffline();
                            SetStatus("已注销 · 守护已暂停", "", IdleGray);
                            AppendLog("校园网已注销下线（守护已暂停）。");
                        }
                        else
                        {
                            UpdateSessionBannerText();
                            SetStatus("注销未确认 · 守护已暂停", lo.Message ?? "", WarnAmber);
                            AppendLog("注销返回: " + (lo.Message ?? "未知响应") + "（守护已暂停）。");
                        }
                    });
                }
                catch (Exception ex)
                {
                    SafeUi(delegate
                    {
                        SetStatus("注销异常 · 守护已暂停", ex.Message, WarnAmber);
                        AppendLog("注销异常: " + ex.Message + "（守护已暂停）。");
                    });
                }
                finally
                {
                    _isBusy = false;
                }
            });
        }

        private void TriggerRefreshNowAsync(string reason)
        {
            if (_isBusy) return;
            string user = _cfg.Username;
            string pass = ConfigStore.DecryptPassword(_cfg.PasswordEncrypted);
            DeviceProfile profile = DeviceProfile.FromId(_cfg.DeviceType);
            if (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(pass))
            {
                AppendLog(reason + "跳过：尚未保存学号和密码。");
                return;
            }

            _isBusy = true;
            SetStatus("正在主动刷新校园网...", reason, WarnAmber);
            AppendLog(reason + "触发：开始执行注销并以 [" + profile.ShortName + "] 标识重新登录...");

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    PortalStatus st = _client.CheckStatus(false);
                    bool attemptedLogout = false;
                    if (st.PortalReachable && st.IsOnline)
                    {
                        attemptedLogout = true;
                        AuthResult lo = _client.Logout(user, st);
                        SafeUi(delegate
                        {
                            AppendLog("注销结果: " + (lo.Success ? "成功" : lo.Message));
                        });
                        Thread.Sleep(5000);
                    }

                    PortalStatus stAfter = _client.CheckStatus(true);
                    AuthResult li = _client.Login(user, pass, stAfter, profile);
                    if (attemptedLogout && li.AlreadyOnline)
                    {
                        SafeUi(delegate
                        {
                            AppendLog("提示: 终端 IP 仍显示在线（旧会话可能尚未完全释放），若需确认切换生效请稍后重试。");
                        });
                    }
                    HandleAuthResult(li, reason, profile);
                }
                catch (Exception ex)
                {
                    SafeUi(delegate
                    {
                        SetStatus("刷新异常", ex.Message, WarnAmber);
                        AppendLog(reason + "异常: " + ex.Message);
                    });
                }
                finally
                {
                    _isBusy = false;
                }
            });
        }

        private void HandleAuthResult(AuthResult ar, string scene, DeviceProfile profile)
        {
            string modeLabel = profile != null ? profile.ShortName : DeviceProfile.Pc.ShortName;
            if (ar.Success)
            {
                _consecutiveCredErrors = 0;
                _backoffUntilTick = 0;
                DateTime nowUtc = DateTime.UtcNow;
                _kickTracker.OnLoginSucceeded(nowUtc);
                DateTime reconnectLocal = DateTime.Now;
                SafeUi(delegate
                {
                    _isCurrentlyOnline = true;
                    _hasStatusCheckedOnce = true;
                    if (!ar.AlreadyOnline)
                    {
                        _sessionStartUtc = nowUtc;
                        _sessionFromGateway = false;
                        _cfg.LastLoginUtcTicks = nowUtc.Ticks;
                        ConfigStore.Save(_cfg);
                    }
                    else if (_sessionStartUtc == DateTime.MinValue)
                    {
                        _sessionStartUtc = _appStartUtc;
                        _sessionFromGateway = false;
                    }
                    UpdateSessionBannerText();
                    SetStatus(_cfg.GuardEnabled ? "在线 · 守护中" : "校园网在线", "已恢复 · " + modeLabel, OkGreen);
                    AppendLog(scene + "成功 (" + modeLabel + "): " + ar.Message);
                    string nextText = ScheduleHelper.ComputeNextReconnectText(_cfg, reconnectLocal);
                    ShowReconnectNotice(reconnectLocal, nextText, scene, profile);
                });
                return;
            }

            if (ar.IsCredentialError)
            {
                _consecutiveCredErrors++;
                if (_consecutiveCredErrors >= 2)
                {
                    _cfg.GuardEnabled = false;
                    ConfigStore.Save(_cfg);
                    SafeUi(delegate
                    {
                        UpdateGuardButtonVisual();
                        SetStatus("账号或密码异常，已自动暂停", "防止锁号，请核对后重新开启", BrandRed);
                        AppendLog(scene + "失败（防锁号保护已自动暂停）: " + ar.Message);
                        ShowTrayTip("请检查校园网账号密码", "连续认证失败，已暂停自动重试以防锁号：" + ar.Message, ToolTipIcon.Warning);
                    });
                    return;
                }
            }

            // 临时性失败，退避 30 秒后再试
            _backoffUntilTick = Environment.TickCount + 30000;
            SafeUi(delegate
            {
                SetStatus("重登失败，稍后重试", ar.Message, WarnAmber);
                AppendLog(scene + "失败（30 秒后重试）: " + ar.Message);
            });
        }

        private void SetStatus(string mainText, string subText, Color color)
        {
            if (_statusPill != null)
            {
                _statusPill.SetState(mainText, color);
            }
            _lblSubStatus.Text = subText ?? "";

            string trayText = "校园网登录工具 - " + mainText;
            if (trayText.Length > 63) trayText = trayText.Substring(0, 63);
            if (_trayIcon != null) _trayIcon.Text = trayText;
        }

        private bool ShowConfirm(string windowTitle, string heading, string detail, string confirmText)
        {
            using (ConfirmDialog dlg = new ConfirmDialog(_dpiScale, Icon, windowTitle, heading, detail, confirmText))
            {
                DialogResult dr = Visible ? dlg.ShowDialog(this) : dlg.ShowDialog();
                return dr == DialogResult.OK;
            }
        }

        private void ShowUpdateBanner(UpdateCheckResult info)
        {
            if (info == null || !info.HasUpdate || _updateBanner == null || _contentHost == null) return;
            _pendingUpdate = info;
            _lblBannerText.Text = string.Format("发现新版本 v{0} · 点击查看更新公告", info.LatestVersion);

            if (_btnCheckUpdate != null)
            {
                _btnCheckUpdate.ShowDot = true;
                _btnCheckUpdate.DotColor = BrandRed;
                _btnCheckUpdate.Text = "有新版本";
                _btnCheckUpdate.ForeColor = BrandRed;
                _btnCheckUpdate.Invalidate();
            }

            if (!_updateBanner.Visible)
            {
                _updateBanner.Visible = true;
                RelayoutMainContent(true);
            }
        }

        private void HideUpdateBanner()
        {
            if (_updateBanner == null || _contentHost == null || !_updateBanner.Visible) return;
            _updateBanner.Visible = false;
            RelayoutMainContent(true);
        }

        private void OpenPendingUpdateDialog()
        {
            if (_pendingUpdate == null || !_pendingUpdate.HasUpdate)
            {
                TriggerUpdateCheckAsync(false);
                return;
            }
            using (UpdateAvailableDialog dlg = new UpdateAvailableDialog(_dpiScale, Icon, _pendingUpdate, ExitApplication))
            {
                if (Visible) dlg.ShowDialog(this);
                else dlg.ShowDialog();
            }
        }

        private void TriggerUpdateCheckAsync(bool silent)
        {
            if (_isCheckingUpdate) return;
            _isCheckingUpdate = true;

            if (!silent)
            {
                if (_btnCheckUpdate != null)
                {
                    _btnCheckUpdate.Enabled = false;
                    _btnCheckUpdate.ShowDot = false;
                    _btnCheckUpdate.Text = "检查中...";
                }
                AppendLog("正在连接 GitHub 检查更新...");
            }

            string etag = _cachedUpdateETag;
            ThreadPool.QueueUserWorkItem(delegate
            {
                UpdateCheckResult res = UpdateChecker.CheckLatest(etag);
                SafeUi(delegate
                {
                    _isCheckingUpdate = false;
                    if (!string.IsNullOrEmpty(res.ETag))
                    {
                        _cachedUpdateETag = res.ETag;
                    }

                    if (_btnCheckUpdate != null && !_btnCheckUpdate.IsDisposed)
                    {
                        _btnCheckUpdate.Enabled = true;
                        if (_pendingUpdate != null && _pendingUpdate.HasUpdate)
                        {
                            _btnCheckUpdate.ShowDot = true;
                            _btnCheckUpdate.DotColor = BrandRed;
                            _btnCheckUpdate.Text = "有新版本";
                            _btnCheckUpdate.ForeColor = BrandRed;
                        }
                        else
                        {
                            _btnCheckUpdate.ShowDot = false;
                            _btnCheckUpdate.Text = "检查更新";
                            _btnCheckUpdate.ForeColor = Color.FromArgb(75, 85, 99);
                        }
                        _btnCheckUpdate.Invalidate();
                    }

                    if (!res.Success)
                    {
                        if (silent) return;
                        string msg = string.IsNullOrEmpty(res.ErrorMessage)
                            ? "访问 GitHub 失败，可能需要开启代理。"
                            : res.ErrorMessage;
                        AppendLog("检查更新失败: " + msg);
                        MessageBox.Show(
                            Visible ? (IWin32Window)this : null,
                            msg,
                            "检查更新",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                        return;
                    }

                    if (res.NotModified)
                    {
                        if (_pendingUpdate != null && _pendingUpdate.HasUpdate)
                        {
                            ShowUpdateBanner(_pendingUpdate);
                            if (!silent) OpenPendingUpdateDialog();
                        }
                        else if (!silent)
                        {
                            AppendLog(string.Format("当前已是最新版本（v{0}）。", AppMeta.CurrentVersion));
                            MessageBox.Show(
                                Visible ? (IWin32Window)this : null,
                                string.Format("当前已是最新版本（v{0}）。", AppMeta.CurrentVersion),
                                "检查更新",
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Information);
                        }
                        return;
                    }

                    if (res.NoReleaseYet)
                    {
                        if (silent) return;
                        AppendLog(string.Format("检查更新: 暂未发布 Release（当前 v{0}）。", res.CurrentVersion));
                        MessageBox.Show(
                            Visible ? (IWin32Window)this : null,
                            string.Format("当前已是最新版本（v{0}）。", res.CurrentVersion),
                            "检查更新",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Information);
                        return;
                    }

                    if (res.HasUpdate)
                    {
                        ShowUpdateBanner(res);
                        bool isNewDiscovery = !string.Equals(_notifiedUpdateVersion, res.LatestVersion, StringComparison.OrdinalIgnoreCase);
                        if (isNewDiscovery)
                        {
                            _notifiedUpdateVersion = res.LatestVersion;
                            AppendLog(string.Format("发现新版本 v{0}（当前 v{1}），点击顶部横幅查看更新公告。", res.LatestVersion, res.CurrentVersion));
                            if (silent && !Visible && !FullscreenHelper.IsUserInFullscreen(Handle))
                            {
                                _lastTrayTipWasUpdate = true;
                                ShowTrayTip(
                                    string.Format("发现新版本 v{0}", res.LatestVersion),
                                    "点击此处或打开主界面查看更新公告并一键升级。",
                                    ToolTipIcon.Info);
                            }
                        }
                        if (!silent)
                        {
                            OpenPendingUpdateDialog();
                        }
                    }
                    else if (!silent)
                    {
                        AppendLog(string.Format("当前已是最新版本（v{0}）。", res.CurrentVersion));
                        MessageBox.Show(
                            Visible ? (IWin32Window)this : null,
                            string.Format("当前已是最新版本（v{0}）。", res.CurrentVersion),
                            "检查更新",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Information);
                    }
                });
            });
        }

        private void ShowReconnectNotice(DateTime reconnectLocal, string nextReconnectText, string scene, DeviceProfile profile)
        {
            if (_exiting || IsDisposed) return;
            if (!IsReconnectPopupEnabled()) return;
            try
            {
                if (_reconnectNoticeForm == null || _reconnectNoticeForm.IsDisposed)
                {
                    _reconnectNoticeForm = new ReconnectNoticeForm(_dpiScale, RestoreFromTray, OnReconnectPopupQuietChanged, IsReconnectPopupEnabled());
                }
                else
                {
                    _reconnectNoticeForm.SyncPopupSetting(IsReconnectPopupEnabled());
                }
                _reconnectNoticeForm.UpdateContent(reconnectLocal, nextReconnectText, scene, profile);
                bool inFullscreen = FullscreenHelper.IsUserInFullscreen(Handle);
                if (inFullscreen)
                {
                    AppendLog("当前全屏中，已在底部状态栏闪烁提示。");
                    _reconnectNoticeForm.ShowFlashingInTaskbarOnly();
                }
                else
                {
                    _reconnectNoticeForm.ShowNormalPopup();
                }
            }
            catch { }
        }

        private void ShowConflictAlert(RapidKickEvaluation ev, DeviceProfile profile)
        {
            if (_exiting || IsDisposed) return;
            try
            {
                if (_conflictAlertForm == null || _conflictAlertForm.IsDisposed)
                {
                    _conflictAlertForm = new ConflictAlertForm(_dpiScale, Icon, RestoreFromTray);
                }
                _conflictAlertForm.UpdateContent(ev, profile);
                if (!_conflictAlertForm.Visible)
                {
                    _conflictAlertForm.Show();
                }
                if (_conflictAlertForm.WindowState == FormWindowState.Minimized)
                {
                    _conflictAlertForm.WindowState = FormWindowState.Normal;
                }
                _conflictAlertForm.BringToFront();
                _conflictAlertForm.Activate();
            }
            catch { }
        }

        private void ShowTrayTip(string title, string text, ToolTipIcon icon)
        {
            try
            {
                if (title == null || !title.StartsWith("发现新版本", StringComparison.Ordinal))
                {
                    _lastTrayTipWasUpdate = false;
                }
                if (_trayIcon != null && _trayIcon.Visible)
                {
                    _trayIcon.ShowBalloonTip(4000, title, text, icon);
                }
            }
            catch { }
        }

        private void AppendLog(string message)
        {
            string line = string.Format("[{0}] {1}", DateTime.Now.ToString("HH:mm:ss"), message);
            ConfigStore.AppendLog(string.Format("[{0}] {1}", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), message));

            if (_txtLog == null || _txtLog.IsDisposed) return;
            if (_txtLog.Lines.Length > 120)
            {
                string[] oldLines = _txtLog.Lines;
                string[] trimmed = new string[80];
                Array.Copy(oldLines, oldLines.Length - 80, trimmed, 0, 80);
                _txtLog.Lines = trimmed;
            }
            _txtLog.AppendText(line + Environment.NewLine);
        }

        private void SafeUi(Action act)
        {
            if (_exiting || IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(act); } catch { }
            }
            else
            {
                act();
            }
        }
    }
}

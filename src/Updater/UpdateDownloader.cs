using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace CampusNetGuard
{
    internal sealed class UpdateDownloadResult
    {
        public bool Success;
        public bool Cancelled;
        public bool UsedMirror;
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
            return DownloadAndVerifyWithFallback(
                info.DownloadUrl,
                info.AssetName,
                info.ChecksumUrl,
                info.ExpectedSha256,
                AppMeta.DownloadMirrorPrefixes,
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
            return DownloadAndVerifyWithFallback(
                exeUrl,
                assetName,
                checksumUrl,
                "",
                null,
                targetTempPath,
                onProgress,
                isCancelled,
                allowLocalhostForTest);
        }

        public static UpdateDownloadResult DownloadAndVerifyWithFallback(
            string exeUrl,
            string assetName,
            string checksumUrl,
            string knownExpectedSha256,
            string[] mirrorPrefixes,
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

                // 构建候选下载列表：官方直连优先，若失败再依次尝试国内加速镜像
                List<string> candidates = new List<string>();
                List<bool> candidateIsMirror = new List<bool>();
                candidates.Add(exeUrl);
                candidateIsMirror.Add(false);

                if (mirrorPrefixes != null &&
                    (exeUrl.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase) || allowLocalhostForTest))
                {
                    for (int i = 0; i < mirrorPrefixes.Length; i++)
                    {
                        if (!string.IsNullOrEmpty(mirrorPrefixes[i]))
                        {
                            candidates.Add(mirrorPrefixes[i] + exeUrl);
                            candidateIsMirror.Add(true);
                        }
                    }
                }

                bool downloaded = false;
                bool usedMirror = false;
                string lastErr = "下载失败：访问 GitHub 失败，可能需要开启代理。";

                for (int c = 0; c < candidates.Count; c++)
                {
                    if (isCancelled != null && isCancelled())
                    {
                        res.Cancelled = true;
                        res.ErrorMessage = "已取消更新。";
                        TryDeleteFile(targetTempPath);
                        return res;
                    }

                    bool isMir = candidateIsMirror[c];
                    string targetUrl = candidates[c];
                    int connectTimeout = isMir ? 10000 : (candidates.Count > 1 ? 8000 : 20000);

                    if (onProgress != null)
                    {
                        onProgress(2, isMir ? "直连较慢，已切换加速通道下载..." : "正在连接 GitHub 下载更新...");
                    }

                    string attemptErr;
                    bool cancelled;
                    if (TryStreamDownload(targetUrl, targetTempPath, connectTimeout, isMir, onProgress, isCancelled, out cancelled, out attemptErr))
                    {
                        downloaded = true;
                        usedMirror = isMir;
                        break;
                    }

                    TryDeleteFile(targetTempPath);
                    if (cancelled)
                    {
                        res.Cancelled = true;
                        res.ErrorMessage = "已取消更新。";
                        return res;
                    }
                    if (!string.IsNullOrEmpty(attemptErr))
                    {
                        lastErr = attemptErr;
                    }
                }

                if (!downloaded)
                {
                    TryDeleteFile(targetTempPath);
                    res.ErrorMessage = lastErr;
                    return res;
                }
                res.UsedMirror = usedMirror;

                // 1. 基本 PE 可执行文件头与体积校验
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

                // 2. SHA-256 完整性校验（若走了加速镜像，则必须拿到独立可信的 SHA-256 并严格比对，绝不放行未校验文件）
                string expectedHash = UpdateChecker.IsValidSha256Hex(knownExpectedSha256)
                    ? knownExpectedSha256.Trim().ToLowerInvariant()
                    : "";

                bool mustVerify = usedMirror || !string.IsNullOrEmpty(checksumUrl) || !string.IsNullOrEmpty(expectedHash);
                if (mustVerify)
                {
                    if (onProgress != null) onProgress(90, "正在校验 SHA-256 完整性...");

                    if (string.IsNullOrEmpty(expectedHash) && !string.IsNullOrEmpty(checksumUrl))
                    {
                        expectedHash = TryFetchExpectedSha256(checksumUrl, assetName);
                    }

                    // 若直连 SHA256SUMS.txt 失败（例如无代理环境），再尝试从独立 CDN 清单读取官方云端构建的 sha256
                    if (string.IsNullOrEmpty(expectedHash) && !allowLocalhostForTest)
                    {
                        UpdateCheckResult manifestInfo = UpdateChecker.CheckLatestFromManifestUrls(AppMeta.ManifestFallbackUrls, AppMeta.CurrentVersion);
                        if (manifestInfo.Success && UpdateChecker.IsValidSha256Hex(manifestInfo.ExpectedSha256) &&
                            (string.IsNullOrEmpty(assetName) || string.Equals(manifestInfo.AssetName, assetName, StringComparison.OrdinalIgnoreCase)))
                        {
                            expectedHash = manifestInfo.ExpectedSha256.Trim().ToLowerInvariant();
                        }
                    }

                    if (string.IsNullOrEmpty(expectedHash))
                    {
                        TryDeleteFile(targetTempPath);
                        res.ErrorMessage = usedMirror
                            ? "未能获取可信 SHA-256 校验值，出于安全考虑已取消加速更新。"
                            : "校验文件下载失败，已取消更新（可重试或查看发布页）。";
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
                res.ErrorMessage = "下载失败：访问 GitHub 及加速通道均失败，请检查网络或开启代理。";
                return res;
            }
            catch (Exception ex)
            {
                TryDeleteFile(targetTempPath);
                res.ErrorMessage = "下载更新失败：" + ex.Message;
                return res;
            }
        }

        private static bool TryStreamDownload(
            string url,
            string targetTempPath,
            int connectTimeoutMs,
            bool isMirror,
            Action<int, string> onProgress,
            Func<bool> isCancelled,
            out bool cancelled,
            out string errorMessage)
        {
            cancelled = false;
            errorMessage = "";
            try
            {
                HttpWebRequest req = CreateDownloadRequest(url, connectTimeoutMs, 30000);
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    int statusCode = (int)resp.StatusCode;
                    if (statusCode < 200 || statusCode >= 300)
                    {
                        errorMessage = string.Format("下载失败（HTTP {0}），可能需要开启代理。", statusCode);
                        return false;
                    }

                    long totalBytes = resp.ContentLength;
                    long receivedBytes = 0;
                    int lastReportTick = Environment.TickCount;
                    string label = isMirror ? "加速通道下载中..." : "正在下载更新...";

                    using (Stream rs = resp.GetResponseStream())
                    using (FileStream fs = new FileStream(targetTempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        byte[] buf = new byte[16384];
                        int n;
                        while (rs != null && (n = rs.Read(buf, 0, buf.Length)) > 0)
                        {
                            if (isCancelled != null && isCancelled())
                            {
                                cancelled = true;
                                return false;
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
                                    onProgress(pct, string.Format("{0} {1} KB / {2} KB",
                                        label,
                                        Math.Max(1, receivedBytes / 1024),
                                        Math.Max(1, totalBytes / 1024)));
                                }
                                else
                                {
                                    onProgress(45, string.Format("{0} {1} KB", label, Math.Max(1, receivedBytes / 1024)));
                                }
                            }
                        }
                    }
                }
                return true;
            }
            catch (WebException)
            {
                errorMessage = "下载失败：访问 GitHub 失败，可能需要开启代理。";
                return false;
            }
            catch (Exception ex)
            {
                errorMessage = "下载更新失败：" + ex.Message;
                return false;
            }
        }

        private static string TryFetchExpectedSha256(string checksumUrl, string assetName)
        {
            try
            {
                HttpWebRequest sumReq = CreateDownloadRequest(checksumUrl, 8000, 10000);
                using (HttpWebResponse sumResp = (HttpWebResponse)sumReq.GetResponse())
                using (Stream s = sumResp.GetResponseStream())
                using (StreamReader sr = new StreamReader(s, Encoding.UTF8))
                {
                    string sumsText = sr.ReadToEnd();
                    return ParseExpectedSha256(sumsText, assetName);
                }
            }
            catch
            {
                return "";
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
}

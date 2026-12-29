using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;

namespace CampusNetGuard
{
    internal sealed class UpdateDownloadResult
    {
        public string FilePath, VerifiedSha256, ErrorMessage;
        public bool Success { get { return VerifiedSha256 != null; } }
    }

    internal static class UpdateDownloader
    {
        public static string ParseExpectedSha256(string sumsText, string assetName)
        {
            string hash = "";
            foreach (string line in (sumsText ?? "").Split('\n'))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                Match m = Regex.Match(line.TrimEnd('\r'), @"\A([0-9a-fA-F]{64})[ \t]+\*?(.+)\z");
                if (!m.Success) return "";
                if (m.Groups[2].Value != assetName) continue;
                string next = m.Groups[1].Value.ToLowerInvariant();
                if (hash != "" && hash != next) return "";
                hash = next;
            }
            return hash;
        }

        public static string ComputeFileSha256(string path)
        {
            using (var file = File.OpenRead(path))
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
        }

        internal static bool Delete(string path)
        {
            if (path == null) return true;
            try { File.Delete(path); return true; }
            catch { return false; }
        }

        public static UpdateDownloadResult DownloadAndVerify(UpdateChecker checker, UpdateCheckResult info,
            string currentExe, Action<int, string> progress, CancellationToken token, UpdateRequest request)
        {
            var result = new UpdateDownloadResult();
            var target = info.Release;
            var trace = info.Trace;
            string stage = "校验信息";
            try
            {
                token.ThrowIfCancellationRequested();
                progress(1, "正在核对官方校验信息…");
                var pinned = info.HasUpdate ? checker.ResolveHash(target, trace, token) : null;
                if (pinned == null || !UpdateChecker.IsValidSha256Hex(pinned.Sha256))
                {
                    result.ErrorMessage = "未取得 " + target.Tag + " 的校验信息，已停止安装。";
                    trace.Add(stage, target.Version, "缺少摘要");
                    return result;
                }

                if (checker.Conflicts(pinned))
                {
                    result.ErrorMessage = pinned.Tag + " 的校验信息发生变化，请核实发布页。";
                    trace.Add(stage, target.Version, "摘要冲突");
                    return result;
                }
                stage = "准备文件";
                if ((File.GetAttributes(currentExe) & FileAttributes.ReadOnly) != 0)
                    throw new UnauthorizedAccessException();
                // Create a unique file on the target volume so File.Replace is atomic.
                string path = currentExe + "." + Guid.NewGuid().ToString("N") + ".new";
                var urls = new List<string> { pinned.DownloadUrl };
                foreach (string prefix in AppMeta.DownloadMirrorPrefixes) urls.Add(prefix + pinned.DownloadUrl);
                using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    result.FilePath = path;
                    stage = "下载";
                    bool downloaded = false;
                    foreach (string url in urls)
                    {
                        token.ThrowIfCancellationRequested();
                        file.SetLength(0);
                        file.Position = 0;
                        progress(2, url == pinned.DownloadUrl ? "正在连接 GitHub…" : "正在通过备用线路下载…");
                        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
                        {
                            timeout.CancelAfter(45000);
                            var response = request(url, null, file, progress, timeout.Token);
                            token.ThrowIfCancellationRequested();
                            trace.Add(stage, pinned.Version, response.Error ?? (response.Ok ? "成功" : "失败"), response);
                            if (response.Ok && !timeout.IsCancellationRequested) { downloaded = true; break; }
                        }
                    }
                    if (!downloaded)
                    {
                        result.ErrorMessage = "程序包下载失败，请检查网络后重试。";
                        return result;
                    }
                    stage = "SHA-256";
                    progress(90, "正在校验 SHA-256…");
                    file.Position = 0;
                    if (file.Length < 65536 || file.ReadByte() != 0x4D || file.ReadByte() != 0x5A)
                    {
                        trace.Add(stage, pinned.Version, "文件异常");
                        result.ErrorMessage = "程序包不完整或格式异常，已停止安装。";
                        return result;
                    }
                    file.Position = 0;
                    using (var sha = SHA256.Create())
                    {
                        string actual = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
                        if (actual != pinned.Sha256)
                        {
                            trace.Add(stage, pinned.Version, "不一致");
                            result.ErrorMessage = "文件校验不一致，已停止安装。";
                            return result;
                        }
                    }
                }
                token.ThrowIfCancellationRequested();
                trace.Add(stage, pinned.Version, "通过");
                result.VerifiedSha256 = pinned.Sha256;
            }
            catch (OperationCanceledException)
            {
                trace.Add(stage, target.Version, "取消");
                result.ErrorMessage = "已取消更新。";
            }
            catch (Exception)
            {
                trace.Add(stage, target.Version, "失败");
                result.ErrorMessage = stage == "准备文件" ? "程序目录不可写，请退出后手动更新。" :
                    "更新失败，请重试或查看发布页。";
            }
            finally
            {
                if (!result.Success && !Delete(result.FilePath))
                    result.ErrorMessage += " 临时文件未能清理。";
            }
            return result;
        }
    }
}

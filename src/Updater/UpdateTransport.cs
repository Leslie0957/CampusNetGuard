using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Text;
using System.Threading;

namespace CampusNetGuard
{
    // Keep diagnostics structured. Never include response bodies, URLs, ETags or exception text.
    internal sealed class UpdateTrace
    {
        private readonly List<string> lines = new List<string>();
        private readonly string client;

        public UpdateTrace(string current) { client = current; }

        public void Add(string stage, Version version, string outcome, UpdateResponse response = null)
        {
            string line = string.Format("{0:yyyy-MM-dd HH:mm:ss}  {1}  {2}  {3}",
                DateTime.Now, stage, version, outcome);
            if (response != null)
                line += string.Format("  {0}  HTTP={1}  ms={2}  Age={3}  Remaining={4}",
                    response.Host, response.Status, response.Elapsed, response.Age, response.Remaining);
            lock (lines)
            {
                if (lines.Count == 64) lines.RemoveAt(0);
                lines.Add(line);
            }
        }

        public string Report()
        {
            lock (lines) return "CampusNetGuard v" + client + "\r\n" + string.Join("\r\n", lines);
        }
    }

    internal sealed class UpdateResponse
    {
        public string Host, ETag, Error;
        public int? Status, Age, Remaining;
        public long Elapsed;
        public string Text;
        public bool Ok { get { return Status == 200 && Error == null; } }
    }

    internal delegate UpdateResponse UpdateRequest(string url, string etag, Stream output,
        Action<int, string> progress, CancellationToken token);

    internal static class UpdateTransport
    {
        private const int MaxMetadata = 1024 * 1024;
        private const int MaxPackage = 32 * 1024 * 1024;

        internal static bool AllowedStart(string url)
        {
            if (url == AppMeta.ReleasesApiUrl || url == AppMeta.RawManifest ||
                Array.IndexOf(AppMeta.ManifestFallbackUrls, url) >= 0) return true;
            if (string.IsNullOrEmpty(url)) return false;
            bool mirror = false;
            foreach (string prefix in AppMeta.DownloadMirrorPrefixes)
                if (url.StartsWith(prefix, StringComparison.Ordinal))
                {
                    mirror = true;
                    url = url.Substring(prefix.Length);
                    break;
                }
            string[] parts = url.Split('/');
            Version v = UpdateChecker.ParseSemVer(parts[parts.Length - 1]);
            if (v != null) return !mirror && url == AppMeta.TagApi(v);
            if (parts.Length < 2) return false;
            v = UpdateChecker.ParseSemVer(parts[parts.Length - 2]);
            if (v == null) return false;
            string root = AppMeta.ReleasesPageUrl + "/download/v" + v + "/";
            return (!mirror && url == root + "SHA256SUMS.txt") || url == root + "CampusNetGuard-v" + v + "-win.exe";
        }

        internal static bool AllowedRedirect(Uri target)
        {
            if (!target.IsAbsoluteUri || target.Scheme != Uri.UriSchemeHttps || !target.IsDefaultPort ||
                target.UserInfo != "" || target.Fragment != "" ||
                (target.Host != "release-assets.githubusercontent.com" && target.Host != "objects.githubusercontent.com"))
                return false;

            // GitHub serves both plain and bucket-suffixed release asset paths.
            string[] parts = target.Segments;
            Guid asset;
            return parts.Length == 4 &&
                (parts[1] == "github-production-release-asset/" || parts[1] == "github-production-release-asset-2e65be/") &&
                parts[2] == AppMeta.GitHubRepoId + "/" && Guid.TryParseExact(parts[3], "D", out asset);
        }

        private static int? Number(string value)
        {
            int n;
            return int.TryParse(value, out n) && n >= 0 ? (int?)n : null;
        }

        // Initial URLs come exclusively from AppMeta and canonical versioned asset paths.
        public static UpdateResponse Get(string url, string etag, Stream output,
            Action<int, string> progress, CancellationToken token)
        {
            var result = new UpdateResponse();
            var watch = Stopwatch.StartNew();
            if (!AllowedStart(url)) return new UpdateResponse { Error = "地址被拒绝" };
            bool asset = output != null || url.EndsWith("/SHA256SUMS.txt", StringComparison.Ordinal);
            try
            {
                var uri = new Uri(url);
                for (int hop = 0; ; hop++)
                {
                    token.ThrowIfCancellationRequested();
                    result.Host = uri.Host;
                    result.Status = result.Age = result.Remaining = null;
                    var req = (HttpWebRequest)WebRequest.Create(uri);
                    req.AllowAutoRedirect = false;
                    req.Timeout = output == null ? 5000 : 9000;
                    req.ReadWriteTimeout = output == null ? 5000 : 15000;
                    req.KeepAlive = false;
                    req.CachePolicy = new RequestCachePolicy(RequestCacheLevel.BypassCache);
                    req.Headers[HttpRequestHeader.CacheControl] = "no-cache";
                    req.UserAgent = "CampusNetGuard/" + AppMeta.CurrentVersion;
                    if (uri.Host == "api.github.com") req.Accept = "application/vnd.github+json";
                    if (!string.IsNullOrEmpty(etag)) req.Headers[HttpRequestHeader.IfNoneMatch] = etag;
                    if (req.Proxy != null) req.Proxy.Credentials = CredentialCache.DefaultCredentials;

                    using (token.Register(req.Abort))
                    {
                        HttpWebResponse response;
                        try { response = (HttpWebResponse)req.GetResponse(); }
                        catch (WebException ex)
                        {
                            response = ex.Response as HttpWebResponse;
                            if (response == null) throw;
                        }
                        using (response)
                        {
                            result.Status = (int)response.StatusCode;
                            result.Age = Number(response.Headers["Age"]);
                            result.Remaining = Number(response.Headers["X-RateLimit-Remaining"]);
                            result.ETag = response.Headers["ETag"];
                            if (result.Status == 304) return result;
                            if (result.Status == 301 || result.Status == 302 || result.Status == 303 ||
                                result.Status == 307 || result.Status == 308)
                            {
                                Uri next;
                                if (!asset || hop >= 3 || !Uri.TryCreate(response.Headers["Location"], UriKind.Absolute, out next)
                                    || !AllowedRedirect(next))
                                {
                                    result.Error = "跳转被拒绝";
                                    return result;
                                }
                                uri = next;
                                continue;
                            }
                            if (result.Status != 200)
                            {
                                result.Error = "HTTP";
                                return result;
                            }
                            using (var input = response.GetResponseStream())
                                ReadBody(input, response.ContentLength, output, progress, token, result);
                            return result;
                        }
                    }
                }
            }
            catch (WebException ex) { result.Error = ex.Status.ToString(); }
            catch (IOException) { result.Error = "读写中断"; }
            catch (Exception) { result.Error = "请求失败"; }
            finally { result.Elapsed = watch.ElapsedMilliseconds; }
            if (token.IsCancellationRequested) result.Error = "超时或取消";
            return result;
        }

        internal static void ReadBody(Stream input, long length, Stream output, Action<int, string> progress,
            CancellationToken token, UpdateResponse result)
        {
            int limit = output == null ? MaxMetadata : MaxPackage;
            if (length > limit) throw new InvalidDataException();
            using (var buffer = new MemoryStream())
            {
                var bytes = new byte[16384];
                int n, total = 0, last = -1;
                while ((n = input.Read(bytes, 0, bytes.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    total += n;
                    if (total > limit) throw new InvalidDataException();
                    (output ?? buffer).Write(bytes, 0, n);
                    int percent = length > 0 ? (int)Math.Min(85, total * 85L / length) : 45;
                    if (progress != null && last != percent)
                    {
                        progress(percent, "正在下载更新… " + (total / 1024) + " KB");
                        last = percent;
                    }
                }
                if (length >= 0 && total != length) throw new EndOfStreamException();
                if (output == null) result.Text = Encoding.UTF8.GetString(buffer.ToArray()).TrimStart('\uFEFF');
            }
        }
    }
}

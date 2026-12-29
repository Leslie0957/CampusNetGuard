using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace CampusNetGuard
{
    internal sealed class UpdateChecker
    {
        private sealed class Probe
        {
            public string Url, ETag;
            public ReleaseInfo Release;
        }

        private readonly Dictionary<string, Probe> cache = new Dictionary<string, Probe>();
        internal readonly UpdateRequest Request;
        private readonly Version current;
        private readonly int budget;
        private int running;
        private ReleaseInfo highest;

        public UpdateChecker() : this(UpdateTransport.Get, AppMeta.CurrentVersion, 12000) { }

        internal UpdateChecker(UpdateRequest get, string version, int budgetMs = 12000)
        {
            Request = get;
            current = Version.Parse(version);
            budget = budgetMs;
        }

        public static Version ParseSemVer(string raw)
        {
            Version v;
            if (raw == null || raw.Length > 33 ||
                !Regex.IsMatch(raw, @"\Av?(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\z")) return null;
            return Version.TryParse(raw.TrimStart('v'), out v) ? v : null;
        }

        public static bool IsValidSha256Hex(string s)
        {
            return s != null && Regex.IsMatch(s, @"\A[0-9a-fA-F]{64}\z");
        }

        public static string ParseAssetDigestSha256(string digest)
        {
            string s = (digest ?? "").Trim();
            if (s.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) s = s.Substring(7).Trim();
            return IsValidSha256Hex(s) ? s.ToLowerInvariant() : "";
        }

        private Probe Fetch(string url, Probe saved, UpdateTrace trace, CancellationToken token, Version tag)
        {
            string stage = tag != null ? "按标签核实" : url == AppMeta.ReleasesApiUrl ? "正式发布" :
                url == AppMeta.RawManifest ? "官方清单" : "备用清单";
            for (int attempt = 0; attempt < 2; attempt++)
            {
                token.ThrowIfCancellationRequested();
                var response = Request(url, saved == null ? null : saved.ETag, null, null, token);
                if (response.Status == 304 && response.Error == null)
                {
                    if (saved != null && !string.IsNullOrEmpty(saved.ETag) &&
                        (response.ETag == null || response.ETag == saved.ETag))
                    {
                        trace.Add(stage, saved.Release.Version, "重新验证", response);
                        return saved;
                    }
                    trace.Add(stage, tag, "无匹配缓存", response);
                    saved = null;
                    continue;
                }
                var info = response.Ok ? ReleaseInfo.Parse(response.Text, tag != null || url == AppMeta.ReleasesApiUrl) : null;
                if (tag != null && info != null && info.Version != tag) info = null;
                trace.Add(stage, info == null ? tag : info.Version, response.Error ??
                    (info == null ? "无效响应" : info.Ready ? "成功" : "上传中"), response);
                if (info == null) return null;
                return new Probe { Url = url, ETag = response.ETag, Release = info };
            }
            return null;
        }

        // Only this coordinator publishes completed results. Slow DNS/proxy callbacks never touch cache or UI.
        private List<Probe> Batch(IEnumerable<string> urls, bool conditional, UpdateTrace trace,
            CancellationToken stop, int timeout, Version tag = null)
        {
            var completed = new List<Probe>();
            if (timeout <= 0 || stop.IsCancellationRequested) return completed;
            using (var phase = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                var token = phase.Token;
                phase.CancelAfter(timeout);
                var tasks = new List<Task<Probe>>();
                foreach (string url in urls)
                {
                    Probe old;
                    cache.TryGetValue(url, out old);
                    string path = url;
                    tasks.Add(Task.Run(delegate
                    {
                        try { return Fetch(path, conditional ? old : null, trace, token, tag); }
                        catch (OperationCanceledException) { return null; }
                        catch (Exception) { trace.Add("检查", tag, "请求失败"); return null; }
                    }));
                }
                try { Task.WaitAll(tasks.ToArray(), timeout, token); }
                catch (OperationCanceledException) { }
                foreach (var task in tasks)
                    if (task.Status == TaskStatus.RanToCompletion && task.Result != null)
                        completed.Add(task.Result);
                if (tasks.Any(t => !t.IsCompleted)) trace.Add("检查", tag, "超时或取消");
                phase.Cancel();
            }
            return completed;
        }

        public UpdateCheckResult Check(bool manual, CancellationToken stop)
        {
            var trace = new UpdateTrace(current.ToString());
            if (Interlocked.CompareExchange(ref running, 1, 0) != 0)
                return new UpdateCheckResult(UpdateState.Unknown, trace);
            try
            {
                var watch = Stopwatch.StartNew();
                var official = Batch(new[] { AppMeta.ReleasesApiUrl, AppMeta.RawManifest }, !manual,
                    trace, stop, Math.Min(4500, budget));
                stop.ThrowIfCancellationRequested();
                foreach (var p in official)
                {
                    cache.Remove(p.Url);
                    if (p.Release.Ready && !string.IsNullOrEmpty(p.ETag)) cache[p.Url] = p;
                }
                ReleaseInfo api = official.Where(p => p.Url == AppMeta.ReleasesApiUrl).Select(p => p.Release).FirstOrDefault();
                ReleaseInfo raw = official.Where(p => p.Url == AppMeta.RawManifest).Select(p => p.Release).FirstOrDefault();
                ReleaseInfo best = api;
                if (raw != null && (best == null || raw.Version > best.Version)) best = raw;
                if (api != null && api.Conflicts(raw))
                    return new UpdateCheckResult(UpdateState.Conflict, trace, api);
                if (api != null && raw != null && api.Version == raw.Version && api.Sha256 == "")
                    best = api.WithHash(raw.Sha256);

                if (api == null || raw == null || !api.Ready || api.Version != raw.Version ||
                    (highest != null && best.Version < highest.Version))
                {
                    // Two waves, three concurrent requests each. Reserve time for the tag lookup.
                    var mirrors = new List<Probe>();
                    for (int i = 0; i < AppMeta.ManifestFallbackUrls.Length; i += 3)
                        mirrors.AddRange(Batch(AppMeta.ManifestFallbackUrls.Skip(i).Take(3), false,
                            trace, stop, Math.Min(2000, budget - (int)watch.ElapsedMilliseconds)));
                    Version candidate = mirrors.Select(p => p.Release.Version).OrderByDescending(v => v).FirstOrDefault();
                    if (highest != null && (candidate == null || highest.Version > candidate)) candidate = highest.Version;
                    if (candidate != null && candidate > current && (best == null || candidate > best.Version))
                    {
                        var verified = Batch(new[] { AppMeta.TagApi(candidate) }, false, trace, stop,
                            budget - (int)watch.ElapsedMilliseconds, candidate).FirstOrDefault();
                        if (verified != null) best = verified.Release;
                        else if (best == null || best.Version <= current)
                            return new UpdateCheckResult(UpdateState.Unknown, trace);
                    }
                }
                stop.ThrowIfCancellationRequested();
                if (best == null || best.Version < current || (highest != null && best.Version < highest.Version))
                    return new UpdateCheckResult(UpdateState.Unknown, trace);
                if (best.Conflicts(highest)) return new UpdateCheckResult(UpdateState.Conflict, trace, best);
                // Keep the previous digest for comparison only. A retry that lacks a fresh
                // digest must resolve it again for the target tag before any bytes are downloaded.
                if (highest == null || highest.Version < best.Version || best.Sha256 != "") highest = best;
                if (!best.Ready) return new UpdateCheckResult(UpdateState.Publishing, trace, best);
                if (best.Version > current) return new UpdateCheckResult(UpdateState.Available, trace, best);
                // A rolling manifest by itself can be stale even after an HTTP 200.
                return new UpdateCheckResult(api != null && api.Version == current ?
                    UpdateState.Current : UpdateState.Unknown, trace, best);
            }
            catch (OperationCanceledException) { return new UpdateCheckResult(UpdateState.Unknown, trace); }
            finally { Interlocked.Exchange(ref running, 0); }
        }

        internal ReleaseInfo ResolveHash(ReleaseInfo target, UpdateTrace trace, CancellationToken token)
        {
            if (target.Version <= current || highest == null || target.Version != highest.Version)
                return null;
            if (IsValidSha256Hex(target.Sha256)) return target;
            var match = Batch(new[] { AppMeta.TagApi(target.Version) }, false, trace, token, 4500, target.Version)
                .FirstOrDefault();
            token.ThrowIfCancellationRequested();
            if (match != null)
            {
                if (!match.Release.Ready) return null;
                if (IsValidSha256Hex(match.Release.Sha256)) return Remember(target, match.Release.Sha256);
            }
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                timeout.CancelAfter(8000);
                var response = Request(target.ChecksumUrl, null, null, null, timeout.Token);
                token.ThrowIfCancellationRequested();
                string hash = response.Ok ? UpdateDownloader.ParseExpectedSha256(response.Text, target.AssetName) : "";
                trace.Add("校验文本", target.Version, response.Error ?? (hash == "" ? "无匹配摘要" : "成功"), response);
                return hash == "" ? null : Remember(target, hash);
            }
        }

        internal bool Conflicts(ReleaseInfo resolved)
        {
            return resolved.Conflicts(highest);
        }

        // Shared with the dialog, which serializes check, download and retry.
        private ReleaseInfo Remember(ReleaseInfo target, string hash)
        {
            var resolved = target.WithHash(hash);
            if (!resolved.Conflicts(highest)) highest = resolved;
            return resolved;
        }
    }
}

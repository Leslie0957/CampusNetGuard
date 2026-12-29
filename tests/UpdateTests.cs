using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace CampusNetGuard
{
    internal static class UpdateTests
    {
        private const string ApiUrl = "https://api.github.com/repos/Leslie0957/CampusNetGuard/releases/latest";
        private const string Raw = AppMeta.RawManifest;
        private const string New = "2.0.2";
        private static readonly byte[] package = new byte[72000];
        private static string hash;
        private static readonly string other = new string('b', 64);
        private static readonly CancellationToken none = CancellationToken.None;
        private static string old;
        private static int count;
        private static Action<bool, string> assert;

        private static void Check(bool ok, string message)
        {
            assert(ok, "Update: " + message);
            count++;
        }

        private static string Asset(string v) { return "CampusNetGuard-v" + v + "-win.exe"; }
        private static string BaseUrl(string v) { return AppMeta.ReleasesPageUrl + "/download/v" + v + "/"; }

        internal static string Api(string v, string digest)
        {
            return new JavaScriptSerializer().Serialize(new
            {
                tag_name = "v" + v, draft = false, prerelease = false, body = "notes " + v,
                html_url = AppMeta.ReleasesPageUrl + "/tag/v" + v,
                assets = new object[] {
                    new { name = "other.exe", browser_download_url = "https://example.invalid/wrong.exe" },
                    new { name = Asset(v), browser_download_url = BaseUrl(v) + Asset(v),
                        digest = digest == null ? null : "sha256:" + digest, state = "uploaded" },
                    new { name = "SHA256SUMS.txt", browser_download_url = BaseUrl(v) + "SHA256SUMS.txt", state = "uploaded" }
                }
            });
        }

        internal static string RawBody(string v, string digest)
        {
            return new JavaScriptSerializer().Serialize(new
            {
                tag = "v" + v, version = v, notes = "notes " + v, asset_name = Asset(v), sha256 = digest,
                release_url = AppMeta.ReleasesPageUrl + "/tag/v" + v, download_url = BaseUrl(v) + Asset(v),
                checksum_url = BaseUrl(v) + "SHA256SUMS.txt"
            });
        }

        private static UpdateResponse Reply(string body = null, int status = 200, string etag = null)
        {
            return new UpdateResponse { Text = body, Status = status, ETag = etag,
                Error = status == 200 || status == 304 ? null : "HTTP" };
        }

        private static UpdateChecker Fake(Func<string, string, UpdateResponse> get, string version = "2.0.0")
        {
            return new UpdateChecker((url, etag, file, progress, token) => get(url, etag), version);
        }

        private static void Versions()
        {
            foreach (string v in new[] { "v2", "2.1", "2.0.01", "2.0.0-rc1", "-1.0.0", "2.0.0+build",
                "2.0.x", "2.0.0.0", "2.0.0\n", "v2147483648.1.0", "2.0.０", "" })
                Check(UpdateChecker.ParseSemVer(v) == null, "invalid version " + v);
            Check(UpdateChecker.ParseSemVer("v2.10.0") > UpdateChecker.ParseSemVer("2.9.0"), "numeric order");
            var api = Api(New, hash);
            var raw = RawBody(New, hash);
            foreach (var invalid in new[] { "{", "null", "[]", api.Replace("draft\":false", "draft\":true"),
                api.Replace("prerelease\":false", "prerelease\":true"), api.Replace("https:", "http:"),
                api.Replace("Leslie0957", "someone"), api.Replace("/download/v2", "/download/v3"),
                api.Replace(hash, "broken"), api.Replace("github.com/", "github.com@invalid/") })
                Check(ReleaseInfo.Parse(invalid, true) == null, "invalid release");
            foreach (var invalid in new[] { raw.Replace("tag\":\"v2", "tag\":\"v3"), raw.Replace("https:", "http:"),
                raw.Replace(Asset(New), "bad.exe"), raw.Replace(hash, "0"), raw.Replace("github.com", "github.com.evil") })
                Check(ReleaseInfo.Parse(invalid, false) == null, "invalid manifest");
            string exe = BaseUrl(New) + Asset(New);
            Check(UpdateTransport.AllowedStart(exe) && UpdateTransport.AllowedStart(AppMeta.DownloadMirrorPrefixes[0] + exe),
                "canonical URLs");
            foreach (string bad in new[] { exe.Replace("https:", "http:"), exe.Replace("Leslie0957", "evil"),
                AppMeta.DownloadMirrorPrefixes[0] + BaseUrl(New) + "SHA256SUMS.txt",
                exe.Replace(Asset(New), Asset("2.0.1")), exe + "?sig=x", exe.Replace("github.com/", "github.com@evil/") })
                Check(!UpdateTransport.AllowedStart(bad), "initial request rejected");
            string cdn = "https://release-assets.githubusercontent.com/github-production-release-asset/1514762442/12345678-1234-1234-1234-123456789abc";
            Check(UpdateTransport.AllowedRedirect(new Uri(cdn + "?sig=secret")), "current GitHub asset redirect");
            Check(UpdateTransport.AllowedRedirect(new Uri(cdn.Replace("asset/", "asset-2e65be/"))), "bucket asset redirect");
            Check(!UpdateTransport.AllowedRedirect(new Uri(cdn.Replace("1514762442", "123"))), "other repository");
            Check(!UpdateTransport.AllowedRedirect(new Uri(cdn + "/other")), "unexpected asset path");
            Check(!UpdateTransport.AllowedRedirect(new Uri(cdn.Replace("123456789abc", "bad"))), "invalid asset GUID");
            foreach (string url in new[] { cdn.Replace("https", "http"), cdn.Replace(".com/", ".com.evil/"),
                cdn.Replace(".com/", ".com:8443/"), cdn.Replace("//", "//user@"), cdn.Replace("github-production", "bad") })
                Check(!UpdateTransport.AllowedRedirect(new Uri(url)), "redirect rejected");
        }

        private static void Selection()
        {
            foreach (var order in new[] { new[] { "2.0.0", "2.0.1", New }, new[] { New, "2.0.1", "2.0.0" } })
            {
                int hits = 0;
                var checker = Fake((u, etag) =>
                {
                    if (u == ApiUrl) return Reply(null, 403);
                    if (u == Raw) return Reply(RawBody("2.0.0", other));
                    if (u == AppMeta.TagApi(Version.Parse(New))) return Reply(Api(New, hash));
                    int i = Array.IndexOf(AppMeta.ManifestFallbackUrls, u);
                    if (i < 0 || i >= order.Length) return Reply(null, 503);
                    Interlocked.Increment(ref hits);
                    Thread.Sleep((3-i) * 5);
                    return Reply(RawBody(order[i], other));
                });
                var res = checker.Check(true, none);
                Check(res.HasUpdate && res.LatestVersion == New && res.Release.Sha256 == hash && hits == 3, "403 + stale proxy");
            }
            var rawOnly = Fake((u,e) => u == Raw ? Reply(RawBody(New, hash)) : Reply(null, 429));
            Check(rawOnly.Check(true, none).HasUpdate, "official raw available");
            foreach (int status in new[] { 403, 404, 503, 429, 200 })
            {
                var check = Fake((u,e) => u == Raw ? Reply(RawBody("2.0.0", hash)) : Reply("broken", status));
                Check(check.Check(true, none).State == UpdateState.Unknown, "stale raw only " + status);
            }
            var mirror = Fake((u,e) => u == ApiUrl ? Reply(Api("2.0.0", hash)) :
                u.Contains("proxy") ? Reply(RawBody("99.0.0", hash)) : Reply(null, 404));
            Check(mirror.Check(true, none).State == UpdateState.Unknown, "unverified 99");
            var mirrorsOnly = Fake((u,e) => u.Contains("proxy") ? Reply(RawBody(New, hash)) : Reply(null, 403));
            Check(!mirrorsOnly.Check(true, none).HasUpdate, "mirrors cannot authorize");
            var checkCurrent = Fake((u,e) => u == ApiUrl ? Reply(Api(New, hash)) : Reply(null, 404), New);
            Check(checkCurrent.Check(true, none).State == UpdateState.Current, "official current");
            var upload = Fake((u,e) => u == ApiUrl ? Reply(Api(New, hash).Replace("uploaded", "starter")) : Reply(null, 404));
            Check(upload.Check(true, none).State == UpdateState.Publishing, "upload unfinished");
            var conflict = Fake((u,e) => Reply(u == ApiUrl ? Api(New, hash) : RawBody(New, other)));
            Check(conflict.Check(true, none).State == UpdateState.Conflict, "official conflict");
            var lag = Fake((u,e) => Reply(u == ApiUrl ? Api("2.10.0", hash) : RawBody("2.9.0", other)), "2.9.0");
            Check(lag.Check(true, none).LatestVersion == "2.10.0", "lagging manifest");
            var oldCache = Fake((u,e) => Reply(u == ApiUrl ? Api(New, hash) : RawBody(New, hash)), "2.1.0");
            Check(oldCache.Check(true, none).State == UpdateState.Unknown, "never downgrade");
        }

        private static void Cache()
        {
            int step = 0, conditional = 0, calls = 0;
            string version = "2.0.1", digest = hash;
            var checker = Fake((u, e) =>
            {
                Interlocked.Increment(ref calls);
                string tag = u == ApiUrl ? "api" : "raw";
                if (e != null)
                {
                    if (e == tag) Interlocked.Increment(ref conditional);
                    return Reply(null, 304);
                }
                if (step == 0) return Reply(null, 304);
                return Reply(u == ApiUrl ? Api(version, digest) : RawBody(version, digest), 200, tag);
            });
            Check(checker.Check(false, none).State == UpdateState.Unknown && calls >= 4, "304 no cache");
            step++;
            var first = checker.Check(true, none);
            Check(first.HasUpdate, "warm cache");
            var cached = checker.Check(false, none);
            Check(cached.HasUpdate && cached.Release.Sha256 == hash && conditional == 2, "304 per URL");
            version = New;
            var refreshed = checker.Check(true, none);
            Check(refreshed.LatestVersion == New && refreshed.Release.Notes == "notes " + New && conditional == 2,
                "retry refreshes notes and version");
            digest = other;
            Check(checker.Check(true, none).State == UpdateState.Conflict, "same version different hash");
            version = "2.0.0";
            Check(checker.Check(true, none).State == UpdateState.Unknown, "no stale overwrite");

            int round = 0;
            var entered = new ManualResetEventSlim(false);
            var slow = new UpdateChecker((u,e,f,p,t) =>
            {
                if (round == 0) { entered.Set(); Thread.Sleep(600); return Reply(Api("9.0.0", hash)); }
                return Reply(u == ApiUrl ? Api(New, hash) : RawBody(New, hash));
            }, "2.0.0", 120);
            var clock = Stopwatch.StartNew();
            var pending = Task.Run(() => slow.Check(false, none));
            Check(entered.Wait(2000), "slow request started");
            Check(!slow.Check(true, none).HasUpdate, "single flight");
            Check(pending.Result.State == UpdateState.Unknown && clock.ElapsedMilliseconds < 550, "deadline");
            round++;
            Check(slow.Check(true, none).HasUpdate, "next check");
            Thread.Sleep(620);
            Check(slow.Check(false, none).LatestVersion == New, "late results ignored");
        }

        private static UpdateDownloadResult Download(UpdateChecker checker, UpdateCheckResult info, UpdateRequest get,
            CancellationToken token)
        {
            return UpdateDownloader.DownloadAndVerify(checker, info, old, (n,m) => {}, token, get);
        }

        private static void Downloads()
        {
            string name = Asset(New);
            Check(UpdateDownloader.ParseExpectedSha256(hash + " *" + name, name) == hash, "exact name");
            foreach (string bad in new[] { hash + "  wrong.exe", hash + "  x/" + name,
                hash + "  " + name + "\n" + other + "  " + name, "bad  " + name })
                Check(UpdateDownloader.ParseExpectedSha256(bad, name) == "", "reject checksum ambiguity");
            int sumHits = 0, downloads = 0;
            string digest = hash;
            string sums = null;
            var checker = Fake((u,e) =>
            {
                if (u == ApiUrl || u == AppMeta.TagApi(Version.Parse(New))) return Reply(Api(New, digest));
                if (u == BaseUrl(New) + "SHA256SUMS.txt") { sumHits++; return Reply(sums, sums == null ? 503 : 200); }
                return Reply(null, 403);
            });
            var info = checker.Check(true, none);
            byte[] data = package;
            UpdateRequest send = (u,e,f,p,t) =>
            {
                downloads++;
                f.Write(data, 0, data.Length);
                return Reply();
            };
            var result = Download(checker, info, send, none);
            Check(result.Success && result.VerifiedSha256 == hash && sumHits == 0, "digest with sums unavailable");
            File.Delete(result.FilePath);
            digest = null;
            var missing = Fake((u,e) => (u == ApiUrl || u.Contains("/tags/")) ? Reply(Api(New, null)) :
                u.Contains("proxy") ? Reply(RawBody(New, hash)) : Reply(null, 503));
            var missingInfo = missing.Check(true, none);
            result = Download(missing, missingInfo, send, none);
            Check(!result.Success && result.ErrorMessage.Contains("校验信息") && downloads == 1, "no download before digest");
            bool rolled = false;
            int rawAfterRoll = 0;
            var fresh = new UpdateChecker((u,e,f,p,t) =>
            {
                if (u == ApiUrl) return Reply(Api(New, null));
                if (u == Raw)
                {
                    if (rolled) { rawAfterRoll++; return Reply(RawBody("2.1.0", other)); }
                    return Reply(null, 404);
                }
                if (u == BaseUrl(New) + "SHA256SUMS.txt") return Reply(hash + "  " + name);
                return Reply(null, 403);
            }, "2.0.0");
            var pinned = fresh.Check(true, none);
            rolled = true;
            int attempts = 0;
            result = Download(fresh, pinned, (u,e,f,p,t) =>
            {
                if (!u.EndsWith(BaseUrl(New) + name)) return Reply(null, 404);
                if (attempts++ == 0) { f.WriteByte(1); return Reply(null, 503); }
                return send(u,e,f,p,t);
            }, none);
            Check(result.Success && attempts == 2 && result.VerifiedSha256 == hash && rawAfterRoll == 0, "same target on mirror");
            File.Delete(result.FilePath);
            sums = other + "  " + name;
            int before = downloads;
            var refreshed = checker.Check(true, none);
            var conflict = Download(checker, refreshed, send, none);
            Check(!conflict.Success && conflict.ErrorMessage.Contains("发生变化") && downloads == before,
                "resolved checksum changed on retry");
            data = new byte[] { 77, 90 };
            result = Download(checker, info, send, none);
            Check(!result.Success && !File.Exists(result.FilePath), "truncated");
            data = (byte[])package.Clone();
            data[100] ^= 1;
            result = Download(checker, info, send, none);
            Check(!result.Success && result.ErrorMessage.Contains("不一致") && !File.Exists(result.FilePath), "tampered");
            result = Download(checker, info, (u,e,f,p,t) => Reply(null, 503), none);
            Check(!result.Success && result.ErrorMessage.Contains("下载失败") && !File.Exists(result.FilePath), "offline");
            using (var cancel = new CancellationTokenSource())
            {
                result = Download(checker, info, (u,e,f,p,t) => { f.WriteByte(77); cancel.Cancel(); return Reply(); }, cancel.Token);
                Check(!result.Success && !File.Exists(result.FilePath), "cancelled");
            }
            File.SetAttributes(old, FileAttributes.ReadOnly);
            try
            {
                result = Download(checker, info, send, none);
                Check(!result.Success && result.ErrorMessage.Contains("不可写"), "readonly");
            }
            finally { File.SetAttributes(old, FileAttributes.Normal); }
            bool interrupted = false;
            try { UpdateTransport.ReadBody(new MemoryStream(data), data.Length+1, Stream.Null, null, none, Reply()); }
            catch (EndOfStreamException) { interrupted = true; }
            Check(interrupted, "unexpected EOF");
            Check(File.ReadAllText(old) == "original" && Directory.GetFiles(Path.GetDirectoryName(old)).Length == 1, "old intact");
        }

        private static void PumpUntil(Func<bool> done)
        {
            var elapsed = Stopwatch.StartNew();
            while (!done() && elapsed.ElapsedMilliseconds < 3000)
            {
                Application.DoEvents();
                Thread.Sleep(5);
            }
            Check(done(), "dialog responded");
        }

        private static void Dialog()
        {
            int downloads = 0, refreshes = 0;
            bool closing = false;
            string version = "2.0.1";
            var checker = new UpdateChecker((u,e,f,p,t) =>
            {
                if (f == null) return Reply(u == ApiUrl ? Api(version, hash) : RawBody(version, hash));
                Interlocked.Increment(ref downloads);
                if (closing) t.WaitHandle.WaitOne(2000);
                return Reply(null, 503);
            }, "2.0.0");
            var info = checker.Check(true, none);
            using (var dialog = new UpdateAvailableDialog(1, null, info, checker,
                r => { refreshes++; info = r; }, () => { throw new Exception("unexpected restart"); }))
            {
                const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
                var type = dialog.GetType();
                var handle = dialog.Handle;
                Func<string,Control> find = key => (Control)type.GetField(key, flags).GetValue(dialog);
                Action click = () => type.GetMethod("StartInAppUpdate", flags).Invoke(dialog, null);
                click();
                click();
                PumpUntil(() => find("_btnAction").Enabled);
                Check(dialog.NeedsRetry && downloads == 4 && find("_btnAction").Text == "重试更新", "double click coalesced");
                version = New;
                click();
                PumpUntil(() => find("_btnAction").Enabled);
                Check(!dialog.NeedsRetry && downloads == 4 && refreshes == 1 && info.LatestVersion == New &&
                    find("_title").Text.Contains(New) && find("_subtitle").Text.Contains(New) &&
                    find("_txtNotes").Text.Contains(New), "retry waits for confirmation");
                closing = true;
                click();
                PumpUntil(() => downloads == 5);
                dialog.Close();
                PumpUntil(() => dialog.IsDisposed);
                Check(downloads == 5 && refreshes == 1 &&
                    Directory.GetFiles(AppDomain.CurrentDomain.BaseDirectory, "GuardTests.exe.*.new").Length == 0, "close cleanup");
            }
        }

        internal static void Run(Action<bool,string> verify)
        {
            assert = verify;
            package[0] = 77;
            package[1] = 90;
            using (var sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(package)).Replace("-", "").ToLowerInvariant();
            var folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            old = Path.Combine(folder, "original.exe");
            File.WriteAllText(old, "original");
            try
            {
                Versions();
                Selection();
                Cache();
                Downloads();
                Dialog();
                string privateText = "private-user password=42 192.0.2.42 112233445566 https://example.invalid/?sig=secret C:\\private";
                var diag = Fake((u,e) => new UpdateResponse { Host = new Uri(u).Host, Status = 403, Remaining = 0,
                    Text = privateText, ETag = privateText, Age = 120, Error = "HTTP" }).Check(true, none).Trace.Report();
                Check(diag.Contains("Remaining=0") && diag.Contains("Age=120") && diag.Contains("HTTP=403"), "diagnostic fields");
                foreach (var secret in privateText.Split(' ')) Check(!diag.Contains(secret), "diagnostic redaction");
                Console.WriteLine("Update checks passed: " + count);
            }
            finally { File.Delete(old); Directory.Delete(folder); }
        }
    }
}

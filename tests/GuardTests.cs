using System;
using System.Collections.Generic;
using System.Threading;

namespace CampusNetGuard
{
    internal static class GuardTests
    {
        private static int count;

        private static void Check(bool ok, string name)
        {
            if (!ok) throw new Exception(name);
            count++;
        }

        private static void State(int code, string text, PortalState expected)
        {
            Dictionary<string, object> data;
            Check(CampusNetwork.Classify(code, text, out data) == expected, "status: " + text);
        }

        private static void Diagnostics()
        {
            Check(!NetworkDiagnostics.IsUsableAddress(System.Net.IPAddress.Loopback), "loopback");
            Check(!NetworkDiagnostics.IsUsableAddress(System.Net.IPAddress.Parse("169.254.1.3")), "link-local");
            Check(!NetworkDiagnostics.IsUsableAddress(System.Net.IPAddress.IPv6Loopback), "IPv6 is not IPv4");
            Check(NetworkDiagnostics.IsUsableAddress(System.Net.IPAddress.Parse("192.0.2.42")), "IPv4");
            var disconnected = DiagnosticReport.Create(false, null, 0, PortalState.Unknown);
            Check(disconnected.Marks[0] == CheckMark.Attention && disconnected.Marks[1] == CheckMark.Skipped, "no link");
            var noIp = DiagnosticReport.Create(true, false, 0, PortalState.Unknown);
            Check(noIp.Marks[1] == CheckMark.Attention && noIp.Marks[2] == CheckMark.Skipped, "no address");
            var timeout = DiagnosticReport.Create(true, true, 0, PortalState.Unreachable);
            Check(timeout.Marks[2] == CheckMark.Attention && timeout.Marks[3] == CheckMark.Skipped, "gateway timeout");
            var maintenance = DiagnosticReport.Create(true, true, 503, PortalState.Unreachable);
            Check(maintenance.Marks[2] == CheckMark.Passed && maintenance.Marks[3] == CheckMark.Attention &&
                  maintenance.Marks[4] == CheckMark.Skipped && maintenance.ToShareText().Contains("503"), "503 is a response");
            Check(DiagnosticReport.Create(true, true, 200, PortalState.Unknown).Marks[4] == CheckMark.Skipped, "unknown session");
            var offline = DiagnosticReport.Create(true, true, 200, PortalState.Offline);
            Check(offline.Marks[4] == CheckMark.Attention && !offline.Advice.Contains("密码"), "offline without inferring bad password");
            Dictionary<string, object> ignored;
            var state = CampusNetwork.Classify(200,
                @"dr1002({""result"":1,""uid"":""fakeUser42"",""ss4"":""112233445566"",""v46ip"":""192.0.2.42"",""msg"":""fakeSecret""})", out ignored);
            var online = DiagnosticReport.Create(true, true, 200, state);
            Check(online.Marks[4] == CheckMark.Passed, "online");
            var shared = online.ToShareText();
            foreach (string secret in new string[] { "fakeUser42", "112233445566", "192.0.2.42", "fakeSecret", "dr1002" })
                Check(!shared.Contains(secret), "sensitive field");
            bool cancelled = false;
            try { NetworkDiagnostics.Run("", 0, new CancellationToken(true)); }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled, "cancelled diagnostics");
        }

        [STAThread]
        public static void Main()
        {
            Diagnostics();
            State(200, @"  dr1002({""result"":1,""actt"":22}) ", PortalState.Online);
            State(200, @"dr1002({""result"":""0"",""v46ip"":""192.0.2.2""});", PortalState.Offline);
            State(200, "{}", PortalState.Unknown);
            State(200, "dr1002({})", PortalState.Unknown);
            State(200, "dr1002({broken})", PortalState.Unknown);
            State(200, @"dr1002({""result"":null})", PortalState.Unknown);
            State(200, @"dr1002({""result"":false})", PortalState.Unknown);
            State(200, @"dr1002({""result"":""unknown""})", PortalState.Unknown);
            State(200, @"dr1002({""result"":2})", PortalState.Unknown);
            State(200, @"other({""result"":0})", PortalState.Unknown);
            State(200, @"<html>dr1002({""result"":0})</html>", PortalState.Unknown);
            State(302, @"dr1002({""result"":0})", PortalState.Unknown);
            State(503, @"{""error"":""maintenance""}", PortalState.Unreachable);
            State(500, @"dr1002({""result"":0})", PortalState.Unreachable);
            State(0, "", PortalState.Unreachable);

            Check(CampusNetwork.OnlineLogMessage(PortalState.Unreachable, true) == "已恢复连接认证网关，校园网在线。", "silent recovery log");
            Check(CampusNetwork.OnlineLogMessage(PortalState.Online, true) == null, "silent online no spam");
            Check(CampusNetwork.OnlineLogMessage(PortalState.Unknown, true) == null, "silent unknown no spam");
            Check(CampusNetwork.OnlineLogMessage(PortalState.Offline, true) == null, "silent offline no spam");
            Check(CampusNetwork.OnlineLogMessage(PortalState.Unreachable, false) == "检测结果：校园网在线。", "explicit check log");
            Check(CampusNetwork.OnlineLogMessage(PortalState.Online, false) == "检测结果：校园网在线。", "explicit online log");

            string sampleHash = "adbfbc37d7356fd5b981b78d5110302fa350e4adc9229ff187c44d299642f416";
            Check(UpdateChecker.ParseAssetDigestSha256("sha256:" + sampleHash.ToUpperInvariant()) == sampleHash, "parse github digest");
            Check(UpdateChecker.ParseAssetDigestSha256("SHA256: " + sampleHash) == sampleHash, "parse digest with space");
            Check(UpdateChecker.ParseAssetDigestSha256(sampleHash) == sampleHash, "parse bare sha256");
            Check(UpdateChecker.ParseAssetDigestSha256("sha256:invalid") == "", "reject bad digest");
            Check(UpdateChecker.ParseAssetDigestSha256("") == "", "reject empty digest");
            UpdateTests.Run(Check);
            StatisticsTests.Run(Check);

            var retry = new RetryPolicy();
            DateTime now = DateTime.UtcNow;
            foreach (int delay in new int[] { 5, 15, 30, 60, 300, 300 })
            {
                Check(retry.Fail(now) == delay, "retry delay");
                Check(!retry.IsDue(now.AddSeconds(delay - 1), now, 30), "early retry");
                Check(retry.IsDue(now.AddSeconds(delay), now, 300), "retry blocked by poll interval");
                now = now.AddSeconds(delay);
            }
            retry.Reset();
            Check(!retry.IsDue(now, now, 60) && retry.Fail(now) == 5, "reset");

            var client = new DrComClient("invalid.invalid", 801, CancellationToken.None);
            foreach (PortalState state in new PortalState[] { PortalState.Unknown, PortalState.Online, PortalState.Unreachable })
                Check(!client.Login("dummy", "dummy", new PortalStatus { State = state }, null).Success, "unsafe login");
            using (var cts = new CancellationTokenSource())
            {
                var cancelled = new DrComClient("", 0, cts.Token);
                cts.Cancel();
                bool stopped = false;
                try { cancelled.Login("dummy", "dummy", new PortalStatus { State = PortalState.Offline }, null); }
                catch (OperationCanceledException) { stopped = true; }
                Check(stopped, "cancel before login");
            }

            var stats = new DailyStatistics();
            DateTime t = new DateTime(2026, 1, 1, 23, 59, 50);
            stats.Observe(t, PortalState.Online, false);
            stats.Sample(t.AddSeconds(8));
            Check(stats.OnlineTicks == TimeSpan.FromSeconds(8).Ticks, "online time");
            stats.Observe(t.AddSeconds(12), PortalState.Offline, true);
            stats.Observe(t.AddSeconds(13), PortalState.Offline, true);
            Check(stats.OnlineTicks == TimeSpan.FromSeconds(2).Ticks && stats.Drops == 1, "midnight & dedup");
            stats.BeginReconnect(t.AddSeconds(14));
            stats.Reconnected(t.AddSeconds(15));
            Check(stats.Attempts == 1 && stats.Successes == 1 && stats.LastReconnect != null, "recovery");
            stats.Observe(t.AddSeconds(16), PortalState.Online, false);
            stats.Observe(t.AddSeconds(18), PortalState.Offline, false);
            stats.Observe(t.AddSeconds(21), PortalState.Unreachable, true);
            Check(stats.Drops == 1 && stats.OnlineTicks == TimeSpan.FromSeconds(4).Ticks, "manual logout");
            stats.Sample(t.AddDays(2));
            Check(stats.Attempts == 0 && stats.Successes == 0 && stats.LastReconnect == null && stats.Drops == 0, "new day");

            var kicks = new RapidKickTracker();
            for (int n = 1; n <= 5; n++)
            {
                kicks.OnLoginSucceeded(now);
                now = now.AddSeconds(60);
                var ev = kicks.EvaluateOfflineDuringGuard(now, 60);
                Check(ev.Count == n && ev.ShouldFuse == (n == 5), "fuse");
                Check(!kicks.EvaluateOfflineDuringGuard(now, 60).IsRapidKick, "duplicate kick");
            }

            PortalParamsAndNicTests();
            Console.WriteLine("Guard tests passed: " + count);
        }

        private static void PortalParamsAndNicTests()
        {
            // 1. Real 1.1.1.1 captive portal redirect HTML with nasip & wlanacname
            string html = "<script>window.location.href='http://172.22.184.89/?wlanuserip=10.32.0.17&wlanusermac=AA-BB-CC-DD-A7-27&nasip=172.168.1.254&wlanacname=RGZN-BRAS&vlanid=0';</script>";
            RedirectParams parsed;
            Check(DrComClient.TryExtractRedirectParams("172.22.184.89", "", html, out parsed) &&
                parsed.WlanAcIp == "172.168.1.254" &&
                parsed.WlanAcName == "RGZN-BRAS" &&
                parsed.ClientIp == "10.32.0.17" &&
                parsed.ClientMac == "aabbccdda727" &&
                parsed.VlanId == "0", "parse 1.1.1.1 redirect body");

            // 2. Partial AC redirect (acip only, no acname) keeps WlanAcName empty instead of leaking preset
            RedirectParams acOnly;
            Check(DrComClient.TryExtractRedirectParams("172.22.184.89", "http://172.22.184.89/?wlanacip=172.168.1.254", "", out acOnly) &&
                acOnly.WlanAcIp == "172.168.1.254" &&
                acOnly.WlanAcName == "", "paired AC without preset mixing");

            // 3. Reject untrusted non-portal HTML & reject invalid / VPN / zero-MAC values
            RedirectParams ignored;
            Check(!DrComClient.TryExtractRedirectParams("172.22.184.89", "", "<a href='http://www.w3.org/TR/xhtml1/?foo=bar'>x</a>", out ignored), "reject unrelated html url");
            RedirectParams badFields;
            Check(DrComClient.TryExtractRedirectParams("172.22.184.89", "http://172.22.184.89/?wlanuserip=198.18.0.1&wlanusermac=000000000000&nasip=127.0.0.1&wlanacname=RGZN-BRAS", "", out badFields) &&
                badFields.ClientIp == "" && badFields.ClientMac == "" && badFields.WlanAcIp == "" && badFields.WlanAcName == "RGZN-BRAS", "filter invalid ip/mac");

            // 4. Multi-NIC + VPN exact IP-to-MAC matching
            var nics = new LocalNicInfo[]
            {
                new LocalNicInfo { Name = "iKuuuVPN", Ip = "198.18.0.1", Mac = "001122334455", HasGateway = true, IsVirtual = true, Metric = 0 },
                new LocalNicInfo { Name = "WiFi", Ip = "10.37.7.2", Mac = "112233447441", HasGateway = true, IsWireless = true, IsVirtual = false, Metric = 45 },
                new LocalNicInfo { Name = "Ethernet", Ip = "10.32.0.17", Mac = "aabbccdda727", HasGateway = true, IsWireless = false, IsVirtual = false, Metric = 25 }
            };
            string ip, mac, src;
            DrComClient.MatchNicForIp(nics, "10.32.0.17", out ip, out mac, out src);
            Check(ip == "10.32.0.17" && mac == "aabbccdda727" && src == "同IP网卡", "exact wired nic match");

            DrComClient.MatchNicForIp(nics, "10.37.7.2", out ip, out mac, out src);
            Check(ip == "10.37.7.2" && mac == "112233447441" && src == "同IP网卡", "exact wifi nic match");

            DrComClient.MatchNicForIp(nics, "10.99.99.9", out ip, out mac, out src);
            Check(ip == "10.99.99.9" && mac == "" && src == "未匹配网卡", "unknown ip never borrows unrelated mac");

            DrComClient.MatchNicForIp(nics, "", out ip, out mac, out src);
            Check(ip == "10.32.0.17" && mac == "aabbccdda727" && src == "回退网卡", "fallback skips vpn and picks physical ethernet");

            // 5. Gateway numeric code 512 vs real password error classification
            Check(!DrComClient.IsLikelyPasswordMessage("512"), "512 is gateway rejection not password message");
            Check(!DrComClient.IsLikelyPasswordMessage("终端数超限"), "device limit not password message");
            Check(DrComClient.IsLikelyPasswordMessage("账号或密码错误"), "cn password error");
            Check(DrComClient.IsLikelyPasswordMessage("LDAP auth error"), "ldap error");
            Check(DrComClient.IsLikelyPasswordMessage(""), "empty ret_code=1 treated as credential");
            Check(!DrComClient.IsValidUsableIPv4("198.18.0.1") && !DrComClient.IsValidUsableIPv4("169.254.138.64") && DrComClient.IsValidUsableIPv4("172.168.1.254"), "usable ipv4 validation");
            Check(DrComClient.NormalizeValidMac("00-00-00-00-00-00") == "" && DrComClient.NormalizeValidMac("AA:BB:CC:DD:A7:27") == "aabbccdda727", "mac normalization");

            // 6. Default autostart and first-run visible password policy
            Check(AppConfig.CreateDefault().StartWithWindows, "default autostart enabled");
            Check(!ConfigStore.ShouldMaskPasswordInitially(""), "empty password visible on first input");
            Check(!ConfigStore.ShouldMaskPasswordInitially(null), "null password visible on first input");
            Check(ConfigStore.ShouldMaskPasswordInitially("demo-pass"), "saved password masked by default");
        }
    }
}

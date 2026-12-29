using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Threading;
using System.Windows.Forms;
using System.Web.Script.Serialization;

namespace CampusNetGuard
{
    // Compiled only by upgrade.py, with isolated config storage and loopback requests.
    internal static class UpgradeFixture
    {
        static readonly string dir = AppDomain.CurrentDomain.BaseDirectory;
        static string At(string name) { return Path.Combine(dir, name); }

        public static string Local(string url)
        {
            return "http://127.0.0.1:" + Environment.GetEnvironmentVariable("FIXTURE_PORT") + "/" + Uri.EscapeDataString(url);
        }

        [STAThread]
        static int Main(string[] args)
        {
            try
            {
                WebRequest.DefaultWebProxy = null;
                if (args.Length == 0 || args[0] == "--update-started")
                {
                    if (File.Exists(At("crash")) && args.Length == 2) return 5;
                    if (File.Exists(At("hang")) && args.Length == 2) Thread.Sleep(60000);
                    var config = ConfigStore.Load();
                    if (!config.GuardEnabled || config.Username != "fixture" || config.CheckIntervalSeconds != 90 ||
                        ConfigStore.DecryptPassword(config.PasswordEncrypted) != "test-pass" ||
                        DailyStatistics.Load().Successes != 4 || File.ReadAllText(At("autostart")) != Application.ExecutablePath)
                        throw new Exception("settings mismatch");
#if !LEGACY
                    if (args.Length == 2)
                    {
                        if (!File.Exists(Application.ExecutablePath + "." + args[1] + ".bak")) throw new Exception("backup missing");
                        using (var control = new Control())
                        {
                            control.CreateControl();
                            control.BeginInvoke(new Action(delegate
                            {
                                SelfUpdate.ConfirmStartup(args);
                                Application.ExitThread();
                            }));
                            Application.Run();
                        }
                        Thread.Sleep(1800);
                    }
#endif
                    File.AppendAllText(At("booted"), AppMeta.CurrentVersion + "\n");
                    return 0;
                }

                var c = AppConfig.CreateDefault();
                c.GuardEnabled = true;
                c.Username = "fixture";
                c.CheckIntervalSeconds = 90;
                c.PasswordEncrypted = ConfigStore.EncryptPassword("test-pass");
                ConfigStore.Save(c);
                File.WriteAllText(At("autostart"), Application.ExecutablePath);
                File.WriteAllText(Path.Combine(ConfigStore.DataDir, "statistics.json"),
                    new JavaScriptSerializer().Serialize(new DailyStatistics { Day = DateTime.Today.ToString("yyyy-MM-dd"), Successes = 4 }));
                if (args[0] == "manual") return 0;
#if LEGACY
                var info = UpdateChecker.CheckLatest(null);
                if (args[0] == "stale")
                    return !info.HasUpdate && info.LatestVersion == "2.0.0" ? 0 : 1;
                if (!info.HasUpdate) throw new Exception("legacy discovery");
                var dl = UpdateDownloader.DownloadAndVerify(info, At("download.exe"), null, null);
                if (args[0] == "missing")
                    return !dl.Success && dl.ErrorMessage.Contains("校验文件下载失败") ? 0 : 2;
                string error;
                if (!dl.Success || dl.VerifiedSha256 == null) throw new Exception(dl.ErrorMessage);
                if (!UpdateDownloader.LaunchSelfReplaceScript(dl.FilePath, Application.ExecutablePath,
                    Process.GetCurrentProcess().Id, out error)) throw new Exception(error);
#else
                var checker = new UpdateChecker();
                var info = checker.Check(true, CancellationToken.None);
                if (!info.HasUpdate || info.LatestVersion != Environment.GetEnvironmentVariable("FIXTURE_TARGET"))
                    throw new Exception(info.Message + info.Trace.Report());
                if (args[0] == "dialog")
                {
                    // Run the same async UI handoff as a click, without showing a real update window.
                    bool restart = false;
                    using (var dialog = new UpdateAvailableDialog(1, null, info, checker, r => {}, () => restart = true))
                    {
                        var handle = dialog.Handle;
                        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic |
                            System.Reflection.BindingFlags.Instance;
                        typeof(UpdateAvailableDialog).GetMethod("StartInAppUpdate", flags).Invoke(dialog, null);
                        var clock = Stopwatch.StartNew();
                        while (!restart && !dialog.NeedsRetry && clock.ElapsedMilliseconds < 20000)
                        {
                            Application.DoEvents();
                            Thread.Sleep(10);
                        }
                        if (!restart || dialog.CancelBeforeExit()) throw new Exception("dialog handoff: " + info.Trace.Report());
                    }
                    return 0;
                }
                if (args[0] == "cache")
                {
                    info = checker.Check(false, CancellationToken.None);
                    if (!info.HasUpdate || !info.Trace.Report().Contains("HTTP=304")) throw new Exception("conditional GET");
                }
                var dl = UpdateDownloader.DownloadAndVerify(checker, info, Application.ExecutablePath,
                    (n,m) => {}, CancellationToken.None, UpdateTransport.Get);
                if (!dl.Success) throw new Exception(dl.ErrorMessage + info.Trace.Report());
                var id = Guid.NewGuid().ToString("N");
#if OLD_WORKER
                if (!SelfUpdate.LaunchSelfReplaceScript(dl, id, CancellationToken.None))
                    throw new Exception("worker failed to initialize");
#else
                int expected = 0;
                if (args[0] == "prepare-changed") { File.AppendAllText(dl.FilePath, "changed"); expected = 42; }
                if (args[0] == "prepare-missing") { File.Delete(dl.FilePath); expected = 46; }
                if (args[0] == "prepare-locked") expected = 44;
                string error;
                using (var held = expected == 44 || args[0] == "prepare-released"
                    ? File.Open(dl.FilePath, FileMode.Open, FileAccess.Read, FileShare.None) : null)
                {
                    if (args[0] == "prepare-released")
                        System.Threading.Tasks.Task.Run(delegate { Thread.Sleep(1200); held.Dispose(); });
                    error = SelfUpdate.PrepareReplacement(dl, id, CancellationToken.None, info);
                }
                if (expected != 0)
                {
                    var report = info.Trace.Report();
                    if (error != SelfUpdate.PreparationError(expected) || !report.Contains("exit=" + expected + " ")
                        || report.Contains(dir) || report.Contains(dl.VerifiedSha256))
                        throw new Exception("wrong preparation diagnostic: " + report);
                    if (!UpdateDownloader.Delete(dl.FilePath)) throw new Exception("staging cleanup failed");
                    return 0;
                }
                if (error != null) throw new Exception(error + info.Trace.Report());
#endif
                if (args[0] == "changed") File.AppendAllText(dl.FilePath, "changed");
                if (args[0] == "no-commit")
                {
                    for (int i = 0; i < 180 && File.Exists(dl.FilePath); i++) Thread.Sleep(100);
                    if (File.Exists(dl.FilePath)) throw new Exception("worker did not expire");
                    return 0;
                }
                if (!SelfUpdate.Commit(id)) throw new Exception("commit");
                if (args[0] == "slow-exit" || args[0] == "exit-timeout")
                {
                    Thread.Sleep(args[0] == "slow-exit" ? 1600 : 21000);
                    if (File.Exists(Application.ExecutablePath + "." + id + ".bak") ||
                        (args[0] == "slow-exit" && !File.Exists(dl.FilePath)))
                        throw new Exception("replacement before original exited");
                }
#endif
                return 0;
            }
            catch (Exception ex)
            {
                File.WriteAllText(At("error"), ex.ToString());
                return 3;
            }
        }
    }
}

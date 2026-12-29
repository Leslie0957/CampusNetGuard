using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace CampusNetGuard
{
    internal static class SelfUpdate
    {
        // Fixed messages only. This shared journal must survive the UI process exiting.
        private static string JournalPath()
        {
            try { return Path.Combine(ConfigStore.DataDir, "update.log"); }
            catch (Exception) { return ""; }
        }

        private static void Record(string id, string message, bool begin = false)
        {
            try
            {
                string path = JournalPath();
                if (path.Length == 0) return;
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [" + id.Substring(0, 8) +
                    "] " + message + Environment.NewLine;
                if (begin && File.Exists(path) && new FileInfo(path).Length >= 128 * 1024)
                    File.WriteAllText(path, line);
                else File.AppendAllText(path, line);
            }
            catch (Exception) { } // Diagnostics must never block the update.
        }

        // Called only after the main window has initialized and the message loop is running.
        public static void ConfirmStartup(string[] args)
        {
            Guid id;
            if (args.Length != 2 || args[0] != "--update-started" || !Guid.TryParseExact(args[1], "N", out id)) return;
            try
            {
                using (var ack = EventWaitHandle.OpenExisting(@"Local\CNG-started-" + id.ToString("N")))
                    if (ack.Set()) Record(id.ToString("N"), "v" + AppMeta.CurrentVersion + " 已发送启动确认");
            }
            catch (Exception ex) { Record(id.ToString("N"), "启动确认失败 code=" + ex.HResult); }
        }

        public static bool Commit(string id)
        {
            try
            {
                Record(id, "准备提交替换并退出旧版");
                using (var commit = EventWaitHandle.OpenExisting(@"Local\CNG-commit-" + id))
                    if (commit.Set()) return true;
                Record(id, "发送替换确认失败");
            }
            catch (Exception ex) { Record(id, "发送替换确认失败 code=" + ex.HResult); }
            return false;
        }

        internal static string PreparationError(int code)
        {
            switch (code)
            {
                case 41: return "运行路径不一致，请退出后重新打开。";
                case 42: return "更新包复核不一致，已停止安装。";
                case 43: return "当前程序已改变，请退出后重新检查更新。";
                case 44: return "更新文件仍被占用，请稍后重试。";
                case 45: return "无法读取更新文件，请检查访问权限。";
                case 46: return "更新文件已丢失，请重新下载。";
                case 47: return "无法读取更新文件，请检查磁盘后重试。";
                case 48: return "替换程序初始化失败，请复制诊断。";
                default: return "替换程序提前退出，请复制诊断。";
            }
        }

        // The caller still holds the original process open. Only Commit permits a replacement.
        public static string PrepareReplacement(UpdateDownloadResult download, string id, CancellationToken stop,
            UpdateCheckResult info)
        {
            string stage = "载入替换脚本";
            var timer = Stopwatch.StartNew();
            try
            {
                stop.ThrowIfCancellationRequested();
                Record(id, "v" + AppMeta.CurrentVersion + " -> v" + info.LatestVersion + " 下载完成，SHA-256 通过", true);
                string script;
                using (var reader = new StreamReader(typeof(SelfUpdate).Assembly.GetManifestResourceStream("Replace.ps1")))
                    script = reader.ReadToEnd();
                var start = new ProcessStartInfo
                {
                    FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    Arguments = "-NoProfile -NonInteractive -WindowStyle Hidden -Command \"& {\r\n" + script + "\r\n}\""
                };
                stage = "读取当前程序";
                start.EnvironmentVariables["CNG_TARGET"] = Application.ExecutablePath;
                start.EnvironmentVariables["CNG_STAGE"] = download.FilePath;
                start.EnvironmentVariables["CNG_HASH"] = download.VerifiedSha256;
                start.EnvironmentVariables["CNG_ORIGINAL"] = UpdateDownloader.ComputeFileSha256(Application.ExecutablePath);
                start.EnvironmentVariables["CNG_ID"] = id;
                start.EnvironmentVariables["CNG_LOG"] = JournalPath();
                start.EnvironmentVariables["CNG_PARENT"] = Process.GetCurrentProcess().Id.ToString();
                stage = "启动替换程序";
                Record(id, stage);
                using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\CNG-ready-" + id))
                using (var worker = Process.Start(start))
                {
                    stage = "等待替换程序就绪";
                    timer.Restart();
                    while (!stop.IsCancellationRequested && timer.ElapsedMilliseconds < 15000)
                    {
                        if (worker.HasExited)
                        {
                            string error = PreparationError(worker.ExitCode);
                            string detail = error + " exit=" + worker.ExitCode + " ms=" + timer.ElapsedMilliseconds;
                            Record(id, stage + " " + detail);
                            info.Trace.Add(stage, info.Release.Version, detail);
                            return error;
                        }
                        if (ready.WaitOne(100))
                        {
                            info.Trace.Add(stage, info.Release.Version, "就绪 ms=" + timer.ElapsedMilliseconds);
                            return null;
                        }
                    }
                    if (!worker.HasExited) worker.Kill();
                    stop.ThrowIfCancellationRequested();
                    Record(id, stage + "超时 ms=" + timer.ElapsedMilliseconds);
                    info.Trace.Add(stage, info.Release.Version, "超时 ms=" + timer.ElapsedMilliseconds);
                    return "替换程序就绪超时，请稍后重试。";
                }
            }
            catch (OperationCanceledException) { Record(id, stage + "已取消"); throw; }
            catch (Exception ex)
            {
                var systemError = ex as System.ComponentModel.Win32Exception;
                int code = systemError == null ? ex.HResult : systemError.NativeErrorCode;
                string detail = ex.GetType().Name + " code=" + code + " ms=" + timer.ElapsedMilliseconds;
                Record(id, stage + " " + detail);
                info.Trace.Add(stage, info.Release.Version, detail);
                return stage + "失败，已保留原版本。";
            }
        }
    }
}

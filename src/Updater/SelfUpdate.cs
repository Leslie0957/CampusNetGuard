using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace CampusNetGuard
{
    internal static class SelfUpdate
    {
        // Called only after the main window has initialized and the message loop is running.
        public static void ConfirmStartup(string[] args)
        {
            Guid id;
            if (args.Length != 2 || args[0] != "--update-started" || !Guid.TryParseExact(args[1], "N", out id)) return;
            try
            {
                using (var ack = EventWaitHandle.OpenExisting(@"Local\CNG-started-" + id.ToString("N")))
                    ack.Set();
            }
            catch (WaitHandleCannotBeOpenedException) { }
        }

        public static bool Commit(string id)
        {
            try
            {
                using (var commit = EventWaitHandle.OpenExisting(@"Local\CNG-commit-" + id))
                    return commit.Set();
            }
            catch (Exception) { return false; }
        }

        public static bool LaunchSelfReplaceScript(UpdateDownloadResult download, string id, CancellationToken stop)
        {
            try
            {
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
                start.EnvironmentVariables["CNG_TARGET"] = Application.ExecutablePath;
                start.EnvironmentVariables["CNG_STAGE"] = download.FilePath;
                start.EnvironmentVariables["CNG_HASH"] = download.VerifiedSha256;
                start.EnvironmentVariables["CNG_ORIGINAL"] = UpdateDownloader.ComputeFileSha256(Application.ExecutablePath);
                start.EnvironmentVariables["CNG_ID"] = id;
                start.EnvironmentVariables["CNG_PARENT"] = Process.GetCurrentProcess().Id.ToString();
                using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\CNG-ready-" + id))
                using (var worker = Process.Start(start))
                {
                    for (int i = 0; i < 80 && !stop.IsCancellationRequested && !worker.HasExited; i++)
                        if (ready.WaitOne(100)) return true;
                    if (!worker.HasExited) worker.Kill();
                }
            }
            catch (Exception) { }
            return false;
        }
    }
}

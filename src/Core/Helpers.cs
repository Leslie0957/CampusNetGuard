using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace CampusNetGuard
{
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
}

using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace CampusNetGuard
{
    internal static class StatisticsTests
    {
        private static Action<bool, string> check;
        private static int count;

        private static void Verify(bool ok, string message)
        {
            check(ok, "Statistics: " + message);
            count++;
        }

        public static void Run(Action<bool, string> assert)
        {
            check = assert;
            var folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "stats-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                Boundaries();
                Reports();
                LongHistory(folder);
                Persistence(folder);
                Card();
                Session();
                Log();
                Console.WriteLine("Statistics checks passed: " + count);
            }
            finally
            {
                foreach (string path in Directory.GetFiles(folder)) File.Delete(path);
                Directory.Delete(folder);
            }
        }

        private static void LongHistory(string folder)
        {
            var stats = DailyStatistics.Load(folder);
            DateTime start = new DateTime(2020, 1, 1);
            DateTime end = new DateTime(2026, 1, 1);
            int days = (end - start).Days;
            for (DateTime date = start; date < end; date = date.AddDays(1))
            {
                stats.Sample(date);
                stats.OnlineTicks = TimeSpan.FromHours(9).Ticks;
                stats.BeginReconnect(date.AddHours(3));
                stats.Reconnected(date.AddHours(3).AddSeconds(5));
            }
            stats.Save(true);
            stats = DailyStatistics.Load(folder);
            stats.Sample(end);
            var total = stats.Report(StatisticsPeriod.Total, end);
            Verify(total.OnlineTicks == TimeSpan.FromHours(days * 9).Ticks, "six years online");
            Verify(total.RecordedDays == days + 1 && total.Start == start && total.Successes == days, "six years continuity");
            Verify(total.LastReconnect == end.AddDays(-1).AddHours(3).AddSeconds(5), "latest historical reconnect");
            Verify(stats.Report(StatisticsPeriod.Month, start).Attempts == 31, "oldest month still accessible");
            Verify(stats.Report(StatisticsPeriod.Month, new DateTime(2020, 2, 1)).Attempts == 29, "historical leap month");
            Verify(new FileInfo(Path.Combine(folder, "statistics.json")).Length < 512, "constant live snapshot size");
            File.Delete(Path.Combine(folder, "statistics.json"));
            File.Delete(Path.Combine(folder, "statistics-history.json"));
        }

        private static void Boundaries()
        {
            var stats = new DailyStatistics();
            var start = new DateTime(2023, 12, 31, 23, 59, 55);
            stats.Observe(start, PortalState.Online, false);
            stats.BeginReconnect(start.AddSeconds(2));
            stats.Reconnected(start.AddSeconds(3));
            stats.Observe(start.AddSeconds(12), PortalState.Offline, true);
            var old = stats.Report(StatisticsPeriod.Week, start);
            var monday = stats.Report(StatisticsPeriod.Week, start.AddDays(1));
            Verify(old.Start == new DateTime(2023, 12, 25) && old.End == start.Date, "Monday through Sunday");
            Verify(old.OnlineTicks == 5 * TimeSpan.TicksPerSecond && old.Drops == 0, "before midnight");
            Verify(old.Attempts == 1 && old.Successes == 1 && old.LastReconnect == start.AddSeconds(3), "old week reconnect");
            Verify(monday.Start == new DateTime(2024, 1, 1) && monday.End == new DateTime(2024, 1, 7), "new week");
            Verify(monday.OnlineTicks == 7 * TimeSpan.TicksPerSecond && monday.Drops == 1 && monday.Successes == 0, "after midnight");
            Verify(stats.Report(StatisticsPeriod.Total, start).OnlineTicks == 12 * TimeSpan.TicksPerSecond, "midnight total");
            Verify(stats.Report(StatisticsPeriod.Month, start).OnlineTicks == old.OnlineTicks, "December boundary");
            Verify(stats.Report(StatisticsPeriod.Today, start).Drops == 1, "today follows local date");

            var later = start.AddDays(3);
            stats.Observe(later, PortalState.Online, false);
            stats.Sample(later.AddSeconds(31));
            stats.Observe(later.AddSeconds(32), PortalState.Unknown, false);
            stats.Sample(later.AddHours(4));
            Verify(stats.OnlineTicks == TimeSpan.TicksPerSecond, "sleep and unknown excluded");
            Verify(stats.Report(StatisticsPeriod.Total, later).RecordedDays == 4, "no synthetic days");
            Verify(stats.GetDay(start.AddDays(2)) == null, "unobserved date absent");
            stats.Sample(start);
            Verify(stats.OnlineTicks == 5 * TimeSpan.TicksPerSecond, "clock rollback restores day");
            stats.Sample(later.AddHours(5));
            Verify(stats.Report(StatisticsPeriod.Total, later).OnlineTicks == 13 * TimeSpan.TicksPerSecond,
                "clock rollback does not duplicate days");
        }

        private static void Reports()
        {
            var stats = new DailyStatistics();
            DateTime start = new DateTime(2024, 1, 29);
            for (int i = 0; i < 35; i++)
            {
                var date = start.AddDays(i);
                stats.Observe(date, PortalState.Online, false);
                stats.Observe(date.AddSeconds(20), PortalState.Offline, true);
                stats.BeginReconnect(date.AddSeconds(21));
                if (i % 2 == 0) stats.Reconnected(date.AddSeconds(22));
            }
            var feb = stats.Report(StatisticsPeriod.Month, new DateTime(2024, 2, 4));
            Verify(feb.Start.Day == 1 && feb.End.Day == 29 && feb.RecordedDays == 29, "leap month");
            Verify(feb.Drops == 29 && feb.Attempts == 29 && feb.Successes == 14, "monthly counts");
            Verify(feb.LastReconnect == new DateTime(2024, 2, 28, 0, 0, 22), "monthly last reconnect");
            var across = stats.Report(StatisticsPeriod.Week, start);
            Verify(across.End == new DateTime(2024, 2, 4) && across.Attempts == 7, "week crossing months");
            var empty = stats.Report(StatisticsPeriod.Month, start.AddMonths(-1));
            Verify(empty.RecordedDays == 0 && empty.OnlineTicks == 0 && empty.LastReconnect == null, "empty period");
            var all = stats.Report(StatisticsPeriod.Total, start);
            Verify(all.RecordedDays == 35 && all.Attempts == 35 && all.Successes == 18 && all.Drops == 35, "all days");
            Verify(all.OnlineTicks == 700 * TimeSpan.TicksPerSecond && all.Start == start && all.End == start.AddDays(34), "total span");
            stats.BeginReconnect(start.AddDays(34).AddMinutes(1));
            Verify(stats.Report(StatisticsPeriod.Total, start).Attempts == 36, "current edits reflected once");
            Verify(StatisticsPanel.Duration(TimeSpan.FromHours(120.5).Ticks) == "120时30分", "duration over 24h");
            Verify(StatisticsPanel.Duration(TimeSpan.FromMinutes(12).Ticks) == "12 分", "duration under 1h");
            Verify(StatisticsPanel.Duration(TimeSpan.FromSeconds(45).Ticks) == "45 秒", "duration under 1m");
        }

        private static void Persistence(string folder)
        {
            string current = Path.Combine(folder, "statistics.json");
            string archive = Path.Combine(folder, "statistics-history.json");
            string legacy = @"{""Day"":""2026-12-20"",""OnlineTicks"":72000000000,""Attempts"":3,
                ""Successes"":2,""Drops"":4,""LastReconnect"":""14:35:08""}";
            File.WriteAllText(current, legacy);
            var stats = DailyStatistics.Load(folder);
            var date = new DateTime(2026, 12, 28, 8, 0, 0);
            stats.Sample(date);
            stats.Save(false);
            Verify(File.Exists(archive), "archive saved on rollover");
            var total = stats.Report(StatisticsPeriod.Total, date);
            Verify(total.RecordedDays == 2 && total.Attempts == 3 && total.Successes == 2 && total.Drops == 4,
                "legacy stats preserved");
            Verify(total.LastReconnect == new DateTime(2026, 12, 20, 14, 35, 8), "legacy timestamp");
            Verify(stats.GetDay(date.AddDays(-1)) == null, "gap across restart");
            Verify(stats.Report(StatisticsPeriod.Week, date).Attempts == 0, "past week not in this week");
            string archived = File.ReadAllText(archive);
            Verify(archived.Contains("2026-12-20") && !archived.Contains("2026-12-28"), "finished days only");
            stats.Observe(date, PortalState.Online, false);
            stats.Sample(date.AddSeconds(8));
            stats.Reconnected(date.AddSeconds(9));
            stats.Save(true);
            Verify(File.ReadAllText(archive) == archived, "no duplicate snapshot");
            Verify(!File.ReadAllText(current).Contains("2026-12-20"), "current schema compatible");
            stats = DailyStatistics.Load(folder);
            stats.Sample(date.AddHours(5));
            Verify(stats.OnlineTicks == 9 * TimeSpan.TicksPerSecond, "restart excludes downtime");
            Verify(stats.Report(StatisticsPeriod.Total, date).Successes == 3, "history reloaded");

            // Simulate interruption after writing history, before replacing the live file.
            File.WriteAllText(current, legacy);
            stats = DailyStatistics.Load(folder);
            stats.Sample(date);
            stats.Save(true);
            Verify(stats.Report(StatisticsPeriod.Total, date).Successes == 2, "restart idempotence");

            File.WriteAllText(archive, "[" + legacy + "," + legacy + ",null,{\"Day\":\"bad\"}," +
                "{\"Day\":\"2026-12-21\",\"OnlineTicks\":-1}]");
            stats = DailyStatistics.Load(folder);
            stats.Sample(date);
            Verify(stats.Report(StatisticsPeriod.Total, date).RecordedDays == 2, "reject invalid rows and duplicates");
            stats.Sample(date.AddDays(1));
            stats.Save(true);
            File.WriteAllText(archive, "invalid");
            stats = DailyStatistics.Load(folder);
            stats.Sample(date.AddDays(1));
            Verify(stats.Report(StatisticsPeriod.Total, date).Attempts == 3, "recover last good history");
            File.WriteAllText(current, "{invalid");
            stats = DailyStatistics.Load(folder);
            stats.Sample(date.AddDays(2));
            Verify(stats.Report(StatisticsPeriod.Total, date).Attempts == 3, "bad current does not erase history");
        }

        private static void Session()
        {
            Verify(ScheduleHelper.FormatDuration(TimeSpan.FromSeconds(-1)) == "00:00:00", "negative clock drift");
            Verify(ScheduleHelper.FormatDuration(new TimeSpan(2, 3, 4, 5)) == "2 天 03:04:05", "multi-day session");
            var cfg = AppConfig.CreateDefault();
            var now = new DateTime(2026, 12, 29, 20, 0, 0, DateTimeKind.Local);
            cfg.GuardEnabled = false;
            Verify(ScheduleHelper.ComputeSessionNextText(cfg, now, DateTime.MinValue) == "未开启自动守护", "paused");
            cfg.GuardEnabled = cfg.AutoRecoverOnDrop = true;
            cfg.ScheduledRefreshEnabled = false;
            cfg.CheckIntervalSeconds = 60;
            Verify(ScheduleHelper.ComputeSessionNextText(cfg, now, now.ToUniversalTime().AddSeconds(-15))
                == "下次检测 20:00:45 · 每 60 秒", "next check");
            cfg.ScheduledRefreshEnabled = true;
            cfg.ScheduleDays = new[] { (int)now.AddDays(1).DayOfWeek };
            cfg.ScheduleHour = 4;
            cfg.ScheduleMinute = 5;
            Verify(ScheduleHelper.ComputeSessionNextText(cfg, now, DateTime.MinValue) == "定时刷新 明天 04:05", "scheduled refresh");
        }

        private static void Log()
        {
            using (var log = new RunLogBox { Width = 400 })
            {
                log.Height = log.MinimumSize.Height;
                log.CreateControl();
                for (int i = 1; i <= 6; ++i) log.AppendEntry("测试日志 " + i);
                int lineHeight = log.GetPositionFromCharIndex(log.GetFirstCharIndexFromLine(1)).Y
                    - log.GetPositionFromCharIndex(0).Y;
                Verify(log.Lines.Length == 6 && log.Text.EndsWith("6"), "no trailing blank log entry");
                Verify(log.ClientSize.Height == 4 * lineHeight, "four full log rows");
                Verify(log.GetPositionFromCharIndex(log.GetFirstCharIndexFromLine(2)).Y == 0
                    && log.GetPositionFromCharIndex(log.TextLength - 1).Y == 3 * lineHeight, "last four rows without focus");
                log.Height = 8 * lineHeight;
                log.Height = log.MinimumSize.Height;
                Verify(log.GetPositionFromCharIndex(log.TextLength - 1).Y == 3 * lineHeight, "last row after resizing");
                for (int i = 7; i <= 122; ++i) log.AppendEntry("测试日志 " + i);
                Verify(log.Lines.Length == 81 && log.Lines[80] == "测试日志 122", "trim keeps last log entry");
                log.Clear();
                log.AppendEntry("新日志");
                Verify(log.Text == "新日志", "no initial blank row after clearing");
                log.AppendEntry(new string('测', 250));
                Verify(log.GetPositionFromCharIndex(log.TextLength - 1).Y == 3 * lineHeight, "wrapped log scrolls to end");
            }
        }

        private static void Card()
        {
            var stats = new DailyStatistics();
            DateTime today = new DateTime(2026, 12, 29);
            stats.BeginReconnect(today.AddDays(-40));
            stats.Reconnected(today.AddDays(-40));
            stats.Sample(today);
            using (var tips = new ToolTip())
            {
                int toggles = 0;
                StatisticsPanel panel = null;
                Action refresh = delegate { panel.ShowReport(today, true); panel.Height = panel.CardHeight - 12; };
                using (panel = new StatisticsPanel(1, stats, tips, delegate { toggles++; }, refresh))
                {
                    const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                    Func<string, object> field = key => typeof(StatisticsPanel).GetField(key, flags).GetValue(panel);
                    Action<Control> click = c => typeof(Control).GetMethod("OnClick", flags).Invoke(c, new object[] { EventArgs.Empty });
                    var tabs = (RoundedButton[])field("tabs");
                    var previous = (Control)field("previous");
                    var next = (Control)field("next");
                    var range = (Control)field("range");
                    var values = (Label[])field("values");
                    var chevron = (Control)field("chevron");
                    var title = (Control)field("title");
                    panel.Width = 400;
                    panel.CreateControl();
                    panel.ShowReport(today, false);
                    Verify(panel.CardHeight == 40 && ((Label)field("summary")).Text.Contains("重连成功 1 次"), "total collapsed");
                    click(panel);
                    Verify(toggles == 1, "collapsed panel click expands");
                    var session = (Label)field("session");
                    var nextAction = (Label)field("nextAction");
                    var body = (Panel)field("body");
                    int originalTop = body.Top;
                    panel.SetSessionInfo("本次在线  00:20:00", "下次检测 20:01:00", "网关同步");
                    panel.Height = panel.CardHeight - 12;
                    Verify(session.Visible && session.Bottom <= panel.Height && nextAction.Left >= session.Right &&
                        nextAction.Visible && nextAction.Text.Contains("20:01:00"), "session visible when collapsed");
                    refresh();
                    int beforeExpandedClick = toggles;
                    click(panel);
                    click(title);
                    click(session);
                    Verify(toggles == beforeExpandedClick, "expanded gap/header click does not collapse");
                    click(chevron);
                    Verify(toggles == beforeExpandedClick + 1, "only chevron click collapses when expanded");
                    Verify(body.Top >= session.Bottom && body.Bottom <= panel.Height && tips.GetToolTip(session) == "网关同步",
                        "expanded report below live session");
                    panel.SetSessionInfo("校园网已离线", "下次重试 20:02:00", null);
                    Verify(!session.Text.Contains("00:20") && tips.GetToolTip(session) == "", "clear old login on disconnect");
                    panel.SetSessionInfo(null, null, null);
                    Verify(!session.Visible && !nextAction.Visible && body.Top == originalTop, "hidden session frees space");
                    refresh();
                    Verify(values[2].Text == "1 次" && !previous.Visible, "total expanded");
                    click(tabs[1]);
                    Verify(values[2].Text == "0 次" && panel.CardHeight == StatisticsPanel.CompactHeight, "today");
                    click(tabs[2]);
                    Verify(!next.Enabled && previous.Enabled && range.Text.Contains("12-28"), "week controls");
                    click(previous);
                    Verify(next.Enabled && values[2].Text == "—", "empty history");
                    click(range);
                    Verify(!next.Enabled, "return to current");
                    click(tabs[3]);
                    Verify(range.Text.Contains("2026-12"), "month ISO format");
                    click(previous);
                    Verify(!previous.Enabled && next.Enabled && values[2].Text == "1 次", "previous month");
                    click(next);
                    Verify(!next.Enabled && values[2].Text == "0 次", "next month");
                    using (var bitmap = new Bitmap(panel.Width, panel.Height))
                        panel.DrawToBitmap(bitmap, panel.ClientRectangle);
                    // Verify all unified linear icons render cleanly without error.
                    using (var iconBmp = new Bitmap(24, 24))
                    using (var g = Graphics.FromImage(iconBmp))
                    {
                        foreach (UiIconKind kind in Enum.GetValues(typeof(UiIconKind)))
                            UiIcons.Draw(g, kind, new RectangleF(4, 4, 16, 16), UiTheme.InkPrimary, 1.5f);
                    }
                    panel.ShowReport(today, false);
                    refresh();
                    Verify(values[2].Text == "1 次" && !next.Visible, "reopen defaults to total");
                }
            }
            using (var host = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-3200, -3200), ShowInTaskbar = false, ClientSize = new Size(200, 120) })
            using (var picker = new IntervalPicker { Font = UiTheme.CreateFont(UiTheme.SizeCaption, false) })
            {
                picker.SetBounds(20, 20, 90, 28);
                host.Controls.Add(picker);
                host.Show();
                Application.DoEvents();
                const BindingFlags mFlags = BindingFlags.Instance | BindingFlags.NonPublic;
                var mouseDown = typeof(Control).GetMethod("OnMouseDown", mFlags);
                mouseDown.Invoke(picker, new object[] { new MouseEventArgs(MouseButtons.Left, 1, 16, 14, 0) });
                Verify(picker.IsDropDownOpen, "clicking interval text immediately opens dropdown");
                var popup = (Control)typeof(IntervalPicker).GetField("_popupList", mFlags).GetValue(picker);
                using (var bmp = new Bitmap(popup.Width, popup.Height))
                    popup.DrawToBitmap(bmp, popup.ClientRectangle);
                var dd = (ToolStripDropDown)typeof(IntervalPicker).GetField("_dropDown", mFlags).GetValue(picker);
                dd.Close();
                Verify(!picker.IsDropDownOpen, "dropdown closes cleanly");
            }
            TrayBadgeAndMenu();
        }

        private static void TrayBadgeAndMenu()
        {
            using (var baseBmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(baseBmp))
            {
                g.Clear(UiTheme.BrandRed);
                using (var normalBmp = TrayBadgeIcons.BuildIconBitmap(baseBmp, 32, false, 1.0f))
                using (var badgedBmp = TrayBadgeIcons.BuildIconBitmap(baseBmp, 32, true, 1.0f))
                using (var dimBmp = TrayBadgeIcons.BuildIconBitmap(baseBmp, 32, false, 0.35f))
                {
                    Color dotPx = badgedBmp.GetPixel(24, 8);
                    Color normalPx = normalBmp.GetPixel(24, 8);
                    Color dimPx = dimBmp.GetPixel(10, 16);
                    Color solidPx = normalBmp.GetPixel(10, 16);
                    Verify(dotPx.R == TrayBadgeIcons.UpdateDotColor.R && dotPx.G == TrayBadgeIcons.UpdateDotColor.G &&
                        dotPx.B == TrayBadgeIcons.UpdateDotColor.B && dotPx.A == 255, "tray update badge dot pixel color");
                    Verify(normalPx.G < 60 && dotPx.G > 140, "tray badge distinct from crimson seal");
                    Verify(dimPx.A > 40 && dimPx.A < solidPx.A / 2, "tray blink dim frame reduces opacity");
                }
                IntPtr hIcon = IntPtr.Zero;
                try
                {
                    using (Icon ico = TrayBadgeIcons.CreateIcon(baseBmp, 32, true, 1.0f, out hIcon))
                    {
                        Verify(ico != null && ico.Width == 32 && hIcon != IntPtr.Zero, "badged tray HICON created");
                    }
                }
                finally
                {
                    if (hIcon != IntPtr.Zero) FullscreenHelper.DestroyIcon(hIcon);
                }
            }

            int hNoUpdate = MainForm.ComputeTrayMenuHeight(6, 54, 8, 32, false);
            int hWithUpdate = MainForm.ComputeTrayMenuHeight(6, 54, 8, 32, true);
            Verify(hWithUpdate - hNoUpdate == 32, "tray menu grows by one row for update item");

            string tipNormal = MainForm.FormatTrayTooltip("校园网在线 · 守护中", "已在线 1时20分", null);
            string tipUpdate = MainForm.FormatTrayTooltip("校园网在线 · 守护中", "已在线 1时20分", "2.3.4");
            string tipLong = MainForm.FormatTrayTooltip(new string('A', 80), "detail", "2.3.4");
            Verify(tipNormal.Contains("已在线") && !tipNormal.Contains("发现新版本"), "normal tray tooltip");
            Verify(tipUpdate.StartsWith("发现新版本 v2.3.4\n", StringComparison.Ordinal) && tipUpdate.Length <= 63, "update tray tooltip");
            Verify(tipLong.Length == 63, "tray tooltip clamped to 63 chars");

            using (var menu = new ContextMenuStrip())
            {
                menu.Renderer = new ModernTrayMenuRenderer(1.0f);
                menu.AutoSize = false;
                menu.Size = new Size(216, hWithUpdate);
                var hdr = new ToolStripMenuItem { Enabled = false, AutoSize = false, Size = new Size(216, 54), Tag = new TrayHeaderMeta() };
                var upd = new ToolStripMenuItem("发现新版本 v2.3.4") { AutoSize = false, Size = new Size(216, 32), Tag = new TrayMenuItemMeta(UiIconKind.ArrowUpCircle, false, true) };
                menu.Items.Add(hdr);
                menu.Items.Add(upd);
                using (var bmp = new Bitmap(menu.Width, menu.Height))
                    menu.DrawToBitmap(bmp, new Rectangle(0, 0, menu.Width, menu.Height));
                Verify(true, "accent update tray menu renders cleanly");
            }
        }
    }
}

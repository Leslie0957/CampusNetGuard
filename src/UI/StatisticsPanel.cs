using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace CampusNetGuard
{
    internal sealed class StatisticsPanel : Panel
    {
        private readonly DailyStatistics stats;
        private readonly float scale;
        private readonly ToolTip tips;
        private readonly Label summary, chevron, range;
        private readonly Label session, nextAction;
        private readonly Label[] values = new Label[5];
        private readonly RoundedButton[] tabs = new RoundedButton[4];
        private readonly RoundedButton previous, next;
        private readonly Panel body;
        private readonly StatisticsTrend trend;
        private static readonly Color Red = Color.FromArgb(196, 26, 33);
        private static readonly Color Muted = Color.FromArgb(101, 113, 133);
        private StatisticsPeriod period;
        // Null follows the current period across midnight. Browsing history pins the selected period.
        private DateTime? selected;
        private DateTime today;
        private bool expanded;
        private bool showSession;
        private const int SessionHeight = 24;

        internal const int ExpandedHeight = 252;
        internal const int CompactHeight = 148;
        internal int CardHeight
        {
            get
            {
                int height = !expanded ? 40 : period == StatisticsPeriod.Today ? CompactHeight : ExpandedHeight;
                return height + (showSession ? SessionHeight : 0);
            }
        }

        private int S(int px) { return (int)Math.Round(px * scale); }

        private Label TextLabel(Control parent, string text, int x, int y, int w, int h, bool bold)
        {
            var label = new Label {
                Text = text, ForeColor = bold ? Color.FromArgb(36, 46, 63) : Muted,
                Font = new Font("Microsoft YaHei UI", bold ? 9F : 8.5F, bold ? FontStyle.Bold : FontStyle.Regular),
                AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft
            };
            label.SetBounds(S(x), S(y), S(w), S(h));
            parent.Controls.Add(label);
            return label;
        }

        private RoundedButton ButtonAt(Control parent, string text, int x, int y, int width)
        {
            var b = new RoundedButton {
                Text = text, AccessibleName = text, CornerRadius = S(6), ForeColor = Muted,
                Font = new Font("Microsoft YaHei UI", 8.6F),
                HoverColor = Color.FromArgb(244, 246, 249), PressColor = Color.FromArgb(234, 238, 243)
            };
            b.SetBounds(S(x), S(y), S(width), S(26));
            parent.Controls.Add(b);
            return b;
        }

        internal StatisticsPanel(float dpiScale, DailyStatistics statistics, ToolTip toolTip, Action toggleExpanded, Action relayout)
        {
            stats = statistics;
            scale = dpiScale;
            tips = toolTip;
            BackColor = Color.White;
            Size = new Size(S(440), S(ExpandedHeight - 12));
            var title = TextLabel(this, "运行统计", 2, 0, 74, 28, true);
            summary = TextLabel(this, "", 82, 0, 294, 28, false);
            summary.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
            chevron = TextLabel(this, "", 380, 0, 58, 28, false);
            chevron.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            chevron.TextAlign = ContentAlignment.MiddleRight;
            chevron.ForeColor = Red;
            session = TextLabel(this, "", 2, 28, 173, SessionHeight, false);
            nextAction = TextLabel(this, "", 178, 28, 260, SessionHeight, false);
            nextAction.TextAlign = ContentAlignment.MiddleRight;
            nextAction.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
            session.Visible = nextAction.Visible = false;
            foreach (Control c in new Control[] { title, summary, chevron, session, nextAction })
            {
                c.Cursor = Cursors.Hand;
                c.Click += delegate { toggleExpanded(); };
            }
            tips.SetToolTip(summary, "从最早保留的记录开始累计。展开查看今日、周报和月报。");
            Click += delegate { toggleExpanded(); };
            var names = new[] { "累计", "今日", "周报", "月报" };
            for (int i = 0; i < names.Length; i++)
            {
                StatisticsPeriod choice = (StatisticsPeriod)i;
                var tab = tabs[i] = ButtonAt(this, names[i], 85 + i * 60, 1, 56);
                tab.Click += delegate
                {
                    int height = CardHeight;
                    period = choice;
                    selected = null;
                    if (CardHeight != height) relayout();
                    else ShowReport(today, true);
                };
            }

            body = new Panel { BackColor = Color.White };
            body.SetBounds(0, S(34), Width, S(ExpandedHeight - 46));
            body.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(body);
            previous = ButtonAt(body, "", 0, 1, 63);
            next = ButtonAt(body, "", 377, 1, 63);
            next.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            previous.Click += delegate { Navigate(-1); };
            next.Click += delegate { Navigate(1); };
            range = TextLabel(body, "", 66, 0, 308, 28, false);
            range.TextAlign = ContentAlignment.MiddleCenter;
            range.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            range.Click += delegate { selected = null; ShowReport(today, true); };
            string[] captions = { "在线时长", "自动重连", "重连成功", "异常掉线", "最近重连" };
            for (int i = 0; i < captions.Length; i++)
            {
                var caption = TextLabel(body, captions[i], 0, 35, 75, 21, false);
                values[i] = TextLabel(body, "", 0, 56, 75, 28, true);
                caption.TextAlign = values[i].TextAlign = ContentAlignment.MiddleCenter;
                int index = i;
                body.Resize += delegate { PositionMetric(index, caption); };
                PositionMetric(i, caption);
            }
            trend = new StatisticsTrend(scale);
            trend.SetBounds(0, S(92), Width, S(110));
            trend.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            body.Controls.Add(trend);
            tips.SetToolTip(title, "按本机日期统计，只累计工具运行期间检测到的在线时长。");
        }

        internal void SetSessionInfo(string text, string action, string hint)
        {
            bool visible = text != null;
            if (showSession != visible)
            {
                showSession = visible;
                session.Visible = nextAction.Visible = visible;
                body.Top = S(34 + (visible ? SessionHeight : 0));
            }
            session.Text = text;
            nextAction.Text = action;
            session.ForeColor = hint == null ? Muted : Color.FromArgb(19, 133, 74);
            if (tips.GetToolTip(session) != (hint ?? "")) tips.SetToolTip(session, hint ?? "");
        }

        private void PositionMetric(int index, Label caption)
        {
            // Leave more space for multi-day durations and timestamps.
            int[] edges = { 0, 24, 42, 60, 78, 100 };
            int left = body.Width * edges[index] / 100;
            int right = body.Width * edges[index + 1] / 100;
            caption.Left = values[index].Left = left;
            caption.Width = values[index].Width = right - left;
        }

        private void Navigate(int step)
        {
            DateTime start = StatisticsReport.StartOf(period, selected ?? today);
            DateTime destination = period == StatisticsPeriod.Week ? start.AddDays(step * 7) : start.AddMonths(step);
            selected = destination < StatisticsReport.StartOf(period, today) ? (DateTime?)destination : null;
            ShowReport(today, true);
        }

        internal static string Duration(long ticks)
        {
            var time = TimeSpan.FromTicks(ticks);
            if (time.TotalMinutes < 1) return time.Seconds + " 秒";
            if (time.TotalHours < 1) return time.Minutes + " 分钟";
            return (long)time.TotalHours + "时 " + time.Minutes.ToString("00") + "分";
        }

        internal void ShowReport(DateTime now, bool open)
        {
            today = now.Date;
            if (expanded != open)
            {
                expanded = open;
                if (!open) { period = StatisticsPeriod.Total; selected = null; }
            }
            var total = stats.Report(StatisticsPeriod.Total, today);
            summary.Visible = !expanded;
            chevron.Text = expanded ? "收起 ▴" : "展开 ▾";
            body.Visible = expanded;
            for (int i = 0; i < tabs.Length; i++) tabs[i].Visible = expanded;
            if (!expanded)
            {
                summary.Text = "累计在线 " + Duration(total.OnlineTicks) + " · 重连成功 " + total.Successes + " 次";
                return;
            }

            for (int i = 0; i < tabs.Length; i++)
            {
                bool active = (int)period == i;
                var tab = tabs[i];
                Color fill = active ? Color.FromArgb(254, 237, 238) : Color.White;
                if (tab.FillColor != fill)
                {
                    tab.FillColor = fill;
                    tab.HoverColor = active ? fill : Color.FromArgb(244, 246, 249);
                    tab.ForeColor = active ? Red : Muted;
                    tab.Invalidate();
                }
            }
            if (selected > today) selected = null;
            var report = period == StatisticsPeriod.Total ? total : stats.Report(period, selected ?? today);
            bool week = period == StatisticsPeriod.Week;
            bool browse = week || period == StatisticsPeriod.Month;
            previous.Visible = next.Visible = browse;
            previous.Enabled = report.Start > total.Start;
            next.Enabled = report.End < today;
            string unit = week ? "周" : "月";
            previous.Text = previous.AccessibleName = "‹ 上" + unit;
            next.Text = next.AccessibleName = "下" + unit + " ›";
            string span = period == StatisticsPeriod.Total ? report.Start.ToString("yyyy.MM.dd") + " 至今" :
                period == StatisticsPeriod.Today ? today.ToString("yyyy.MM.dd") + "  今天" :
                week ? report.Start.ToString("yyyy.MM.dd") + " – " + report.End.ToString(
                    report.Start.Year == report.End.Year ? "MM.dd" : "yyyy.MM.dd") : report.Start.ToString("yyyy 年 M 月");
            range.Text = span + (period == StatisticsPeriod.Today ? "" : report.RecordedDays == 0 ?
                "  ·  暂无记录" : "  ·  记录 " + report.RecordedDays + " 天");
            range.Cursor = selected.HasValue ? Cursors.Hand : Cursors.Default;
            string hint = selected.HasValue ? "点击日期返回本" + unit : "只统计有记录的日期，未运行期间不补算。";
            if (tips.GetToolTip(range) != hint) tips.SetToolTip(range, hint);

            bool empty = report.RecordedDays == 0;
            values[0].Text = empty ? "—" : Duration(report.OnlineTicks);
            values[1].Text = empty ? "—" : report.Attempts + " 次";
            values[2].Text = empty ? "—" : report.Successes + " 次";
            values[3].Text = empty ? "—" : report.Drops + " 次";
            values[4].Text = report.LastReconnect.HasValue ? report.LastReconnect.Value.ToString(
                report.LastReconnect.Value.Date == today ? "HH:mm:ss" : "MM-dd HH:mm", CultureInfo.InvariantCulture) : "—";
            string last = report.LastReconnect.HasValue ? report.LastReconnect.Value.ToString("yyyy-MM-dd HH:mm:ss") : "";
            if (tips.GetToolTip(values[4]) != last) tips.SetToolTip(values[4], last);
            trend.Visible = period != StatisticsPeriod.Today;
            if (period != StatisticsPeriod.Today)
                trend.Display(stats, period, report, today);
        }
    }
}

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
        private readonly Label title, summary, range;
        private readonly RoundedButton chevron;
        private readonly Label session, nextAction;
        private readonly Label[] values = new Label[5];
        private readonly RoundedButton[] tabs = new RoundedButton[4];
        private readonly RoundedButton previous, next;
        private readonly Panel body;
        private readonly RoundedPanel kpiGroup;
        private readonly StatisticsTrend trend;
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

        private Label TextLabel(Control parent, string text, int x, int y, int w, int h, float fontSize, bool bold, Color color)
        {
            var label = new Label
            {
                Text = text,
                ForeColor = color,
                BackColor = parent is RoundedPanel ? ((RoundedPanel)parent).FillColor : Color.White,
                Font = UiTheme.CreateFont(fontSize, bold),
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft
            };
            label.SetBounds(S(x), S(y), S(w), S(h));
            parent.Controls.Add(label);
            return label;
        }

        private RoundedButton NavButton(Control parent, string text, int x, int y, int width, UiIconKind icon, bool iconAfter)
        {
            var b = new RoundedButton
            {
                Text = text,
                AccessibleName = text,
                CornerRadius = S(6),
                Font = UiTheme.CreateFont(UiTheme.SizeCaption, false),
                Icon = icon,
                IconAfterText = iconAfter,
                IconSize = S(13)
            };
            UiTheme.StyleSecondary(b);
            b.DisabledFillColor = Color.Transparent;
            b.DisabledForeColor = UiTheme.InkDisabled;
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
            Size = new Size(S(432), S(ExpandedHeight - 12));

            var title = TextLabel(this, "运行统计", 2, 0, 74, 28, UiTheme.SizeBody, true, UiTheme.InkPrimary);
            this.title = title;
            summary = TextLabel(this, "", 80, 0, 290, 28, UiTheme.SizeCaption, false, UiTheme.InkMuted);
            summary.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;

            chevron = new RoundedButton
            {
                Text = "展开",
                AccessibleName = "展开运行统计",
                CornerRadius = S(6),
                Font = UiTheme.CreateFont(UiTheme.SizeCaption, false),
                Icon = UiIconKind.ChevronDown,
                IconAfterText = true,
                IconSize = S(13)
            };
            UiTheme.StyleGhost(chevron);
            chevron.SetBounds(S(374), S(1), S(56), S(26));
            chevron.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            Controls.Add(chevron);

            session = TextLabel(this, "", 2, 28, 172, SessionHeight, UiTheme.SizeCaption, false, UiTheme.InkMuted);
            nextAction = TextLabel(this, "", 176, 28, 254, SessionHeight, UiTheme.SizeCaption, false, UiTheme.InkMuted);
            nextAction.TextAlign = ContentAlignment.MiddleRight;
            nextAction.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
            session.Visible = nextAction.Visible = false;

            foreach (Control c in new Control[] { title, summary, session, nextAction })
            {
                c.Cursor = Cursors.Hand;
                c.Click += delegate { if (!expanded) toggleExpanded(); };
            }
            chevron.Click += delegate { toggleExpanded(); };
            tips.SetToolTip(summary, "从最早保留的记录开始累计。展开查看今日、周报和月报。");
            Click += delegate { if (!expanded) toggleExpanded(); };

            var names = new[] { "累计", "今日", "周报", "月报" };
            for (int i = 0; i < names.Length; i++)
            {
                StatisticsPeriod choice = (StatisticsPeriod)i;
                var tab = tabs[i] = new RoundedButton
                {
                    Text = names[i],
                    AccessibleName = names[i],
                    CornerRadius = S(6),
                    Font = UiTheme.CreateFont(UiTheme.SizeCaption, false)
                };
                UiTheme.StyleGhost(tab);
                tab.SetBounds(S(80 + i * 56), S(1), S(52), S(26));
                Controls.Add(tab);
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

            previous = NavButton(body, "", 0, 1, 66, UiIconKind.ChevronLeft, false);
            next = NavButton(body, "", 366, 1, 66, UiIconKind.ChevronRight, true);
            next.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            previous.Click += delegate { Navigate(-1); };
            next.Click += delegate { Navigate(1); };

            range = TextLabel(body, "", 70, 0, 292, 28, UiTheme.SizeCaption, false, UiTheme.InkSecondary);
            range.TextAlign = ContentAlignment.MiddleCenter;
            range.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            range.Click += delegate { selected = null; ShowReport(today, true); };

            kpiGroup = new RoundedPanel
            {
                CornerRadius = S(8),
                FillColor = UiTheme.SurfaceRaised,
                BorderColor = Color.Transparent,
                BorderWidth = 0f
            };
            kpiGroup.SetBounds(0, S(34), Width, S(54));
            kpiGroup.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            body.Controls.Add(kpiGroup);

            string[] captions = { "在线时长", "自动重连", "重连成功", "异常掉线", "最近重连" };
            for (int i = 0; i < captions.Length; i++)
            {
                var caption = TextLabel(kpiGroup, captions[i], 0, 6, 75, 18, UiTheme.SizeCaption, false, UiTheme.InkMuted);
                values[i] = TextLabel(kpiGroup, "", 0, 25, 75, 24, UiTheme.SizeMetric, true, UiTheme.InkPrimary);
                caption.TextAlign = values[i].TextAlign = ContentAlignment.MiddleCenter;
                int index = i;
                kpiGroup.Resize += delegate { PositionMetric(index, caption); };
                PositionMetric(i, caption);
            }

            trend = new StatisticsTrend(scale);
            trend.SetBounds(0, S(94), Width, S(110));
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
            session.ForeColor = hint == null ? UiTheme.InkMuted : UiTheme.OkGreen;
            if (tips.GetToolTip(session) != (hint ?? "")) tips.SetToolTip(session, hint ?? "");
        }

        private void PositionMetric(int index, Label caption)
        {
            // Leave more space for multi-day durations and timestamps.
            int[] edges = { 0, 24, 42, 60, 78, 100 };
            int left = kpiGroup.Width * edges[index] / 100;
            int right = kpiGroup.Width * edges[index + 1] / 100;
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
            if (time.TotalHours < 1) return time.Minutes + " 分";
            return (long)time.TotalHours + "时" + time.Minutes.ToString("00") + "分";
        }

        internal void ShowReport(DateTime now, bool open)
        {
            today = now.Date;
            if (expanded != open)
            {
                expanded = open;
                if (!open) { period = StatisticsPeriod.Total; selected = null; }
            }
            Cursor headerCursor = expanded ? Cursors.Default : Cursors.Hand;
            Cursor = headerCursor;
            title.Cursor = headerCursor;
            session.Cursor = headerCursor;
            nextAction.Cursor = headerCursor;
            var total = stats.Report(StatisticsPeriod.Total, today);
            summary.Visible = !expanded;
            chevron.Text = expanded ? "收起" : "展开";
            chevron.Icon = expanded ? UiIconKind.ChevronUp : UiIconKind.ChevronDown;
            chevron.Invalidate();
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
                Color fill = active ? UiTheme.SurfaceSubtle : Color.Transparent;
                if (tab.FillColor != fill)
                {
                    tab.FillColor = fill;
                    tab.HoverColor = active ? UiTheme.SurfaceSubtle : UiTheme.SurfaceSubtle;
                    tab.ForeColor = active ? UiTheme.InkPrimary : UiTheme.InkSecondary;
                    tab.Font = UiTheme.CreateFont(UiTheme.SizeCaption, active);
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
            previous.Text = previous.AccessibleName = "上" + unit;
            next.Text = next.AccessibleName = "下" + unit;

            string span = period == StatisticsPeriod.Total ? report.Start.ToString("yyyy-MM-dd") + " 至今" :
                period == StatisticsPeriod.Today ? today.ToString("yyyy-MM-dd") + " · 今日" :
                week ? report.Start.ToString("yyyy-MM-dd") + " ~ " + report.End.ToString(
                    report.Start.Year == report.End.Year ? "MM-dd" : "yyyy-MM-dd") : report.Start.ToString("yyyy-MM");
            range.Text = span + (period == StatisticsPeriod.Today ? "" : report.RecordedDays == 0 ?
                " · 暂无记录" : " · 记录 " + report.RecordedDays + " 天");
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

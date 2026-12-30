using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CampusNetGuard
{
    internal sealed class StatisticsTrend : Control
    {
        private readonly float scale;
        private readonly StatisticsDay[] days = new StatisticsDay[31];
        private readonly long[] seconds = new long[31];
        private StatisticsPeriod period;
        private DateTime first, today;
        private int count, hover = -1, recorded;
        private long peak;

        public StatisticsTrend(float dpiScale)
        {
            scale = dpiScale;
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Color.White;
            ForeColor = UiTheme.InkMuted;
            Font = UiTheme.CreateFont(UiTheme.SizeCaption, false);
            AccessibleRole = AccessibleRole.Chart;
            AccessibleName = "每日在线时长";
        }

        private int S(int n) { return (int)Math.Round(n * scale); }

        internal void Display(DailyStatistics stats, StatisticsPeriod choice, StatisticsReport report, DateTime date)
        {
            DateTime start = choice == StatisticsPeriod.Total ? date.AddDays(-6) : report.Start;
            bool changed = choice != period || start != first || today != date;
            if (changed) hover = -1;
            first = start;
            period = choice;
            today = date;
            count = (report.End - start).Days + 1;
            peak = 0;
            recorded = 0;
            for (int i = 0; i < count; i++)
            {
                DateTime day = start.AddDays(i);
                var item = day > date ? null : stats.GetDay(day);
                long value = item == null ? -1 : item.OnlineTicks / TimeSpan.TicksPerSecond;
                if (item != null) recorded++;
                if (days[i] != item || seconds[i] / 60 != value / 60 ||
                    (seconds[i] < 60 && value != seconds[i])) changed = true;
                days[i] = item;
                seconds[i] = value;
                peak = Math.Max(peak, value);
            }
            if (changed || hover >= 0) Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int index = Width == 0 || e.Y < S(22) ? -1 : e.X * count / Width;
            if (index >= count || index < 0 || first.AddDays(index) > today) index = -1;
            if (index != hover) { hover = index; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hover = -1;
            Invalidate();
        }

        private string Description()
        {
            if (hover < 0)
                return period == StatisticsPeriod.Total ? "近 7 天在线时长" : "每日在线时长";
            var day = days[hover];
            string date = first.AddDays(hover).ToString("MM-dd");
            if (day == null) return date + " · 无记录";
            return date + " · 在线 " + StatisticsPanel.Duration(day.OnlineTicks) +
                " · 重连 " + day.Successes + " 次 · 掉线 " + day.Drops + " 次";
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (count == 0) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var text = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
            var heading = new Rectangle(S(2), 0, Width - S(4), S(21));
            TextRenderer.DrawText(g, Description(), Font, heading, ForeColor, text);
            if (recorded == 0)
            {
                TextRenderer.DrawText(g, "这段时间没有运行记录", Font, ClientRectangle, ForeColor,
                    text | TextFormatFlags.HorizontalCenter);
                return;
            }
            if (hover < 0)
                TextRenderer.DrawText(g, period == StatisticsPeriod.Month && peak > 0 ?
                    "单日最长 " + StatisticsPanel.Duration(peak * TimeSpan.TicksPerSecond) + " · 悬停查看详情" : "悬停查看每日详情",
                    Font, heading, ForeColor, text | TextFormatFlags.Right);

            int bottom = Height - S(20);
            int plotHeight = bottom - S(40);
            if (plotHeight <= 0) return;
            using (var basePen = new Pen(UiTheme.Divider, 1f))
                g.DrawLine(basePen, 0, bottom, Width, bottom);
            float step = Width / (float)count;
            bool month = period == StatisticsPeriod.Month;
            float bar = Math.Min(S(25), step * (month ? 0.66f : 0.51f));
            var accent = UiTheme.OkGreen;
            using (var normal = new SolidBrush(UiTheme.OkGreenBarMuted))
            using (var active = new SolidBrush(accent))
            {
                for (int i = 0; i < count; i++)
                {
                    DateTime date = first.AddDays(i);
                    bool highlight = hover == i || (hover < 0 && date == today);
                    float center = step * (i + 0.5f);
                    var ink = highlight ? accent : ForeColor;
                    float height = seconds[i] <= 0 ? 0 : Math.Max(S(3), plotHeight * (float)seconds[i] / peak);
                    if (height > 0)
                    {
                        var box = new RectangleF(center - bar / 2f, bottom - height, bar, height);
                        using (var path = UiDraw.CreateRoundedRect(box, S(3)))
                            g.FillPath(highlight ? active : normal, path);
                    }
                    else if (days[i] != null)
                        g.FillRectangle(normal, center - bar / 2f, bottom - S(2), bar, S(2));

                    var centerText = text | TextFormatFlags.HorizontalCenter;
                    if (!month)
                    {
                        string value = seconds[i] < 0 ? "—" : seconds[i] > 0 && seconds[i] < 60 ?
                            "<1分" : string.Format("{0}:{1:00}", seconds[i] / 3600, seconds[i] / 60 % 60);
                        int y = bottom - (int)height;
                        var label = new Rectangle((int)(center - step / 2), y - S(19), (int)step, S(16));
                        if (date <= today) TextRenderer.DrawText(g, value, Font, label, ink, centerText);
                    }
                    if (month && i != 0 && date.Day % 5 != 0) continue;
                    string axis = month ? date.Day.ToString("00") : date == today ? "今日" :
                        period == StatisticsPeriod.Week ? "周" + "日一二三四五六"[(int)date.DayOfWeek] : date.ToString("MM-dd");
                    int width = month ? S(24) : (int)step;
                    int x = Math.Max(0, Math.Min(Width - width, (int)center - width / 2));
                    TextRenderer.DrawText(g, axis, Font, new Rectangle(x, bottom + S(1), width, S(19)),
                        date > today ? UiTheme.InkDisabled : ink, centerText);
                }
            }
        }
    }
}

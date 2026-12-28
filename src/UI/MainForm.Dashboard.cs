using System;
using System.Drawing;
using System.Windows.Forms;

namespace CampusNetGuard
{
    internal sealed partial class MainForm
    {
        private readonly DailyStatistics _stats = DailyStatistics.Load();
        private RoundedPanel _cardStats;
        private Panel _statsBody;
        private Label _statsSummary, _statsChevron;
        private readonly Label[] _values = new Label[5];
        private bool _statsExpanded;
        private ToolStripLabel _trayStatus, _trayDuration;
        private ToolStripItem _trayCheck, _trayGuard, _trayLogout;

        private string StateLabel()
        {
            switch (_state)
            {
                case PortalState.Online: return "校园网在线";
                case PortalState.Offline: return "校园网已离线";
                case PortalState.Unreachable: return "网关暂不可达";
                default: return _hasStatusCheckedOnce ? "未识别到校园网" : "正在检测";
            }
        }

        private ContextMenuStrip CreateTrayMenu()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Font = new Font("Microsoft YaHei UI", 9F);
            menu.ShowImageMargin = false;
            _trayStatus = new ToolStripLabel("正在检测");
            _trayDuration = new ToolStripLabel();
            _trayDuration.ForeColor = IdleGray;
            menu.Items.Add(_trayStatus);
            menu.Items.Add(_trayDuration);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("打开主界面", null, delegate { RestoreFromTray(); });
            _trayCheck = menu.Items.Add("立即检测", null, delegate { TriggerCheckAsync(false, false, "立即检测"); });
            _trayGuard = menu.Items.Add("暂停守护", null, OnToggleGuardClick);
            _trayLogout = menu.Items.Add("注销下线", null, delegate { RequestLogout(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出程序", null, delegate { ExitApplication(); });
            menu.Opening += delegate { RefreshDashboard(); };
            return menu;
        }

        private Label StatsLabel(Control parent, string caption, int x, int y, int w, int h, bool bold)
        {
            Label label = new Label();
            label.Text = caption;
            label.SetBounds(S(x), S(y), S(w), S(h));
            label.Font = new Font("Microsoft YaHei UI", bold ? 9F : 8.5F, bold ? FontStyle.Bold : FontStyle.Regular);
            label.ForeColor = bold ? Color.FromArgb(41, 51, 68) : IdleGray;
            label.BackColor = Color.White;
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.AutoEllipsis = true;
            parent.Controls.Add(label);
            return label;
        }

        private void InitializeStatistics()
        {
            _cardStats = CreateCard(S(18), 0, S(464), S(40));
            _cardStats.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _contentHost.Controls.Add(_cardStats);
            Label title = StatsLabel(_cardStats, "今日运行统计", 14, 5, 96, 30, true);
            _statsSummary = StatsLabel(_cardStats, "", 112, 5, 260, 30, false);
            _statsSummary.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _statsChevron = StatsLabel(_cardStats, "", 382, 5, 66, 30, false);
            _statsChevron.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _statsChevron.TextAlign = ContentAlignment.MiddleRight;
            _statsChevron.ForeColor = BrandRed;
            foreach (Control c in new Control[] { title, _statsSummary, _statsChevron, _cardStats })
            {
                c.Cursor = Cursors.Hand;
                c.Click += delegate
                {
                    _statsExpanded = !_statsExpanded;
                    if (_statsExpanded) SetGuardSettingsExpanded(false, true);
                    else RelayoutMainContent(true);
                };
            }
            _statsBody = new Panel();
            _statsBody.BackColor = Color.White;
            _statsBody.SetBounds(S(10), S(40), S(444), S(62));
            _statsBody.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _statsBody.Cursor = Cursors.Default;
            _cardStats.Controls.Add(_statsBody);
            string[] captions = { "累计在线", "自动重连", "重连成功", "异常掉线", "最近重连" };
            for (int i = 0; i < captions.Length; i++)
            {
                int x = i == 0 ? 4 : 121 + (i - 1) * 78;
                int width = i == 0 ? 115 : 76;
                StatsLabel(_statsBody, captions[i], x, 3, width, 22, false);
                _values[i] = StatsLabel(_statsBody, "", x, 26, width, 30, true);
            }
            _toolTip.SetToolTip(_statsSummary, "按本机日期统计，仅累计工具运行期间检测到的在线时长。");
        }

        private static string BriefDuration(TimeSpan time)
        {
            if (time.TotalMinutes < 1) return Math.Max(0, time.Seconds) + " 秒";
            return time.TotalHours >= 1 ? (int)time.TotalHours + " 小时 " + time.Minutes + " 分" : time.Minutes + " 分钟";
        }

        private void RefreshDashboard()
        {
            if (_exiting || _cardStats == null || _trayStatus == null) return;
            _stats.Sample(DateTime.Now);
            string duration = BriefDuration(TimeSpan.FromTicks(_stats.OnlineTicks));
            _statsSummary.Text = _statsExpanded ? "" : "在线 " + duration + " · 重连成功 " + _stats.Successes + " 次";
            _statsChevron.Text = _statsExpanded ? "收起 ▴" : "展开 ▾";
            if (_statsExpanded)
            {
                _values[0].Text = duration;
                _values[1].Text = _stats.Attempts + " 次";
                _values[2].Text = _stats.Successes + " 次";
                _values[3].Text = _stats.Drops + " 次";
                _values[4].Text = _stats.LastReconnect ?? "—";
            }

            string status = StateLabel() + " · " + (!_cfg.GuardEnabled ? "已暂停" : Sleeping ? "守护休眠中" : "守护中");
            string detail = _isCurrentlyOnline && _sessionStartUtc != DateTime.MinValue
                ? "已在线 " + BriefDuration(DateTime.UtcNow - _sessionStartUtc)
                : AutoRecover && _retry.Pending ? "重试时间 " + _retry.DueUtc.ToLocalTime().ToString("HH:mm:ss")
                : Sleeping && _cfg.GuardEnabled ? "等待校园网恢复" : "今日累计在线 " + duration;
            _trayStatus.Text = "● " + status;
            _trayStatus.ForeColor = _state == PortalState.Online ? OkGreen :
                _state == PortalState.Offline ? BrandRed : _state == PortalState.Unreachable ? WarnAmber : IdleGray;
            _trayDuration.Text = detail;
            _trayCheck.Enabled = !_isBusy && !_confirming;
            _trayGuard.Text = _cfg.GuardEnabled ? "暂停守护" : "开启守护";
            _trayGuard.Enabled = !_confirming && (_cfg.GuardEnabled || !_isBusy);
            _trayLogout.Enabled = _isCurrentlyOnline && !_isBusy && !_confirming;
            string tip = status + "\n" + detail;
            if (tip.Length > 63) tip = tip.Substring(0, 63);
            if (_trayIcon != null && _trayIcon.Text != tip) _trayIcon.Text = tip;
        }
    }
}

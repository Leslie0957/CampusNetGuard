using System;
using System.Drawing;
using System.Windows.Forms;

namespace CampusNetGuard
{
    internal sealed partial class MainForm
    {
        private readonly DailyStatistics _stats = DailyStatistics.Load();
        private RoundedPanel _cardStats;
        private StatisticsPanel _statistics;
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

        private void InitializeStatistics()
        {
            _cardStats = CreateCard(S(18), 0, S(464), S(40));
            _cardStats.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _contentHost.Controls.Add(_cardStats);
            _statistics = new StatisticsPanel(_dpiScale, _stats, _toolTip, ToggleStatistics,
                delegate { RelayoutMainContent(true); });
            _statistics.SetBounds(S(12), S(6), S(440), S(28));
            _statistics.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            _cardStats.Controls.Add(_statistics);
            _cardStats.Click += delegate { ToggleStatistics(); };
        }

        private void ToggleStatistics()
        {
            _statsExpanded = !_statsExpanded;
            if (_statsExpanded) SetGuardSettingsExpanded(false, true);
            else RelayoutMainContent(true);
        }

        private static string BriefDuration(TimeSpan time)
        {
            if (time.TotalMinutes < 1) return Math.Max(0, time.Seconds) + " 秒";
            return time.TotalHours >= 1 ? (int)time.TotalHours + " 小时 " + time.Minutes + " 分" : time.Minutes + " 分钟";
        }

        private void RefreshDashboard()
        {
            if (_exiting || _cardStats == null || _trayStatus == null) return;
            var now = DateTime.Now;
            // 隐藏且守护已暂停时，没有后台轮询，不能把上次在线状态延续到下一次打开。
            if (!_cfg.GuardEnabled && !Visible) _stats.Observe(now, PortalState.Unknown, false);
            else _stats.Sample(now);
            _statistics.ShowReport(now, _statsExpanded);
            string duration = BriefDuration(TimeSpan.FromTicks(_stats.OnlineTicks));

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

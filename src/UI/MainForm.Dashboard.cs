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
        private ToolStripMenuItem _trayHeaderItem;
        private readonly TrayHeaderMeta _trayHeaderMeta = new TrayHeaderMeta();
        private ToolStripMenuItem _trayOpen, _trayCheck, _trayGuard, _trayLogout, _trayExit;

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

        private ToolStripMenuItem CreateTrayActionItem(string text, UiIconKind icon, bool danger, int menuW, EventHandler onClick)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(text, null, onClick);
            item.AutoSize = false;
            item.Size = new Size(menuW, S(32));
            item.Margin = Padding.Empty;
            item.Padding = Padding.Empty;
            item.Font = UiTheme.CreateFont(UiTheme.SizeBody, false);
            item.Tag = new TrayMenuItemMeta(icon, danger);
            return item;
        }

        private ContextMenuStrip CreateTrayMenu()
        {
            int menuW = S(216);
            int padV = S(6);
            int headerH = S(54);
            int sepH = S(8);
            int rowH = S(32);
            int totalH = padV * 2 + headerH + sepH * 2 + rowH * 5;

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Font = UiTheme.CreateFont(UiTheme.SizeBody, false);
            menu.ShowImageMargin = false;
            menu.ShowCheckMargin = false;
            menu.AutoSize = false;
            menu.Size = new Size(menuW, totalH);
            menu.LayoutStyle = ToolStripLayoutStyle.VerticalStackWithOverflow;
            menu.BackColor = Color.White;
            menu.Padding = new Padding(0, padV, 0, padV);
            menu.DropShadowEnabled = true;
            menu.Renderer = new ModernTrayMenuRenderer(_dpiScale);

            _trayHeaderItem = new ToolStripMenuItem();
            _trayHeaderItem.Enabled = false;
            _trayHeaderItem.AutoSize = false;
            _trayHeaderItem.Size = new Size(menuW, headerH);
            _trayHeaderItem.Margin = Padding.Empty;
            _trayHeaderItem.Padding = Padding.Empty;
            _trayHeaderItem.Tag = _trayHeaderMeta;
            menu.Items.Add(_trayHeaderItem);

            ToolStripSeparator sep1 = new ToolStripSeparator();
            sep1.AutoSize = false;
            sep1.Size = new Size(menuW, sepH);
            sep1.Margin = Padding.Empty;
            menu.Items.Add(sep1);

            _trayOpen = CreateTrayActionItem("打开主界面", UiIconKind.Monitor, false, menuW, delegate { RestoreFromTray(); });
            _trayCheck = CreateTrayActionItem("立即检测", UiIconKind.Refresh, false, menuW, delegate { TriggerCheckAsync(false, false, "立即检测"); });
            _trayGuard = CreateTrayActionItem("暂停守护", UiIconKind.Pause, false, menuW, OnToggleGuardClick);
            _trayLogout = CreateTrayActionItem("注销下线", UiIconKind.Logout, false, menuW, delegate { RequestLogout(); });
            menu.Items.Add(_trayOpen);
            menu.Items.Add(_trayCheck);
            menu.Items.Add(_trayGuard);
            menu.Items.Add(_trayLogout);

            ToolStripSeparator sep2 = new ToolStripSeparator();
            sep2.AutoSize = false;
            sep2.Size = new Size(menuW, sepH);
            sep2.Margin = Padding.Empty;
            menu.Items.Add(sep2);

            _trayExit = CreateTrayActionItem("退出程序", UiIconKind.Power, true, menuW, delegate { ExitApplication(); });
            menu.Items.Add(_trayExit);

            menu.Opening += delegate { RefreshDashboard(); };
            menu.Opened += delegate { UiTheme.ApplyRoundedPopup(menu.Handle); };
            return menu;
        }

        private void InitializeStatistics()
        {
            _cardStats = CreateCard(S(18), 0, S(460), S(40));
            _contentHost.Controls.Add(_cardStats);
            _statistics = new StatisticsPanel(_dpiScale, _stats, _toolTip, ToggleStatistics,
                delegate { RelayoutMainContent(true); });
            _statistics.SetBounds(S(14), S(6), S(432), S(28));
            _statistics.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            _cardStats.Controls.Add(_statistics);
            _cardStats.Cursor = Cursors.Hand;
            _cardStats.Click += delegate { if (!_statsExpanded) ToggleStatistics(); };
        }

        private void ToggleStatistics()
        {
            _statsExpanded = !_statsExpanded;
            if (_cardStats != null) _cardStats.Cursor = _statsExpanded ? Cursors.Default : Cursors.Hand;
            if (_statsExpanded) SetGuardSettingsExpanded(false, true);
            else RelayoutMainContent(true);
        }

        private static string BriefDuration(TimeSpan time)
        {
            return StatisticsPanel.Duration(Math.Max(0L, time.Ticks));
        }

        private void RefreshDashboard()
        {
            if (_exiting || _cardStats == null || _trayHeaderItem == null) return;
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
            Color accent = _state == PortalState.Online ? OkGreen :
                _state == PortalState.Offline ? BrandRed : _state == PortalState.Unreachable ? WarnAmber : IdleGray;

            _trayHeaderMeta.Status = status;
            _trayHeaderMeta.Detail = detail;
            _trayHeaderMeta.Accent = accent;
            _trayHeaderMeta.ShowDot = _state == PortalState.Online;
            _trayHeaderItem.Invalidate();

            _trayCheck.Enabled = !_isBusy && !_confirming;
            _trayGuard.Text = _cfg.GuardEnabled ? "暂停守护" : "开启守护";
            TrayMenuItemMeta guardMeta = _trayGuard.Tag as TrayMenuItemMeta;
            if (guardMeta != null) guardMeta.Icon = _cfg.GuardEnabled ? UiIconKind.Pause : UiIconKind.ShieldCheck;
            _trayGuard.Enabled = !_confirming && (_cfg.GuardEnabled || !_isBusy);
            _trayLogout.Enabled = _isCurrentlyOnline && !_isBusy && !_confirming;
            string tip = status + "\n" + detail;
            if (tip.Length > 63) tip = tip.Substring(0, 63);
            if (_trayIcon != null && _trayIcon.Text != tip) _trayIcon.Text = tip;
        }
    }
}

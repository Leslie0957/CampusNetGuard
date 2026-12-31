using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CampusNetGuard
{
    internal sealed partial class MainForm : Form
    {
        private static readonly Color BrandRed = UiTheme.BrandRed;
        private static readonly Color BrandRedHover = UiTheme.BrandRedHover;
        private static readonly Color OkGreen = UiTheme.OkGreen;
        private static readonly Color OkGreenHover = UiTheme.OkGreenHover;
        private static readonly Color WarnAmber = UiTheme.WarnAmber;
        private static readonly Color IdleGray = UiTheme.InkMuted;
        private static readonly Color BgPage = UiTheme.BgPage;
        private static readonly Color BorderColor = UiTheme.BorderSubtle;

        private AppConfig _cfg;
        private readonly bool _startMinimized;
        private readonly EventWaitHandle _showEvent;
        private Thread _showListenerThread;
        private volatile bool _exiting = false;
        private volatile bool _isBusy = false;
        private volatile bool _isCheckingUpdate = false;
        private bool _uiReady = false;
        private bool _firstVisibleHandled = false;
        private bool _hasShownTrayTip = false;
        private string _selectedDeviceType = DeviceProfile.PcId;

        private int _consecutiveCredErrors = 0;
        private DateTime _lastDropCheckUtc = DateTime.MinValue;
        private DateTime _nextAutoUpdateCheckUtc = DateTime.MaxValue;
        private readonly DateTime _appStartUtc = DateTime.UtcNow;
        private DateTime _sessionStartUtc = DateTime.MinValue;
        private bool _sessionFromGateway = false;
        private bool _isCurrentlyOnline = false;
        private bool _hasStatusCheckedOnce = false;
        private string _lastOnlineSubInfo = "";
        private bool _guardSettingsExpanded = true;
        private string _lastScheduleMinuteKey = "";
        private readonly UpdateChecker _updates = new UpdateChecker();
        private CancellationTokenSource _updateStop;
        private UpdateAvailableDialog _updateDialog;
        private bool _manualQueued, _backgroundCheck, _refreshBeforeDownload, _exitAfterUpdateCancel;
        private string _notifiedUpdateVersion = "";
        private UpdateCheckResult _pendingUpdate;
        private readonly RapidKickTracker _kickTracker = new RapidKickTracker();
        private ConflictAlertForm _conflictAlertForm;
        private ReconnectNoticeForm _reconnectNoticeForm;

        // UI Controls
        private Panel _titleBar;
        private RoundedButton _btnWinMin;
        private RoundedButton _btnWinMax;
        private RoundedButton _btnWinClose;
        private bool _wasMinimized;
        private Panel _updateBanner;
        private Label _lblBannerText;
        private VerticalScrollPanel _contentHost;
        private Panel _headerPanel;
        private PictureBox _picLogo;
        private Label _lblTitle;
        private Label _lblVer;
        private StatusPill _statusPill;
        private Label _lblSubStatus;
        private RoundedButton _btnCheckUpdate;
        private RoundedPanel _cardCred;
        private TextBox _txtUser;
        private RoundedButton _btnLogout;
        private TextBox _txtPass;
        private RoundedButton _btnTogglePass;
        private RoundedButton _btnUaPc;
        private RoundedButton _btnUaMobile;
        private ToolTip _toolTip;
        private Font _fontToggleNormal;
        private Font _fontToggleBold;

        private RoundedPanel _cardMode;
        private Panel _panelModeHeader;
        private Label _lblModeTitle;
        private Label _lblModeSummary;
        private RoundedButton _btnModeChevron;
        private Panel _divModeHeader;
        private Panel _panelModeBody;
        private ToggleSwitch _chkAutoRecover;
        private IntervalPicker _cboInterval;
        private ToggleSwitch _chkScheduled;
        private DayPillButton[] _chkDays;
        private ScheduleTimePicker _dtpTime;
        private bool _syncingModeSwitch;
        private ToggleSwitch _chkAutoStart;
        private ToggleSwitch _chkReconnectPopup;
        private ToggleSwitch _chkShowSessionInfo;
        private bool _suppressPrefCheckEvents = false;

        private RoundedButton _btnToggleGuard;
        private RoundedPanel _cardLog;
        private RoundedPanel _logWrap;
        private RunLogBox _txtLog;

        private NotifyIcon _trayIcon;
        private Icon _trayIconNormal;
        private Icon _trayIconUpdate;
        private Icon _trayIconBlink;
        private IntPtr _hTrayIconUpdate = IntPtr.Zero;
        private IntPtr _hTrayIconBlink = IntPtr.Zero;
        private System.Windows.Forms.Timer _updateBlinkTimer;
        private int _updateBlinkRemaining = 0;
        private bool _updateBlinkPhase = false;
        private bool _trayUpdateDismissed = false;
        private System.Windows.Forms.Timer _tickTimer;
        private System.Windows.Forms.Timer _sessionUiTimer;
        private System.Windows.Forms.Timer _quickCheckTimer;
        private string _quickCheckReason = "";
        private bool _lastTrayTipWasUpdate = false;

        private const int WM_NCCALCSIZE = 0x0083;
        private const int WM_NCHITTEST = 0x0084;
        private const int WM_NCLBUTTONDOWN = 0x00A1;
        private const int HTCAPTION = 2;
        private const int HTLEFT = 10;
        private const int HTRIGHT = 11;
        private const int HTTOP = 12;
        private const int HTTOPLEFT = 13;
        private const int HTTOPRIGHT = 14;
        private const int HTBOTTOM = 15;
        private const int HTBOTTOMLEFT = 16;
        private const int HTBOTTOMRIGHT = 17;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_ROUND = 2;

        [StructLayout(LayoutKind.Sequential)]
        private struct WinRect { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct NCCALCSIZE_PARAMS
        {
            public WinRect rgrc0, rgrc1, rgrc2;
            public IntPtr lppos;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DwmMargins { public int Left, Right, Top, Bottom; }

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        private static extern int GetDeviceCaps(IntPtr hdc, int nIndex);

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("dwmapi.dll")]
        private static extern int DwmExtendFrameIntoClientArea(IntPtr hWnd, ref DwmMargins pMarInset);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int pref = DWMWCP_ROUND;
                DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
                DwmMargins margins = new DwmMargins { Left = 0, Right = 0, Top = 1, Bottom = 0 };
                DwmExtendFrameIntoClientArea(Handle, ref margins);
            }
            catch { }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCCALCSIZE && m.WParam != IntPtr.Zero)
            {
                NCCALCSIZE_PARAMS p = (NCCALCSIZE_PARAMS)Marshal.PtrToStructure(m.LParam, typeof(NCCALCSIZE_PARAMS));
                int frameX = GetSystemMetrics(32) + GetSystemMetrics(92);
                int frameY = GetSystemMetrics(33) + GetSystemMetrics(92);
                p.rgrc0.Left += frameX;
                p.rgrc0.Right -= frameX;
                p.rgrc0.Bottom -= frameY;
                if (WindowState == FormWindowState.Maximized)
                {
                    p.rgrc0.Top += frameY;
                }
                Marshal.StructureToPtr(p, m.LParam, false);
                m.Result = IntPtr.Zero;
                return;
            }

            if (m.Msg == WM_NCHITTEST)
            {
                base.WndProc(ref m);
                if ((int)m.Result == 1 && WindowState == FormWindowState.Normal)
                {
                    Point pt = PointToClient(new Point((short)(m.LParam.ToInt64() & 0xFFFF), (short)((m.LParam.ToInt64() >> 16) & 0xFFFF)));
                    int grip = S(6);
                    bool top = pt.Y < grip;
                    bool left = pt.X < grip;
                    bool right = pt.X >= ClientSize.Width - grip;
                    bool bottom = pt.Y >= ClientSize.Height - grip;
                    if (top && left) { m.Result = (IntPtr)HTTOPLEFT; return; }
                    if (top && right) { m.Result = (IntPtr)HTTOPRIGHT; return; }
                    if (bottom && left) { m.Result = (IntPtr)HTBOTTOMLEFT; return; }
                    if (bottom && right) { m.Result = (IntPtr)HTBOTTOMRIGHT; return; }
                    if (top) { m.Result = (IntPtr)HTTOP; return; }
                    if (left) { m.Result = (IntPtr)HTLEFT; return; }
                    if (right) { m.Result = (IntPtr)HTRIGHT; return; }
                    if (bottom) { m.Result = (IntPtr)HTBOTTOM; return; }
                }
                return;
            }

            base.WndProc(ref m);
        }

        private void BeginWindowDrag(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (e.Clicks == 2)
            {
                ToggleMaximizeState();
                return;
            }
            ReleaseCapture();
            SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
        }

        private void ToggleMaximizeState()
        {
            WindowState = (WindowState == FormWindowState.Maximized)
                ? FormWindowState.Normal
                : FormWindowState.Maximized;
            UpdateMaximizeButtonIcon();
        }

        private void UpdateMaximizeButtonIcon()
        {
            if (_btnWinMax == null || _btnWinMax.IsDisposed) return;
            bool maxed = WindowState == FormWindowState.Maximized;
            _btnWinMax.Icon = maxed ? UiIconKind.WindowRestore : UiIconKind.WindowMaximize;
            _btnWinMax.AccessibleName = maxed ? "还原窗口" : "最大化窗口";
            _btnWinMax.Invalidate();
        }

        private float _dpiScale = 1.0f;

        private float DetectDpiScale()
        {
            IntPtr hdc = IntPtr.Zero;
            try
            {
                hdc = GetDC(IntPtr.Zero);
                if (hdc != IntPtr.Zero)
                {
                    int dpiX = GetDeviceCaps(hdc, 88);
                    if (dpiX >= 96 && dpiX <= 480)
                    {
                        return dpiX / 96.0f;
                    }
                }
            }
            catch { }
            finally
            {
                if (hdc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, hdc);
            }
            return 1.0f;
        }

        private int S(int px)
        {
            return (int)Math.Round(px * _dpiScale);
        }

        private Image LoadEmbeddedLogo()
        {
            try
            {
                Stream st = typeof(MainForm).Assembly.GetManifestResourceStream("cqcai_logo.png");
                if (st != null)
                {
                    return Image.FromStream(st);
                }
            }
            catch { }
            return null;
        }

        public MainForm(bool startMinimized, string showEventName)
        {
            _startMinimized = startMinimized;
            _dpiScale = DetectDpiScale();
            _cfg = ConfigStore.Load();

            bool created;
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, showEventName, out created);

            InitializeUi();
            ApplyConfigToUi();
            _uiReady = true;
            if (!IsHandleCreated) CreateHandle();
            StartShowEventListener();

            if (_cfg.IsFreshConfig)
            {
                try { ConfigStore.SetAutoStart(true); } catch { }
                _cfg.StartWithWindows = ConfigStore.IsAutoStartEnabled();
                _cfg.IsFreshConfig = false;
                _chkAutoStart.CheckedChanged -= OnAutoStartCheckedChanged;
                _chkAutoStart.Checked = _cfg.StartWithWindows;
                _chkAutoStart.CheckedChanged += OnAutoStartCheckedChanged;
                UpdateGuardModeSummary();
                try { ConfigStore.Save(_cfg); } catch { }
                if (_cfg.StartWithWindows)
                {
                    AppendLog("已默认开启开机自启动（静默托盘启动），可在「守护设置」关闭。");
                }
            }
            else if (ConfigStore.SyncAutoStartPathIfEnabled())
            {
                AppendLog("已自动修复开机自启动路径为当前程序位置。");
            }

            Shown += delegate
            {
                if (_txtUser != null) _txtUser.SelectionLength = 0;
                if (_btnToggleGuard != null) ActiveControl = _btnToggleGuard;
                UpdateLogoutButtonState();
            };

            _quickCheckTimer = new System.Windows.Forms.Timer();
            _quickCheckTimer.Interval = 3500;
            _quickCheckTimer.Tick += OnQuickCheckTimerTick;

            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;

            _tickTimer = new System.Windows.Forms.Timer();
            _tickTimer.Interval = 1000;
            _tickTimer.Tick += OnTimerTick;
            _tickTimer.Start();

            _sessionUiTimer = new System.Windows.Forms.Timer();
            _sessionUiTimer.Interval = 1000;
            _sessionUiTimer.Tick += delegate
            {
                if (_suspended || _exiting) return;
                RefreshDashboard();
                _stats.Save(false);
                if (Visible && IsSessionInfoEnabled())
                {
                    UpdateSessionInfo();
                }
            };
            _sessionUiTimer.Start();

            // 启动 5 秒后静默检查一次 GitHub 新版本，之后每 4 小时自动轮询一次
            _nextAutoUpdateCheckUtc = DateTime.UtcNow.AddSeconds(5);

            bool shouldStartExpanded = !(_cfg.GuardEnabled || (_cfg.HasStartedGuardOnce.HasValue && _cfg.HasStartedGuardOnce.Value));
            SetGuardSettingsExpanded(shouldStartExpanded, true);

            if (_cfg.GuardEnabled && !string.IsNullOrEmpty(_cfg.Username) && !string.IsNullOrEmpty(ConfigStore.DecryptPassword(_cfg.PasswordEncrypted)))
            {
                AppendLog("自动守护已启动。");
                UpdateGuardButtonVisual();
                UpdateSessionInfo();
            }
            else
            {
                _cfg.GuardEnabled = false;
                UpdateGuardButtonVisual();
                SetStatus("未开启守护", "", IdleGray);
                UpdateSessionInfo();
                AppendLog("就绪。");
            }
            // 等待 WinForms 消息循环启动，保证首次异步检测也在 UI 线程提交结果。
            BeginInvoke(new Action(delegate
            {
                if (!_exiting && !_quickCheckTimer.Enabled)
                    TriggerCheckAsync(AutoRecover, !_cfg.GuardEnabled);
            }));
        }

        private RoundedPanel CreateInputWrap(int x, int y, int w, int h, out TextBox inner)
        {
            RoundedPanel wrap = new RoundedPanel();
            wrap.Location = new Point(x, y);
            wrap.Size = new Size(w, h);
            wrap.CornerRadius = S(7);
            wrap.FillColor = UiTheme.SurfaceSubtle;
            wrap.BorderColor = Color.Transparent;
            wrap.BorderWidth = 0f;
            wrap.Cursor = Cursors.IBeam;

            TextBox tb = new TextBox();
            tb.BorderStyle = BorderStyle.None;
            tb.BackColor = wrap.FillColor;
            tb.ForeColor = UiTheme.InkPrimary;
            tb.Font = UiTheme.CreateFont(UiTheme.SizeBody, false);
            tb.Location = new Point(S(10), Math.Max(2, (h - tb.PreferredHeight) / 2));
            tb.Width = Math.Max(S(40), w - S(20));
            tb.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            wrap.Controls.Add(tb);

            wrap.Resize += delegate
            {
                tb.Location = new Point(S(10), Math.Max(2, (wrap.Height - tb.PreferredHeight) / 2));
                tb.Width = Math.Max(S(40), wrap.Width - S(20));
            };
            wrap.Click += delegate { tb.Focus(); };
            tb.Enter += delegate
            {
                wrap.FillColor = Color.White;
                tb.BackColor = Color.White;
                wrap.BorderColor = UiTheme.FocusBorder;
                wrap.BorderWidth = 1f;
                wrap.Invalidate();
            };
            tb.Leave += delegate
            {
                wrap.FillColor = UiTheme.SurfaceSubtle;
                tb.BackColor = wrap.FillColor;
                wrap.BorderColor = Color.Transparent;
                wrap.BorderWidth = 0f;
                wrap.Invalidate();
            };

            inner = tb;
            return wrap;
        }

        private void InitializeUi()
        {
            AutoScaleMode = AutoScaleMode.None;
            Text = "校园网登录工具";
            Font = UiTheme.CreateFont(UiTheme.SizeBody, false);
            BackColor = BgPage;
            ForeColor = UiTheme.InkPrimary;
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(S(500), S(606));
            MinimumSize = new Size(S(476), S(540));

            _fontToggleNormal = UiTheme.CreateFont(UiTheme.SizeBody, false);
            _fontToggleBold = UiTheme.CreateFont(UiTheme.SizeBody, true);
            _toolTip = new ToolTip();
            _toolTip.AutoPopDelay = 10000;
            _toolTip.InitialDelay = 400;
            _toolTip.ReshowDelay = 100;

            Icon appIcon = null;
            try
            {
                appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch { }
            if (appIcon != null)
            {
                Icon = appIcon;
            }

            // Subtle Tinted Top Window Chrome (blank top-left, clean window controls top-right)
            _titleBar = new Panel();
            _titleBar.BackColor = UiTheme.TitleBarBg;
            _titleBar.Location = new Point(0, 0);
            _titleBar.Size = new Size(S(500), S(30));
            _titleBar.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _titleBar.MouseDown += delegate(object s, MouseEventArgs ev) { BeginWindowDrag(ev); };
            _titleBar.Resize += delegate { _titleBar.Invalidate(); };
            _titleBar.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Color.FromArgb(232, 235, 240)))
                {
                    e.Graphics.DrawLine(p, 0, _titleBar.Height - 1, _titleBar.Width, _titleBar.Height - 1);
                }
            };
            Controls.Add(_titleBar);

            int winBtnW = S(42);
            int winBtnH = S(29);

            _btnWinClose = new RoundedButton();
            _btnWinClose.Text = "";
            _btnWinClose.AccessibleName = "关闭到托盘";
            _btnWinClose.CornerRadius = 0;
            _btnWinClose.FillColor = UiTheme.TitleBarBg;
            _btnWinClose.HoverColor = Color.FromArgb(232, 17, 35);
            _btnWinClose.PressColor = Color.FromArgb(196, 16, 32);
            _btnWinClose.ForeColor = UiTheme.InkSecondary;
            _btnWinClose.HoverForeColor = Color.White;
            _btnWinClose.Icon = UiIconKind.Close;
            _btnWinClose.IconSize = S(12);
            _btnWinClose.Location = new Point(_titleBar.Width - winBtnW, 0);
            _btnWinClose.Size = new Size(winBtnW, winBtnH);
            _btnWinClose.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnWinClose.Click += delegate { Close(); };
            _titleBar.Controls.Add(_btnWinClose);

            _btnWinMax = new RoundedButton();
            _btnWinMax.Text = "";
            _btnWinMax.AccessibleName = "最大化窗口";
            _btnWinMax.CornerRadius = 0;
            _btnWinMax.FillColor = UiTheme.TitleBarBg;
            _btnWinMax.HoverColor = UiTheme.TitleBarHover;
            _btnWinMax.PressColor = UiTheme.TitleBarPress;
            _btnWinMax.ForeColor = UiTheme.InkSecondary;
            _btnWinMax.HoverForeColor = UiTheme.InkPrimary;
            _btnWinMax.Icon = UiIconKind.WindowMaximize;
            _btnWinMax.IconSize = S(12);
            _btnWinMax.Location = new Point(_titleBar.Width - winBtnW * 2, 0);
            _btnWinMax.Size = new Size(winBtnW, winBtnH);
            _btnWinMax.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnWinMax.Click += delegate { ToggleMaximizeState(); };
            _titleBar.Controls.Add(_btnWinMax);

            _btnWinMin = new RoundedButton();
            _btnWinMin.Text = "";
            _btnWinMin.AccessibleName = "最小化到任务栏";
            _btnWinMin.CornerRadius = 0;
            _btnWinMin.FillColor = UiTheme.TitleBarBg;
            _btnWinMin.HoverColor = UiTheme.TitleBarHover;
            _btnWinMin.PressColor = UiTheme.TitleBarPress;
            _btnWinMin.ForeColor = UiTheme.InkSecondary;
            _btnWinMin.HoverForeColor = UiTheme.InkPrimary;
            _btnWinMin.Icon = UiIconKind.WindowMinimize;
            _btnWinMin.IconSize = S(12);
            _btnWinMin.Location = new Point(_titleBar.Width - winBtnW * 3, 0);
            _btnWinMin.Size = new Size(winBtnW, winBtnH);
            _btnWinMin.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnWinMin.Click += delegate { WindowState = FormWindowState.Minimized; };
            _titleBar.Controls.Add(_btnWinMin);

            _toolTip.SetToolTip(_btnWinMin, "最小化到任务栏");
            _toolTip.SetToolTip(_btnWinClose, "隐藏到右下角托盘继续守护");

            // Top Update Notification Banner (hidden until a newer GitHub Release is detected)
            _updateBanner = new Panel();
            _updateBanner.BackColor = UiTheme.BrandRedSoft;
            _updateBanner.Location = new Point(0, S(30));
            _updateBanner.Size = new Size(S(500), S(36));
            _updateBanner.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _updateBanner.Visible = false;
            _updateBanner.Resize += delegate { _updateBanner.Invalidate(); };
            _updateBanner.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                int dot = S(6);
                using (SolidBrush br = new SolidBrush(BrandRed))
                {
                    e.Graphics.FillEllipse(br, S(18), (_updateBanner.Height - dot) / 2, dot, dot);
                }
                using (Pen p = new Pen(UiTheme.BrandRedBorder))
                {
                    e.Graphics.DrawLine(p, 0, _updateBanner.Height - 1, _updateBanner.Width, _updateBanner.Height - 1);
                }
            };
            Controls.Add(_updateBanner);

            _lblBannerText = new Label();
            _lblBannerText.Text = "";
            _lblBannerText.Font = UiTheme.CreateFont(UiTheme.SizeCaption, true);
            _lblBannerText.ForeColor = BrandRed;
            _lblBannerText.BackColor = _updateBanner.BackColor;
            _lblBannerText.Location = new Point(S(32), 0);
            _lblBannerText.Size = new Size(S(342), S(35));
            _lblBannerText.TextAlign = ContentAlignment.MiddleLeft;
            _lblBannerText.AutoEllipsis = true;
            _lblBannerText.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _lblBannerText.Cursor = Cursors.Hand;
            _lblBannerText.Click += delegate { OpenPendingUpdateDialog(); };
            _updateBanner.Controls.Add(_lblBannerText);

            RoundedButton btnBannerOpen = new RoundedButton();
            btnBannerOpen.Text = "查看更新";
            btnBannerOpen.Font = UiTheme.CreateFont(UiTheme.SizeCaption, true);
            btnBannerOpen.Location = new Point(S(382), S(6));
            btnBannerOpen.Size = new Size(S(72), S(24));
            btnBannerOpen.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnBannerOpen.CornerRadius = S(6);
            UiTheme.StylePrimary(btnBannerOpen, BrandRed, BrandRedHover);
            btnBannerOpen.Click += delegate { OpenPendingUpdateDialog(); };
            _updateBanner.Controls.Add(btnBannerOpen);

            RoundedButton btnBannerClose = new RoundedButton();
            btnBannerClose.Text = "";
            btnBannerClose.AccessibleName = "关闭更新提示";
            btnBannerClose.Icon = UiIconKind.Close;
            btnBannerClose.IconSize = S(13);
            btnBannerClose.Location = new Point(S(460), S(6));
            btnBannerClose.Size = new Size(S(24), S(24));
            btnBannerClose.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnBannerClose.CornerRadius = S(6);
            btnBannerClose.FillColor = _updateBanner.BackColor;
            btnBannerClose.HoverColor = Color.FromArgb(254, 226, 226);
            btnBannerClose.PressColor = UiTheme.BrandRedBorder;
            btnBannerClose.ForeColor = BrandRed;
            btnBannerClose.Click += delegate { HideUpdateBanner(); };
            _updateBanner.Controls.Add(btnBannerClose);

            // Pinned Header Banner (sits cleanly above vertical scroll area; never triggers horizontal scroll)
            _headerPanel = new Panel();
            _headerPanel.BackColor = Color.White;
            _headerPanel.Location = new Point(0, S(30));
            _headerPanel.Size = new Size(S(500), S(74));
            _headerPanel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _headerPanel.MouseDown += delegate(object s, MouseEventArgs ev) { BeginWindowDrag(ev); };
            _headerPanel.Resize += delegate { _headerPanel.Invalidate(); };
            _headerPanel.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(UiTheme.Divider))
                {
                    e.Graphics.DrawLine(p, 0, _headerPanel.Height - 1, _headerPanel.Width, _headerPanel.Height - 1);
                }
            };
            Controls.Add(_headerPanel);

            _picLogo = new PictureBox();
            _picLogo.Location = new Point(S(18), S(16));
            _picLogo.Size = new Size(S(42), S(42));
            _picLogo.SizeMode = PictureBoxSizeMode.Zoom;
            _picLogo.MouseDown += delegate(object s, MouseEventArgs ev) { BeginWindowDrag(ev); };
            Image embeddedLogo = LoadEmbeddedLogo();
            if (embeddedLogo != null)
            {
                _picLogo.Image = embeddedLogo;
            }
            else if (appIcon != null)
            {
                _picLogo.Image = appIcon.ToBitmap();
            }
            _headerPanel.Controls.Add(_picLogo);

            _lblTitle = new Label();
            _lblTitle.Text = "校园网登录工具";
            _lblTitle.Font = UiTheme.CreateFont(UiTheme.SizeTitle, true);
            _lblTitle.ForeColor = UiTheme.InkPrimary;
            _lblTitle.AutoSize = true;
            _lblTitle.Location = new Point(S(72), S(12));
            _lblTitle.MouseDown += delegate(object s, MouseEventArgs ev) { BeginWindowDrag(ev); };
            _headerPanel.Controls.Add(_lblTitle);

            _lblVer = new Label();
            _lblVer.Text = "v" + AppMeta.CurrentVersion;
            _lblVer.Font = UiTheme.CreateFont(UiTheme.SizeCaption, false);
            _lblVer.ForeColor = UiTheme.InkMuted;
            _lblVer.AutoSize = true;
            _lblVer.Location = new Point(_lblTitle.Left + _lblTitle.PreferredWidth + S(6), S(17));
            _lblVer.MouseDown += delegate(object s, MouseEventArgs ev) { BeginWindowDrag(ev); };
            _headerPanel.Controls.Add(_lblVer);

            _btnCheckUpdate = new RoundedButton();
            _btnCheckUpdate.Text = "检查更新";
            _btnCheckUpdate.Font = UiTheme.CreateFont(UiTheme.SizeCaption, false);
            _btnCheckUpdate.Location = new Point(S(392), S(12));
            _btnCheckUpdate.Size = new Size(S(86), S(26));
            _btnCheckUpdate.CornerRadius = S(6);
            UiTheme.StyleSecondary(_btnCheckUpdate);
            _btnCheckUpdate.Icon = UiIconKind.Refresh;
            _btnCheckUpdate.IconSize = S(13);
            _btnCheckUpdate.DotSize = S(5);
            _btnCheckUpdate.Click += delegate { TriggerUpdateCheckAsync(false); };
            _headerPanel.Controls.Add(_btnCheckUpdate);

            _statusPill = new StatusPill(_dpiScale);
            _statusPill.Location = new Point(S(72), S(42));
            _statusPill.Size = new Size(S(110), S(22));
            _statusPill.SetState("未开启守护", IdleGray, false);
            _headerPanel.Controls.Add(_statusPill);

            _lblSubStatus = new Label();
            _lblSubStatus.Text = "";
            _lblSubStatus.Font = UiTheme.CreateFont(UiTheme.SizeCaption, false);
            _lblSubStatus.ForeColor = UiTheme.InkMuted;
            _lblSubStatus.AutoSize = false;
            _lblSubStatus.AutoEllipsis = true;
            _lblSubStatus.Size = new Size(S(210), S(22));
            _lblSubStatus.Location = new Point(S(268), S(42));
            _lblSubStatus.TextAlign = ContentAlignment.MiddleRight;
            _lblSubStatus.MouseDown += delegate(object s, MouseEventArgs ev) { BeginWindowDrag(ev); };
            _headerPanel.Controls.Add(_lblSubStatus);

            _contentHost = new VerticalScrollPanel();
            _contentHost.BackColor = BgPage;
            _contentHost.Location = new Point(0, S(104));
            _contentHost.Size = new Size(ClientSize.Width, Math.Max(S(200), ClientSize.Height - S(104)));
            _contentHost.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _contentHost.HorizontalScroll.Enabled = false;
            _contentHost.HorizontalScroll.Visible = false;
            _contentHost.HorizontalScroll.Maximum = 0;
            Controls.Add(_contentHost);

            // Card 1: 账号与设备类型
            _cardCred = CreateCard(S(18), S(88), S(460), S(150));
            _contentHost.Controls.Add(_cardCred);

            Label lblUser = new Label();
            lblUser.Text = "学号 / 工号";
            lblUser.Font = UiTheme.CreateFont(UiTheme.SizeBody, false);
            lblUser.ForeColor = UiTheme.InkSecondary;
            lblUser.Location = new Point(S(16), S(15));
            lblUser.Size = new Size(S(82), S(34));
            lblUser.TextAlign = ContentAlignment.MiddleLeft;
            _cardCred.Controls.Add(lblUser);

            RoundedPanel userWrap = CreateInputWrap(S(102), S(15), S(270), S(34), out _txtUser);
            userWrap.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _txtUser.KeyDown += delegate(object s, KeyEventArgs ev)
            {
                if (ev.KeyCode == Keys.Enter)
                {
                    ev.SuppressKeyPress = true;
                    if (_txtPass != null) _txtPass.Focus();
                }
            };
            _cardCred.Controls.Add(userWrap);

            _btnLogout = new RoundedButton();
            _btnLogout.Text = "注销";
            _btnLogout.Location = new Point(S(380), S(15));
            _btnLogout.Size = new Size(S(64), S(34));
            _btnLogout.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnLogout.CornerRadius = S(7);
            UiTheme.StyleSecondary(_btnLogout);
            _btnLogout.HoverColor = UiTheme.BrandRedSoft;
            _btnLogout.PressColor = Color.FromArgb(254, 226, 226);
            _btnLogout.HoverForeColor = BrandRed;
            _btnLogout.Font = UiTheme.CreateFont(UiTheme.SizeCaption, false);
            _btnLogout.Enabled = false;
            _btnLogout.Click += delegate { RequestLogout(); };
            _cardCred.Controls.Add(_btnLogout);

            Label lblPass = new Label();
            lblPass.Text = "校园网密码";
            lblPass.Font = UiTheme.CreateFont(UiTheme.SizeBody, false);
            lblPass.ForeColor = UiTheme.InkSecondary;
            lblPass.Location = new Point(S(16), S(58));
            lblPass.Size = new Size(S(82), S(34));
            lblPass.TextAlign = ContentAlignment.MiddleLeft;
            _cardCred.Controls.Add(lblPass);

            RoundedPanel passWrap = CreateInputWrap(S(102), S(58), S(270), S(34), out _txtPass);
            passWrap.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _txtPass.UseSystemPasswordChar = true;
            _txtPass.KeyDown += delegate(object s, KeyEventArgs ev)
            {
                if (ev.KeyCode == Keys.Enter)
                {
                    ev.SuppressKeyPress = true;
                    if (!_cfg.GuardEnabled && !_isBusy)
                    {
                        OnToggleGuardClick(null, EventArgs.Empty);
                    }
                }
            };
            _cardCred.Controls.Add(passWrap);

            _btnTogglePass = new RoundedButton();
            _btnTogglePass.Text = "隐藏";
            _btnTogglePass.Location = new Point(S(380), S(58));
            _btnTogglePass.Size = new Size(S(64), S(34));
            _btnTogglePass.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnTogglePass.CornerRadius = S(7);
            UiTheme.StyleSecondary(_btnTogglePass);
            _btnTogglePass.Icon = UiIconKind.EyeOff;
            _btnTogglePass.IconSize = S(13);
            _btnTogglePass.Font = UiTheme.CreateFont(UiTheme.SizeCaption, false);
            _btnTogglePass.Click += delegate
            {
                SetPasswordMasked(!_txtPass.UseSystemPasswordChar);
            };
            _cardCred.Controls.Add(_btnTogglePass);
            SetPasswordMasked(false);

            Label lblDevice = new Label();
            lblDevice.Text = "设备类型";
            lblDevice.Font = UiTheme.CreateFont(UiTheme.SizeBody, false);
            lblDevice.ForeColor = UiTheme.InkSecondary;
            lblDevice.Location = new Point(S(16), S(101));
            lblDevice.Size = new Size(S(82), S(34));
            lblDevice.TextAlign = ContentAlignment.MiddleLeft;
            _cardCred.Controls.Add(lblDevice);

            RoundedPanel segTrack = new RoundedPanel();
            segTrack.Location = new Point(S(102), S(101));
            segTrack.Size = new Size(S(342), S(34));
            segTrack.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            segTrack.CornerRadius = S(8);
            segTrack.FillColor = UiTheme.SurfaceTrack;
            segTrack.BorderColor = Color.Transparent;
            segTrack.BorderWidth = 0f;
            _cardCred.Controls.Add(segTrack);

            _btnUaPc = new RoundedButton();
            _btnUaPc.CornerRadius = S(6);
            _btnUaPc.Icon = UiIconKind.Monitor;
            _btnUaPc.IconSize = S(13);
            _btnUaPc.Click += delegate { SelectDeviceType(DeviceProfile.PcId, true); };
            segTrack.Controls.Add(_btnUaPc);

            _btnUaMobile = new RoundedButton();
            _btnUaMobile.CornerRadius = S(6);
            _btnUaMobile.Icon = UiIconKind.Phone;
            _btnUaMobile.IconSize = S(13);
            _btnUaMobile.Click += delegate { SelectDeviceType(DeviceProfile.MobileId, true); };
            segTrack.Controls.Add(_btnUaMobile);

            Action layoutSegments = delegate
            {
                int pad = S(3);
                int gap = S(3);
                int avail = Math.Max(S(120), segTrack.Width - pad * 2);
                int half = (avail - gap) / 2;
                int h = Math.Max(S(20), segTrack.Height - pad * 2);
                _btnUaPc.Location = new Point(pad, pad);
                _btnUaPc.Size = new Size(half, h);
                _btnUaMobile.Location = new Point(pad + half + gap, pad);
                _btnUaMobile.Size = new Size(avail - half - gap, h);
            };
            layoutSegments();
            segTrack.Resize += delegate { layoutSegments(); };

            _toolTip.SetToolTip(_btnUaPc, "PC 端\n" + DeviceProfile.PcUserAgent);
            _toolTip.SetToolTip(_btnUaMobile, "移动端\n" + DeviceProfile.MobileUserAgent);

            // Card 2: 守护设置（可收缩）
            _cardMode = CreateCard(S(18), S(298), S(460), S(198));
            _contentHost.Controls.Add(_cardMode);

            _panelModeHeader = new Panel();
            _panelModeHeader.BackColor = Color.White;
            _panelModeHeader.Location = new Point(S(8), S(2));
            _panelModeHeader.Size = new Size(S(444), S(38));
            _panelModeHeader.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _panelModeHeader.Cursor = Cursors.Hand;
            _cardMode.Controls.Add(_panelModeHeader);

            _lblModeTitle = new Label();
            _lblModeTitle.Text = "守护设置";
            _lblModeTitle.Font = UiTheme.CreateFont(UiTheme.SizeBody, true);
            _lblModeTitle.ForeColor = UiTheme.InkPrimary;
            _lblModeTitle.BackColor = Color.White;
            _lblModeTitle.Location = new Point(S(8), 0);
            _lblModeTitle.Size = new Size(S(68), S(38));
            _lblModeTitle.TextAlign = ContentAlignment.MiddleLeft;
            _lblModeTitle.Cursor = Cursors.Hand;
            _panelModeHeader.Controls.Add(_lblModeTitle);

            _lblModeSummary = new Label();
            _lblModeSummary.Text = "";
            _lblModeSummary.Font = UiTheme.CreateFont(UiTheme.SizeCaption, false);
            _lblModeSummary.ForeColor = UiTheme.InkMuted;
            _lblModeSummary.BackColor = Color.White;
            _lblModeSummary.Location = new Point(S(80), 0);
            _lblModeSummary.Size = new Size(S(294), S(38));
            _lblModeSummary.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _lblModeSummary.TextAlign = ContentAlignment.MiddleLeft;
            _lblModeSummary.AutoEllipsis = true;
            _lblModeSummary.Cursor = Cursors.Hand;
            _panelModeHeader.Controls.Add(_lblModeSummary);

            _btnModeChevron = new RoundedButton();
            _btnModeChevron.Text = "收起";
            _btnModeChevron.Font = UiTheme.CreateFont(UiTheme.SizeCaption, false);
            _btnModeChevron.Location = new Point(S(380), S(6));
            _btnModeChevron.Size = new Size(S(56), S(26));
            _btnModeChevron.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnModeChevron.CornerRadius = S(6);
            UiTheme.StyleGhost(_btnModeChevron);
            _btnModeChevron.Icon = UiIconKind.ChevronUp;
            _btnModeChevron.IconAfterText = true;
            _btnModeChevron.IconSize = S(13);
            _panelModeHeader.Controls.Add(_btnModeChevron);

            EventHandler expandOnlyHandler = delegate
            {
                if (!_guardSettingsExpanded) SetGuardSettingsExpanded(true, true);
            };
            _panelModeHeader.Click += expandOnlyHandler;
            _lblModeTitle.Click += expandOnlyHandler;
            _lblModeSummary.Click += expandOnlyHandler;
            _btnModeChevron.Click += delegate
            {
                SetGuardSettingsExpanded(!_guardSettingsExpanded, true);
            };

            _divModeHeader = new Panel();
            _divModeHeader.BackColor = UiTheme.Divider;
            _divModeHeader.Location = new Point(S(16), S(41));
            _divModeHeader.Size = new Size(S(428), Math.Max(1, S(1)));
            _divModeHeader.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _cardMode.Controls.Add(_divModeHeader);

            _panelModeBody = new Panel();
            _panelModeBody.BackColor = Color.White;
            _panelModeBody.Location = new Point(S(8), S(42));
            _panelModeBody.Size = new Size(S(444), S(214));
            _panelModeBody.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _cardMode.Controls.Add(_panelModeBody);

            _chkAutoRecover = AddToggleSettingRow(_panelModeBody, "断网自动重登", S(11), OnAutoRecoverChanged);

            _cboInterval = new IntervalPicker();
            _cboInterval.Font = UiTheme.CreateFont(UiTheme.SizeCaption, false);
            _cboInterval.SetBounds(S(290), S(9), S(90), S(28));
            _cboInterval.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _cboInterval.SelectedIndexChanged += OnIntervalChanged;
            _panelModeBody.Controls.Add(_cboInterval);

            Label lblInt = new Label();
            lblInt.Text = "检测周期";
            lblInt.ForeColor = UiTheme.InkMuted;
            lblInt.Font = UiTheme.CreateFont(UiTheme.SizeCaption, false);
            lblInt.Location = new Point(S(220), _cboInterval.Top);
            lblInt.Size = new Size(S(64), _cboInterval.Height);
            lblInt.TextAlign = ContentAlignment.MiddleRight;
            lblInt.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _panelModeBody.Controls.Add(lblInt);

            Panel div1 = new Panel();
            div1.BackColor = UiTheme.Divider;
            div1.Location = new Point(S(8), S(46));
            div1.Size = new Size(S(428), Math.Max(1, S(1)));
            div1.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _panelModeBody.Controls.Add(div1);

            _chkScheduled = AddToggleSettingRow(_panelModeBody, "定时刷新重登", S(56), OnScheduledToggleChanged);

            _dtpTime = new ScheduleTimePicker();
            _dtpTime.Font = _cboInterval.Font;
            _dtpTime.SetBounds(_cboInterval.Left, S(54), _cboInterval.Width, _cboInterval.Height);
            _dtpTime.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _dtpTime.LostFocus += OnScheduleEdited;
            _panelModeBody.Controls.Add(_dtpTime);

            string[] dayLabels = new string[] { "一", "二", "三", "四", "五", "六", "日" };
            int[] dayValues = new int[] { 1, 2, 3, 4, 5, 6, 0 };
            _chkDays = new DayPillButton[7];
            Font dayFont = UiTheme.CreateFont(UiTheme.SizeCaption, true);
            for (int i = 0; i < 7; i++)
            {
                DayPillButton dp = new DayPillButton();
                dp.Text = dayLabels[i];
                dp.Tag = dayValues[i];
                dp.Font = dayFont;
                dp.CornerRadius = S(6);
                dp.CheckedChanged += OnScheduleEdited;
                _panelModeBody.Controls.Add(dp);
                _chkDays[i] = dp;
            }

            Action layoutDays = delegate
            {
                int left = S(8);
                int avail = Math.Max(S(240), _panelModeBody.Width - left * 2);
                int gap = S(6);
                int w = (avail - gap * 6) / 7;
                int y = S(89);
                int h = S(26);
                for (int i = 0; i < 7; i++)
                {
                    int x = left + i * (w + gap);
                    int cw = (i == 6) ? (avail - i * (w + gap)) : w;
                    _chkDays[i].Location = new Point(x, y);
                    _chkDays[i].Size = new Size(cw, h);
                }
            };
            layoutDays();
            _panelModeBody.Resize += delegate { layoutDays(); };

            Panel div2 = new Panel();
            div2.BackColor = UiTheme.Divider;
            div2.Location = new Point(S(8), S(122));
            div2.Size = new Size(S(428), Math.Max(1, S(1)));
            div2.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _panelModeBody.Controls.Add(div2);

            _chkAutoStart = AddToggleSettingRow(_panelModeBody, "开机自启动", S(130), OnAutoStartCheckedChanged);
            _chkReconnectPopup = AddToggleSettingRow(_panelModeBody, "重连成功弹窗", S(158), OnReconnectPopupCheckChanged);
            _chkShowSessionInfo = AddToggleSettingRow(_panelModeBody, "显示本次登录信息", S(186), OnShowSessionInfoCheckChanged);

            // Action Button (Full Width)
            _btnToggleGuard = new RoundedButton();
            _btnToggleGuard.Text = "开启守护";
            _btnToggleGuard.Font = UiTheme.CreateFont(UiTheme.SizeBody, true);
            _btnToggleGuard.Location = new Point(S(18), S(508));
            _btnToggleGuard.Size = new Size(S(460), S(40));
            _btnToggleGuard.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            _btnToggleGuard.CornerRadius = S(8);
            _btnToggleGuard.IconSize = S(14);
            UiTheme.StylePrimary(_btnToggleGuard, BrandRed, BrandRedHover);
            _btnToggleGuard.Icon = UiIconKind.ShieldCheck;
            _btnToggleGuard.Click += OnToggleGuardClick;
            _contentHost.Controls.Add(_btnToggleGuard);

            InitializeStatistics();

            // Log Card
            _txtLog = new RunLogBox();
            _logWrap = new RoundedPanel();
            _logWrap.Location = new Point(S(16), S(38));
            _logWrap.Size = new Size(S(428), _txtLog.MinimumSize.Height + S(12));
            _logWrap.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _logWrap.CornerRadius = S(7);
            _logWrap.FillColor = UiTheme.SurfaceRaised;
            _logWrap.BorderWidth = 0f;

            _txtLog.Location = new Point(S(10), S(6));
            _txtLog.Size = new Size(S(408), _txtLog.MinimumSize.Height);
            _txtLog.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _logWrap.Controls.Add(_txtLog);

            _cardLog = CreateCard(S(18), 0, S(460), LogCardHeight);
            _contentHost.Controls.Add(_cardLog);

            Label lblLogTitle = new Label();
            lblLogTitle.Text = "运行日志";
            lblLogTitle.Font = UiTheme.CreateFont(UiTheme.SizeBody, true);
            lblLogTitle.ForeColor = UiTheme.InkPrimary;
            lblLogTitle.Location = new Point(S(16), S(11));
            lblLogTitle.AutoSize = true;
            _cardLog.Controls.Add(lblLogTitle);

            var diagnose = new RoundedButton();
            diagnose.Text = "网络诊断";
            diagnose.Font = UiTheme.CreateFont(UiTheme.SizeCaption, false);
            diagnose.SetBounds(S(310), S(7), S(86), S(26));
            diagnose.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            diagnose.CornerRadius = S(6);
            UiTheme.StyleSecondary(diagnose);
            diagnose.Icon = UiIconKind.Activity;
            diagnose.IconSize = S(13);
            diagnose.AccessibleRole = AccessibleRole.PushButton;
            diagnose.AccessibleName = diagnose.Text;
            _toolTip.SetToolTip(diagnose, "检查本机网络和校园网认证状态，可复制脱敏报告");
            diagnose.Click += delegate
            {
                using (var dialog = new NetworkDiagnosticDialog(_dpiScale, Icon, _cfg.PortalHost, _cfg.PortalPort))
                    dialog.ShowDialog(this);
            };
            _cardLog.Controls.Add(diagnose);

            RoundedButton btnClearLog = new RoundedButton();
            btnClearLog.Text = "清空";
            btnClearLog.Font = UiTheme.CreateFont(UiTheme.SizeCaption, false);
            btnClearLog.Location = new Point(S(402), S(7));
            btnClearLog.Size = new Size(S(42), S(26));
            btnClearLog.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnClearLog.CornerRadius = S(6);
            UiTheme.StyleGhost(btnClearLog);
            btnClearLog.ForeColor = UiTheme.InkMuted;
            btnClearLog.Click += delegate
            {
                if (_txtLog != null && !_txtLog.IsDisposed) _txtLog.Clear();
            };
            _cardLog.Controls.Add(btnClearLog);

            _cardLog.Controls.Add(_logWrap);
            _contentHost.Resize += delegate
            {
                LayoutContentWidth();
                FitLogCard();
            };
            Resize += delegate
            {
                if (_headerPanel != null) _headerPanel.Width = ClientSize.Width;
                if (_titleBar != null) _titleBar.Width = ClientSize.Width;
                LayoutContentWidth();
            };
            LayoutContentWidth();

            Rectangle workArea = Screen.PrimaryScreen.WorkingArea;
            int maxClientH = workArea.Height - S(64);
            if (maxClientH >= S(520) && ClientSize.Height > maxClientH)
            {
                ClientSize = new Size(ClientSize.Width, maxClientH);
            }

            ContextMenuStrip trayMenu = CreateTrayMenu();
            _trayIconNormal = appIcon != null ? appIcon : SystemIcons.Application;
            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = _trayIconNormal;
            _trayIcon.Text = "校园网登录工具";
            _trayIcon.ContextMenuStrip = trayMenu;
            _trayIcon.Visible = true;
            _trayIcon.DoubleClick += delegate { RestoreFromTray(); };
            _trayIcon.BalloonTipClicked += delegate
            {
                if (_lastTrayTipWasUpdate && _pendingUpdate != null && _pendingUpdate.HasUpdate)
                {
                    _lastTrayTipWasUpdate = false;
                    RestoreFromTray();
                    OpenPendingUpdateDialog();
                }
            };
        }

        private ToggleSwitch AddToggleSettingRow(Panel parent, string labelText, int y, EventHandler onChanged)
        {
            Label lbl = new Label();
            lbl.Text = labelText;
            lbl.Font = UiTheme.CreateFont(UiTheme.SizeBody, false);
            lbl.ForeColor = UiTheme.InkPrimary;
            lbl.BackColor = Color.White;
            lbl.Location = new Point(S(8), y);
            lbl.Size = new Size(S(158), S(24));
            lbl.TextAlign = ContentAlignment.MiddleLeft;
            lbl.Cursor = Cursors.Hand;
            parent.Controls.Add(lbl);

            ToggleSwitch sw = new ToggleSwitch();
            sw.AccessibleName = labelText;
            sw.AccessibleRole = AccessibleRole.CheckButton;
            sw.Location = new Point(S(400), y + S(2));
            sw.Size = new Size(S(36), S(20));
            sw.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            if (onChanged != null) sw.CheckedChanged += onChanged;
            parent.Controls.Add(sw);

            lbl.Click += delegate { sw.Checked = !sw.Checked; };
            return sw;
        }

        private RoundedPanel CreateCard(int x, int y, int w, int h)
        {
            RoundedPanel p = new RoundedPanel();
            p.Location = new Point(x, y);
            p.Size = new Size(w, h);
            p.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            p.CornerRadius = S(10);
            p.FillColor = UiTheme.SurfaceCard;
            p.BorderColor = Color.Transparent;
            p.BorderWidth = 0f;
            return p;
        }

        private void LayoutContentWidth()
        {
            if (_contentHost == null || _headerPanel == null || _cardCred == null) return;

            int hostW = Math.Max(S(360), ClientSize.Width);
            int availW = _contentHost.ClientSize.Width > 0 ? _contentHost.ClientSize.Width : hostW;
            int sbW = SystemInformation.VerticalScrollBarWidth;
            int padLeft = S(18);
            int padRight = Math.Max(padLeft, sbW + S(4));

            // Keep cards strictly inside ClientSize.Width so a horizontal scrollbar can never trigger,
            // and center within a comfortable max width when the window is widened or maximized.
            int maxCardW = S(720);
            int maxAllowedW = Math.Max(S(300), Math.Min(hostW - padLeft - padRight, availW - padLeft - S(4)));
            int cardW = Math.Min(maxCardW, maxAllowedW);
            int cardLeft = (hostW > cardW + padLeft + padRight)
                ? Math.Max(padLeft, (availW - cardW) / 2)
                : padLeft;

            _headerPanel.Left = 0;
            _headerPanel.Width = ClientSize.Width;
            int contentRight = cardLeft + cardW;
            if (_picLogo != null) _picLogo.Left = cardLeft;
            if (_lblTitle != null) _lblTitle.Left = cardLeft + S(54);
            if (_lblVer != null && _lblTitle != null) _lblVer.Left = _lblTitle.Left + _lblTitle.PreferredWidth + S(6);
            if (_statusPill != null) _statusPill.Left = cardLeft + S(54);
            if (_btnCheckUpdate != null)
            {
                _btnCheckUpdate.Left = Math.Max(cardLeft + S(200), contentRight - _btnCheckUpdate.Width);
            }
            if (_lblSubStatus != null)
            {
                int pillRight = (_statusPill != null ? _statusPill.Right : cardLeft + S(160)) + S(8);
                int subW = Math.Max(S(80), Math.Min(S(260), contentRight - pillRight));
                _lblSubStatus.Width = subW;
                _lblSubStatus.Left = Math.Max(pillRight, contentRight - subW);
            }

            Control[] cards = new Control[] { _cardCred, _cardMode, _btnToggleGuard, _cardStats, _cardLog };
            for (int i = 0; i < cards.Length; i++)
            {
                if (cards[i] != null)
                {
                    cards[i].Left = cardLeft;
                    cards[i].Width = cardW;
                }
            }
            _contentHost.HideHorizontalBar();
        }

        protected override void SetVisibleCore(bool value)
        {
            if (_startMinimized && !_firstVisibleHandled)
            {
                _firstVisibleHandled = true;
                if (!IsHandleCreated) CreateHandle();
                value = false;
            }
            base.SetVisibleCore(value);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_exiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HideToTray();
                return;
            }
            if (!e.Cancel && !_exiting)
            {
                _exiting = true;
                CancelWork();
                _stats.Sample(DateTime.Now);
                _stats.Save(true);
            }
            if (_exiting)
            {
                if (_updateStop != null) _updateStop.Cancel();
                if (_updateDialog != null) _updateDialog.Close();
            }
            base.OnFormClosing(e);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateMaximizeButtonIcon();
            if (WindowState == FormWindowState.Minimized)
            {
                _wasMinimized = true;
            }
            else if (_wasMinimized)
            {
                _wasMinimized = false;
                StopTrayUpdateBlink();
                if (IsSessionInfoEnabled()) UpdateSessionInfo();
                if (_uiReady && !_isBusy && !_quickCheckTimer.Enabled && !Sleeping && !_retry.Pending &&
                    (DateTime.UtcNow - _lastDropCheckUtc).TotalSeconds >= 5)
                {
                    TriggerCheckAsync(AutoRecover, true);
                }
            }
        }

        private void HideToTray()
        {
            Hide();
            if (!_hasShownTrayTip)
            {
                _hasShownTrayTip = true;
                ShowTrayTip("校园网登录工具", "程序已隐藏到右下角系统托盘继续运行，双击图标可重新打开，右键可检测、暂停守护或退出。", ToolTipIcon.Info);
            }
        }

        private void RestoreFromTray()
        {
            StopTrayUpdateBlink();
            Show();
            WindowState = FormWindowState.Normal;
            if (IsSessionInfoEnabled())
            {
                UpdateSessionInfo();
            }
            if (!_isBusy && !_quickCheckTimer.Enabled && !Sleeping && !_retry.Pending && (DateTime.UtcNow - _lastDropCheckUtc).TotalSeconds >= 5)
            {
                TriggerCheckAsync(AutoRecover, true);
            }
            Activate();
            BringToFront();
        }

        private void ExitApplication()
        {
            if (_updateDialog != null && _updateDialog.CancelBeforeExit())
            {
                _exitAfterUpdateCancel = true;
                return;
            }
            _exiting = true;
            CancelWork();
            _stats.Sample(DateTime.Now);
            _stats.Save(true);
            try { SystemEvents.PowerModeChanged -= OnPowerModeChanged; } catch { }
            try { NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged; } catch { }
            try { _showEvent.Set(); } catch { }
            if (_tickTimer != null) _tickTimer.Stop();
            if (_sessionUiTimer != null)
            {
                _sessionUiTimer.Stop();
                _sessionUiTimer.Dispose();
                _sessionUiTimer = null;
            }
            if (_quickCheckTimer != null)
            {
                _quickCheckTimer.Stop();
                _quickCheckTimer.Dispose();
                _quickCheckTimer = null;
            }
            if (_conflictAlertForm != null && !_conflictAlertForm.IsDisposed)
            {
                try { _conflictAlertForm.Close(); } catch { }
            }
            if (_reconnectNoticeForm != null && !_reconnectNoticeForm.IsDisposed)
            {
                try
                {
                    _reconnectNoticeForm.StopFlashingArtifacts();
                    _reconnectNoticeForm.Dispose();
                }
                catch { }
            }
            if (_toolTip != null) _toolTip.Dispose();
            if (_fontToggleNormal != null) _fontToggleNormal.Dispose();
            if (_fontToggleBold != null) _fontToggleBold.Dispose();
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.ContextMenuStrip.Dispose();
                _trayIcon.Dispose();
            }
            DisposeTrayUpdateIcons();
            Application.Exit();
        }

        private void StartShowEventListener()
        {
            _showListenerThread = new Thread(delegate()
            {
                while (!_exiting)
                {
                    try
                    {
                        _showEvent.WaitOne();
                        if (_exiting) break;
                        if (IsHandleCreated)
                        {
                            BeginInvoke(new Action(RestoreFromTray));
                        }
                    }
                    catch
                    {
                        break;
                    }
                }
            });
            _showListenerThread.IsBackground = true;
            _showListenerThread.Start();
        }

        private void SetPasswordMasked(bool masked)
        {
            if (_txtPass == null || _btnTogglePass == null) return;
            _txtPass.UseSystemPasswordChar = masked;
            _btnTogglePass.Text = masked ? "显示" : "隐藏";
            _btnTogglePass.Icon = masked ? UiIconKind.Eye : UiIconKind.EyeOff;
            _btnTogglePass.Invalidate();
        }

        private void ApplyConfigToUi()
        {
            _syncingModeSwitch = true;
            try
            {
                _txtUser.Text = _cfg.Username ?? "";
                string plainPass = ConfigStore.DecryptPassword(_cfg.PasswordEncrypted);
                _txtPass.Text = plainPass;
                SetPasswordMasked(ConfigStore.ShouldMaskPasswordInitially(plainPass));
                SelectDeviceType(_cfg.DeviceType, false);
                _chkAutoRecover.Checked = _cfg.AutoRecoverOnDrop;

                if (_cfg.CheckIntervalSeconds <= 30) _cboInterval.SelectedIndex = 0;
                else if (_cfg.CheckIntervalSeconds <= 60) _cboInterval.SelectedIndex = 1;
                else if (_cfg.CheckIntervalSeconds <= 120) _cboInterval.SelectedIndex = 2;
                else _cboInterval.SelectedIndex = 3;

                _chkScheduled.Checked = _cfg.ScheduledRefreshEnabled;
                HashSet<int> selectedDays = new HashSet<int>(_cfg.ScheduleDays ?? new int[] { 0 });
                for (int i = 0; i < _chkDays.Length; i++)
                {
                    int dayVal = (int)_chkDays[i].Tag;
                    _chkDays[i].Checked = selectedDays.Contains(dayVal);
                }

                _dtpTime.Value = new DateTime(2026, 1, 1, _cfg.ScheduleHour, _cfg.ScheduleMinute, 0);

                _chkAutoStart.CheckedChanged -= OnAutoStartCheckedChanged;
                _chkAutoStart.Checked = _cfg.StartWithWindows;
                _chkAutoStart.CheckedChanged += OnAutoStartCheckedChanged;

                SyncPreferenceCheckboxes();
                UpdateScheduleVisualState();
                UpdateGuardModeSummary();
            }
            finally
            {
                _syncingModeSwitch = false;
            }
        }

        private void UpdateScheduleVisualState()
        {
            bool dimmed = _cfg == null || !_cfg.ScheduledRefreshEnabled;
            if (_dtpTime != null) _dtpTime.Dimmed = dimmed;
            if (_chkDays != null)
            {
                for (int i = 0; i < _chkDays.Length; i++)
                {
                    if (_chkDays[i] != null) _chkDays[i].Dimmed = dimmed;
                }
            }
        }

        private bool IsSessionInfoEnabled()
        {
            return !_cfg.ShowSessionBanner.HasValue || _cfg.ShowSessionBanner.Value;
        }

        private void SyncPreferenceCheckboxes()
        {
            _suppressPrefCheckEvents = true;
            try
            {
                if (_chkReconnectPopup != null)
                {
                    _chkReconnectPopup.Checked = IsReconnectPopupEnabled();
                }
                if (_chkShowSessionInfo != null)
                {
                    _chkShowSessionInfo.Checked = IsSessionInfoEnabled();
                }
            }
            finally
            {
                _suppressPrefCheckEvents = false;
            }
        }

        private void OnReconnectPopupCheckChanged(object sender, EventArgs e)
        {
            if (!_uiReady || _suppressPrefCheckEvents || _chkReconnectPopup == null) return;
            bool showPopup = _chkReconnectPopup.Checked;
            _cfg.ShowReconnectPopup = showPopup;
            ConfigStore.Save(_cfg);
            if (_reconnectNoticeForm != null && !_reconnectNoticeForm.IsDisposed)
            {
                _reconnectNoticeForm.SyncPopupSetting(showPopup);
            }
            AppendLog(showPopup ? "已开启重连成功弹窗提醒。" : "已关闭重连成功弹窗提醒。");
        }

        private void OnShowSessionInfoCheckChanged(object sender, EventArgs e)
        {
            if (!_uiReady || _suppressPrefCheckEvents || _chkShowSessionInfo == null) return;
            bool visible = _chkShowSessionInfo.Checked;
            _cfg.ShowSessionBanner = visible;
            ConfigStore.Save(_cfg);
            RelayoutMainContent(true);
            AppendLog(visible ? "已在运行统计中显示本次登录信息。" : "已隐藏本次登录信息。");
        }

        private void SetGuardSettingsExpanded(bool expanded, bool adjustWindowHeight)
        {
            _guardSettingsExpanded = expanded;
            if (expanded)
            {
                _statsExpanded = false;
                if (_cardStats != null) _cardStats.Cursor = Cursors.Hand;
            }
            Cursor headerCursor = expanded ? Cursors.Default : Cursors.Hand;
            if (_panelModeHeader != null) _panelModeHeader.Cursor = headerCursor;
            if (_lblModeTitle != null) _lblModeTitle.Cursor = headerCursor;
            if (_lblModeSummary != null) _lblModeSummary.Cursor = headerCursor;
            if (_divModeHeader != null) _divModeHeader.Visible = expanded;
            if (_panelModeBody != null) _panelModeBody.Visible = expanded;
            if (_btnModeChevron != null)
            {
                _btnModeChevron.Text = expanded ? "收起" : "展开";
                _btnModeChevron.Icon = expanded ? UiIconKind.ChevronUp : UiIconKind.ChevronDown;
                _btnModeChevron.Invalidate();
            }
            if (_lblModeSummary != null) _lblModeSummary.Visible = !expanded;
            UpdateGuardModeSummary();
            RelayoutMainContent(adjustWindowHeight);
        }

        private void UpdateGuardModeSummary()
        {
            if (_lblModeSummary == null) return;
            List<string> parts = new List<string>();
            if (_chkAutoRecover != null && _chkAutoRecover.Checked)
            {
                int sec = GetSelectedIntervalSeconds();
                string iv = (sec >= 120 && sec % 60 == 0) ? ((sec / 60) + " 分钟") : (sec + " 秒");
                parts.Add("断网重登 " + iv);
            }
            if (_cfg != null && _cfg.ScheduledRefreshEnabled)
            {
                parts.Add(string.Format("定时 {0:D2}:{1:D2}", _cfg.ScheduleHour, _cfg.ScheduleMinute));
            }
            if (_chkAutoStart != null && _chkAutoStart.Checked)
            {
                parts.Add("开机自启");
            }
            _lblModeSummary.Text = parts.Count > 0 ? string.Join(" · ", parts.ToArray()) : "未启用守护项";
        }

        private int LogCardHeight
        {
            get { return _logWrap.Top + _txtLog.MinimumSize.Height + S(12) + S(12); }
        }

        private void FitLogCard()
        {
            // A bottom anchor tracks the scrollable virtual height, which changes between report tabs.
            int minimum = _contentHost.AutoScrollMinSize.Height;
            if (minimum > 0)
                _cardLog.Height = LogCardHeight + Math.Max(0, _contentHost.ClientSize.Height - minimum);
        }

        private void RelayoutMainContent(bool adjustWindowHeight)
        {
            if (_contentHost == null || _headerPanel == null || _cardCred == null || _cardMode == null || _cardLog == null) return;

            SuspendLayout();
            _contentHost.SuspendLayout();
            try
            {
                int titleH = (_titleBar != null) ? _titleBar.Height : 0;
                int topBannerH = (_updateBanner != null && _updateBanner.Visible) ? _updateBanner.Height : 0;
                int headerH = (_headerPanel != null) ? _headerPanel.Height : 0;
                int topChrome = titleH + topBannerH + headerH;

                if (_titleBar != null)
                {
                    _titleBar.Top = 0;
                    _titleBar.Width = ClientSize.Width;
                }
                if (_updateBanner != null && _updateBanner.Visible)
                {
                    _updateBanner.Top = titleH;
                    _updateBanner.Width = ClientSize.Width;
                }
                if (_headerPanel != null)
                {
                    _headerPanel.Top = titleH + topBannerH;
                    _headerPanel.Width = ClientSize.Width;
                }

                _contentHost.AutoScrollPosition = Point.Empty;
                int y = S(12);
                _cardCred.Top = y;
                y += _cardCred.Height + S(10);

                int modeH = _guardSettingsExpanded ? S(260) : S(42);
                _cardMode.Top = y;
                _cardMode.Height = modeH;
                y += modeH + S(10);

                _btnToggleGuard.Top = y;
                y += _btnToggleGuard.Height + S(10);

                _cardStats.Top = y;
                UpdateSessionInfo();
                RefreshDashboard();
                _cardStats.Height = S(_statistics.CardHeight);
                y += _cardStats.Height + S(10);
                int logTop = y;
                int scrollContentH = logTop + LogCardHeight + S(14);

                Rectangle workArea = Screen.FromControl(this).WorkingArea;
                int frameChromeH = IsHandleCreated
                    ? Math.Max(0, Height - ClientSize.Height)
                    : (GetSystemMetrics(33) + GetSystemMetrics(92));
                int maxClientH = Math.Max(S(400), workArea.Height - S(48) - frameChromeH);
                int desiredClientH = Math.Min(topChrome + scrollContentH, maxClientH);

                // Keep MinimumSize flexible so the user can freely shrink or enlarge the window.
                int minOuterW = Math.Min(S(444), Math.Max(S(360), workArea.Width - S(40)));
                int minOuterH = Math.Min(S(440), Math.Max(S(360), workArea.Height - S(80)));
                MinimumSize = new Size(minOuterW, minOuterH);

                if (WindowState == FormWindowState.Normal && adjustWindowHeight)
                {
                    int targetOuterH = desiredClientH + frameChromeH;
                    Height = targetOuterH;
                    // Keep expanded window completely inside screen working area.
                    if (Visible && Bottom > workArea.Bottom)
                    {
                        Top = Math.Max(workArea.Top, workArea.Bottom - Height);
                    }
                }

                _cardLog.Top = logTop;
                _contentHost.Location = new Point(0, topChrome);
                _contentHost.Size = new Size(ClientSize.Width, Math.Max(S(180), ClientSize.Height - topChrome));
                _contentHost.AutoScrollMinSize = new Size(0, scrollContentH);
                LayoutContentWidth();
                FitLogCard();
                _contentHost.HideHorizontalBar();
            }
            finally
            {
                _contentHost.ResumeLayout(true);
                ResumeLayout(true);
            }
        }

        private void UpdateSessionInfo()
        {
            if (_statistics == null) return;
            if (!IsSessionInfoEnabled())
            {
                _statistics.SetSessionInfo(null, null, null);
                return;
            }

            string session = _hasStatusCheckedOnce ? StateLabel() : "正在同步…";
            string hint = null;
            if (_isCurrentlyOnline && _sessionStartUtc != DateTime.MinValue)
            {
                session = "本次在线  " + ScheduleHelper.FormatDuration(DateTime.UtcNow - _sessionStartUtc);
                hint = (_sessionFromGateway ? "网关实时同步 · 登录于 " : "本机计时 · 起始于 ")
                    + _sessionStartUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
            }

            string next;
            if (_cfg.GuardEnabled && Sleeping)
                next = "守护休眠中 · 最迟 " + _sleepUntil.ToLocalTime().ToString("HH:mm:ss") + " 复查";
            else if (AutoRecover && _retry.Pending)
                next = "下次重试 " + _retry.DueUtc.ToLocalTime().ToString("HH:mm:ss");
            else
                next = ScheduleHelper.ComputeSessionNextText(_cfg, DateTime.Now, _lastDropCheckUtc);
            _statistics.SetSessionInfo(session, next, hint);
        }

        private void SyncSessionOnOnline(PortalStatus st)
        {
            _isCurrentlyOnline = true;
            _hasStatusCheckedOnce = true;

            if (st != null && st.ActiveSessionSeconds > 0)
            {
                DateTime gwStart = DateTime.UtcNow.AddSeconds(-st.ActiveSessionSeconds);
                if (_sessionStartUtc == DateTime.MinValue || Math.Abs((gwStart - _sessionStartUtc).TotalSeconds) > 5)
                {
                    _sessionStartUtc = gwStart;
                }
                _sessionFromGateway = true;
            }
            else if (_sessionStartUtc == DateTime.MinValue)
            {
                if (_cfg.LastLoginUtcTicks > 0)
                {
                    try
                    {
                        DateTime persisted = new DateTime(_cfg.LastLoginUtcTicks, DateTimeKind.Utc);
                        if (persisted <= DateTime.UtcNow && (DateTime.UtcNow - persisted).TotalDays < 30)
                        {
                            _sessionStartUtc = persisted;
                        }
                        else
                        {
                            _sessionStartUtc = _appStartUtc;
                        }
                    }
                    catch
                    {
                        _sessionStartUtc = _appStartUtc;
                    }
                }
                else
                {
                    _sessionStartUtc = _appStartUtc;
                }
                _sessionFromGateway = false;
            }

            UpdateSessionInfo();
            UpdateLogoutButtonState();
        }

        private void MarkSessionOffline()
        {
            _isCurrentlyOnline = false;
            _hasStatusCheckedOnce = true;
            _sessionStartUtc = DateTime.MinValue;
            _sessionFromGateway = false;
            _lastOnlineSubInfo = "";
            UpdateSessionInfo();
            UpdateLogoutButtonState();
        }

        private void UpdateLogoutButtonState()
        {
            if (_btnLogout == null || _btnLogout.IsDisposed) return;
            bool canLogout = _isCurrentlyOnline && !_isBusy;
            if (_btnLogout.Enabled != canLogout)
            {
                _btnLogout.Enabled = canLogout;
            }
            if (_toolTip != null)
            {
                _toolTip.SetToolTip(_btnLogout, canLogout ? "注销校园网并暂停守护" : "当前未登录校园网");
            }
        }

        private bool IsReconnectPopupEnabled()
        {
            return !_cfg.ShowReconnectPopup.HasValue || _cfg.ShowReconnectPopup.Value;
        }

        private void OnReconnectPopupQuietChanged(bool quiet)
        {
            bool showPopup = !quiet;
            _cfg.ShowReconnectPopup = showPopup;
            ConfigStore.Save(_cfg);
            SyncPreferenceCheckboxes();
            AppendLog(showPopup ? "已开启重连成功弹窗提醒。" : "已关闭重连成功弹窗提醒（可在「守护设置」重新开启）。");
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e == null || e.Mode == PowerModes.StatusChange) return;
            SafeUi(delegate { ChangeNetwork("唤醒后检测", e.Mode == PowerModes.Suspend); });
        }

        private void OnNetworkAddressChanged(object sender, EventArgs e)
        {
            SafeUi(delegate { if (!_suspended) ChangeNetwork("网络切换后检测", false); });
        }

        private void OnQuickCheckTimerTick(object sender, EventArgs e)
        {
            if (_isBusy || _confirming) return;
            _quickCheckTimer.Stop();
            if (_exiting || _suspended) return;
            TriggerCheckAsync(AutoRecover, true, _quickCheckReason);
            _quickCheckReason = "";
        }

        private int[] GetSelectedScheduleDays()
        {
            List<int> days = new List<int>();
            for (int i = 0; i < _chkDays.Length; i++)
            {
                if (_chkDays[i].Checked)
                {
                    days.Add((int)_chkDays[i].Tag);
                }
            }
            return days.ToArray();
        }

        private static string FormatScheduleSummary(int[] days, int hour, int minute)
        {
            string timeText = string.Format("{0:D2}:{1:D2}", hour, minute);
            if (days == null || days.Length == 0) return timeText;

            HashSet<int> set = new HashSet<int>(days);
            if (set.Count >= 7) return "每天 " + timeText;
            if (set.Count == 5 && set.Contains(1) && set.Contains(2) && set.Contains(3) && set.Contains(4) && set.Contains(5))
            {
                return "每周一至周五 " + timeText;
            }
            if (set.Count == 2 && set.Contains(6) && set.Contains(0))
            {
                return "每周六、周日 " + timeText;
            }

            int[] order = new int[] { 1, 2, 3, 4, 5, 6, 0 };
            string[] shortNames = new string[] { "一", "二", "三", "四", "五", "六", "日" };
            string[] fullNames = new string[] { "周一", "周二", "周三", "周四", "周五", "周六", "周日" };
            List<string> picked = new List<string>();
            bool useShort = set.Count > 3;
            for (int i = 0; i < order.Length; i++)
            {
                if (set.Contains(order[i]))
                {
                    picked.Add(useShort ? shortNames[i] : fullNames[i]);
                }
            }

            if (useShort)
            {
                return "每周" + string.Join("、", picked.ToArray()) + " " + timeText;
            }
            return "每" + string.Join("、", picked.ToArray()) + " " + timeText;
        }

        private void RestoreModeSwitch(ToggleSwitch toggle, bool enabled)
        {
            _syncingModeSwitch = true;
            try { toggle.Checked = enabled; }
            finally { _syncingModeSwitch = false; }
        }

        private void OnScheduledToggleChanged(object sender, EventArgs e)
        {
            if (!_uiReady || _syncingModeSwitch) return;
            if (_chkScheduled.Checked)
            {
                try { ConfirmScheduleSetting(); }
                finally
                {
                    RestoreModeSwitch(_chkScheduled, _cfg.ScheduledRefreshEnabled);
                    UpdateScheduleVisualState();
                }
                return;
            }

            _cfg.ScheduledRefreshEnabled = false;
            if (_cfg.GuardEnabled && !_cfg.AutoRecoverOnDrop) PauseGuard();
            else ConfigStore.Save(_cfg);
            UpdateScheduleVisualState();
            UpdateGuardModeSummary();
            UpdateSessionInfo();
            AppendLog("已关闭定时刷新重登。");
        }

        private void OnScheduleEdited(object sender, EventArgs e)
        {
            if (!_uiReady || _syncingModeSwitch) return;
            int[] days = GetSelectedScheduleDays();
            if (days.Length == 0 && _cfg.ScheduledRefreshEnabled)
            {
                // 生效中的计划必须至少保留一天。
                var day = sender as DayPillButton;
                if (day != null)
                {
                    _syncingModeSwitch = true;
                    try { day.Checked = true; }
                    finally { _syncingModeSwitch = false; }
                }
                return;
            }
            if (_dtpTime.Value.Hour == _cfg.ScheduleHour && _dtpTime.Value.Minute == _cfg.ScheduleMinute &&
                new HashSet<int>(_cfg.ScheduleDays ?? new int[0]).SetEquals(days)) return;
            SaveSchedule(days);
        }

        private void SaveSchedule(int[] days)
        {
            _cfg.ScheduleDays = days;
            _cfg.ScheduleHour = _dtpTime.Value.Hour;
            _cfg.ScheduleMinute = _dtpTime.Value.Minute;
            ConfigStore.Save(_cfg);
            UpdateGuardModeSummary();
            UpdateSessionInfo();
        }

        private void ConfirmScheduleSetting()
        {
            int[] days = GetSelectedScheduleDays();
            _confirming = true;
            try
            {
                if (days.Length == 0)
                {
                    MessageBox.Show(this, "请至少选择一天。", "定时刷新重登", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                string summary = FormatScheduleSummary(days, _dtpTime.Value.Hour, _dtpTime.Value.Minute);
                string heading = string.Format("确认按「{0}」定时重登？", summary);
                string detail = "届时会自动注销并重新登录校园网，网络会短暂断开数秒。";
                if (!ShowConfirm("确认定时刷新", heading, detail, "确认生效")) return;
                _cfg.ScheduledRefreshEnabled = true;
                SaveSchedule(days);
                UpdateScheduleVisualState();
                AppendLog(string.Format("已生效定时刷新：{0} 自动重登。", summary));
            }
            finally { _confirming = false; }
        }

        private int GetSelectedIntervalSeconds()
        {
            switch (_cboInterval.SelectedIndex)
            {
                case 0: return 30;
                case 1: return 60;
                case 2: return 120;
                default: return 300;
            }
        }

        private void SelectDeviceType(string deviceType, bool userInitiated)
        {
            string normalized = DeviceProfile.NormalizeId(deviceType);
            bool changed = !string.Equals(_selectedDeviceType, normalized, StringComparison.OrdinalIgnoreCase);

            if (userInitiated && _uiReady)
            {
                if (!changed) return;

                if (_isBusy)
                {
                    MessageBox.Show(
                        this,
                        "当前正在执行网络检测或认证，请稍后再切换设备类型。",
                        "提示",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }

                DeviceProfile targetProf = DeviceProfile.FromId(normalized);
                bool hasCred = !string.IsNullOrEmpty(_txtUser.Text.Trim()) && !string.IsNullOrEmpty(_txtPass.Text);
                string heading = hasCred
                    ? string.Format("切换为「{0}」并重新登录？", targetProf.ShortName)
                    : string.Format("确定切换为「{0}」？", targetProf.ShortName);
                string detail = hasCred ? "网络可能会短暂断开数秒。" : "后续登录将使用该设备类型。";

                _confirming = true;
                try { if (!ShowConfirm("确认切换", heading, detail, "确认切换")) return; }
                finally { _confirming = false; }

                _selectedDeviceType = normalized;
                _kickTracker.Reset();
                UpdateDeviceTypeVisual();
                SaveUiToConfig(hasCred, false);

                AppendLog(string.Format("已切换设备类型为 {0}。", targetProf.ShortName));

                if (hasCred)
                {
                    TriggerRefreshNowAsync("切换" + targetProf.ShortName);
                }
                return;
            }

            _selectedDeviceType = normalized;
            UpdateDeviceTypeVisual();
        }

        private void UpdateDeviceTypeVisual()
        {
            DeviceProfile prof = DeviceProfile.FromId(_selectedDeviceType);
            bool isPc = string.Equals(prof.Id, DeviceProfile.PcId, StringComparison.OrdinalIgnoreCase);

            StyleSegmentButton(_btnUaPc, isPc, "PC 端");
            StyleSegmentButton(_btnUaMobile, !isPc, "移动端");
        }

        private void StyleSegmentButton(RoundedButton btn, bool selected, string label)
        {
            if (btn == null) return;
            btn.Text = label;
            btn.ShowDot = false;
            if (selected)
            {
                btn.FillColor = Color.White;
                btn.HoverColor = Color.White;
                btn.PressColor = UiTheme.SurfaceRaised;
                btn.BorderColor = Color.Transparent;
                btn.BorderWidth = 0f;
                btn.SoftShadow = true;
                btn.ForeColor = UiTheme.InkPrimary;
                btn.HoverForeColor = UiTheme.InkPrimary;
                btn.Font = _fontToggleBold;
            }
            else
            {
                btn.FillColor = Color.Transparent;
                btn.HoverColor = UiTheme.SurfaceHover;
                btn.PressColor = UiTheme.SurfacePress;
                btn.BorderColor = Color.Transparent;
                btn.BorderWidth = 0f;
                btn.SoftShadow = false;
                btn.ForeColor = UiTheme.InkSecondary;
                btn.HoverForeColor = UiTheme.InkPrimary;
                btn.Font = _fontToggleNormal;
            }
            btn.Invalidate();
        }

        private bool SaveUiToConfig(bool requireCredentials)
        {
            return SaveUiToConfig(requireCredentials, requireCredentials);
        }

        private bool SaveUiToConfig(bool requireCredentials, bool requireGuardMode, bool validateOnly = false)
        {
            string user = _txtUser.Text.Trim();
            string pass = _txtPass.Text;

            if (requireCredentials && (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(pass)))
            {
                MessageBox.Show("请先输入学号和密码。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }

            if (requireGuardMode && !_chkAutoRecover.Checked && !_cfg.ScheduledRefreshEnabled)
            {
                MessageBox.Show("请至少开启一种模式（断网自动重登或定时刷新重登）。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }

            if (validateOnly) return true;
            if (requireCredentials)
            {
                _cfg.Username = user;
                _cfg.PasswordEncrypted = ConfigStore.EncryptPassword(pass);
            }
            _cfg.DeviceType = DeviceProfile.NormalizeId(_selectedDeviceType);
            _cfg.AutoRecoverOnDrop = _chkAutoRecover.Checked;
            _cfg.CheckIntervalSeconds = GetSelectedIntervalSeconds();
            _cfg.StartWithWindows = _chkAutoStart.Checked;

            ConfigStore.Save(_cfg);
            return true;
        }

        private void OnIntervalChanged(object sender, EventArgs e)
        {
            if (!_uiReady || _syncingModeSwitch) return;
            _cfg.CheckIntervalSeconds = GetSelectedIntervalSeconds();
            ConfigStore.Save(_cfg);
            UpdateGuardModeSummary();
            UpdateSessionInfo();
        }

        private void OnAutoRecoverChanged(object sender, EventArgs e)
        {
            if (!_uiReady || _syncingModeSwitch) return;
            try
            {
                if (!_cfg.ScheduledRefreshEnabled)
                {
                    if (_chkAutoRecover.Checked && !_cfg.GuardEnabled)
                    {
                        // 复用主按钮的账号校验、设备选择及单次刷新。
                        OnToggleGuardClick(sender, e);
                        return;
                    }
                    if (!_chkAutoRecover.Checked && _cfg.GuardEnabled)
                    {
                        _confirming = true;
                        try
                        {
                            if (!ShowConfirm("关闭守护", "是否关闭守护？",
                                "关闭后将停止自动重登，当前连接不会被注销。", "关闭守护")) return;
                        }
                        finally { _confirming = false; }
                        _cfg.AutoRecoverOnDrop = false;
                        PauseGuard();
                        return;
                    }
                }

                _cfg.AutoRecoverOnDrop = _chkAutoRecover.Checked;
                ConfigStore.Save(_cfg);
                if (!_cfg.AutoRecoverOnDrop)
                {
                    _retry.Reset();
                    if (_operation != null && _operationKind == Operation.Recover) _operation.Cancel();
                }
            }
            finally
            {
                RestoreModeSwitch(_chkAutoRecover, _cfg.AutoRecoverOnDrop);
                UpdateGuardModeSummary();
                UpdateSessionInfo();
            }
        }

        private void OnAutoStartCheckedChanged(object sender, EventArgs e)
        {
            if (!_uiReady || _syncingModeSwitch) return;
            try
            {
                ConfigStore.SetAutoStart(_chkAutoStart.Checked);
                _cfg.StartWithWindows = _chkAutoStart.Checked;
                ConfigStore.Save(_cfg);
                UpdateGuardModeSummary();
                AppendLog(_chkAutoStart.Checked ? "已开启开机自启动（静默托盘启动）。" : "已取消开机自启动。");
            }
            catch (Exception ex)
            {
                MessageBox.Show("设置开机自启动失败: " + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OnToggleGuardClick(object sender, EventArgs e)
        {
            if (_cfg.GuardEnabled)
            {
                PauseGuard();
            }
            else
            {
                if (_isBusy)
                {
                    MessageBox.Show(this, "当前正在执行检测或登录，请稍候。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                if (!SaveUiToConfig(true, true, true)) return;

                string chosenDevice = null;
                using (StartGuardConfirmDialog dlg = new StartGuardConfirmDialog(_dpiScale, Icon, _selectedDeviceType))
                {
                    DialogResult dr;
                    _confirming = true;
                    try { dr = Visible ? dlg.ShowDialog(this) : dlg.ShowDialog(); }
                    finally { _confirming = false; }
                    if (dr != DialogResult.OK || string.IsNullOrEmpty(dlg.SelectedDeviceType))
                    {
                        return;
                    }
                    chosenDevice = dlg.SelectedDeviceType;
                }

                _selectedDeviceType = chosenDevice;
                UpdateDeviceTypeVisual();
                _consecutiveCredErrors = 0;
                CancelWork();
                _kickTracker.Reset();
                _cfg.GuardEnabled = true;
                _cfg.HasStartedGuardOnce = true;
                SaveUiToConfig(true);
                SetPasswordMasked(true);
                UpdateGuardButtonVisual();
                SetGuardSettingsExpanded(false, true);
                UpdateSessionInfo();

                DeviceProfile prof = DeviceProfile.FromId(_cfg.DeviceType);
                AppendLog(string.Format("已开启守护（{0}），正在刷新登录...", prof.ShortName));
                TriggerRefreshNowAsync("开启守护(" + prof.ShortName + ")");
            }
        }

        private void UpdateGuardButtonVisual()
        {
            if (_cfg.GuardEnabled)
            {
                _btnToggleGuard.Text = "暂停守护";
                _btnToggleGuard.Icon = UiIconKind.Pause;
                _btnToggleGuard.FillColor = Color.White;
                _btnToggleGuard.HoverColor = UiTheme.BrandRedSoft;
                _btnToggleGuard.PressColor = Color.FromArgb(254, 226, 226);
                _btnToggleGuard.BorderColor = UiTheme.BorderSubtle;
                _btnToggleGuard.HoverBorderColor = UiTheme.BrandRedBorder;
                _btnToggleGuard.BorderWidth = 1f;
                _btnToggleGuard.ForeColor = UiTheme.InkPrimary;
                _btnToggleGuard.HoverForeColor = BrandRed;
            }
            else
            {
                _btnToggleGuard.Text = "开启守护";
                _btnToggleGuard.Icon = UiIconKind.ShieldCheck;
                UiTheme.StylePrimary(_btnToggleGuard, BrandRed, BrandRedHover);
            }
            _btnToggleGuard.Invalidate();
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            if (!_isCheckingUpdate && _updateDialog == null && DateTime.UtcNow >= _nextAutoUpdateCheckUtc)
            {
                _nextAutoUpdateCheckUtc = DateTime.UtcNow.AddHours(4);
                TriggerUpdateCheckAsync(true);
            }

            if (_isBusy || _suspended || _confirming || _quickCheckTimer.Enabled) return;
            if (!_cfg.GuardEnabled)
            {
                // 主界面打开且未开启守护时，低频只读刷新在线/离线状态（绝不自动登录）
                if (Visible && !Sleeping && (DateTime.UtcNow - _lastDropCheckUtc).TotalSeconds >= 20)
                {
                    TriggerCheckAsync(false, true);
                }
                return;
            }

            DateTime nowLocal = DateTime.Now;

            // 1. 检查闹钟式定时刷新
            if (_cfg.ScheduledRefreshEnabled && _cfg.ScheduleDays != null && _cfg.ScheduleDays.Length > 0)
            {
                int dow = (int)nowLocal.DayOfWeek;
                bool matchDay = false;
                for (int i = 0; i < _cfg.ScheduleDays.Length; i++)
                {
                    if (_cfg.ScheduleDays[i] == dow)
                    {
                        matchDay = true;
                        break;
                    }
                }

                if (matchDay && nowLocal.Hour == _cfg.ScheduleHour && nowLocal.Minute == _cfg.ScheduleMinute)
                {
                    string key = nowLocal.ToString("yyyy-MM-dd HH:mm");
                    if (_lastScheduleMinuteKey != key)
                    {
                        _lastScheduleMinuteKey = key;
                        TriggerRefreshNowAsync("定时刷新闹钟");
                        return;
                    }
                }
            }

            if (Sleeping) return;
            if (_retry.IsDue(DateTime.UtcNow, _lastDropCheckUtc, _cfg.CheckIntervalSeconds))
                TriggerCheckAsync(AutoRecover, true);
        }

        private void HandleAuthResult(AuthResult ar, string scene, DeviceProfile profile)
        {
            string modeLabel = profile != null ? profile.ShortName : DeviceProfile.Pc.ShortName;
            _consecutiveCredErrors = 0;
            DateTime nowUtc = DateTime.UtcNow;
            if (!ar.AlreadyOnline)
            {
                _kickTracker.OnLoginSucceeded(nowUtc);
                _sessionStartUtc = nowUtc;
                _cfg.LastLoginUtcTicks = nowUtc.Ticks;
                ConfigStore.Save(_cfg);
            }
            else _sessionStartUtc = nowUtc;
            _isCurrentlyOnline = true;
            _hasStatusCheckedOnce = true;
            _sessionFromGateway = false;
            UpdateSessionInfo();
            SetStatus(_cfg.GuardEnabled ? "在线 · 守护中" : "校园网在线", "已恢复 · " + modeLabel, OkGreen);
            string diag = string.IsNullOrEmpty(ar.ParamSummary) ? "" : "（" + ar.ParamSummary + "）";
            AppendLog(scene + "成功 (" + modeLabel + "): " + ar.Message + diag);
            DateTime local = nowUtc.ToLocalTime();
            ShowReconnectNotice(local, ScheduleHelper.ComputeNextReconnectText(_cfg, local), scene, profile);
        }

        private void SetStatus(string mainText, string subText, Color color)
        {
            if (_statusPill != null)
            {
                bool showDot = (color == OkGreen) ||
                    (!string.IsNullOrEmpty(mainText) && mainText.StartsWith("正在", StringComparison.Ordinal));
                _statusPill.SetState(mainText, color, showDot);
            }
            _lblSubStatus.Text = subText ?? "";

            RefreshDashboard();
        }

        private bool ShowConfirm(string windowTitle, string heading, string detail, string confirmText)
        {
            using (ConfirmDialog dlg = new ConfirmDialog(_dpiScale, Icon, windowTitle, heading, detail, confirmText))
            {
                DialogResult dr = Visible ? dlg.ShowDialog(this) : dlg.ShowDialog();
                return dr == DialogResult.OK;
            }
        }

        private bool HasPendingUpdate()
        {
            return _pendingUpdate != null && _pendingUpdate.HasUpdate;
        }

        private void EnsureTrayUpdateIcons()
        {
            if (_trayIconUpdate != null && _trayIconBlink != null) return;
            try
            {
                Image baseImg = (_picLogo != null && _picLogo.Image != null) ? _picLogo.Image : null;
                Bitmap fallbackBmp = null;
                try
                {
                    if (baseImg == null && _trayIconNormal != null)
                    {
                        fallbackBmp = _trayIconNormal.ToBitmap();
                        baseImg = fallbackBmp;
                    }
                    if (_trayIconUpdate == null)
                    {
                        _trayIconUpdate = TrayBadgeIcons.CreateIcon(baseImg, 32, true, 1.0f, out _hTrayIconUpdate);
                    }
                    if (_trayIconBlink == null)
                    {
                        _trayIconBlink = TrayBadgeIcons.CreateIcon(baseImg, 32, false, 0.35f, out _hTrayIconBlink);
                    }
                }
                finally
                {
                    if (fallbackBmp != null) fallbackBmp.Dispose();
                }
            }
            catch { }
        }

        private void ApplyTrayIconState()
        {
            if (_exiting || _trayIcon == null) return;
            bool showBadge = HasPendingUpdate() && !_trayUpdateDismissed;
            if (showBadge)
            {
                EnsureTrayUpdateIcons();
                Icon target = _trayIconUpdate != null ? _trayIconUpdate : _trayIconNormal;
                if (target != null && _trayIcon.Icon != target) _trayIcon.Icon = target;
            }
            else
            {
                if (_trayIconNormal != null && _trayIcon.Icon != _trayIconNormal) _trayIcon.Icon = _trayIconNormal;
            }
        }

        private void StartTrayUpdateReminder(bool allowBlink)
        {
            if (_exiting || _trayIcon == null || !HasPendingUpdate()) return;
            _trayUpdateDismissed = false;
            EnsureTrayUpdateIcons();
            ApplyTrayIconState();

            bool windowHiddenOrMinimized = !Visible || WindowState == FormWindowState.Minimized;
            if (!allowBlink || !windowHiddenOrMinimized || _trayIconUpdate == null || _trayIconBlink == null) return;
            if (FullscreenHelper.IsUserInFullscreen(Handle)) return;

            if (_updateBlinkTimer == null)
            {
                _updateBlinkTimer = new System.Windows.Forms.Timer();
                _updateBlinkTimer.Interval = 600;
                _updateBlinkTimer.Tick += OnUpdateBlinkTimerTick;
            }
            _updateBlinkRemaining = 16; // ~9.6s restrained blink, then stays permanently badged
            _updateBlinkPhase = false;
            _trayIcon.Icon = _trayIconUpdate;
            _updateBlinkTimer.Start();
        }

        private void OnUpdateBlinkTimerTick(object sender, EventArgs e)
        {
            if (_exiting || _trayIcon == null || !HasPendingUpdate() || _trayUpdateDismissed)
            {
                StopTrayUpdateBlink();
                return;
            }
            if (FullscreenHelper.IsUserInFullscreen(Handle) || _updateBlinkRemaining <= 0)
            {
                StopTrayUpdateBlink();
                return;
            }
            _updateBlinkRemaining--;
            _updateBlinkPhase = !_updateBlinkPhase;
            Icon nextIcon = _updateBlinkPhase ? _trayIconBlink : _trayIconUpdate;
            if (nextIcon != null) _trayIcon.Icon = nextIcon;
        }

        private void StopTrayUpdateBlink()
        {
            if (_updateBlinkTimer != null)
            {
                _updateBlinkTimer.Stop();
            }
            _updateBlinkRemaining = 0;
            _updateBlinkPhase = false;
            ApplyTrayIconState();
        }

        private void DisposeTrayUpdateIcons()
        {
            if (_updateBlinkTimer != null)
            {
                _updateBlinkTimer.Stop();
                _updateBlinkTimer.Dispose();
                _updateBlinkTimer = null;
            }
            if (_trayIconUpdate != null)
            {
                _trayIconUpdate.Dispose();
                _trayIconUpdate = null;
            }
            if (_trayIconBlink != null)
            {
                _trayIconBlink.Dispose();
                _trayIconBlink = null;
            }
            if (_hTrayIconUpdate != IntPtr.Zero)
            {
                FullscreenHelper.DestroyIcon(_hTrayIconUpdate);
                _hTrayIconUpdate = IntPtr.Zero;
            }
            if (_hTrayIconBlink != IntPtr.Zero)
            {
                FullscreenHelper.DestroyIcon(_hTrayIconBlink);
                _hTrayIconBlink = IntPtr.Zero;
            }
        }

        private void ResetUpdateUiState()
        {
            _pendingUpdate = null;
            _trayUpdateDismissed = false;
            if (_btnCheckUpdate != null)
            {
                UiTheme.StyleSecondary(_btnCheckUpdate);
                _btnCheckUpdate.Text = "检查更新";
                _btnCheckUpdate.Icon = UiIconKind.Refresh;
                _btnCheckUpdate.ShowDot = false;
                _btnCheckUpdate.Invalidate();
            }
            if (_updateBanner != null && _updateBanner.Visible)
            {
                _updateBanner.Visible = false;
                RelayoutMainContent(true);
            }
            StopTrayUpdateBlink();
            RefreshDashboard();
        }

        private void ShowUpdateBanner(UpdateCheckResult info)
        {
            if (info == null || !info.HasUpdate || _updateBanner == null || _contentHost == null) return;
            _pendingUpdate = info;
            _lblBannerText.Text = string.Format("发现新版本 v{0} · 点击查看更新公告", info.LatestVersion);

            if (_btnCheckUpdate != null)
            {
                _btnCheckUpdate.Icon = UiIconKind.None;
                _btnCheckUpdate.ShowDot = true;
                _btnCheckUpdate.DotColor = BrandRed;
                _btnCheckUpdate.Text = "有新版本";
                _btnCheckUpdate.ForeColor = BrandRed;
                _btnCheckUpdate.HoverForeColor = BrandRed;
                _btnCheckUpdate.Invalidate();
            }

            if (!_updateBanner.Visible)
            {
                _updateBanner.Visible = true;
                RelayoutMainContent(true);
            }
            ApplyTrayIconState();
            RefreshDashboard();
        }

        private void HideUpdateBanner()
        {
            _trayUpdateDismissed = true;
            StopTrayUpdateBlink();
            if (_updateBanner == null || _contentHost == null || !_updateBanner.Visible) return;
            _updateBanner.Visible = false;
            RelayoutMainContent(true);
        }

        private void OpenPendingUpdateDialog()
        {
            StopTrayUpdateBlink();
            if (_pendingUpdate == null || _refreshBeforeDownload || _isCheckingUpdate)
                TriggerUpdateCheckAsync(false);
            else ShowUpdateDialog(_pendingUpdate);
        }

        private void ShowUpdateDialog(UpdateCheckResult result)
        {
            if (_exiting || _updateDialog != null) return;
            StopTrayUpdateBlink();
            using (var dlg = new UpdateAvailableDialog(_dpiScale, Icon, result, _updates, delegate(UpdateCheckResult fresh)
            {
                _refreshBeforeDownload = !fresh.HasUpdate;
                if (fresh.HasUpdate) ShowUpdateBanner(fresh);
                else if (fresh.State == UpdateState.Current) ResetUpdateUiState();
            }, ExitApplication))
            {
                _updateDialog = dlg;
                try
                {
                    if (Visible) dlg.ShowDialog(this);
                    else dlg.ShowDialog();
                }
                finally
                {
                    _updateDialog = null;
                    _refreshBeforeDownload = dlg.NeedsRetry;
                }
            }
            if (_exitAfterUpdateCancel && !_exiting) ExitApplication();
        }

        private async void TriggerUpdateCheckAsync(bool silent)
        {
            if (_exiting || _updateDialog != null) return;
            if (_isCheckingUpdate)
            {
                if (!silent && _backgroundCheck && !_manualQueued)
                {
                    _manualQueued = true;
                    _updateStop.Cancel();
                }
                return;
            }
            _isCheckingUpdate = true;
            _backgroundCheck = silent;
            if (!silent)
            {
                _btnCheckUpdate.Enabled = false;
                _btnCheckUpdate.Text = "检查中...";
                AppendLog("正在检查更新...");
            }

            UpdateCheckResult result;
            using (_updateStop = new CancellationTokenSource())
            {
                var token = _updateStop.Token;
                result = await Task.Run(() => _updates.Check(!silent, token));
            }
            _updateStop = null;
            _isCheckingUpdate = false;
            if (_exiting || IsDisposed) return;
            if (_manualQueued)
            {
                _manualQueued = false;
                TriggerUpdateCheckAsync(false);
                return;
            }

            _btnCheckUpdate.Enabled = true;
            _btnCheckUpdate.Text = _pendingUpdate == null ? "检查更新" : "有新版本";
            _btnCheckUpdate.Icon = _pendingUpdate == null ? UiIconKind.Refresh : UiIconKind.None;
            _btnCheckUpdate.ShowDot = _pendingUpdate != null;
            _btnCheckUpdate.Invalidate();
            _refreshBeforeDownload = !result.HasUpdate;
            if (result.HasUpdate)
            {
                if (!silent) _trayUpdateDismissed = false;
                ShowUpdateBanner(result);
                if (_notifiedUpdateVersion != result.LatestVersion)
                {
                    _notifiedUpdateVersion = result.LatestVersion;
                    StartTrayUpdateReminder(silent);
                    string message = "发现新版本 v" + result.LatestVersion;
                    AppendLog(message + "，点击顶部横幅查看更新公告。");
                    if (silent && !Visible && !FullscreenHelper.IsUserInFullscreen(Handle))
                    {
                        _lastTrayTipWasUpdate = true;
                        ShowTrayTip(message, "点击此处查看更新公告并一键升级。", ToolTipIcon.Info);
                    }
                }
                else
                {
                    ApplyTrayIconState();
                }
                if (!silent) ShowUpdateDialog(result);
            }
            else
            {
                if (result.State == UpdateState.Current)
                {
                    ResetUpdateUiState();
                }
                if (!silent)
                {
                    AppendLog(result.Message);
                    if (result.State == UpdateState.Current)
                        MessageBox.Show(Visible ? (IWin32Window)this : null, result.Message, "检查更新",
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                    else ShowUpdateDialog(result);
                }
            }
        }

        private void ShowReconnectNotice(DateTime reconnectLocal, string nextReconnectText, string scene, DeviceProfile profile)
        {
            if (_exiting || IsDisposed) return;
            if (!IsReconnectPopupEnabled()) return;
            try
            {
                if (_reconnectNoticeForm == null || _reconnectNoticeForm.IsDisposed)
                {
                    _reconnectNoticeForm = new ReconnectNoticeForm(_dpiScale, RestoreFromTray, OnReconnectPopupQuietChanged, IsReconnectPopupEnabled());
                }
                else
                {
                    _reconnectNoticeForm.SyncPopupSetting(IsReconnectPopupEnabled());
                }
                _reconnectNoticeForm.UpdateContent(reconnectLocal, nextReconnectText, scene, profile);
                bool inFullscreen = FullscreenHelper.IsUserInFullscreen(Handle);
                if (inFullscreen)
                {
                    AppendLog("当前全屏中，已在底部状态栏闪烁提示。");
                    _reconnectNoticeForm.ShowFlashingInTaskbarOnly();
                }
                else
                {
                    _reconnectNoticeForm.ShowNormalPopup();
                }
            }
            catch { }
        }

        private void ShowConflictAlert(RapidKickEvaluation ev, DeviceProfile profile)
        {
            if (_exiting || IsDisposed) return;
            try
            {
                if (_conflictAlertForm == null || _conflictAlertForm.IsDisposed)
                {
                    _conflictAlertForm = new ConflictAlertForm(_dpiScale, Icon, RestoreFromTray);
                }
                _conflictAlertForm.UpdateContent(ev, profile);
                if (!_conflictAlertForm.Visible)
                {
                    _conflictAlertForm.Show();
                }
                if (_conflictAlertForm.WindowState == FormWindowState.Minimized)
                {
                    _conflictAlertForm.WindowState = FormWindowState.Normal;
                }
                _conflictAlertForm.BringToFront();
                _conflictAlertForm.Activate();
            }
            catch { }
        }

        private void ShowTrayTip(string title, string text, ToolTipIcon icon)
        {
            try
            {
                if (title == null || !title.StartsWith("发现新版本", StringComparison.Ordinal))
                {
                    _lastTrayTipWasUpdate = false;
                }
                if (_trayIcon != null && _trayIcon.Visible)
                {
                    _trayIcon.ShowBalloonTip(4000, title, text, icon);
                }
            }
            catch { }
        }

        private void AppendLog(string message)
        {
            string line = string.Format("[{0}] {1}", DateTime.Now.ToString("HH:mm:ss"), message);
            ConfigStore.AppendLog(string.Format("[{0}] {1}", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), message));

            if (_txtLog != null && !_txtLog.IsDisposed) _txtLog.AppendEntry(line);
        }

        private void SafeUi(Action act)
        {
            if (_exiting || IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(act); } catch { }
            }
            else
            {
                act();
            }
        }
    }
}

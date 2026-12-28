using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CampusNetGuard
{
    internal sealed partial class MainForm : Form
    {
        private static readonly Color BrandRed = Color.FromArgb(196, 26, 33);
        private static readonly Color BrandRedHover = Color.FromArgb(168, 20, 26);
        private static readonly Color OkGreen = Color.FromArgb(24, 148, 76);
        private static readonly Color OkGreenHover = Color.FromArgb(18, 124, 62);
        private static readonly Color WarnAmber = Color.FromArgb(212, 136, 6);
        private static readonly Color IdleGray = Color.FromArgb(110, 118, 129);
        private static readonly Color BgPage = Color.FromArgb(245, 246, 248);
        private static readonly Color BorderColor = Color.FromArgb(228, 232, 238);
        private static readonly Color InputBorder = Color.FromArgb(214, 220, 229);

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
        private string _cachedUpdateETag = "";
        private string _notifiedUpdateVersion = "";
        private UpdateCheckResult _pendingUpdate;
        private readonly RapidKickTracker _kickTracker = new RapidKickTracker();
        private ConflictAlertForm _conflictAlertForm;
        private ReconnectNoticeForm _reconnectNoticeForm;

        // UI Controls
        private Panel _updateBanner;
        private Label _lblBannerText;
        private Panel _contentHost;
        private Panel _headerPanel;
        private Panel _sessionBanner;
        private Label _lblSessionDuration;
        private Label _lblSessionNext;
        private RoundedButton _btnCloseSessionBanner;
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
        private Label _lblModeSummary;
        private Label _lblModeChevron;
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
        private ToggleSwitch _chkShowSessionBanner;
        private bool _suppressPrefCheckEvents = false;

        private RoundedButton _btnToggleGuard;
        private RoundedPanel _cardLog;
        private TextBox _txtLog;

        private NotifyIcon _trayIcon;
        private System.Windows.Forms.Timer _tickTimer;
        private System.Windows.Forms.Timer _sessionUiTimer;
        private System.Windows.Forms.Timer _quickCheckTimer;
        private string _quickCheckReason = "";
        private bool _lastTrayTipWasUpdate = false;

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        private static extern int GetDeviceCaps(IntPtr hdc, int nIndex);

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

            if (ConfigStore.SyncAutoStartPathIfEnabled())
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
                if (Visible && IsSessionBannerEnabled())
                {
                    UpdateSessionBannerText();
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
                UpdateSessionBannerText();
            }
            else
            {
                _cfg.GuardEnabled = false;
                UpdateGuardButtonVisual();
                SetStatus("未开启守护", "", IdleGray);
                UpdateSessionBannerText();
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
            wrap.FillColor = Color.FromArgb(250, 251, 252);
            wrap.BorderColor = InputBorder;
            wrap.BorderWidth = 1f;
            wrap.Cursor = Cursors.IBeam;

            TextBox tb = new TextBox();
            tb.BorderStyle = BorderStyle.None;
            tb.BackColor = wrap.FillColor;
            tb.ForeColor = Color.FromArgb(31, 35, 41);
            tb.Font = new Font("Microsoft YaHei UI", 9.6F, FontStyle.Regular);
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
                wrap.BorderColor = BrandRed;
                wrap.Invalidate();
            };
            tb.Leave += delegate
            {
                wrap.FillColor = Color.FromArgb(250, 251, 252);
                tb.BackColor = wrap.FillColor;
                wrap.BorderColor = InputBorder;
                wrap.Invalidate();
            };

            inner = tb;
            return wrap;
        }

        private void InitializeUi()
        {
            AutoScaleMode = AutoScaleMode.None;
            Text = "校园网登录工具";
            Font = new Font("Microsoft YaHei UI", 9.4F, FontStyle.Regular);
            BackColor = BgPage;
            ForeColor = Color.FromArgb(31, 35, 41);
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(S(500), S(606));
            MinimumSize = new Size(S(476), S(540));

            _fontToggleNormal = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Regular);
            _fontToggleBold = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Bold);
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

            // Top Update Notification Banner (hidden until a newer GitHub Release is detected)
            _updateBanner = new Panel();
            _updateBanner.BackColor = Color.FromArgb(254, 242, 242);
            _updateBanner.Location = new Point(0, 0);
            _updateBanner.Size = new Size(S(500), S(36));
            _updateBanner.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _updateBanner.Visible = false;
            _updateBanner.Resize += delegate { _updateBanner.Invalidate(); };
            _updateBanner.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                int dot = S(7);
                using (SolidBrush br = new SolidBrush(BrandRed))
                {
                    e.Graphics.FillEllipse(br, S(16), (_updateBanner.Height - dot) / 2, dot, dot);
                }
                using (Pen p = new Pen(Color.FromArgb(254, 202, 202)))
                {
                    e.Graphics.DrawLine(p, 0, _updateBanner.Height - 1, _updateBanner.Width, _updateBanner.Height - 1);
                }
            };
            Controls.Add(_updateBanner);

            _lblBannerText = new Label();
            _lblBannerText.Text = "";
            _lblBannerText.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Bold);
            _lblBannerText.ForeColor = BrandRed;
            _lblBannerText.BackColor = _updateBanner.BackColor;
            _lblBannerText.Location = new Point(S(30), 0);
            _lblBannerText.Size = new Size(S(348), S(35));
            _lblBannerText.TextAlign = ContentAlignment.MiddleLeft;
            _lblBannerText.AutoEllipsis = true;
            _lblBannerText.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _lblBannerText.Cursor = Cursors.Hand;
            _lblBannerText.Click += delegate { OpenPendingUpdateDialog(); };
            _updateBanner.Controls.Add(_lblBannerText);

            RoundedButton btnBannerOpen = new RoundedButton();
            btnBannerOpen.Text = "查看更新";
            btnBannerOpen.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Bold);
            btnBannerOpen.Location = new Point(S(386), S(6));
            btnBannerOpen.Size = new Size(S(68), S(24));
            btnBannerOpen.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnBannerOpen.CornerRadius = S(6);
            btnBannerOpen.FillColor = BrandRed;
            btnBannerOpen.HoverColor = BrandRedHover;
            btnBannerOpen.PressColor = BrandRedHover;
            btnBannerOpen.ForeColor = Color.White;
            btnBannerOpen.Click += delegate { OpenPendingUpdateDialog(); };
            _updateBanner.Controls.Add(btnBannerOpen);

            RoundedButton btnBannerClose = new RoundedButton();
            btnBannerClose.Text = "×";
            btnBannerClose.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
            btnBannerClose.Location = new Point(S(462), S(6));
            btnBannerClose.Size = new Size(S(24), S(24));
            btnBannerClose.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnBannerClose.CornerRadius = S(6);
            btnBannerClose.FillColor = _updateBanner.BackColor;
            btnBannerClose.HoverColor = Color.FromArgb(254, 226, 226);
            btnBannerClose.PressColor = Color.FromArgb(254, 202, 202);
            btnBannerClose.ForeColor = Color.FromArgb(180, 60, 66);
            btnBannerClose.Click += delegate { HideUpdateBanner(); };
            _updateBanner.Controls.Add(btnBannerClose);

            _contentHost = new Panel();
            _contentHost.BackColor = BgPage;
            _contentHost.Location = new Point(0, 0);
            _contentHost.Size = ClientSize;
            _contentHost.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(_contentHost);

            // Header Banner
            _headerPanel = new Panel();
            _headerPanel.BackColor = Color.White;
            _headerPanel.Location = new Point(0, 0);
            _headerPanel.Size = new Size(S(500), S(76));
            _headerPanel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _headerPanel.Resize += delegate { _headerPanel.Invalidate(); };
            _headerPanel.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Color.FromArgb(232, 235, 240)))
                {
                    e.Graphics.DrawLine(p, 0, _headerPanel.Height - 1, _headerPanel.Width, _headerPanel.Height - 1);
                }
            };
            _contentHost.Controls.Add(_headerPanel);

            PictureBox picLogo = new PictureBox();
            picLogo.Location = new Point(S(20), S(16));
            picLogo.Size = new Size(S(44), S(44));
            picLogo.SizeMode = PictureBoxSizeMode.Zoom;
            Image embeddedLogo = LoadEmbeddedLogo();
            if (embeddedLogo != null)
            {
                picLogo.Image = embeddedLogo;
            }
            else if (appIcon != null)
            {
                picLogo.Image = appIcon.ToBitmap();
            }
            _headerPanel.Controls.Add(picLogo);

            Label lblTitle = new Label();
            lblTitle.Text = "校园网登录工具";
            lblTitle.Font = new Font("Microsoft YaHei UI", 12F, FontStyle.Bold);
            lblTitle.ForeColor = Color.FromArgb(24, 28, 34);
            lblTitle.AutoSize = true;
            lblTitle.Location = new Point(S(76), S(13));
            _headerPanel.Controls.Add(lblTitle);

            Label lblVer = new Label();
            lblVer.Text = "v" + AppMeta.CurrentVersion;
            lblVer.Font = new Font("Microsoft YaHei UI", 8.4F, FontStyle.Regular);
            lblVer.ForeColor = Color.FromArgb(148, 156, 168);
            lblVer.AutoSize = true;
            lblVer.Location = new Point(lblTitle.Left + lblTitle.PreferredWidth + S(4), S(18));
            _headerPanel.Controls.Add(lblVer);

            _btnCheckUpdate = new RoundedButton();
            _btnCheckUpdate.Text = "检查更新";
            _btnCheckUpdate.Font = new Font("Microsoft YaHei UI", 8.3F, FontStyle.Regular);
            _btnCheckUpdate.Location = new Point(S(410), S(13));
            _btnCheckUpdate.Size = new Size(S(70), S(24));
            _btnCheckUpdate.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnCheckUpdate.CornerRadius = S(6);
            _btnCheckUpdate.FillColor = Color.FromArgb(245, 246, 248);
            _btnCheckUpdate.HoverColor = Color.FromArgb(236, 239, 244);
            _btnCheckUpdate.PressColor = Color.FromArgb(228, 232, 238);
            _btnCheckUpdate.BorderColor = BorderColor;
            _btnCheckUpdate.BorderWidth = 1f;
            _btnCheckUpdate.ForeColor = Color.FromArgb(75, 85, 99);
            _btnCheckUpdate.DotSize = S(5);
            _btnCheckUpdate.Click += delegate { TriggerUpdateCheckAsync(false); };
            _headerPanel.Controls.Add(_btnCheckUpdate);

            _statusPill = new StatusPill(_dpiScale);
            _statusPill.Location = new Point(S(76), S(42));
            _statusPill.Size = new Size(S(110), S(22));
            _statusPill.SetState("未开启守护", IdleGray);
            _headerPanel.Controls.Add(_statusPill);

            _lblSubStatus = new Label();
            _lblSubStatus.Text = "";
            _lblSubStatus.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular);
            _lblSubStatus.ForeColor = Color.FromArgb(107, 114, 128);
            _lblSubStatus.AutoSize = false;
            _lblSubStatus.AutoEllipsis = true;
            _lblSubStatus.Size = new Size(S(210), S(22));
            _lblSubStatus.Location = new Point(S(270), S(42));
            _lblSubStatus.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _lblSubStatus.TextAlign = ContentAlignment.MiddleRight;
            _headerPanel.Controls.Add(_lblSubStatus);

            // Dismissible Session Duration & Next Reconnect Banner
            _sessionBanner = new Panel();
            _sessionBanner.BackColor = Color.FromArgb(248, 249, 251);
            _sessionBanner.Location = new Point(0, S(76));
            _sessionBanner.Size = new Size(S(500), S(46));
            _sessionBanner.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _sessionBanner.Resize += delegate { _sessionBanner.Invalidate(); };
            _sessionBanner.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                int dot = S(7);
                Color dotCol = _isCurrentlyOnline ? OkGreen : IdleGray;
                using (SolidBrush br = new SolidBrush(dotCol))
                {
                    e.Graphics.FillEllipse(br, S(18), S(11), dot, dot);
                }
                Color lineCol = _isCurrentlyOnline ? Color.FromArgb(218, 236, 224) : Color.FromArgb(232, 235, 240);
                using (Pen p = new Pen(lineCol))
                {
                    e.Graphics.DrawLine(p, 0, _sessionBanner.Height - 1, _sessionBanner.Width, _sessionBanner.Height - 1);
                }
            };
            _contentHost.Controls.Add(_sessionBanner);

            _lblSessionDuration = new Label();
            _lblSessionDuration.Text = "本次登录持续：正在同步...";
            _lblSessionDuration.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Bold);
            _lblSessionDuration.ForeColor = Color.FromArgb(75, 85, 99);
            _lblSessionDuration.BackColor = Color.Transparent;
            _lblSessionDuration.Location = new Point(S(32), S(5));
            _lblSessionDuration.Size = new Size(S(426), S(19));
            _lblSessionDuration.AutoEllipsis = true;
            _lblSessionDuration.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _sessionBanner.Controls.Add(_lblSessionDuration);

            _lblSessionNext = new Label();
            _lblSessionNext.Text = "预计下次重登：未开启自动守护";
            _lblSessionNext.Font = new Font("Microsoft YaHei UI", 8.0F, FontStyle.Regular);
            _lblSessionNext.ForeColor = Color.FromArgb(107, 114, 128);
            _lblSessionNext.BackColor = Color.Transparent;
            _lblSessionNext.Location = new Point(S(32), S(24));
            _lblSessionNext.Size = new Size(S(426), S(17));
            _lblSessionNext.AutoEllipsis = true;
            _lblSessionNext.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _sessionBanner.Controls.Add(_lblSessionNext);

            _btnCloseSessionBanner = new RoundedButton();
            _btnCloseSessionBanner.Text = "×";
            _btnCloseSessionBanner.Font = new Font("Microsoft YaHei UI", 9.6F, FontStyle.Bold);
            _btnCloseSessionBanner.Location = new Point(S(462), S(11));
            _btnCloseSessionBanner.Size = new Size(S(24), S(24));
            _btnCloseSessionBanner.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnCloseSessionBanner.CornerRadius = S(6);
            _btnCloseSessionBanner.FillColor = _sessionBanner.BackColor;
            _btnCloseSessionBanner.HoverColor = Color.FromArgb(232, 236, 240);
            _btnCloseSessionBanner.PressColor = Color.FromArgb(220, 225, 232);
            _btnCloseSessionBanner.ForeColor = Color.FromArgb(130, 140, 152);
            _btnCloseSessionBanner.Click += delegate { SetSessionBannerVisible(false); };
            _sessionBanner.Controls.Add(_btnCloseSessionBanner);
            _toolTip.SetToolTip(_btnCloseSessionBanner, "隐藏时间横幅（可在「守护设置」重新开启）");

            // Card 1: 账号与设备类型
            _cardCred = CreateCard(S(18), S(134), S(464), S(152));
            _cardCred.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _contentHost.Controls.Add(_cardCred);

            Label lblUser = new Label();
            lblUser.Text = "学号 / 工号";
            lblUser.ForeColor = Color.FromArgb(75, 85, 99);
            lblUser.Location = new Point(S(18), S(16));
            lblUser.Size = new Size(S(84), S(34));
            lblUser.TextAlign = ContentAlignment.MiddleLeft;
            _cardCred.Controls.Add(lblUser);

            RoundedPanel userWrap = CreateInputWrap(S(106), S(16), S(274), S(34), out _txtUser);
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
            _btnLogout.Location = new Point(S(388), S(16));
            _btnLogout.Size = new Size(S(58), S(34));
            _btnLogout.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnLogout.CornerRadius = S(7);
            _btnLogout.FillColor = Color.FromArgb(245, 246, 248);
            _btnLogout.HoverColor = Color.FromArgb(254, 242, 242);
            _btnLogout.PressColor = Color.FromArgb(254, 226, 226);
            _btnLogout.BorderColor = BorderColor;
            _btnLogout.BorderWidth = 1f;
            _btnLogout.ForeColor = BrandRed;
            _btnLogout.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Regular);
            _btnLogout.Enabled = false;
            _btnLogout.Click += delegate { RequestLogout(); };
            _cardCred.Controls.Add(_btnLogout);

            Label lblPass = new Label();
            lblPass.Text = "校园网密码";
            lblPass.ForeColor = Color.FromArgb(75, 85, 99);
            lblPass.Location = new Point(S(18), S(60));
            lblPass.Size = new Size(S(84), S(34));
            lblPass.TextAlign = ContentAlignment.MiddleLeft;
            _cardCred.Controls.Add(lblPass);

            RoundedPanel passWrap = CreateInputWrap(S(106), S(60), S(274), S(34), out _txtPass);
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
            _btnTogglePass.Text = "显示";
            _btnTogglePass.Location = new Point(S(388), S(60));
            _btnTogglePass.Size = new Size(S(58), S(34));
            _btnTogglePass.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnTogglePass.CornerRadius = S(7);
            _btnTogglePass.FillColor = Color.FromArgb(245, 246, 248);
            _btnTogglePass.HoverColor = Color.FromArgb(236, 239, 244);
            _btnTogglePass.PressColor = Color.FromArgb(228, 232, 238);
            _btnTogglePass.BorderColor = BorderColor;
            _btnTogglePass.BorderWidth = 1f;
            _btnTogglePass.ForeColor = Color.FromArgb(75, 85, 99);
            _btnTogglePass.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Regular);
            _btnTogglePass.Click += delegate
            {
                _txtPass.UseSystemPasswordChar = !_txtPass.UseSystemPasswordChar;
                _btnTogglePass.Text = _txtPass.UseSystemPasswordChar ? "显示" : "隐藏";
            };
            _cardCred.Controls.Add(_btnTogglePass);

            Label lblDevice = new Label();
            lblDevice.Text = "设备类型";
            lblDevice.ForeColor = Color.FromArgb(75, 85, 99);
            lblDevice.Location = new Point(S(18), S(104));
            lblDevice.Size = new Size(S(84), S(34));
            lblDevice.TextAlign = ContentAlignment.MiddleLeft;
            _cardCred.Controls.Add(lblDevice);

            RoundedPanel segTrack = new RoundedPanel();
            segTrack.Location = new Point(S(106), S(104));
            segTrack.Size = new Size(S(340), S(34));
            segTrack.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            segTrack.CornerRadius = S(8);
            segTrack.FillColor = Color.FromArgb(241, 243, 246);
            segTrack.BorderColor = Color.Transparent;
            segTrack.BorderWidth = 0f;
            _cardCred.Controls.Add(segTrack);

            _btnUaPc = new RoundedButton();
            _btnUaPc.CornerRadius = S(6);
            _btnUaPc.DotSize = S(6);
            _btnUaPc.Click += delegate { SelectDeviceType(DeviceProfile.PcId, true); };
            segTrack.Controls.Add(_btnUaPc);

            _btnUaMobile = new RoundedButton();
            _btnUaMobile.CornerRadius = S(6);
            _btnUaMobile.DotSize = S(6);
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
            _cardMode = CreateCard(S(18), S(298), S(464), S(198));
            _cardMode.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _contentHost.Controls.Add(_cardMode);

            _panelModeHeader = new Panel();
            _panelModeHeader.BackColor = Color.White;
            _panelModeHeader.Location = new Point(S(8), S(2));
            _panelModeHeader.Size = new Size(S(448), S(36));
            _panelModeHeader.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _panelModeHeader.Cursor = Cursors.Hand;
            _cardMode.Controls.Add(_panelModeHeader);

            Label lblModeTitle = new Label();
            lblModeTitle.Text = "守护设置";
            lblModeTitle.Font = new Font("Microsoft YaHei UI", 9.3F, FontStyle.Bold);
            lblModeTitle.ForeColor = Color.FromArgb(31, 35, 41);
            lblModeTitle.BackColor = Color.White;
            lblModeTitle.Location = new Point(S(10), 0);
            lblModeTitle.Size = new Size(S(64), S(36));
            lblModeTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblModeTitle.Cursor = Cursors.Hand;
            _panelModeHeader.Controls.Add(lblModeTitle);

            _lblModeSummary = new Label();
            _lblModeSummary.Text = "";
            _lblModeSummary.Font = new Font("Microsoft YaHei UI", 8.3F, FontStyle.Regular);
            _lblModeSummary.ForeColor = Color.FromArgb(120, 128, 140);
            _lblModeSummary.BackColor = Color.White;
            _lblModeSummary.Location = new Point(S(76), 0);
            _lblModeSummary.Size = new Size(S(304), S(36));
            _lblModeSummary.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _lblModeSummary.TextAlign = ContentAlignment.MiddleLeft;
            _lblModeSummary.AutoEllipsis = true;
            _lblModeSummary.Cursor = Cursors.Hand;
            _panelModeHeader.Controls.Add(_lblModeSummary);

            _lblModeChevron = new Label();
            _lblModeChevron.Text = "收起 ▴";
            _lblModeChevron.Font = new Font("Microsoft YaHei UI", 8.4F, FontStyle.Regular);
            _lblModeChevron.ForeColor = Color.FromArgb(107, 114, 128);
            _lblModeChevron.BackColor = Color.White;
            _lblModeChevron.Location = new Point(S(384), 0);
            _lblModeChevron.Size = new Size(S(54), S(36));
            _lblModeChevron.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _lblModeChevron.TextAlign = ContentAlignment.MiddleRight;
            _lblModeChevron.Cursor = Cursors.Hand;
            _panelModeHeader.Controls.Add(_lblModeChevron);

            EventHandler toggleModeHandler = delegate
            {
                SetGuardSettingsExpanded(!_guardSettingsExpanded, true);
            };
            EventHandler modeEnter = delegate { _lblModeChevron.ForeColor = BrandRed; };
            EventHandler modeLeave = delegate { _lblModeChevron.ForeColor = Color.FromArgb(107, 114, 128); };
            Control[] modeHeaderParts = new Control[] { _panelModeHeader, lblModeTitle, _lblModeSummary, _lblModeChevron };
            for (int i = 0; i < modeHeaderParts.Length; i++)
            {
                modeHeaderParts[i].Click += toggleModeHandler;
                modeHeaderParts[i].MouseEnter += modeEnter;
                modeHeaderParts[i].MouseLeave += modeLeave;
            }

            _divModeHeader = new Panel();
            _divModeHeader.BackColor = Color.FromArgb(238, 240, 244);
            _divModeHeader.Location = new Point(S(18), S(39));
            _divModeHeader.Size = new Size(S(428), Math.Max(1, S(1)));
            _divModeHeader.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _cardMode.Controls.Add(_divModeHeader);

            _panelModeBody = new Panel();
            _panelModeBody.BackColor = Color.White;
            _panelModeBody.Location = new Point(S(8), S(40));
            _panelModeBody.Size = new Size(S(448), S(214));
            _panelModeBody.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _cardMode.Controls.Add(_panelModeBody);

            _chkAutoRecover = AddToggleSettingRow(_panelModeBody, "断网自动重登", S(11), OnAutoRecoverChanged);

            _cboInterval = new IntervalPicker();
            _cboInterval.Font = _fontToggleNormal;
            _cboInterval.SetBounds(S(292), S(9), S(92), S(28));
            _cboInterval.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _cboInterval.SelectedIndexChanged += OnIntervalChanged;
            _panelModeBody.Controls.Add(_cboInterval);

            Label lblInt = new Label();
            lblInt.Text = "检测周期";
            lblInt.ForeColor = Color.FromArgb(107, 114, 128);
            lblInt.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Regular);
            lblInt.Location = new Point(S(222), _cboInterval.Top);
            lblInt.Size = new Size(S(64), _cboInterval.Height);
            lblInt.TextAlign = ContentAlignment.MiddleRight;
            lblInt.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _panelModeBody.Controls.Add(lblInt);

            Panel div1 = new Panel();
            div1.BackColor = Color.FromArgb(238, 240, 244);
            div1.Location = new Point(S(10), S(46));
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
            Font dayFont = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Bold);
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
                int left = S(10);
                int avail = Math.Max(S(240), _panelModeBody.Width - left * 2);
                int gap = S(7);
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
            div2.BackColor = Color.FromArgb(238, 240, 244);
            div2.Location = new Point(S(10), S(121));
            div2.Size = new Size(S(428), Math.Max(1, S(1)));
            div2.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _panelModeBody.Controls.Add(div2);

            _chkAutoStart = AddToggleSettingRow(_panelModeBody, "开机自启动", S(129), OnAutoStartCheckedChanged);
            _chkReconnectPopup = AddToggleSettingRow(_panelModeBody, "重连成功弹窗", S(157), OnReconnectPopupCheckChanged);
            _chkShowSessionBanner = AddToggleSettingRow(_panelModeBody, "显示在线时长横幅", S(185), OnShowSessionBannerCheckChanged);

            // Action Button (Full Width)
            _btnToggleGuard = new RoundedButton();
            _btnToggleGuard.Text = "开启守护";
            _btnToggleGuard.Font = new Font("Microsoft YaHei UI", 10.2F, FontStyle.Bold);
            _btnToggleGuard.Location = new Point(S(18), S(508));
            _btnToggleGuard.Size = new Size(S(464), S(42));
            _btnToggleGuard.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _btnToggleGuard.CornerRadius = S(9);
            _btnToggleGuard.FillColor = BrandRed;
            _btnToggleGuard.HoverColor = BrandRedHover;
            _btnToggleGuard.PressColor = BrandRedHover;
            _btnToggleGuard.ForeColor = Color.White;
            _btnToggleGuard.Click += OnToggleGuardClick;
            _contentHost.Controls.Add(_btnToggleGuard);

            InitializeStatistics();

            // Log Card
            _cardLog = CreateCard(S(18), S(562), S(464), S(108));
            _cardLog.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _contentHost.Controls.Add(_cardLog);

            Label lblLogTitle = new Label();
            lblLogTitle.Text = "运行日志";
            lblLogTitle.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Bold);
            lblLogTitle.ForeColor = Color.FromArgb(107, 114, 128);
            lblLogTitle.Location = new Point(S(14), S(10));
            lblLogTitle.AutoSize = true;
            _cardLog.Controls.Add(lblLogTitle);

            var diagnose = new RoundedButton();
            diagnose.Text = "网络诊断";
            diagnose.Font = new Font("Microsoft YaHei UI", 8.4F);
            diagnose.SetBounds(S(328), S(6), S(76), S(24));
            diagnose.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            diagnose.CornerRadius = S(6);
            diagnose.FillColor = Color.FromArgb(245, 247, 250);
            diagnose.HoverColor = Color.FromArgb(235, 239, 245);
            diagnose.ForeColor = Color.FromArgb(52, 66, 86);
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
            btnClearLog.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular);
            btnClearLog.Location = new Point(S(410), S(7));
            btnClearLog.Size = new Size(S(42), S(22));
            btnClearLog.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnClearLog.CornerRadius = S(5);
            btnClearLog.FillColor = Color.White;
            btnClearLog.HoverColor = Color.FromArgb(243, 244, 246);
            btnClearLog.PressColor = Color.FromArgb(232, 235, 240);
            btnClearLog.ForeColor = Color.FromArgb(140, 148, 158);
            btnClearLog.Click += delegate
            {
                if (_txtLog != null && !_txtLog.IsDisposed) _txtLog.Clear();
            };
            _cardLog.Controls.Add(btnClearLog);

            _txtLog = new TextBox();
            _txtLog.Multiline = true;
            _txtLog.ReadOnly = true;
            _txtLog.ScrollBars = ScrollBars.Vertical;
            _txtLog.BackColor = Color.White;
            _txtLog.ForeColor = Color.FromArgb(75, 85, 99);
            _txtLog.BorderStyle = BorderStyle.None;
            _txtLog.Font = new Font("Microsoft YaHei UI", 8.4F);
            _txtLog.Location = new Point(S(14), S(32));
            _txtLog.Size = new Size(S(436), S(66));
            _txtLog.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _cardLog.Controls.Add(_txtLog);

            Rectangle workArea = Screen.PrimaryScreen.WorkingArea;
            int maxClientH = workArea.Height - S(64);
            if (maxClientH >= S(520) && ClientSize.Height > maxClientH)
            {
                ClientSize = new Size(ClientSize.Width, maxClientH);
            }

            ContextMenuStrip trayMenu = CreateTrayMenu();
            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = appIcon != null ? appIcon : SystemIcons.Application;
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
            lbl.Font = new Font("Microsoft YaHei UI", 9.0F, FontStyle.Regular);
            lbl.ForeColor = Color.FromArgb(55, 65, 81);
            lbl.BackColor = Color.White;
            lbl.Location = new Point(S(10), y);
            lbl.Size = new Size(S(158), S(24));
            lbl.TextAlign = ContentAlignment.MiddleLeft;
            lbl.Cursor = Cursors.Hand;
            parent.Controls.Add(lbl);

            ToggleSwitch sw = new ToggleSwitch();
            sw.AccessibleName = labelText;
            sw.AccessibleRole = AccessibleRole.CheckButton;
            sw.Location = new Point(S(402), y + S(2));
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
            p.CornerRadius = S(10);
            p.FillColor = Color.White;
            p.BorderColor = BorderColor;
            p.BorderWidth = 1f;
            return p;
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
            base.OnFormClosing(e);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized)
            {
                HideToTray();
            }
        }

        private void HideToTray()
        {
            Hide();
            if (!_hasShownTrayTip)
            {
                _hasShownTrayTip = true;
                ShowTrayTip("校园网登录工具", "程序已最小化到右下角系统托盘默默运行，右键可检测网络、暂停守护或注销。", ToolTipIcon.Info);
            }
        }

        private void RestoreFromTray()
        {
            Show();
            WindowState = FormWindowState.Normal;
            if (IsSessionBannerEnabled())
            {
                UpdateSessionBannerText();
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

        private void ApplyConfigToUi()
        {
            _txtUser.Text = _cfg.Username ?? "";
            _txtPass.Text = ConfigStore.DecryptPassword(_cfg.PasswordEncrypted);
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
            UpdateGuardModeSummary();
        }

        private bool IsSessionBannerEnabled()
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
                if (_chkShowSessionBanner != null)
                {
                    _chkShowSessionBanner.Checked = IsSessionBannerEnabled();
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

        private void OnShowSessionBannerCheckChanged(object sender, EventArgs e)
        {
            if (!_uiReady || _suppressPrefCheckEvents || _chkShowSessionBanner == null) return;
            SetSessionBannerVisible(_chkShowSessionBanner.Checked);
        }

        private void SetSessionBannerVisible(bool visible)
        {
            _cfg.ShowSessionBanner = visible;
            ConfigStore.Save(_cfg);
            SyncPreferenceCheckboxes();
            if (visible)
            {
                UpdateSessionBannerText();
            }
            RelayoutMainContent(true);
            AppendLog(visible ? "已显示在线时长横幅。" : "已隐藏在线时长横幅（可在「守护设置」重新开启）。");
        }

        private void SetGuardSettingsExpanded(bool expanded, bool adjustWindowHeight)
        {
            _guardSettingsExpanded = expanded;
            if (expanded) _statsExpanded = false;
            if (_divModeHeader != null) _divModeHeader.Visible = expanded;
            if (_panelModeBody != null) _panelModeBody.Visible = expanded;
            if (_lblModeChevron != null) _lblModeChevron.Text = expanded ? "收起 ▴" : "展开 ▾";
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

        private void RelayoutMainContent(bool adjustWindowHeight)
        {
            if (_contentHost == null || _headerPanel == null || _cardCred == null || _cardMode == null || _cardLog == null) return;

            SuspendLayout();
            _contentHost.SuspendLayout();
            try
            {
                int topBannerH = (_updateBanner != null && _updateBanner.Visible) ? _updateBanner.Height : 0;
                if (_updateBanner != null && _updateBanner.Visible)
                {
                    _updateBanner.Width = ClientSize.Width;
                }

                int y = _headerPanel.Height;
                bool showSession = IsSessionBannerEnabled();
                if (_sessionBanner != null)
                {
                    _sessionBanner.Visible = showSession;
                    if (showSession)
                    {
                        _sessionBanner.Location = new Point(0, y);
                        _sessionBanner.Width = _contentHost.Width;
                        y += _sessionBanner.Height;
                    }
                }

                y += S(12);
                _cardCred.Top = y;
                y += _cardCred.Height + S(12);

                int modeH = _guardSettingsExpanded ? S(258) : S(40);
                _cardMode.Top = y;
                _cardMode.Height = modeH;
                y += modeH + S(12);

                _btnToggleGuard.Top = y;
                y += _btnToggleGuard.Height + S(12);

                _cardStats.Top = y;
                _cardStats.Height = S(_statsExpanded ? 112 : 40);
                _statsBody.Visible = _statsExpanded;
                y += _cardStats.Height + S(12);
                RefreshDashboard();
                int logTop = y;
                int idealLogH = S(108);
                int bottomPad = S(14);
                int minLogH = S(74);

                int frameChromeH = Height - ClientSize.Height;
                if (frameChromeH < S(24)) frameChromeH = S(39);

                int minClientH = topBannerH + logTop + minLogH + bottomPad;
                int targetClientH = topBannerH + logTop + idealLogH + bottomPad;

                Rectangle workArea = Screen.FromControl(this).WorkingArea;
                int maxClientH = workArea.Height - S(64);
                if (maxClientH >= S(420))
                {
                    if (targetClientH > maxClientH) targetClientH = maxClientH;
                    if (minClientH > maxClientH) minClientH = maxClientH;
                }

                _contentHost.AutoScrollPosition = Point.Empty;
                _cardLog.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
                MinimumSize = new Size(S(476), Math.Max(S(380), minClientH + frameChromeH));

                if (adjustWindowHeight)
                {
                    ClientSize = new Size(ClientSize.Width, targetClientH);
                }
                else if (ClientSize.Height < minClientH)
                {
                    ClientSize = new Size(ClientSize.Width, minClientH);
                }

                _contentHost.Location = new Point(0, topBannerH);
                _contentHost.Size = new Size(ClientSize.Width, Math.Max(S(200), ClientSize.Height - topBannerH));

                _cardLog.Top = logTop;
                _cardLog.Height = Math.Max(minLogH, _contentHost.Height - logTop - bottomPad);
                _contentHost.AutoScrollMinSize = new Size(0, logTop + minLogH + bottomPad);
                _contentHost.AutoScroll = true;
                _cardLog.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            }
            finally
            {
                _contentHost.ResumeLayout(true);
                ResumeLayout(true);
            }
        }

        private void UpdateSessionBannerText()
        {
            if (_sessionBanner == null || _lblSessionDuration == null || _lblSessionNext == null) return;

            Color bg = _isCurrentlyOnline ? Color.FromArgb(244, 250, 246) : Color.FromArgb(248, 249, 251);
            if (_sessionBanner.BackColor != bg)
            {
                _sessionBanner.BackColor = bg;
                _lblSessionDuration.BackColor = bg;
                _lblSessionNext.BackColor = bg;
                if (_btnCloseSessionBanner != null)
                {
                    _btnCloseSessionBanner.FillColor = bg;
                    _btnCloseSessionBanner.Invalidate();
                }
                _sessionBanner.Invalidate(true);
            }

            if (_isCurrentlyOnline && _sessionStartUtc != DateTime.MinValue)
            {
                TimeSpan dur = DateTime.UtcNow - _sessionStartUtc;
                _lblSessionDuration.Text = "本次登录持续：" + ScheduleHelper.FormatDuration(dur);
                _lblSessionDuration.ForeColor = Color.FromArgb(24, 28, 34);
                if (_toolTip != null)
                {
                    string srcLabel = _sessionFromGateway ? "网关实时同步 · 登录于 " : "自登录/启动起计时 · 起始于 ";
                    _toolTip.SetToolTip(_lblSessionDuration, srcLabel + _sessionStartUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"));
                }
            }
            else if (_hasStatusCheckedOnce)
            {
                _lblSessionDuration.Text = "本次登录持续：" + StateLabel();
                _lblSessionDuration.ForeColor = Color.FromArgb(107, 114, 128);
                if (_toolTip != null) _toolTip.SetToolTip(_lblSessionDuration, "");
            }
            else
            {
                _lblSessionDuration.Text = "本次登录持续：正在同步...";
                _lblSessionDuration.ForeColor = Color.FromArgb(107, 114, 128);
            }

            if (_cfg.GuardEnabled && Sleeping)
                _lblSessionNext.Text = "守护休眠中 · 切网后自动检测，最迟 " + _sleepUntil.ToLocalTime().ToString("HH:mm:ss") + " 复查";
            else if (AutoRecover && _retry.Pending)
                _lblSessionNext.Text = "下次重试：" + _retry.DueUtc.ToLocalTime().ToString("HH:mm:ss");
            else
                _lblSessionNext.Text = "预计下次重登：" + ScheduleHelper.ComputeBannerNextReconnectText(_cfg, DateTime.Now, _lastDropCheckUtc);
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

            UpdateSessionBannerText();
            UpdateLogoutButtonState();
        }

        private void MarkSessionOffline()
        {
            _isCurrentlyOnline = false;
            _hasStatusCheckedOnce = true;
            _sessionStartUtc = DateTime.MinValue;
            _sessionFromGateway = false;
            _lastOnlineSubInfo = "";
            UpdateSessionBannerText();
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
                finally { RestoreModeSwitch(_chkScheduled, _cfg.ScheduledRefreshEnabled); }
                return;
            }

            _cfg.ScheduledRefreshEnabled = false;
            if (_cfg.GuardEnabled && !_cfg.AutoRecoverOnDrop) PauseGuard();
            else ConfigStore.Save(_cfg);
            UpdateGuardModeSummary();
            UpdateSessionBannerText();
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
            UpdateSessionBannerText();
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
            if (selected)
            {
                btn.FillColor = Color.White;
                btn.HoverColor = Color.White;
                btn.PressColor = Color.FromArgb(250, 250, 252);
                btn.BorderColor = Color.FromArgb(226, 230, 236);
                btn.BorderWidth = 1f;
                btn.ForeColor = BrandRed;
                btn.Font = _fontToggleBold;
                btn.ShowDot = true;
                btn.DotColor = BrandRed;
            }
            else
            {
                btn.FillColor = Color.Transparent;
                btn.HoverColor = Color.FromArgb(232, 235, 240);
                btn.PressColor = Color.FromArgb(224, 228, 234);
                btn.BorderColor = Color.Transparent;
                btn.BorderWidth = 0f;
                btn.ForeColor = Color.FromArgb(95, 104, 116);
                btn.Font = _fontToggleNormal;
                btn.ShowDot = false;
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
            if (!_uiReady) return;
            _cfg.CheckIntervalSeconds = GetSelectedIntervalSeconds();
            ConfigStore.Save(_cfg);
            UpdateGuardModeSummary();
            UpdateSessionBannerText();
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
                UpdateSessionBannerText();
            }
        }

        private void OnAutoStartCheckedChanged(object sender, EventArgs e)
        {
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
                UpdateGuardButtonVisual();
                SetGuardSettingsExpanded(false, true);
                UpdateSessionBannerText();

                DeviceProfile prof = DeviceProfile.FromId(_cfg.DeviceType);
                AppendLog(string.Format("已开启守护（{0}），正在刷新登录...", prof.ShortName));
                TriggerRefreshNowAsync("开启守护(" + prof.ShortName + ")");
            }
        }

        private void UpdateGuardButtonVisual()
        {
            if (_cfg.GuardEnabled)
            {
                _btnToggleGuard.Text = "停止守护";
                _btnToggleGuard.FillColor = OkGreen;
                _btnToggleGuard.HoverColor = OkGreenHover;
                _btnToggleGuard.PressColor = OkGreenHover;
            }
            else
            {
                _btnToggleGuard.Text = "开启守护";
                _btnToggleGuard.FillColor = BrandRed;
                _btnToggleGuard.HoverColor = BrandRedHover;
                _btnToggleGuard.PressColor = BrandRedHover;
            }
            _btnToggleGuard.Invalidate();
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            if (!_isCheckingUpdate && DateTime.UtcNow >= _nextAutoUpdateCheckUtc)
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
            UpdateSessionBannerText();
            SetStatus(_cfg.GuardEnabled ? "在线 · 守护中" : "校园网在线", "已恢复 · " + modeLabel, OkGreen);
            AppendLog(scene + "成功 (" + modeLabel + "): " + ar.Message);
            DateTime local = nowUtc.ToLocalTime();
            ShowReconnectNotice(local, ScheduleHelper.ComputeNextReconnectText(_cfg, local), scene, profile);
        }

        private void SetStatus(string mainText, string subText, Color color)
        {
            if (_statusPill != null)
            {
                _statusPill.SetState(mainText, color);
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

        private void ShowUpdateBanner(UpdateCheckResult info)
        {
            if (info == null || !info.HasUpdate || _updateBanner == null || _contentHost == null) return;
            _pendingUpdate = info;
            _lblBannerText.Text = string.Format("发现新版本 v{0} · 点击查看更新公告", info.LatestVersion);

            if (_btnCheckUpdate != null)
            {
                _btnCheckUpdate.ShowDot = true;
                _btnCheckUpdate.DotColor = BrandRed;
                _btnCheckUpdate.Text = "有新版本";
                _btnCheckUpdate.ForeColor = BrandRed;
                _btnCheckUpdate.Invalidate();
            }

            if (!_updateBanner.Visible)
            {
                _updateBanner.Visible = true;
                RelayoutMainContent(true);
            }
        }

        private void HideUpdateBanner()
        {
            if (_updateBanner == null || _contentHost == null || !_updateBanner.Visible) return;
            _updateBanner.Visible = false;
            RelayoutMainContent(true);
        }

        private void OpenPendingUpdateDialog()
        {
            if (_pendingUpdate == null || !_pendingUpdate.HasUpdate)
            {
                TriggerUpdateCheckAsync(false);
                return;
            }
            using (UpdateAvailableDialog dlg = new UpdateAvailableDialog(_dpiScale, Icon, _pendingUpdate, ExitApplication))
            {
                if (Visible) dlg.ShowDialog(this);
                else dlg.ShowDialog();
            }
        }

        private void TriggerUpdateCheckAsync(bool silent)
        {
            if (_isCheckingUpdate) return;
            _isCheckingUpdate = true;

            if (!silent)
            {
                if (_btnCheckUpdate != null)
                {
                    _btnCheckUpdate.Enabled = false;
                    _btnCheckUpdate.ShowDot = false;
                    _btnCheckUpdate.Text = "检查中...";
                }
                AppendLog("正在连接 GitHub 检查更新...");
            }

            string etag = _cachedUpdateETag;
            ThreadPool.QueueUserWorkItem(delegate
            {
                UpdateCheckResult res = UpdateChecker.CheckLatest(etag);
                SafeUi(delegate
                {
                    _isCheckingUpdate = false;
                    if (!string.IsNullOrEmpty(res.ETag))
                    {
                        _cachedUpdateETag = res.ETag;
                    }

                    if (_btnCheckUpdate != null && !_btnCheckUpdate.IsDisposed)
                    {
                        _btnCheckUpdate.Enabled = true;
                        if (_pendingUpdate != null && _pendingUpdate.HasUpdate)
                        {
                            _btnCheckUpdate.ShowDot = true;
                            _btnCheckUpdate.DotColor = BrandRed;
                            _btnCheckUpdate.Text = "有新版本";
                            _btnCheckUpdate.ForeColor = BrandRed;
                        }
                        else
                        {
                            _btnCheckUpdate.ShowDot = false;
                            _btnCheckUpdate.Text = "检查更新";
                            _btnCheckUpdate.ForeColor = Color.FromArgb(75, 85, 99);
                        }
                        _btnCheckUpdate.Invalidate();
                    }

                    if (!res.Success)
                    {
                        if (silent) return;
                        string msg = string.IsNullOrEmpty(res.ErrorMessage)
                            ? "访问 GitHub 失败，可能需要开启代理。"
                            : res.ErrorMessage;
                        AppendLog("检查更新失败: " + msg);
                        MessageBox.Show(
                            Visible ? (IWin32Window)this : null,
                            msg,
                            "检查更新",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                        return;
                    }

                    if (res.NotModified)
                    {
                        if (_pendingUpdate != null && _pendingUpdate.HasUpdate)
                        {
                            ShowUpdateBanner(_pendingUpdate);
                            if (!silent) OpenPendingUpdateDialog();
                        }
                        else if (!silent)
                        {
                            AppendLog(string.Format("当前已是最新版本（v{0}）。", AppMeta.CurrentVersion));
                            MessageBox.Show(
                                Visible ? (IWin32Window)this : null,
                                string.Format("当前已是最新版本（v{0}）。", AppMeta.CurrentVersion),
                                "检查更新",
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Information);
                        }
                        return;
                    }

                    if (res.NoReleaseYet)
                    {
                        if (silent) return;
                        AppendLog(string.Format("检查更新: 暂未发布 Release（当前 v{0}）。", res.CurrentVersion));
                        MessageBox.Show(
                            Visible ? (IWin32Window)this : null,
                            string.Format("当前已是最新版本（v{0}）。", res.CurrentVersion),
                            "检查更新",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Information);
                        return;
                    }

                    if (res.HasUpdate)
                    {
                        ShowUpdateBanner(res);
                        bool isNewDiscovery = !string.Equals(_notifiedUpdateVersion, res.LatestVersion, StringComparison.OrdinalIgnoreCase);
                        if (isNewDiscovery)
                        {
                            _notifiedUpdateVersion = res.LatestVersion;
                            string via = res.UsedMirror ? "（加速通道）" : "";
                            AppendLog(string.Format("发现新版本 v{0}{1}（当前 v{2}），点击顶部横幅查看更新公告。", res.LatestVersion, via, res.CurrentVersion));
                            if (silent && !Visible && !FullscreenHelper.IsUserInFullscreen(Handle))
                            {
                                _lastTrayTipWasUpdate = true;
                                ShowTrayTip(
                                    string.Format("发现新版本 v{0}", res.LatestVersion),
                                    "点击此处或打开主界面查看更新公告并一键升级。",
                                    ToolTipIcon.Info);
                            }
                        }
                        if (!silent)
                        {
                            OpenPendingUpdateDialog();
                        }
                    }
                    else if (!silent)
                    {
                        string via = res.UsedMirror ? "（加速通道）" : "";
                        AppendLog(string.Format("当前已是最新版本（v{0}）{1}。", res.CurrentVersion, via));
                        MessageBox.Show(
                            Visible ? (IWin32Window)this : null,
                            string.Format("当前已是最新版本（v{0}）。", res.CurrentVersion),
                            "检查更新",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Information);
                    }
                });
            });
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

            if (_txtLog == null || _txtLog.IsDisposed) return;
            if (_txtLog.Lines.Length > 120)
            {
                string[] oldLines = _txtLog.Lines;
                string[] trimmed = new string[80];
                Array.Copy(oldLines, oldLines.Length - 80, trimmed, 0, 80);
                _txtLog.Lines = trimmed;
            }
            _txtLog.AppendText(line + Environment.NewLine);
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

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CampusNetGuard
{
    internal sealed class ConflictAlertForm : Form
    {
        private static readonly Color WarnAmber = Color.FromArgb(212, 136, 6);
        private static readonly Color WarnAmberHover = Color.FromArgb(186, 118, 4);
        private static readonly Color FuseRed = Color.FromArgb(196, 26, 33);
        private static readonly Color FuseRedHover = Color.FromArgb(168, 20, 26);
        private static readonly Color BorderColor = Color.FromArgb(224, 228, 234);

        private readonly float _dpiScale;
        private readonly Action _onOpenMain;
        private readonly Panel _topBar;
        private readonly Panel _badge;
        private readonly Label _lblTitle;
        private readonly Label _lblSub;
        private readonly Label _lblBody;
        private readonly RoundedButton _btnOk;
        private Color _accentColor = WarnAmber;

        private int S(int px)
        {
            return (int)Math.Round(px * _dpiScale);
        }

        public ConflictAlertForm(float dpiScale, Icon appIcon, Action onOpenMain)
        {
            _dpiScale = dpiScale > 0 ? dpiScale : 1.0f;
            _onOpenMain = onOpenMain;

            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Regular);
            BackColor = Color.White;
            ForeColor = Color.FromArgb(36, 41, 47);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ShowInTaskbar = true;
            ClientSize = new Size(S(426), S(226));
            if (appIcon != null) Icon = appIcon;

            _topBar = new Panel();
            _topBar.Location = new Point(0, 0);
            _topBar.Size = new Size(S(426), S(4));
            _topBar.BackColor = WarnAmber;
            Controls.Add(_topBar);

            _badge = new Panel();
            _badge.Location = new Point(S(20), S(20));
            _badge.Size = new Size(S(36), S(36));
            _badge.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.Clear(Color.White);
                using (SolidBrush br = new SolidBrush(_accentColor))
                {
                    e.Graphics.FillEllipse(br, 1, 1, _badge.Width - 3, _badge.Height - 3);
                }
                using (Font f = new Font("Microsoft YaHei UI", 13F, FontStyle.Bold))
                using (SolidBrush tbr = new SolidBrush(Color.White))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    e.Graphics.DrawString("!", f, tbr, new RectangleF(0, 0, _badge.Width, _badge.Height), sf);
                }
            };
            Controls.Add(_badge);

            _lblTitle = new Label();
            _lblTitle.Font = new Font("Microsoft YaHei UI", 10.8F, FontStyle.Bold);
            _lblTitle.ForeColor = Color.FromArgb(28, 32, 38);
            _lblTitle.Location = new Point(S(68), S(17));
            _lblTitle.Size = new Size(S(338), S(24));
            Controls.Add(_lblTitle);

            _lblSub = new Label();
            _lblSub.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
            _lblSub.ForeColor = WarnAmber;
            _lblSub.Location = new Point(S(68), S(43));
            _lblSub.Size = new Size(S(338), S(20));
            Controls.Add(_lblSub);

            _lblBody = new Label();
            _lblBody.Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Regular);
            _lblBody.ForeColor = Color.FromArgb(75, 85, 99);
            _lblBody.Location = new Point(S(20), S(76));
            _lblBody.Size = new Size(S(386), S(86));
            Controls.Add(_lblBody);

            Panel divider = new Panel();
            divider.BackColor = Color.FromArgb(238, 240, 244);
            divider.Location = new Point(0, S(170));
            divider.Size = new Size(S(426), Math.Max(1, S(1)));
            Controls.Add(divider);

            RoundedButton btnOpen = new RoundedButton();
            btnOpen.Text = "打开主界面";
            btnOpen.Location = new Point(S(200), S(182));
            btnOpen.Size = new Size(S(102), S(32));
            btnOpen.CornerRadius = S(6);
            btnOpen.FillColor = Color.FromArgb(245, 247, 250);
            btnOpen.HoverColor = Color.FromArgb(236, 239, 244);
            btnOpen.PressColor = Color.FromArgb(228, 232, 238);
            btnOpen.BorderColor = BorderColor;
            btnOpen.BorderWidth = 1f;
            btnOpen.ForeColor = Color.FromArgb(46, 52, 60);
            btnOpen.Click += delegate
            {
                if (_onOpenMain != null) _onOpenMain();
                Close();
            };
            Controls.Add(btnOpen);

            _btnOk = new RoundedButton();
            _btnOk.Text = "我知道了";
            _btnOk.Location = new Point(S(312), S(182));
            _btnOk.Size = new Size(S(94), S(32));
            _btnOk.CornerRadius = S(6);
            _btnOk.FillColor = WarnAmber;
            _btnOk.HoverColor = WarnAmberHover;
            _btnOk.PressColor = WarnAmberHover;
            _btnOk.ForeColor = Color.White;
            _btnOk.Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Bold);
            _btnOk.Click += delegate { Close(); };
            Controls.Add(_btnOk);
        }

        public void UpdateContent(RapidKickEvaluation ev, DeviceProfile profile)
        {
            string curName = profile != null ? profile.ShortName : DeviceProfile.Pc.ShortName;
            string altName = (profile != null && string.Equals(profile.Id, DeviceProfile.MobileId, StringComparison.OrdinalIgnoreCase))
                ? DeviceProfile.Pc.ShortName
                : DeviceProfile.Mobile.ShortName;

            if (ev.ShouldFuse)
            {
                _accentColor = FuseRed;
                Text = "防冲突熔断 - 已停止自动登录";
                _lblTitle.Text = "疑似设备冲突，已停止自动登录";
                _lblSub.Text = string.Format("连续被挤下线 {0} / {1} 次，已触发熔断", ev.Count, ev.MaxCount);
                _lblBody.Text = string.Format(
                    "登录后约 {0} 秒再次被挤下线（当前：{1}），已自动暂停守护。\r\n\r\n建议将其中一台切换为「{2}」后，再重新开启守护。",
                    ev.ElapsedSeconds, curName, altName);
                _btnOk.FillColor = FuseRed;
                _btnOk.HoverColor = FuseRedHover;
                _btnOk.PressColor = FuseRedHover;
            }
            else
            {
                _accentColor = WarnAmber;
                Text = string.Format("疑似设备冲突（第 {0}/{1} 次）", ev.Count, ev.MaxCount);
                _lblTitle.Text = string.Format("疑似设备冲突（第 {0} / {1} 次）", ev.Count, ev.MaxCount);
                _lblSub.Text = string.Format("还剩 {0} 次将熔断并停止自动登录", ev.Remaining);
                _lblBody.Text = string.Format(
                    "刚登录约 {0} 秒即被挤下线（当前：{1}），本次仍将尝试重登。\r\n\r\n若多台电脑同时上网，建议将其中一台切换为「{2}」。",
                    ev.ElapsedSeconds, curName, altName);
                _btnOk.FillColor = WarnAmber;
                _btnOk.HoverColor = WarnAmberHover;
                _btnOk.PressColor = WarnAmberHover;
            }

            _topBar.BackColor = _accentColor;
            _lblSub.ForeColor = _accentColor;
            _btnOk.Invalidate();
            _badge.Invalidate();
        }
    }

    internal sealed class StartGuardConfirmDialog : Form
    {
        private static readonly Color BrandRed = Color.FromArgb(196, 26, 33);
        private static readonly Color BrandRedHover = Color.FromArgb(168, 20, 26);
        private static readonly Color BorderColor = Color.FromArgb(214, 220, 229);

        private readonly float _dpiScale;
        private readonly string _defaultDeviceType;
        public string SelectedDeviceType { get; private set; }

        private int S(int px)
        {
            return (int)Math.Round(px * _dpiScale);
        }

        public StartGuardConfirmDialog(float dpiScale, Icon appIcon, string currentDeviceType)
        {
            _dpiScale = dpiScale > 0 ? dpiScale : 1.0f;
            _defaultDeviceType = DeviceProfile.NormalizeId(currentDeviceType);
            SelectedDeviceType = null;

            bool isPc = string.Equals(_defaultDeviceType, DeviceProfile.PcId, StringComparison.OrdinalIgnoreCase);

            AutoScaleMode = AutoScaleMode.None;
            Text = "确认上线方式";
            Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Regular);
            BackColor = Color.White;
            ForeColor = Color.FromArgb(31, 35, 41);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ClientSize = new Size(S(404), S(172));
            if (appIcon != null) Icon = appIcon;

            Panel topBar = new Panel();
            topBar.Location = new Point(0, 0);
            topBar.Size = new Size(S(404), S(4));
            topBar.BackColor = BrandRed;
            Controls.Add(topBar);

            Label lblTitle = new Label();
            lblTitle.Text = "确认以哪种设备上线并开启守护？";
            lblTitle.Font = new Font("Microsoft YaHei UI", 10.6F, FontStyle.Bold);
            lblTitle.ForeColor = Color.FromArgb(24, 28, 34);
            lblTitle.Location = new Point(S(20), S(20));
            lblTitle.Size = new Size(S(364), S(24));
            Controls.Add(lblTitle);

            Label lblDesc = new Label();
            lblDesc.Text = "开启后会先刷新一次登录（网络短暂断开数秒）。";
            lblDesc.Font = new Font("Microsoft YaHei UI", 9.0F, FontStyle.Regular);
            lblDesc.ForeColor = Color.FromArgb(107, 114, 128);
            lblDesc.Location = new Point(S(20), S(52));
            lblDesc.Size = new Size(S(364), S(42));
            Controls.Add(lblDesc);

            Panel divider = new Panel();
            divider.BackColor = Color.FromArgb(238, 240, 244);
            divider.Location = new Point(0, S(112));
            divider.Size = new Size(S(404), Math.Max(1, S(1)));
            Controls.Add(divider);

            RoundedButton btnCancel = new RoundedButton();
            btnCancel.Text = "取消";
            btnCancel.Location = new Point(S(20), S(124));
            btnCancel.Size = new Size(S(74), S(34));
            btnCancel.CornerRadius = S(7);
            btnCancel.FillColor = Color.FromArgb(245, 246, 248);
            btnCancel.HoverColor = Color.FromArgb(236, 239, 244);
            btnCancel.PressColor = Color.FromArgb(228, 232, 238);
            btnCancel.BorderColor = BorderColor;
            btnCancel.BorderWidth = 1f;
            btnCancel.ForeColor = Color.FromArgb(75, 85, 99);
            btnCancel.Click += delegate
            {
                SelectedDeviceType = null;
                DialogResult = DialogResult.Cancel;
                Close();
            };
            Controls.Add(btnCancel);

            RoundedButton btnPc = CreateChoiceButton("电脑端上线", isPc, S(150), S(124), S(112), S(34));
            btnPc.Click += delegate { ConfirmChoice(DeviceProfile.PcId); };
            Controls.Add(btnPc);

            RoundedButton btnMobile = CreateChoiceButton("手机端上线", !isPc, S(272), S(124), S(112), S(34));
            btnMobile.Click += delegate { ConfirmChoice(DeviceProfile.MobileId); };
            Controls.Add(btnMobile);
        }

        private RoundedButton CreateChoiceButton(string text, bool primary, int x, int y, int w, int h)
        {
            RoundedButton btn = new RoundedButton();
            btn.Text = text;
            btn.Location = new Point(x, y);
            btn.Size = new Size(w, h);
            btn.CornerRadius = S(7);
            if (primary)
            {
                btn.FillColor = BrandRed;
                btn.HoverColor = BrandRedHover;
                btn.PressColor = BrandRedHover;
                btn.ForeColor = Color.White;
                btn.Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Bold);
            }
            else
            {
                btn.FillColor = Color.White;
                btn.HoverColor = Color.FromArgb(247, 248, 250);
                btn.PressColor = Color.FromArgb(238, 240, 244);
                btn.BorderColor = BorderColor;
                btn.BorderWidth = 1f;
                btn.ForeColor = Color.FromArgb(46, 52, 60);
                btn.Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Regular);
            }
            return btn;
        }

        private void ConfirmChoice(string deviceType)
        {
            SelectedDeviceType = DeviceProfile.NormalizeId(deviceType);
            DialogResult = DialogResult.OK;
            Close();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                SelectedDeviceType = null;
                DialogResult = DialogResult.Cancel;
                Close();
                return true;
            }
            if (keyData == Keys.Enter)
            {
                ConfirmChoice(_defaultDeviceType);
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    internal sealed class UpdateAvailableDialog : Form
    {
        private static readonly Color BrandRed = Color.FromArgb(196, 26, 33);
        private static readonly Color BrandRedHover = Color.FromArgb(168, 20, 26);
        private static readonly Color BorderColor = Color.FromArgb(214, 220, 229);

        private readonly float _dpiScale;
        private UpdateCheckResult _info;
        private readonly UpdateChecker _checker;
        private readonly Action<UpdateCheckResult> _onRefresh;
        private readonly Label _title, _subtitle;
        private readonly RoundedButton _copy;
        public bool NeedsRetry { get; private set; }
        private readonly Action _onBeginSelfRestart;
        private readonly TextBox _txtNotes;
        private readonly Label _lblToggleDetail;
        private string _briefNotes;
        private string _detailNotes;
        private readonly Panel _progressPanel;
        private readonly Label _lblProgress;
        private readonly Panel _progressTrack;
        private readonly Panel _divider;
        private readonly RoundedButton _btnLater;
        private readonly RoundedButton _btnPage;
        private readonly RoundedButton _btnAction;

        private bool _showingDetail = false;
        private bool _progressVisible = false;
        private int _progressPercent = 0;
        private volatile bool _isUpdating = false;
        private CancellationTokenSource _stop;
        private bool _closeRequested;
        private bool _restarting = false;

        private int S(int px)
        {
            return (int)Math.Round(px * _dpiScale);
        }

        public UpdateAvailableDialog(float dpiScale, Icon appIcon, UpdateCheckResult info, UpdateChecker checker,
            Action<UpdateCheckResult> onRefresh, Action onBeginSelfRestart)
        {
            _dpiScale = dpiScale > 0 ? dpiScale : 1.0f;
            _checker = checker;
            _onRefresh = onRefresh;
            _onBeginSelfRestart = onBeginSelfRestart;

            AutoScaleMode = AutoScaleMode.None;
            Text = "软件更新";
            Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Regular);
            BackColor = Color.White;
            ForeColor = Color.FromArgb(31, 35, 41);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ClientSize = new Size(S(440), S(254));
            if (appIcon != null) Icon = appIcon;

            Panel topBar = new Panel();
            topBar.Location = new Point(0, 0);
            topBar.Size = new Size(S(440), S(4));
            topBar.BackColor = BrandRed;
            Controls.Add(topBar);

            _title = new Label();
            _title.Font = new Font("Microsoft YaHei UI", 11F, FontStyle.Bold);
            _title.ForeColor = Color.FromArgb(24, 28, 34);
            _title.Location = new Point(S(20), S(18));
            _title.Size = new Size(S(400), S(24));
            Controls.Add(_title);

            _subtitle = new Label();
            _subtitle.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Regular);
            _subtitle.ForeColor = Color.FromArgb(107, 114, 128);
            _subtitle.Location = new Point(S(20), S(44));
            _subtitle.Size = new Size(S(290), S(20));
            Controls.Add(_subtitle);

            _lblToggleDetail = new Label();
            _lblToggleDetail.Text = "详细说明 ▸";
            _lblToggleDetail.Font = new Font("Microsoft YaHei UI", 8.4F, FontStyle.Regular);
            _lblToggleDetail.ForeColor = Color.FromArgb(120, 128, 140);
            _lblToggleDetail.Location = new Point(S(328), S(44));
            _lblToggleDetail.Size = new Size(S(92), S(20));
            _lblToggleDetail.TextAlign = ContentAlignment.MiddleRight;
            _lblToggleDetail.Cursor = Cursors.Hand;
            _lblToggleDetail.MouseEnter += delegate { _lblToggleDetail.ForeColor = BrandRed; };
            _lblToggleDetail.MouseLeave += delegate { _lblToggleDetail.ForeColor = Color.FromArgb(120, 128, 140); };
            _lblToggleDetail.Click += delegate
            {
                _showingDetail = !_showingDetail;
                ApplyNotesText(_showingDetail ? _detailNotes : _briefNotes, _showingDetail);
                _lblToggleDetail.Text = _showingDetail ? "返回简要 ▾" : "详细说明 ▸";
            };
            Controls.Add(_lblToggleDetail);

            RoundedPanel noteBox = new RoundedPanel();
            noteBox.Location = new Point(S(20), S(70));
            noteBox.Size = new Size(S(400), S(116));
            noteBox.CornerRadius = S(7);
            noteBox.FillColor = Color.FromArgb(248, 249, 251);
            noteBox.BorderColor = Color.FromArgb(232, 235, 240);
            noteBox.BorderWidth = 1f;
            Controls.Add(noteBox);

            _txtNotes = new TextBox();
            _txtNotes.Multiline = true;
            _txtNotes.ReadOnly = true;
            _txtNotes.BorderStyle = BorderStyle.None;
            _txtNotes.BackColor = noteBox.FillColor;
            _txtNotes.ForeColor = Color.FromArgb(55, 65, 81);
            _txtNotes.Font = new Font("Microsoft YaHei UI", 8.8F);
            _txtNotes.Location = new Point(S(12), S(10));
            _txtNotes.Size = new Size(S(376), S(96));
            noteBox.Controls.Add(_txtNotes);

            _progressPanel = new Panel();
            _progressPanel.Location = new Point(S(20), S(194));
            _progressPanel.Size = new Size(S(400), S(32));
            _progressPanel.BackColor = Color.White;
            _progressPanel.Visible = false;
            Controls.Add(_progressPanel);

            _lblProgress = new Label();
            _lblProgress.Text = "";
            _lblProgress.Font = new Font("Microsoft YaHei UI", 8.4F, FontStyle.Regular);
            _lblProgress.ForeColor = Color.FromArgb(75, 85, 99);
            _lblProgress.Location = new Point(0, 0);
            _lblProgress.Size = new Size(S(400), S(18));
            _lblProgress.AutoEllipsis = true;
            _progressPanel.Controls.Add(_lblProgress);

            _progressTrack = new Panel();
            _progressTrack.Location = new Point(0, S(21));
            _progressTrack.Size = new Size(S(400), S(8));
            _progressTrack.BackColor = Color.White;
            _progressTrack.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                RectangleF fullRect = new RectangleF(0.5f, 0.5f, Math.Max(1f, _progressTrack.Width - 1.5f), Math.Max(1f, _progressTrack.Height - 1.5f));
                float r = Math.Max(2f, fullRect.Height / 2f);
                using (GraphicsPath bgPath = UiDraw.CreateRoundedRect(fullRect, r))
                using (SolidBrush bgBr = new SolidBrush(Color.FromArgb(236, 239, 244)))
                {
                    e.Graphics.FillPath(bgBr, bgPath);
                }
                if (_progressPercent > 0)
                {
                    float fillW = Math.Max(fullRect.Height, (float)(fullRect.Width * (_progressPercent / 100.0)));
                    if (fillW > fullRect.Width) fillW = fullRect.Width;
                    RectangleF fillRect = new RectangleF(fullRect.X, fullRect.Y, fillW, fullRect.Height);
                    using (GraphicsPath fgPath = UiDraw.CreateRoundedRect(fillRect, r))
                    using (SolidBrush fgBr = new SolidBrush(BrandRed))
                    {
                        e.Graphics.FillPath(fgBr, fgPath);
                    }
                }
            };
            _progressPanel.Controls.Add(_progressTrack);

            _divider = new Panel();
            _divider.BackColor = Color.FromArgb(238, 240, 244);
            _divider.Location = new Point(0, S(198));
            _divider.Size = new Size(S(440), Math.Max(1, S(1)));
            Controls.Add(_divider);

            _btnLater = new RoundedButton();
            _btnLater.Text = "稍后再说";
            _btnLater.Location = new Point(S(20), S(210));
            _btnLater.Size = new Size(S(88), S(32));
            _btnLater.CornerRadius = S(7);
            _btnLater.FillColor = Color.FromArgb(245, 246, 248);
            _btnLater.HoverColor = Color.FromArgb(236, 239, 244);
            _btnLater.PressColor = Color.FromArgb(228, 232, 238);
            _btnLater.BorderColor = BorderColor;
            _btnLater.BorderWidth = 1f;
            _btnLater.ForeColor = Color.FromArgb(75, 85, 99);
            _btnLater.Click += delegate
            {
                if (_isUpdating)
                {
                    _stop.Cancel();
                    SetProgressState(_progressPercent, "正在取消更新...", Color.FromArgb(107, 114, 128));
                    return;
                }
                Close();
            };
            Controls.Add(_btnLater);

            _copy = new RoundedButton();
            _copy.Text = "复制诊断";
            _copy.Location = new Point(S(118), S(210));
            _copy.Size = new Size(S(86), S(32));
            _copy.CornerRadius = S(7);
            _copy.FillColor = Color.White;
            _copy.HoverColor = _btnLater.HoverColor;
            _copy.PressColor = _btnLater.PressColor;
            _copy.BorderColor = BorderColor;
            _copy.BorderWidth = 1f;
            _copy.ForeColor = _btnLater.ForeColor;
            _copy.Visible = false;
            _copy.Click += delegate
            {
                try { Clipboard.SetText(_info.Trace.Report()); _copy.Text = "已复制"; }
                catch { _copy.Text = "复制失败"; }
            };
            Controls.Add(_copy);

            _btnPage = new RoundedButton();
            _btnPage.Text = "查看发布页";
            _btnPage.Location = new Point(S(214), S(210));
            _btnPage.Size = new Size(S(98), S(32));
            _btnPage.CornerRadius = S(7);
            _btnPage.FillColor = Color.White;
            _btnPage.HoverColor = Color.FromArgb(247, 248, 250);
            _btnPage.PressColor = Color.FromArgb(238, 240, 244);
            _btnPage.BorderColor = BorderColor;
            _btnPage.BorderWidth = 1f;
            _btnPage.ForeColor = Color.FromArgb(46, 52, 60);
            _btnPage.Click += delegate
            {
                OpenSafeUrl(_info.HasUpdate ? _info.Release.Page : AppMeta.ReleasesPageUrl);
                if (!_isUpdating) Close();
            };
            Controls.Add(_btnPage);

            _btnAction = new RoundedButton();
            _btnAction.Location = new Point(S(322), S(210));
            _btnAction.Size = new Size(S(98), S(32));
            _btnAction.CornerRadius = S(7);
            _btnAction.FillColor = BrandRed;
            _btnAction.HoverColor = BrandRedHover;
            _btnAction.PressColor = BrandRedHover;
            _btnAction.ForeColor = Color.White;
            _btnAction.Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Bold);
            _btnAction.Click += delegate { StartInAppUpdate(); };
            Controls.Add(_btnAction);
            DisplayResult(info);

            Shown += delegate
            {
                _txtNotes.SelectionLength = 0;
                ActiveControl = _btnAction;
            };
        }

        private void ApplyNotesText(string text, bool forceScrollBar)
        {
            if (_txtNotes == null) return;
            string safe = text ?? "";
            int lineCount = safe.Split('\n').Length;
            _txtNotes.ScrollBars = (forceScrollBar || lineCount > 5) ? ScrollBars.Vertical : ScrollBars.None;
            _txtNotes.Text = safe;
            _txtNotes.SelectionStart = 0;
            _txtNotes.SelectionLength = 0;
        }

        private void EnsureProgressPanelVisible()
        {
            if (_progressVisible) return;
            _progressVisible = true;
            _progressPanel.Visible = true;
            int shift = S(36);
            _divider.Top += shift;
            _btnLater.Top += shift;
            _btnPage.Top += shift;
            _copy.Top += shift;
            _btnAction.Top += shift;
            ClientSize = new Size(ClientSize.Width, ClientSize.Height + shift);
        }

        private void SetProgressState(int percent, string message, Color textColor)
        {
            EnsureProgressPanelVisible();
            _progressPercent = Math.Max(0, Math.Min(100, percent));
            _lblProgress.Text = message ?? "";
            _lblProgress.ForeColor = textColor;
            _progressTrack.Invalidate();
        }

        private void DisplayResult(UpdateCheckResult result)
        {
            _info = result;
            _showingDetail = false;
            _title.Text = result.HasUpdate ? "发现新版本 v" + result.LatestVersion : "检查更新";
            _subtitle.Text = "当前 v" + AppMeta.CurrentVersion +
                (result.HasUpdate ? "  →  目标 v" + result.LatestVersion : "");
            if (result.HasUpdate)
                ParseReleaseNotes(result.Release.Notes, out _briefNotes, out _detailNotes);
            else _briefNotes = _detailNotes = result.Message;
            _lblToggleDetail.Text = "详细说明 ▸";
            _lblToggleDetail.Visible = _briefNotes != _detailNotes;
            ApplyNotesText(_briefNotes, false);
            NeedsRetry = !result.HasUpdate;
            _copy.Visible = NeedsRetry;
            _copy.Text = "复制诊断";
            _btnAction.Text = NeedsRetry ? "重试更新" : "一键更新";
        }

        private void Fail(string message)
        {
            NeedsRetry = true;
            _copy.Visible = true;
            _copy.Text = "复制诊断";
            _btnAction.Text = "重试更新";
            SetProgressState(0, message, BrandRed);
        }

        public bool CancelBeforeExit()
        {
            if (!_isUpdating || _restarting) return false;
            _closeRequested = true;
            _stop.Cancel();
            return true;
        }

        private async void StartInAppUpdate()
        {
            if (_isUpdating || _restarting || _closeRequested) return;
            _isUpdating = true;
            _stop = new CancellationTokenSource();
            var token = _stop.Token;
            _btnAction.Enabled = _btnPage.Enabled = _copy.Visible = false;
            _btnAction.Text = "更新中...";
            _btnLater.Text = "取消更新";
            var gray = Color.FromArgb(75, 85, 99);
            string path = null;
            try
            {
                if (NeedsRetry)
                {
                    SetProgressState(0, "正在重新检查版本…", gray);
                    var previous = _info;
                    var fresh = await Task.Run(() => _checker.Check(true, token));
                    token.ThrowIfCancellationRequested();
                    if (IsDisposed) return;
                    _onRefresh(fresh);
                    DisplayResult(fresh);
                    if (!fresh.HasUpdate)
                    {
                        Fail(fresh.Message);
                        return;
                    }
                    if (!previous.HasUpdate || previous.LatestVersion != fresh.LatestVersion)
                    {
                        SetProgressState(0, "已刷新版本和更新说明，请确认后再更新。", gray);
                        return;
                    }
                }

                SetProgressState(1, "正在准备下载…", gray);
                string current = Application.ExecutablePath;
                IProgress<Tuple<int, string>> progress = new Progress<Tuple<int, string>>(p =>
                {
                    if (!IsDisposed && !token.IsCancellationRequested && _isUpdating && _stop.Token == token)
                        SetProgressState(p.Item1, p.Item2, gray);
                });
                var download = await Task.Run(() => UpdateDownloader.DownloadAndVerify(_checker, _info,
                    current, (n, msg) => progress.Report(Tuple.Create(n, msg)), token, _checker.Request));
                if (download.Success) path = download.FilePath;
                token.ThrowIfCancellationRequested();
                if (IsDisposed) return;
                if (!download.Success)
                {
                    Fail(download.ErrorMessage);
                    return;
                }

                SetProgressState(98, "校验通过，正在准备重启…", gray);
                string id = Guid.NewGuid().ToString("N");
                string error = await Task.Run(() => SelfUpdate.PrepareReplacement(download, id, token, _info));
                token.ThrowIfCancellationRequested();
                if (IsDisposed) return;
                if (error != null)
                {
                    Fail(error);
                    return;
                }
                if (!SelfUpdate.Commit(id))
                {
                    _info.Trace.Add("发送替换确认", _info.Release.Version, "失败");
                    Fail("替换确认失败，已保留原版本。");
                    return;
                }

                _restarting = true;
                Close();
                _onBeginSelfRestart();
            }
            catch (OperationCanceledException)
            {
                if (!IsDisposed) Fail("已取消更新。");
            }
            catch (Exception)
            {
                if (!IsDisposed) Fail("更新失败，请重试或查看发布页。");
            }
            finally
            {
                _isUpdating = false;
                _stop.Dispose();
                if (!_restarting)
                {
                    bool cleaned = UpdateDownloader.Delete(path);
                    if (!IsDisposed)
                    {
                        if (!cleaned) Fail("临时文件未能清理，请检查文件占用。");
                        _btnAction.Enabled = _btnPage.Enabled = true;
                        _btnLater.Text = "稍后再说";
                        if (_closeRequested) Close();
                    }
                }
            }
        }

        public static void ParseReleaseNotes(string raw, out string brief, out string detail)
        {
            const string fallback = "• 包含功能改进与问题修复。";
            if (string.IsNullOrEmpty(raw))
            {
                brief = fallback;
                detail = fallback;
                return;
            }

            // 1. 去掉 GitHub Actions 自动附加的文件校验页脚（--- + ### 文件校验...）
            string normalized = raw.Replace("\r\n", "\n").Trim();
            Match footerMatch = Regex.Match(normalized, @"(?m)^\s*---\s*\n+\s*#{1,4}\s*文件校验[\s\S]*$");
            if (footerMatch.Success)
            {
                normalized = normalized.Substring(0, footerMatch.Index).Trim();
            }
            else
            {
                Match footerOnly = Regex.Match(normalized, @"(?m)^\s*#{1,4}\s*文件校验[\s\S]*$");
                if (footerOnly.Success)
                {
                    normalized = normalized.Substring(0, footerOnly.Index).Trim();
                }
            }

            if (string.IsNullOrEmpty(normalized))
            {
                brief = fallback;
                detail = fallback;
                return;
            }

            string[] lines = normalized.Split('\n');
            List<string> explicitBrief = new List<string>();
            List<string> explicitDetail = new List<string>();
            bool inBriefSection = false;
            bool foundBriefSection = false;

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                Match hdr = Regex.Match(line, @"^#{1,4}\s*(.+)$");
                if (hdr.Success)
                {
                    string h = hdr.Groups[1].Value.Trim();
                    if (h == "更新摘要" || h == "简要更新" || h == "摘要" || h == "更新简介")
                    {
                        inBriefSection = true;
                        foundBriefSection = true;
                        continue;
                    }
                    inBriefSection = false;
                    explicitDetail.Add("【" + h + "】");
                    continue;
                }

                if (string.IsNullOrEmpty(line))
                {
                    if (!inBriefSection && explicitDetail.Count > 0 && explicitDetail[explicitDetail.Count - 1] != "")
                    {
                        explicitDetail.Add("");
                    }
                    continue;
                }

                string clean = CleanMarkdownInline(line);
                if (Regex.IsMatch(clean, @"^[-*•]\s+"))
                {
                    clean = "• " + Regex.Replace(clean, @"^[-*•]\s+", "").Trim();
                }

                if (inBriefSection)
                {
                    explicitBrief.Add(clean);
                }
                else
                {
                    explicitDetail.Add(clean);
                }
            }

            string detailStr = string.Join("\r\n", explicitDetail.ToArray()).Trim();
            string briefStr;

            if (foundBriefSection && explicitBrief.Count > 0)
            {
                briefStr = string.Join("\r\n", explicitBrief.ToArray()).Trim();
                if (string.IsNullOrEmpty(detailStr)) detailStr = briefStr;
            }
            else
            {
                // 旧版或未写「更新摘要」的 Release：自动提炼每条更新的短标题作为简洁版
                List<string> autoBrief = new List<string>();
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (!Regex.IsMatch(line, @"^[-*•]\s+")) continue;
                    string item = CleanMarkdownInline(Regex.Replace(line, @"^[-*•]\s+", "").Trim());
                    if (string.IsNullOrEmpty(item)) continue;

                    int colon = item.IndexOf('：');
                    if (colon < 0) colon = item.IndexOf(':');
                    if (colon > 1 && colon <= 26)
                    {
                        item = item.Substring(0, colon).Trim();
                    }
                    else
                    {
                        int stop = item.IndexOf('。');
                        if (stop > 4 && stop <= 32)
                        {
                            item = item.Substring(0, stop).Trim();
                        }
                        else if (item.Length > 30)
                        {
                            item = item.Substring(0, 29).Trim() + "…";
                        }
                    }
                    autoBrief.Add("• " + item);
                }

                briefStr = autoBrief.Count > 0
                    ? string.Join("\r\n", autoBrief.ToArray()).Trim()
                    : (string.IsNullOrEmpty(detailStr) ? fallback : detailStr);
                if (string.IsNullOrEmpty(detailStr)) detailStr = briefStr;
            }

            brief = string.IsNullOrEmpty(briefStr) ? fallback : briefStr;
            detail = string.IsNullOrEmpty(detailStr) ? brief : detailStr;
        }

        private static string CleanMarkdownInline(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("**", "").Replace("`", "").Trim();
        }

        private static void OpenSafeUrl(string url)
        {
            if (url != AppMeta.ReleasesPageUrl && !url.StartsWith(AppMeta.ReleasesPageUrl + "/tag/v", StringComparison.Ordinal))
                return;
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (CancelBeforeExit()) e.Cancel = e.CloseReason == CloseReason.UserClosing;
            base.OnFormClosing(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                if (_isUpdating)
                {
                    _stop.Cancel();
                    SetProgressState(_progressPercent, "正在取消更新...", Color.FromArgb(107, 114, 128));
                }
                else
                {
                    Close();
                }
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    internal sealed class ReconnectNoticeForm : Form
    {
        private static readonly Color OkGreen = Color.FromArgb(24, 148, 76);
        private static readonly Color OkGreenHover = Color.FromArgb(18, 124, 62);
        private static readonly Color BorderColor = Color.FromArgb(214, 220, 229);

        private readonly float _dpiScale;
        private readonly Action _onOpenMain;
        private readonly Action<bool> _onQuietChanged;
        private readonly Label _lblSub;
        private readonly Label _lblTimeVal;
        private readonly Label _lblNextVal;
        private readonly CheckBox _chkNoPopup;

        private Icon _iconGreen;
        private Icon _iconDim;
        private IntPtr _hIconGreen = IntPtr.Zero;
        private IntPtr _hIconDim = IntPtr.Zero;
        private NotifyIcon _flashTrayIcon;
        private System.Windows.Forms.Timer _blinkTimer;
        private bool _blinkPhase = false;
        private bool _silentShowMode = false;
        private bool _suppressQuietEvent = false;
        private string _lastTimeShort = "";

        private int S(int px)
        {
            return (int)Math.Round(px * _dpiScale);
        }

        protected override bool ShowWithoutActivation
        {
            get { return _silentShowMode; }
        }

        public ReconnectNoticeForm(float dpiScale, Action onOpenMain)
            : this(dpiScale, onOpenMain, null, true)
        {
        }

        public ReconnectNoticeForm(float dpiScale, Action onOpenMain, Action<bool> onQuietChanged, bool initialShowPopup)
        {
            _dpiScale = dpiScale > 0 ? dpiScale : 1.0f;
            _onOpenMain = onOpenMain;
            _onQuietChanged = onQuietChanged;

            CreateBadgeIcons();

            AutoScaleMode = AutoScaleMode.None;
            Text = "校园网重连成功";
            Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Regular);
            BackColor = Color.White;
            ForeColor = Color.FromArgb(31, 35, 41);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = true;
            ClientSize = new Size(S(436), S(226));
            if (_iconGreen != null) Icon = _iconGreen;

            Panel topBar = new Panel();
            topBar.Location = new Point(0, 0);
            topBar.Size = new Size(S(436), S(4));
            topBar.BackColor = OkGreen;
            Controls.Add(topBar);

            Panel badge = new Panel();
            badge.Location = new Point(S(20), S(18));
            badge.Size = new Size(S(36), S(36));
            badge.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.Clear(Color.White);
                using (SolidBrush br = new SolidBrush(OkGreen))
                {
                    e.Graphics.FillEllipse(br, 1, 1, badge.Width - 3, badge.Height - 3);
                }
                using (Pen pen = new Pen(Color.White, Math.Max(2f, 2.2f * _dpiScale)))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    float w = badge.Width;
                    float h = badge.Height;
                    e.Graphics.DrawLines(pen, new PointF[]
                    {
                        new PointF(w * 0.28f, h * 0.52f),
                        new PointF(w * 0.44f, h * 0.67f),
                        new PointF(w * 0.73f, h * 0.34f)
                    });
                }
            };
            Controls.Add(badge);

            Label lblTitle = new Label();
            lblTitle.Text = "校园网已重新连接";
            lblTitle.Font = new Font("Microsoft YaHei UI", 10.8F, FontStyle.Bold);
            lblTitle.ForeColor = Color.FromArgb(24, 28, 34);
            lblTitle.Location = new Point(S(68), S(16));
            lblTitle.Size = new Size(S(348), S(24));
            Controls.Add(lblTitle);

            _lblSub = new Label();
            _lblSub.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Bold);
            _lblSub.ForeColor = OkGreen;
            _lblSub.Location = new Point(S(68), S(40));
            _lblSub.Size = new Size(S(348), S(20));
            Controls.Add(_lblSub);

            RoundedPanel infoCard = new RoundedPanel();
            infoCard.Location = new Point(S(20), S(70));
            infoCard.Size = new Size(S(396), S(86));
            infoCard.CornerRadius = S(8);
            infoCard.FillColor = Color.FromArgb(246, 250, 248);
            infoCard.BorderColor = Color.FromArgb(220, 236, 226);
            infoCard.BorderWidth = 1f;
            Controls.Add(infoCard);

            Label lblTimeKey = new Label();
            lblTimeKey.Text = "重连时间";
            lblTimeKey.ForeColor = Color.FromArgb(107, 114, 128);
            lblTimeKey.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Regular);
            lblTimeKey.Location = new Point(S(14), S(13));
            lblTimeKey.Size = new Size(S(68), S(22));
            lblTimeKey.BackColor = infoCard.FillColor;
            infoCard.Controls.Add(lblTimeKey);

            _lblTimeVal = new Label();
            _lblTimeVal.ForeColor = Color.FromArgb(31, 35, 41);
            _lblTimeVal.Font = new Font("Microsoft YaHei UI", 9.0F, FontStyle.Bold);
            _lblTimeVal.Location = new Point(S(84), S(13));
            _lblTimeVal.Size = new Size(S(298), S(22));
            _lblTimeVal.BackColor = infoCard.FillColor;
            infoCard.Controls.Add(_lblTimeVal);

            Label lblNextKey = new Label();
            lblNextKey.Text = "预计下次";
            lblNextKey.ForeColor = Color.FromArgb(107, 114, 128);
            lblNextKey.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Regular);
            lblNextKey.Location = new Point(S(14), S(44));
            lblNextKey.Size = new Size(S(68), S(32));
            lblNextKey.BackColor = infoCard.FillColor;
            infoCard.Controls.Add(lblNextKey);

            _lblNextVal = new Label();
            _lblNextVal.ForeColor = Color.FromArgb(55, 65, 81);
            _lblNextVal.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Regular);
            _lblNextVal.Location = new Point(S(84), S(44));
            _lblNextVal.Size = new Size(S(298), S(34));
            _lblNextVal.BackColor = infoCard.FillColor;
            infoCard.Controls.Add(_lblNextVal);

            Panel divider = new Panel();
            divider.BackColor = Color.FromArgb(238, 240, 244);
            divider.Location = new Point(0, S(168));
            divider.Size = new Size(S(436), Math.Max(1, S(1)));
            Controls.Add(divider);

            _chkNoPopup = new CheckBox();
            _chkNoPopup.Text = "不再弹出此框";
            _chkNoPopup.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular);
            _chkNoPopup.ForeColor = Color.FromArgb(107, 114, 128);
            _chkNoPopup.AutoSize = true;
            _chkNoPopup.Location = new Point(S(20), S(186));
            _chkNoPopup.Checked = !initialShowPopup;
            _chkNoPopup.CheckedChanged += delegate
            {
                if (_suppressQuietEvent) return;
                if (_onQuietChanged != null) _onQuietChanged(_chkNoPopup.Checked);
            };
            Controls.Add(_chkNoPopup);

            RoundedButton btnOpen = new RoundedButton();
            btnOpen.Text = "打开主界面";
            btnOpen.Location = new Point(S(210), S(180));
            btnOpen.Size = new Size(S(102), S(32));
            btnOpen.CornerRadius = S(7);
            btnOpen.FillColor = Color.FromArgb(245, 246, 248);
            btnOpen.HoverColor = Color.FromArgb(236, 239, 244);
            btnOpen.PressColor = Color.FromArgb(228, 232, 238);
            btnOpen.BorderColor = BorderColor;
            btnOpen.BorderWidth = 1f;
            btnOpen.ForeColor = Color.FromArgb(46, 52, 60);
            btnOpen.Click += delegate
            {
                StopFlashingArtifacts();
                if (_onOpenMain != null) _onOpenMain();
                Hide();
            };
            Controls.Add(btnOpen);

            RoundedButton btnOk = new RoundedButton();
            btnOk.Text = "我知道了";
            btnOk.Location = new Point(S(322), S(180));
            btnOk.Size = new Size(S(94), S(32));
            btnOk.CornerRadius = S(7);
            btnOk.FillColor = OkGreen;
            btnOk.HoverColor = OkGreenHover;
            btnOk.PressColor = OkGreenHover;
            btnOk.ForeColor = Color.White;
            btnOk.Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Bold);
            btnOk.Click += delegate
            {
                StopFlashingArtifacts();
                Hide();
            };
            Controls.Add(btnOk);

            _blinkTimer = new System.Windows.Forms.Timer();
            _blinkTimer.Interval = 550;
            _blinkTimer.Tick += delegate
            {
                if (_flashTrayIcon == null || !_flashTrayIcon.Visible) return;
                _blinkPhase = !_blinkPhase;
                _flashTrayIcon.Icon = _blinkPhase ? _iconGreen : _iconDim;
            };
        }

        private void CreateBadgeIcons()
        {
            _iconGreen = BuildCircleCheckIcon(OkGreen, Color.White, out _hIconGreen);
            _iconDim = BuildCircleCheckIcon(Color.FromArgb(168, 224, 190), Color.White, out _hIconDim);
        }

        private static Icon BuildCircleCheckIcon(Color bg, Color fg, out IntPtr rawHicon)
        {
            rawHicon = IntPtr.Zero;
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (SolidBrush br = new SolidBrush(bg))
                {
                    g.FillEllipse(br, 2, 2, 28, 28);
                }
                using (Pen pen = new Pen(fg, 3.2f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    g.DrawLines(pen, new PointF[]
                    {
                        new PointF(9f, 16.5f),
                        new PointF(14f, 21.5f),
                        new PointF(23.5f, 11f)
                    });
                }
                rawHicon = bmp.GetHicon();
                return Icon.FromHandle(rawHicon);
            }
        }

        public void SyncPopupSetting(bool showPopup)
        {
            if (_chkNoPopup == null || _chkNoPopup.IsDisposed) return;
            _suppressQuietEvent = true;
            try
            {
                _chkNoPopup.Checked = !showPopup;
            }
            finally
            {
                _suppressQuietEvent = false;
            }
        }

        public void UpdateContent(DateTime reconnectLocal, string nextReconnectText, string scene, DeviceProfile profile)
        {
            string modeLabel = profile != null ? profile.ShortName : DeviceProfile.Pc.ShortName;
            _lastTimeShort = reconnectLocal.ToString("HH:mm:ss");
            Text = string.Format("校园网已重连 ({0})", _lastTimeShort);
            _lblSub.Text = string.Format("{0} · {1}", scene, modeLabel);
            _lblTimeVal.Text = reconnectLocal.ToString("yyyy-MM-dd HH:mm:ss");
            _lblNextVal.Text = nextReconnectText ?? "";
        }

        public void ShowNormalPopup()
        {
            StopFlashingArtifacts();
            _silentShowMode = false;
            TopMost = true;
            WindowState = FormWindowState.Normal;
            if (!Visible)
            {
                Show();
            }
            CenterToScreen();
            BringToFront();
            Activate();
        }

        public void ShowFlashingInTaskbarOnly()
        {
            _silentShowMode = true;
            TopMost = false;
            if (!IsHandleCreated) CreateHandle();
            WindowState = FormWindowState.Minimized;
            FullscreenHelper.ShowMinimizedNoActivate(Handle);
            FullscreenHelper.FlashTaskbar(Handle, true);
            StartExtraTrayBlink();
        }

        private void StartExtraTrayBlink()
        {
            try
            {
                if (_flashTrayIcon == null)
                {
                    _flashTrayIcon = new NotifyIcon();
                    _flashTrayIcon.Icon = _iconGreen;
                    _flashTrayIcon.Click += delegate { ShowNormalPopup(); };
                    _flashTrayIcon.DoubleClick += delegate { ShowNormalPopup(); };
                }
                string tip = string.Format("校园网已重连 ({0})，点击查看", _lastTimeShort);
                if (tip.Length > 63) tip = tip.Substring(0, 63);
                _flashTrayIcon.Text = tip;
                _flashTrayIcon.Visible = true;
                _blinkPhase = true;
                _blinkTimer.Start();
            }
            catch { }
        }

        public void StopFlashingArtifacts()
        {
            if (IsHandleCreated)
            {
                FullscreenHelper.FlashTaskbar(Handle, false);
            }
            if (_blinkTimer != null) _blinkTimer.Stop();
            if (_flashTrayIcon != null)
            {
                _flashTrayIcon.Visible = false;
                _flashTrayIcon.Dispose();
                _flashTrayIcon = null;
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_silentShowMode && WindowState == FormWindowState.Normal && Visible)
            {
                _silentShowMode = false;
                TopMost = true;
                StopFlashingArtifacts();
                CenterToScreen();
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                StopFlashingArtifacts();
                Hide();
                return;
            }
            StopFlashingArtifacts();
            base.OnFormClosing(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                StopFlashingArtifacts();
                Hide();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                StopFlashingArtifacts();
                if (_blinkTimer != null) _blinkTimer.Dispose();
                if (_iconGreen != null) _iconGreen.Dispose();
                if (_iconDim != null) _iconDim.Dispose();
            }
            if (_hIconGreen != IntPtr.Zero)
            {
                FullscreenHelper.DestroyIcon(_hIconGreen);
                _hIconGreen = IntPtr.Zero;
            }
            if (_hIconDim != IntPtr.Zero)
            {
                FullscreenHelper.DestroyIcon(_hIconDim);
                _hIconDim = IntPtr.Zero;
            }
            base.Dispose(disposing);
        }
    }

    internal sealed class ConfirmDialog : Form
    {
        private static readonly Color BrandRed = Color.FromArgb(196, 26, 33);
        private static readonly Color BrandRedHover = Color.FromArgb(168, 20, 26);
        private static readonly Color BorderColor = Color.FromArgb(214, 220, 229);

        private readonly float _dpiScale;

        private int S(int px)
        {
            return (int)Math.Round(px * _dpiScale);
        }

        public ConfirmDialog(float dpiScale, Icon appIcon, string windowTitle, string heading, string detail, string confirmText)
        {
            _dpiScale = dpiScale > 0 ? dpiScale : 1.0f;

            AutoScaleMode = AutoScaleMode.None;
            Text = windowTitle ?? "确认";
            Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Regular);
            BackColor = Color.White;
            ForeColor = Color.FromArgb(31, 35, 41);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ControlBox = true;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ClientSize = new Size(S(404), S(172));
            if (appIcon != null) Icon = appIcon;

            Panel topBar = new Panel();
            topBar.Location = new Point(0, 0);
            topBar.Size = new Size(S(404), S(4));
            topBar.BackColor = BrandRed;
            Controls.Add(topBar);

            Label lblTitle = new Label();
            lblTitle.Text = heading ?? "";
            lblTitle.Font = new Font("Microsoft YaHei UI", 10.4F, FontStyle.Bold);
            lblTitle.ForeColor = Color.FromArgb(24, 28, 34);
            lblTitle.Location = new Point(S(20), S(20));
            lblTitle.Size = new Size(S(364), S(24));
            lblTitle.AutoEllipsis = true;
            Controls.Add(lblTitle);

            Label lblDesc = new Label();
            lblDesc.Text = detail ?? "";
            lblDesc.Font = new Font("Microsoft YaHei UI", 9.0F, FontStyle.Regular);
            lblDesc.ForeColor = Color.FromArgb(107, 114, 128);
            lblDesc.Location = new Point(S(20), S(50));
            lblDesc.Size = new Size(S(364), S(48));
            Controls.Add(lblDesc);

            Panel divider = new Panel();
            divider.BackColor = Color.FromArgb(238, 240, 244);
            divider.Location = new Point(0, S(112));
            divider.Size = new Size(S(404), Math.Max(1, S(1)));
            Controls.Add(divider);

            RoundedButton btnCancel = new RoundedButton();
            btnCancel.Text = "取消";
            btnCancel.Location = new Point(S(196), S(124));
            btnCancel.Size = new Size(S(88), S(34));
            btnCancel.CornerRadius = S(7);
            btnCancel.FillColor = Color.FromArgb(245, 246, 248);
            btnCancel.HoverColor = Color.FromArgb(236, 239, 244);
            btnCancel.PressColor = Color.FromArgb(228, 232, 238);
            btnCancel.BorderColor = BorderColor;
            btnCancel.BorderWidth = 1f;
            btnCancel.ForeColor = Color.FromArgb(75, 85, 99);
            btnCancel.Click += delegate
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };
            Controls.Add(btnCancel);

            RoundedButton btnOk = new RoundedButton();
            btnOk.Text = string.IsNullOrEmpty(confirmText) ? "确认" : confirmText;
            btnOk.Location = new Point(S(294), S(124));
            btnOk.Size = new Size(S(90), S(34));
            btnOk.CornerRadius = S(7);
            btnOk.FillColor = BrandRed;
            btnOk.HoverColor = BrandRedHover;
            btnOk.PressColor = BrandRedHover;
            btnOk.ForeColor = Color.White;
            btnOk.Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Bold);
            btnOk.Click += delegate
            {
                DialogResult = DialogResult.OK;
                Close();
            };
            Controls.Add(btnOk);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return true;
            }
            if (keyData == Keys.Enter)
            {
                DialogResult = DialogResult.OK;
                Close();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }
}

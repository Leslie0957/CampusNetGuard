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
        private readonly float _dpiScale;
        private readonly Action _onOpenMain;
        private readonly Panel _badge;
        private readonly Label _lblTitle;
        private readonly Label _lblSub;
        private readonly Label _lblBody;
        private readonly RoundedButton _btnOk;
        private Color _accentColor = UiTheme.WarnAmber;
        private Color _badgeBg = UiTheme.WarnAmberSoft;

        private int S(int px)
        {
            return (int)Math.Round(px * _dpiScale);
        }

        public ConflictAlertForm(float dpiScale, Icon appIcon, Action onOpenMain)
        {
            _dpiScale = dpiScale > 0 ? dpiScale : 1.0f;
            _onOpenMain = onOpenMain;

            AutoScaleMode = AutoScaleMode.None;
            Font = UiTheme.CreateFont(UiTheme.SizeBody, false);
            BackColor = Color.White;
            ForeColor = UiTheme.InkPrimary;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ShowInTaskbar = true;
            ClientSize = new Size(S(426), S(220));
            UiTheme.ApplyWhiteTitleBar(this);
            if (appIcon != null) Icon = appIcon;

            _badge = new Panel();
            _badge.Location = new Point(S(20), S(18));
            _badge.Size = new Size(S(36), S(36));
            _badge.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                e.Graphics.Clear(Color.White);
                using (SolidBrush br = new SolidBrush(_badgeBg))
                {
                    e.Graphics.FillEllipse(br, 1, 1, _badge.Width - 3, _badge.Height - 3);
                }
                float pad = _badge.Width * 0.22f;
                UiIcons.Draw(e.Graphics, UiIconKind.AlertCircle,
                    new RectangleF(pad, pad, _badge.Width - pad * 2f, _badge.Height - pad * 2f),
                    _accentColor, Math.Max(1.5f, 1.6f * _dpiScale));
            };
            Controls.Add(_badge);

            _lblTitle = new Label();
            _lblTitle.Font = UiTheme.CreateFont(UiTheme.SizeTitle, true);
            _lblTitle.ForeColor = UiTheme.InkPrimary;
            _lblTitle.Location = new Point(S(66), S(14));
            _lblTitle.Size = new Size(S(340), S(26));
            Controls.Add(_lblTitle);

            _lblSub = new Label();
            _lblSub.Font = UiTheme.CreateFont(UiTheme.SizeCaption, true);
            _lblSub.ForeColor = UiTheme.WarnAmber;
            _lblSub.Location = new Point(S(66), S(41));
            _lblSub.Size = new Size(S(340), S(20));
            Controls.Add(_lblSub);

            _lblBody = new Label();
            _lblBody.Font = UiTheme.CreateFont(UiTheme.SizeBody, false);
            _lblBody.ForeColor = UiTheme.InkSecondary;
            _lblBody.Location = new Point(S(20), S(74));
            _lblBody.Size = new Size(S(386), S(82));
            Controls.Add(_lblBody);

            Panel divider = new Panel();
            divider.BackColor = UiTheme.Divider;
            divider.Location = new Point(0, S(164));
            divider.Size = new Size(S(426), Math.Max(1, S(1)));
            Controls.Add(divider);

            RoundedButton btnOpen = new RoundedButton();
            btnOpen.Text = "打开主界面";
            btnOpen.Font = UiTheme.CreateFont(UiTheme.SizeBody, false);
            btnOpen.Location = new Point(S(200), S(176));
            btnOpen.Size = new Size(S(102), S(32));
            btnOpen.CornerRadius = S(7);
            UiTheme.StyleSecondary(btnOpen);
            btnOpen.Click += delegate
            {
                if (_onOpenMain != null) _onOpenMain();
                Close();
            };
            Controls.Add(btnOpen);

            _btnOk = new RoundedButton();
            _btnOk.Text = "我知道了";
            _btnOk.Location = new Point(S(312), S(176));
            _btnOk.Size = new Size(S(94), S(32));
            _btnOk.CornerRadius = S(7);
            _btnOk.Font = UiTheme.CreateFont(UiTheme.SizeBody, true);
            UiTheme.StylePrimary(_btnOk, UiTheme.WarnAmber, UiTheme.WarnAmberHover);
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
                _accentColor = UiTheme.BrandRed;
                _badgeBg = UiTheme.BrandRedSoft;
                Text = "防冲突熔断 - 已停止自动登录";
                _lblTitle.Text = "疑似设备冲突，已停止自动登录";
                _lblSub.Text = string.Format("连续被挤下线 {0} / {1} 次，已触发熔断", ev.Count, ev.MaxCount);
                _lblBody.Text = string.Format(
                    "登录后约 {0} 秒再次被挤下线（当前：{1}），已自动暂停守护。\r\n\r\n建议将其中一台切换为「{2}」后，再重新开启守护。",
                    ev.ElapsedSeconds, curName, altName);
                UiTheme.StylePrimary(_btnOk, UiTheme.BrandRed, UiTheme.BrandRedHover);
            }
            else
            {
                _accentColor = UiTheme.WarnAmber;
                _badgeBg = UiTheme.WarnAmberSoft;
                Text = string.Format("疑似设备冲突（第 {0}/{1} 次）", ev.Count, ev.MaxCount);
                _lblTitle.Text = string.Format("疑似设备冲突（第 {0} / {1} 次）", ev.Count, ev.MaxCount);
                _lblSub.Text = string.Format("还剩 {0} 次将熔断并停止自动登录", ev.Remaining);
                _lblBody.Text = string.Format(
                    "刚登录约 {0} 秒即被挤下线（当前：{1}），本次仍将尝试重登。\r\n\r\n若多台电脑同时上网，建议将其中一台切换为「{2}」。",
                    ev.ElapsedSeconds, curName, altName);
                UiTheme.StylePrimary(_btnOk, UiTheme.WarnAmber, UiTheme.WarnAmberHover);
            }

            _lblSub.ForeColor = _accentColor;
            _btnOk.Invalidate();
            _badge.Invalidate();
        }
    }

    internal sealed class StartGuardConfirmDialog : Form
    {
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
            Font = UiTheme.CreateFont(UiTheme.SizeBody, false);
            BackColor = Color.White;
            ForeColor = UiTheme.InkPrimary;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ClientSize = new Size(S(412), S(168));
            UiTheme.ApplyWhiteTitleBar(this);
            if (appIcon != null) Icon = appIcon;

            Label lblTitle = new Label();
            lblTitle.Text = "确认以哪种设备上线并开启守护？";
            lblTitle.Font = UiTheme.CreateFont(UiTheme.SizeTitle, true);
            lblTitle.ForeColor = UiTheme.InkPrimary;
            lblTitle.Location = new Point(S(20), S(18));
            lblTitle.Size = new Size(S(372), S(26));
            Controls.Add(lblTitle);

            Label lblDesc = new Label();
            lblDesc.Text = "开启后会先刷新一次登录（网络短暂断开数秒）。";
            lblDesc.Font = UiTheme.CreateFont(UiTheme.SizeBody, false);
            lblDesc.ForeColor = UiTheme.InkSecondary;
            lblDesc.Location = new Point(S(20), S(50));
            lblDesc.Size = new Size(S(372), S(40));
            Controls.Add(lblDesc);

            Panel divider = new Panel();
            divider.BackColor = UiTheme.Divider;
            divider.Location = new Point(0, S(106));
            divider.Size = new Size(S(412), Math.Max(1, S(1)));
            Controls.Add(divider);

            RoundedButton btnCancel = new RoundedButton();
            btnCancel.Text = "取消";
            btnCancel.Font = UiTheme.CreateFont(UiTheme.SizeBody, false);
            btnCancel.Location = new Point(S(20), S(120));
            btnCancel.Size = new Size(S(66), S(34));
            btnCancel.CornerRadius = S(7);
            UiTheme.StyleGhost(btnCancel);
            btnCancel.Click += delegate
            {
                SelectedDeviceType = null;
                DialogResult = DialogResult.Cancel;
                Close();
            };
            Controls.Add(btnCancel);

            RoundedButton btnPc = CreateChoiceButton("电脑端上线", UiIconKind.Monitor, isPc, S(150), S(120), S(116), S(34));
            btnPc.Click += delegate { ConfirmChoice(DeviceProfile.PcId); };
            Controls.Add(btnPc);

            RoundedButton btnMobile = CreateChoiceButton("手机端上线", UiIconKind.Phone, !isPc, S(276), S(120), S(116), S(34));
            btnMobile.Click += delegate { ConfirmChoice(DeviceProfile.MobileId); };
            Controls.Add(btnMobile);
        }

        private RoundedButton CreateChoiceButton(string text, UiIconKind icon, bool primary, int x, int y, int w, int h)
        {
            RoundedButton btn = new RoundedButton();
            btn.Text = text;
            btn.Icon = icon;
            btn.IconSize = S(13);
            btn.Location = new Point(x, y);
            btn.Size = new Size(w, h);
            btn.CornerRadius = S(7);
            btn.Font = UiTheme.CreateFont(UiTheme.SizeBody, primary);
            if (primary)
            {
                UiTheme.StylePrimary(btn, UiTheme.BrandRed, UiTheme.BrandRedHover);
            }
            else
            {
                UiTheme.StyleSecondary(btn);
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
        private readonly float _dpiScale;
        private UpdateCheckResult _info;
        private readonly UpdateChecker _checker;
        private readonly Action<UpdateCheckResult> _onRefresh;
        private readonly Label _title, _subtitle;
        private readonly RoundedButton _copy;
        public bool NeedsRetry { get; private set; }
        private readonly Action _onBeginSelfRestart;
        private readonly TextBox _txtNotes;
        private readonly RoundedButton _btnToggleDetail;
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
            Font = UiTheme.CreateFont(UiTheme.SizeBody, false);
            BackColor = Color.White;
            ForeColor = UiTheme.InkPrimary;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ClientSize = new Size(S(444), S(254));
            UiTheme.ApplyWhiteTitleBar(this);
            if (appIcon != null) Icon = appIcon;

            _title = new Label();
            _title.Font = UiTheme.CreateFont(UiTheme.SizeTitle, true);
            _title.ForeColor = UiTheme.InkPrimary;
            _title.Location = new Point(S(20), S(16));
            _title.Size = new Size(S(404), S(26));
            Controls.Add(_title);

            _subtitle = new Label();
            _subtitle.Font = UiTheme.CreateFont(UiTheme.SizeCaption, false);
            _subtitle.ForeColor = UiTheme.InkMuted;
            _subtitle.Location = new Point(S(20), S(44));
            _subtitle.Size = new Size(S(290), S(22));
            _subtitle.TextAlign = ContentAlignment.MiddleLeft;
            Controls.Add(_subtitle);

            _btnToggleDetail = new RoundedButton();
            _btnToggleDetail.Text = "详细说明";
            _btnToggleDetail.Font = UiTheme.CreateFont(UiTheme.SizeCaption, false);
            _btnToggleDetail.Location = new Point(S(338), S(42));
            _btnToggleDetail.Size = new Size(S(86), S(24));
            _btnToggleDetail.CornerRadius = S(6);
            UiTheme.StyleGhost(_btnToggleDetail);
            _btnToggleDetail.Icon = UiIconKind.ChevronRight;
            _btnToggleDetail.IconAfterText = true;
            _btnToggleDetail.IconSize = S(13);
            _btnToggleDetail.Click += delegate
            {
                _showingDetail = !_showingDetail;
                ApplyNotesText(_showingDetail ? _detailNotes : _briefNotes);
                _btnToggleDetail.Text = _showingDetail ? "返回简要" : "详细说明";
                _btnToggleDetail.Icon = _showingDetail ? UiIconKind.ChevronDown : UiIconKind.ChevronRight;
                _btnToggleDetail.Invalidate();
            };
            Controls.Add(_btnToggleDetail);

            RoundedPanel noteBox = new RoundedPanel();
            noteBox.Location = new Point(S(20), S(72));
            noteBox.Size = new Size(S(404), S(116));
            noteBox.CornerRadius = S(8);
            noteBox.FillColor = UiTheme.SurfaceRaised;
            noteBox.BorderColor = Color.Transparent;
            noteBox.BorderWidth = 0f;
            Controls.Add(noteBox);

            // Always reserve vertical scrollbar space so toggling brief/detail never shifts text width.
            _txtNotes = new TextBox();
            _txtNotes.Multiline = true;
            _txtNotes.ReadOnly = true;
            _txtNotes.ScrollBars = ScrollBars.Vertical;
            _txtNotes.BorderStyle = BorderStyle.None;
            _txtNotes.BackColor = noteBox.FillColor;
            _txtNotes.ForeColor = UiTheme.InkSecondary;
            _txtNotes.Font = UiTheme.CreateFont(UiTheme.SizeCaption, false);
            _txtNotes.Location = new Point(S(12), S(10));
            _txtNotes.Size = new Size(S(382), S(96));
            noteBox.Controls.Add(_txtNotes);

            _progressPanel = new Panel();
            _progressPanel.Location = new Point(S(20), S(196));
            _progressPanel.Size = new Size(S(404), S(32));
            _progressPanel.BackColor = Color.White;
            _progressPanel.Visible = false;
            Controls.Add(_progressPanel);

            _lblProgress = new Label();
            _lblProgress.Text = "";
            _lblProgress.Font = UiTheme.CreateFont(UiTheme.SizeCaption, false);
            _lblProgress.ForeColor = UiTheme.InkSecondary;
            _lblProgress.Location = new Point(0, 0);
            _lblProgress.Size = new Size(S(404), S(18));
            _lblProgress.AutoEllipsis = true;
            _progressPanel.Controls.Add(_lblProgress);

            _progressTrack = new Panel();
            _progressTrack.Location = new Point(0, S(21));
            _progressTrack.Size = new Size(S(404), S(7));
            _progressTrack.BackColor = Color.White;
            _progressTrack.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                RectangleF fullRect = new RectangleF(0.5f, 0.5f, Math.Max(1f, _progressTrack.Width - 1.5f), Math.Max(1f, _progressTrack.Height - 1.5f));
                float r = Math.Max(2f, fullRect.Height / 2f);
                using (GraphicsPath bgPath = UiDraw.CreateRoundedRect(fullRect, r))
                using (SolidBrush bgBr = new SolidBrush(UiTheme.SurfaceTrack))
                {
                    e.Graphics.FillPath(bgBr, bgPath);
                }
                if (_progressPercent > 0)
                {
                    float fillW = Math.Max(fullRect.Height, (float)(fullRect.Width * (_progressPercent / 100.0)));
                    if (fillW > fullRect.Width) fillW = fullRect.Width;
                    RectangleF fillRect = new RectangleF(fullRect.X, fullRect.Y, fillW, fullRect.Height);
                    using (GraphicsPath fgPath = UiDraw.CreateRoundedRect(fillRect, r))
                    using (SolidBrush fgBr = new SolidBrush(UiTheme.BrandRed))
                    {
                        e.Graphics.FillPath(fgBr, fgPath);
                    }
                }
            };
            _progressPanel.Controls.Add(_progressTrack);

            _divider = new Panel();
            _divider.BackColor = UiTheme.Divider;
            _divider.Location = new Point(0, S(198));
            _divider.Size = new Size(S(444), Math.Max(1, S(1)));
            Controls.Add(_divider);

            _btnLater = new RoundedButton();
            _btnLater.Text = "稍后再说";
            _btnLater.Font = UiTheme.CreateFont(UiTheme.SizeBody, false);
            _btnLater.Location = new Point(S(20), S(210));
            _btnLater.Size = new Size(S(84), S(32));
            _btnLater.CornerRadius = S(7);
            UiTheme.StyleGhost(_btnLater);
            _btnLater.Click += delegate
            {
                if (_isUpdating)
                {
                    _stop.Cancel();
                    SetProgressState(_progressPercent, "正在取消更新...", UiTheme.InkMuted);
                    return;
                }
                Close();
            };
            Controls.Add(_btnLater);

            _copy = new RoundedButton();
            _copy.Text = "复制诊断";
            _copy.Font = UiTheme.CreateFont(UiTheme.SizeBody, false);
            _copy.Location = new Point(S(112), S(210));
            _copy.Size = new Size(S(92), S(32));
            _copy.CornerRadius = S(7);
            UiTheme.StyleSecondary(_copy);
            _copy.Icon = UiIconKind.Copy;
            _copy.IconSize = S(13);
            _copy.Visible = false;
            _copy.Click += delegate
            {
                try { Clipboard.SetText(_info.Trace.Report()); _copy.Text = "已复制"; }
                catch { _copy.Text = "复制失败"; }
            };
            Controls.Add(_copy);

            _btnPage = new RoundedButton();
            _btnPage.Text = "查看发布页";
            _btnPage.Font = UiTheme.CreateFont(UiTheme.SizeBody, false);
            _btnPage.Location = new Point(S(214), S(210));
            _btnPage.Size = new Size(S(98), S(32));
            _btnPage.CornerRadius = S(7);
            UiTheme.StyleSecondary(_btnPage);
            _btnPage.Click += delegate
            {
                OpenSafeUrl(_info.HasUpdate ? _info.Release.Page : AppMeta.ReleasesPageUrl);
                if (!_isUpdating) Close();
            };
            Controls.Add(_btnPage);

            _btnAction = new RoundedButton();
            _btnAction.Location = new Point(S(322), S(210));
            _btnAction.Size = new Size(S(102), S(32));
            _btnAction.CornerRadius = S(7);
            _btnAction.Font = UiTheme.CreateFont(UiTheme.SizeBody, true);
            UiTheme.StylePrimary(_btnAction, UiTheme.BrandRed, UiTheme.BrandRedHover);
            _btnAction.Click += delegate { StartInAppUpdate(); };
            Controls.Add(_btnAction);
            DisplayResult(info);

            Shown += delegate
            {
                _txtNotes.SelectionLength = 0;
                ActiveControl = _btnAction;
            };
        }

        private void ApplyNotesText(string text)
        {
            if (_txtNotes == null) return;
            _txtNotes.Text = text ?? "";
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
                (result.HasUpdate ? "  ->  目标 v" + result.LatestVersion : "");
            if (result.HasUpdate)
                ParseReleaseNotes(result.Release.Notes, out _briefNotes, out _detailNotes);
            else _briefNotes = _detailNotes = result.Message;
            _btnToggleDetail.Text = "详细说明";
            _btnToggleDetail.Icon = UiIconKind.ChevronRight;
            _btnToggleDetail.Visible = _briefNotes != _detailNotes;
            _btnToggleDetail.Invalidate();
            ApplyNotesText(_briefNotes);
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
            SetProgressState(0, message, UiTheme.BrandRed);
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
            var gray = UiTheme.InkSecondary;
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
                    SetProgressState(_progressPercent, "正在取消更新...", UiTheme.InkMuted);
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
        private readonly float _dpiScale;
        private readonly Action _onOpenMain;
        private readonly Action<bool> _onQuietChanged;
        private readonly Label _lblSub;
        private readonly Label _lblTimeVal;
        private readonly Label _lblNextVal;
        private readonly ToggleSwitch _chkNoPopup;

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
            Font = UiTheme.CreateFont(UiTheme.SizeBody, false);
            BackColor = Color.White;
            ForeColor = UiTheme.InkPrimary;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = true;
            ClientSize = new Size(S(436), S(222));
            UiTheme.ApplyWhiteTitleBar(this);
            if (_iconGreen != null) Icon = _iconGreen;

            Panel badge = new Panel();
            badge.Location = new Point(S(20), S(16));
            badge.Size = new Size(S(36), S(36));
            badge.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                e.Graphics.Clear(Color.White);
                using (SolidBrush br = new SolidBrush(UiTheme.OkGreenSoft))
                {
                    e.Graphics.FillEllipse(br, 1, 1, badge.Width - 3, badge.Height - 3);
                }
                float pad = badge.Width * 0.22f;
                UiIcons.Draw(e.Graphics, UiIconKind.CheckCircle,
                    new RectangleF(pad, pad, badge.Width - pad * 2f, badge.Height - pad * 2f),
                    UiTheme.OkGreen, Math.Max(1.5f, 1.6f * _dpiScale));
            };
            Controls.Add(badge);

            Label lblTitle = new Label();
            lblTitle.Text = "校园网已重新连接";
            lblTitle.Font = UiTheme.CreateFont(UiTheme.SizeTitle, true);
            lblTitle.ForeColor = UiTheme.InkPrimary;
            lblTitle.Location = new Point(S(66), S(14));
            lblTitle.Size = new Size(S(350), S(24));
            Controls.Add(lblTitle);

            _lblSub = new Label();
            _lblSub.Font = UiTheme.CreateFont(UiTheme.SizeCaption, true);
            _lblSub.ForeColor = UiTheme.OkGreen;
            _lblSub.Location = new Point(S(66), S(39));
            _lblSub.Size = new Size(S(350), S(20));
            Controls.Add(_lblSub);

            RoundedPanel infoCard = new RoundedPanel();
            infoCard.Location = new Point(S(20), S(68));
            infoCard.Size = new Size(S(396), S(86));
            infoCard.CornerRadius = S(8);
            infoCard.FillColor = UiTheme.SurfaceRaised;
            infoCard.BorderColor = Color.Transparent;
            infoCard.BorderWidth = 0f;
            Controls.Add(infoCard);

            Label lblTimeKey = new Label();
            lblTimeKey.Text = "重连时间";
            lblTimeKey.ForeColor = UiTheme.InkMuted;
            lblTimeKey.Font = UiTheme.CreateFont(UiTheme.SizeCaption, false);
            lblTimeKey.Location = new Point(S(14), S(13));
            lblTimeKey.Size = new Size(S(66), S(22));
            lblTimeKey.BackColor = infoCard.FillColor;
            infoCard.Controls.Add(lblTimeKey);

            _lblTimeVal = new Label();
            _lblTimeVal.ForeColor = UiTheme.InkPrimary;
            _lblTimeVal.Font = UiTheme.CreateFont(UiTheme.SizeBody, true);
            _lblTimeVal.Location = new Point(S(82), S(12));
            _lblTimeVal.Size = new Size(S(300), S(22));
            _lblTimeVal.BackColor = infoCard.FillColor;
            infoCard.Controls.Add(_lblTimeVal);

            Label lblNextKey = new Label();
            lblNextKey.Text = "预计下次";
            lblNextKey.ForeColor = UiTheme.InkMuted;
            lblNextKey.Font = UiTheme.CreateFont(UiTheme.SizeCaption, false);
            lblNextKey.Location = new Point(S(14), S(43));
            lblNextKey.Size = new Size(S(66), S(32));
            lblNextKey.BackColor = infoCard.FillColor;
            infoCard.Controls.Add(lblNextKey);

            _lblNextVal = new Label();
            _lblNextVal.ForeColor = UiTheme.InkSecondary;
            _lblNextVal.Font = UiTheme.CreateFont(UiTheme.SizeCaption, false);
            _lblNextVal.Location = new Point(S(82), S(43));
            _lblNextVal.Size = new Size(S(300), S(34));
            _lblNextVal.BackColor = infoCard.FillColor;
            infoCard.Controls.Add(_lblNextVal);

            Panel divider = new Panel();
            divider.BackColor = UiTheme.Divider;
            divider.Location = new Point(0, S(166));
            divider.Size = new Size(S(436), Math.Max(1, S(1)));
            Controls.Add(divider);

            // Unified ToggleSwitch control instead of native CheckBox.
            _chkNoPopup = new ToggleSwitch();
            _chkNoPopup.AccessibleName = "不再弹出此框";
            _chkNoPopup.AccessibleRole = AccessibleRole.CheckButton;
            _chkNoPopup.Location = new Point(S(20), S(184));
            _chkNoPopup.Size = new Size(S(34), S(19));
            _chkNoPopup.Checked = !initialShowPopup;
            _chkNoPopup.CheckedChanged += delegate
            {
                if (_suppressQuietEvent) return;
                if (_onQuietChanged != null) _onQuietChanged(_chkNoPopup.Checked);
            };
            Controls.Add(_chkNoPopup);

            Label lblNoPopup = new Label();
            lblNoPopup.Text = "不再弹出此框";
            lblNoPopup.Font = UiTheme.CreateFont(UiTheme.SizeCaption, false);
            lblNoPopup.ForeColor = UiTheme.InkSecondary;
            lblNoPopup.Location = new Point(S(60), S(182));
            lblNoPopup.Size = new Size(S(110), S(23));
            lblNoPopup.TextAlign = ContentAlignment.MiddleLeft;
            lblNoPopup.Cursor = Cursors.Hand;
            lblNoPopup.Click += delegate { _chkNoPopup.Checked = !_chkNoPopup.Checked; };
            Controls.Add(lblNoPopup);

            RoundedButton btnOpen = new RoundedButton();
            btnOpen.Text = "打开主界面";
            btnOpen.Font = UiTheme.CreateFont(UiTheme.SizeBody, false);
            btnOpen.Location = new Point(S(210), S(178));
            btnOpen.Size = new Size(S(102), S(32));
            btnOpen.CornerRadius = S(7);
            UiTheme.StyleSecondary(btnOpen);
            btnOpen.Click += delegate
            {
                StopFlashingArtifacts();
                if (_onOpenMain != null) _onOpenMain();
                Hide();
            };
            Controls.Add(btnOpen);

            RoundedButton btnOk = new RoundedButton();
            btnOk.Text = "我知道了";
            btnOk.Location = new Point(S(322), S(178));
            btnOk.Size = new Size(S(94), S(32));
            btnOk.CornerRadius = S(7);
            btnOk.Font = UiTheme.CreateFont(UiTheme.SizeBody, true);
            UiTheme.StylePrimary(btnOk, UiTheme.CalmDark, UiTheme.CalmDarkHover);
            btnOk.PressColor = UiTheme.CalmDarkPress;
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
            _iconGreen = BuildCircleCheckIcon(UiTheme.OkGreenDot, Color.White, out _hIconGreen);
            _iconDim = BuildCircleCheckIcon(UiTheme.OkGreenBarMuted, Color.White, out _hIconDim);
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
            Font = UiTheme.CreateFont(UiTheme.SizeBody, false);
            BackColor = Color.White;
            ForeColor = UiTheme.InkPrimary;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ControlBox = true;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ClientSize = new Size(S(404), S(168));
            UiTheme.ApplyWhiteTitleBar(this);
            if (appIcon != null) Icon = appIcon;

            Label lblTitle = new Label();
            lblTitle.Text = heading ?? "";
            lblTitle.Font = UiTheme.CreateFont(UiTheme.SizeTitle, true);
            lblTitle.ForeColor = UiTheme.InkPrimary;
            lblTitle.Location = new Point(S(20), S(18));
            lblTitle.Size = new Size(S(364), S(26));
            lblTitle.AutoEllipsis = true;
            Controls.Add(lblTitle);

            Label lblDesc = new Label();
            lblDesc.Text = detail ?? "";
            lblDesc.Font = UiTheme.CreateFont(UiTheme.SizeBody, false);
            lblDesc.ForeColor = UiTheme.InkSecondary;
            lblDesc.Location = new Point(S(20), S(48));
            lblDesc.Size = new Size(S(364), S(46));
            Controls.Add(lblDesc);

            Panel divider = new Panel();
            divider.BackColor = UiTheme.Divider;
            divider.Location = new Point(0, S(106));
            divider.Size = new Size(S(404), Math.Max(1, S(1)));
            Controls.Add(divider);

            RoundedButton btnCancel = new RoundedButton();
            btnCancel.Text = "取消";
            btnCancel.Font = UiTheme.CreateFont(UiTheme.SizeBody, false);
            btnCancel.Location = new Point(S(208), S(120));
            btnCancel.Size = new Size(S(76), S(34));
            btnCancel.CornerRadius = S(7);
            UiTheme.StyleGhost(btnCancel);
            btnCancel.Click += delegate
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };
            Controls.Add(btnCancel);

            RoundedButton btnOk = new RoundedButton();
            btnOk.Text = string.IsNullOrEmpty(confirmText) ? "确认" : confirmText;
            btnOk.Location = new Point(S(294), S(120));
            btnOk.Size = new Size(S(90), S(34));
            btnOk.CornerRadius = S(7);
            btnOk.Font = UiTheme.CreateFont(UiTheme.SizeBody, true);
            UiTheme.StylePrimary(btnOk, UiTheme.BrandRed, UiTheme.BrandRedHover);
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

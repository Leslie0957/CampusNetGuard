using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CampusNetGuard
{
    internal sealed class NetworkDiagnosticDialog : Form
    {
        private readonly float _scale;
        private readonly string _host;
        private readonly int _port;
        private readonly Panel _statusIcon;
        private readonly Label _title, _hint, _note;
        private readonly Label[] _results = new Label[DiagnosticReport.Names.Length];
        private readonly RoundedButton _copy, _retry;
        private readonly Panel _body;
        private CancellationTokenSource _active;
        private DiagnosticReport _report;
        private UiIconKind _iconKind = UiIconKind.Activity;
        private Color _iconColor = UiTheme.InkSecondary;

        private int S(int value) { return (int)Math.Round(value * _scale); }

        public NetworkDiagnosticDialog(float scale, Icon icon, string host, int port)
        {
            _scale = scale;
            _host = host;
            _port = port;
            AutoScaleMode = AutoScaleMode.None;
            Text = "校园网网络诊断";
            if (icon != null) Icon = icon;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Color.White;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ShowInTaskbar = MinimizeBox = MaximizeBox = false;
            KeyPreview = true;
            ClientSize = new Size(S(448), S(432));
            UiTheme.ApplyWhiteTitleBar(this);

            _body = new Panel { BackColor = Color.White, Size = ClientSize };
            Controls.Add(_body);

            _statusIcon = new Panel { BackColor = Color.White };
            _statusIcon.SetBounds(S(22), S(21), S(22), S(22));
            _statusIcon.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                float pad = Math.Max(1f, 2f * _scale);
                RectangleF box = new RectangleF(pad, pad, _statusIcon.Width - pad * 2f, _statusIcon.Height - pad * 2f);
                UiIcons.Draw(e.Graphics, _iconKind, box, _iconColor, Math.Max(1.4f, 1.5f * _scale));
            };
            _body.Controls.Add(_statusIcon);

            _title = AddText(_body, "正在检测网络…", 48, 18, 376, 28, UiTheme.SizeTitle, UiTheme.InkPrimary, true);
            _hint = AddText(_body, "只查询网络和认证状态，不会提交账号密码。", 22, 50, 404, 38, UiTheme.SizeCaption, UiTheme.InkSecondary);
            _hint.TextAlign = ContentAlignment.TopLeft;

            var card = new RoundedPanel
            {
                CornerRadius = S(10),
                FillColor = UiTheme.SurfaceRaised,
                BorderColor = Color.Transparent,
                BorderWidth = 0f
            };
            card.SetBounds(S(22), S(96), S(404), S(202));
            _body.Controls.Add(card);

            for (int i = 0; i < _results.Length; i++)
            {
                int y = 5 + i * 38;
                AddText(card, DiagnosticReport.Names[i], 14, y, 146, 38, UiTheme.SizeBody, UiTheme.InkSecondary);
                _results[i] = AddText(card, "待检测", 164, y, 224, 38, UiTheme.SizeBody, UiTheme.InkMuted, true);
                _results[i].TextAlign = ContentAlignment.MiddleRight;
                if (i == 0) continue;
                var line = new Panel { BackColor = Color.FromArgb(234, 237, 242) };
                line.SetBounds(S(14), S(y), S(376), Math.Max(1, S(1)));
                card.Controls.Add(line);
            }

            _note = AddText(_body, "", 22, 308, 404, 36, UiTheme.SizeCaption, UiTheme.InkMuted);

            var divider = new Panel { BackColor = UiTheme.Divider };
            divider.SetBounds(0, S(358), S(448), Math.Max(1, S(1)));
            _body.Controls.Add(divider);

            _retry = ButtonAt("重新检测", 22, 102, UiIconKind.Refresh, false, false);
            RoundedButton close = ButtonAt("关闭", 214, 64, UiIconKind.None, false, true);
            _copy = ButtonAt("复制脱敏报告", 286, 140, UiIconKind.Copy, true, false);

            _copy.Enabled = _retry.Enabled = false;
            close.Click += delegate { Close(); };
            _retry.Click += delegate { StartCheck(); };
            _copy.Click += delegate { CopyReport(); };
        }

        private Label AddText(Control parent, string text, int x, int y, int w, int h, float size, Color color, bool bold = false)
        {
            var label = new Label
            {
                Text = text,
                ForeColor = color,
                BackColor = parent is RoundedPanel ? ((RoundedPanel)parent).FillColor : Color.White,
                Font = UiTheme.CreateFont(size, bold),
                TextAlign = ContentAlignment.MiddleLeft
            };
            label.SetBounds(S(x), S(y), S(w), S(h));
            parent.Controls.Add(label);
            return label;
        }

        private RoundedButton ButtonAt(string text, int x, int width, UiIconKind icon, bool primary, bool ghost)
        {
            var button = new RoundedButton
            {
                Text = text,
                AccessibleName = text,
                AccessibleRole = AccessibleRole.PushButton,
                Font = UiTheme.CreateFont(UiTheme.SizeBody, primary),
                CornerRadius = S(7),
                Icon = icon,
                IconSize = S(13)
            };
            if (primary)
            {
                UiTheme.StylePrimary(button, UiTheme.CalmDark, UiTheme.CalmDarkHover);
                button.PressColor = UiTheme.CalmDarkPress;
            }
            else if (ghost)
            {
                UiTheme.StyleGhost(button);
            }
            else
            {
                UiTheme.StyleSecondary(button);
            }
            button.SetBounds(S(x), S(374), S(width), S(36));
            _body.Controls.Add(button);
            return button;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            StartCheck();
        }

        private async void StartCheck()
        {
            if (_active != null || IsDisposed) return;
            var source = new CancellationTokenSource();
            _active = source;
            var token = source.Token;
            _report = null;
            _iconKind = UiIconKind.Activity;
            _iconColor = UiTheme.InkSecondary;
            _statusIcon.Invalidate();
            _title.ForeColor = UiTheme.InkPrimary;
            _title.Text = "正在检测网络…";
            _hint.Text = "只查询网络和认证状态，不会提交账号密码。";
            _note.Text = "关闭窗口可取消检测。";
            _note.ForeColor = UiTheme.InkMuted;
            _copy.Enabled = _retry.Enabled = false;
            foreach (Label result in _results)
            {
                result.ForeColor = UiTheme.InkMuted;
                result.Text = "检测中…";
            }
            try
            {
                var report = await Task.Run(() => NetworkDiagnostics.Run(_host, _port, token), token);
                if (!token.IsCancellationRequested && !IsDisposed) Present(report);
            }
            catch (OperationCanceledException) { }
            finally
            {
                _active = null;
                source.Dispose();
                if (!IsDisposed) _retry.Enabled = true;
            }
        }

        private void Present(DiagnosticReport report)
        {
            _report = report;
            bool ok = report.Marks[4] == CheckMark.Passed;
            _iconKind = ok ? UiIconKind.CheckCircle : UiIconKind.AlertCircle;
            _iconColor = ok ? UiTheme.OkGreen : UiTheme.WarnAmber;
            _statusIcon.Invalidate();
            _title.Text = report.Summary;
            _title.ForeColor = ok ? UiTheme.OkGreen : UiTheme.InkPrimary;
            _hint.Text = report.Advice;
            for (int i = 0; i < _results.Length; i++)
            {
                CheckMark mark = report.Marks[i];
                _results[i].Text = report.Results[i];
                _results[i].ForeColor = mark == CheckMark.Passed ? UiTheme.OkGreen
                    : mark == CheckMark.Attention ? UiTheme.WarnAmber
                    : UiTheme.InkMuted;
            }
            _note.Text = report.CheckedAt.ToString("HH:mm:ss") + " 检测完成 · 报告不含账号、密码、IP 或 MAC 地址。";
            _copy.Enabled = true;
        }

        private void CopyReport()
        {
            if (_report == null) return;
            try
            {
                Clipboard.SetText(_report.ToShareText());
                _note.ForeColor = UiTheme.OkGreen;
                _note.Text = "脱敏报告已复制，可粘贴给维护者排查。";
            }
            catch (ExternalException)
            {
                _note.ForeColor = UiTheme.WarnAmber;
                _note.Text = "剪贴板暂不可用，请稍后重新复制。";
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData != Keys.Escape) return base.ProcessCmdKey(ref msg, keyData);
            Close();
            return true;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_active != null) _active.Cancel();
            base.OnFormClosed(e);
        }
    }
}

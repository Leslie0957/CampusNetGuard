using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CampusNetGuard
{
    internal sealed class NetworkDiagnosticDialog : Form
    {
        private static readonly Color Ink = Color.FromArgb(29, 39, 56);
        private static readonly Color Muted = Color.FromArgb(91, 105, 124);
        private static readonly Color Good = Color.FromArgb(12, 125, 84);
        private static readonly Color Warning = Color.FromArgb(168, 88, 16);
        private static readonly Color Brand = Color.FromArgb(188, 29, 40);
        private readonly float _scale;
        private readonly string _host;
        private readonly int _port;
        private readonly Label _title, _hint, _note;
        private readonly Label[] _results = new Label[DiagnosticReport.Names.Length];
        private readonly RoundedButton _copy, _retry;
        private readonly Panel _body;
        private CancellationTokenSource _active;
        private DiagnosticReport _report;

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
            ClientSize = new Size(S(450), S(446));
            _body = new Panel { BackColor = Color.White, Size = ClientSize };
            Controls.Add(_body);
            _title = AddText(_body, "正在检测网络…", 24, 16, 400, 34, 14, Ink, true);
            _hint = AddText(_body, "只查询网络和认证状态，不会提交账号密码。", 25, 52, 400, 46, 9, Muted);
            _hint.TextAlign = ContentAlignment.TopLeft;

            var card = new RoundedPanel { CornerRadius = S(12), FillColor = Color.White };
            card.SetBounds(S(24), S(102), S(402), S(212));
            _body.Controls.Add(card);
            for (int i = 0; i < _results.Length; i++)
            {
                int y = 6 + i * 40;
                AddText(card, DiagnosticReport.Names[i], 16, y, 151, 40, 9.4F, Ink);
                _results[i] = AddText(card, "待检测", 170, y, 214, 40, 9.2F, Muted, true);
                _results[i].TextAlign = ContentAlignment.MiddleRight;
                if (i == 0) continue;
                var line = new Panel { BackColor = Color.FromArgb(237, 240, 244) };
                line.SetBounds(S(16), S(y), S(368), Math.Max(1, S(1)));
                card.Controls.Add(line);
            }

            _note = AddText(_body, "", 24, 324, 402, 46, 8.6F, Muted);
            _retry = ButtonAt("重新检测", 24, 100, false);
            _copy = ButtonAt("复制脱敏报告", 204, 132, true);
            RoundedButton close = ButtonAt("关闭", 346, 80, false);
            _copy.Enabled = _retry.Enabled = false;
            close.Click += delegate { Close(); };
            _retry.Click += delegate { StartCheck(); };
            _copy.Click += delegate { CopyReport(); };
        }

        private Label AddText(Control parent, string text, int x, int y, int w, int h, float size, Color color, bool bold = false)
        {
            var label = new Label
            {
                Text = text, ForeColor = color, BackColor = Color.White,
                Font = new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
                TextAlign = ContentAlignment.MiddleLeft
            };
            label.SetBounds(S(x), S(y), S(w), S(h));
            parent.Controls.Add(label);
            return label;
        }

        private RoundedButton ButtonAt(string text, int x, int width, bool primary)
        {
            var button = new RoundedButton
            {
                Text = text, AccessibleName = text, AccessibleRole = AccessibleRole.PushButton,
                Font = new Font("Microsoft YaHei UI", 9.1F),
                ForeColor = primary ? Color.White : Ink,
                FillColor = primary ? Brand : Color.FromArgb(244, 246, 249),
                HoverColor = primary ? Color.FromArgb(166, 22, 32) : Color.FromArgb(234, 238, 244),
                PressColor = primary ? Color.FromArgb(145, 15, 26) : Color.FromArgb(223, 229, 236),
                CornerRadius = S(8)
            };
            button.SetBounds(S(x), S(384), S(width), S(38));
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
            _title.ForeColor = Ink;
            _title.Text = "正在检测网络…";
            _hint.Text = "只查询网络和认证状态，不会提交账号密码。";
            _note.Text = "关闭窗口可取消检测。";
            _note.ForeColor = Muted;
            _copy.Enabled = _retry.Enabled = false;
            foreach (Label result in _results)
            {
                result.ForeColor = Muted;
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
            _title.Text = report.Summary;
            _title.ForeColor = report.Marks[4] == CheckMark.Passed ? Good : Ink;
            _hint.Text = report.Advice;
            for (int i = 0; i < _results.Length; i++)
            {
                CheckMark mark = report.Marks[i];
                _results[i].Text = report.Results[i];
                _results[i].ForeColor = mark == CheckMark.Passed ? Good : mark == CheckMark.Attention ? Warning : Muted;
            }
            _note.Text = report.CheckedAt.ToString("HH:mm:ss") + "  检测完成 · 报告不含账号、密码、IP 或 MAC 地址。";
            _copy.Enabled = true;
        }

        private void CopyReport()
        {
            if (_report == null) return;
            try
            {
                Clipboard.SetText(_report.ToShareText());
                _note.ForeColor = Good;
                _note.Text = "脱敏报告已复制，可粘贴给维护者排查。";
            }
            catch (ExternalException)
            {
                _note.ForeColor = Warning;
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

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CampusNetGuard
{
    internal static class UiDraw
    {
        public static GraphicsPath CreateRoundedRect(RectangleF rect, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = radius * 2f;
            if (d <= 0.5f)
            {
                path.AddRectangle(rect);
                return path;
            }
            if (d > rect.Width) d = rect.Width;
            if (d > rect.Height) d = rect.Height;
            path.AddArc(rect.X, rect.Y, d, d, 180f, 90f);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270f, 90f);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0f, 90f);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
        }
    }

    internal sealed class RoundedPanel : Panel
    {
        public int CornerRadius { get; set; }
        public Color FillColor { get; set; }
        public Color BorderColor { get; set; }
        public float BorderWidth { get; set; }

        public RoundedPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            CornerRadius = 10;
            FillColor = Color.White;
            BorderColor = Color.FromArgb(228, 232, 238);
            BorderWidth = 1f;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Color bg;
            if (Parent is RoundedPanel)
            {
                bg = ((RoundedPanel)Parent).FillColor;
            }
            else if (Parent != null)
            {
                bg = Parent.BackColor;
            }
            else
            {
                bg = SystemColors.Control;
            }
            if (bg == Color.Transparent) bg = Color.White;
            using (SolidBrush br = new SolidBrush(bg))
            {
                e.Graphics.FillRectangle(br, ClientRectangle);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            RectangleF rect = new RectangleF(0.5f, 0.5f, Math.Max(1f, Width - 1.5f), Math.Max(1f, Height - 1.5f));
            using (GraphicsPath path = UiDraw.CreateRoundedRect(rect, CornerRadius))
            {
                using (SolidBrush br = new SolidBrush(FillColor))
                {
                    e.Graphics.FillPath(br, path);
                }
                if (BorderWidth > 0f && BorderColor != Color.Transparent)
                {
                    using (Pen pen = new Pen(BorderColor, BorderWidth))
                    {
                        e.Graphics.DrawPath(pen, path);
                    }
                }
            }
        }
    }

    internal sealed class RoundedButton : Control
    {
        private bool _hover = false;
        private bool _pressed = false;

        public int CornerRadius { get; set; }
        public Color FillColor { get; set; }
        public Color HoverColor { get; set; }
        public Color PressColor { get; set; }
        public Color BorderColor { get; set; }
        public float BorderWidth { get; set; }
        public bool ShowDot { get; set; }
        public Color DotColor { get; set; }
        public int DotSize { get; set; }

        public RoundedButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            CornerRadius = 8;
            FillColor = Color.White;
            HoverColor = Color.FromArgb(245, 247, 250);
            PressColor = Color.FromArgb(236, 239, 244);
            BorderColor = Color.Transparent;
            BorderWidth = 0f;
            DotSize = 7;
            Cursor = Cursors.Hand;
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            if (!Enabled)
            {
                _hover = false;
                _pressed = false;
            }
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Color bg = Color.White;
            if (Parent is RoundedPanel)
            {
                bg = ((RoundedPanel)Parent).FillColor;
            }
            else if (Parent != null)
            {
                bg = Parent.BackColor;
            }
            if (bg == Color.Transparent) bg = Color.White;
            using (SolidBrush br = new SolidBrush(bg))
            {
                e.Graphics.FillRectangle(br, ClientRectangle);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

            Color fill = FillColor;
            if (!Enabled) fill = Color.FromArgb(242, 244, 247);
            else if (_pressed) fill = PressColor;
            else if (_hover) fill = HoverColor;

            RectangleF rect = new RectangleF(0.5f, 0.5f, Math.Max(1f, Width - 1.5f), Math.Max(1f, Height - 1.5f));
            using (GraphicsPath path = UiDraw.CreateRoundedRect(rect, CornerRadius))
            {
                if (fill != Color.Transparent)
                {
                    using (SolidBrush br = new SolidBrush(fill))
                    {
                        e.Graphics.FillPath(br, path);
                    }
                }
                if (BorderWidth > 0f && BorderColor != Color.Transparent)
                {
                    using (Pen pen = new Pen(BorderColor, BorderWidth))
                    {
                        e.Graphics.DrawPath(pen, path);
                    }
                }
            }

            Color textCol = Enabled ? ForeColor : Color.FromArgb(160, 168, 178);
            string txt = Text ?? "";
            TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            if (ShowDot)
            {
                Size sz = TextRenderer.MeasureText(e.Graphics, txt, Font, new Size(Width, Height), flags);
                int gap = Math.Max(4, DotSize / 2 + 2);
                int totalW = DotSize + gap + sz.Width;
                int startX = Math.Max(4, (Width - totalW) / 2);
                int dotY = (Height - DotSize) / 2;
                using (SolidBrush dbr = new SolidBrush(DotColor))
                {
                    e.Graphics.FillEllipse(dbr, startX, dotY, DotSize, DotSize);
                }
                Rectangle textRect = new Rectangle(startX + DotSize + gap, 0, Math.Max(1, Width - (startX + DotSize + gap)), Height);
                TextRenderer.DrawText(e.Graphics, txt, Font, textRect, textCol, flags);
            }
            else
            {
                TextRenderer.DrawText(e.Graphics, txt, Font, ClientRectangle, textCol, flags | TextFormatFlags.HorizontalCenter);
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hover = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            _pressed = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                _pressed = true;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_pressed)
            {
                _pressed = false;
                Invalidate();
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                OnClick(EventArgs.Empty);
            }
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            Invalidate();
        }
    }

    internal sealed class ToggleSwitch : Control
    {
        private static readonly Color OnFill = Color.FromArgb(24, 148, 76);
        private static readonly Color OnHover = Color.FromArgb(18, 128, 64);
        private static readonly Color OffFill = Color.FromArgb(203, 210, 220);
        private static readonly Color OffHover = Color.FromArgb(180, 189, 202);

        private bool _checked = false;
        private bool _hover = false;
        public event EventHandler CheckedChanged;

        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked != value)
                {
                    _checked = value;
                    Invalidate();
                    if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
                }
            }
        }

        public ToggleSwitch()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
        }

        protected override void OnClick(EventArgs e)
        {
            if (!Enabled) return;
            Checked = !Checked;
            base.OnClick(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                OnClick(EventArgs.Empty);
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hover = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Color bg = (Parent != null && Parent.BackColor != Color.Transparent) ? Parent.BackColor : Color.White;
            using (SolidBrush br = new SolidBrush(bg))
            {
                e.Graphics.FillRectangle(br, ClientRectangle);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

            float w = Math.Max(10f, Width - 1f);
            float h = Math.Max(8f, Height - 1f);
            RectangleF trackRect = new RectangleF(0.5f, 0.5f, w - 0.5f, h - 0.5f);
            float radius = trackRect.Height / 2f;

            Color trackColor = _checked ? (_hover ? OnHover : OnFill) : (_hover ? OffHover : OffFill);
            using (GraphicsPath path = UiDraw.CreateRoundedRect(trackRect, radius))
            using (SolidBrush br = new SolidBrush(trackColor))
            {
                e.Graphics.FillPath(br, path);
            }

            float pad = Math.Max(2f, trackRect.Height * 0.14f);
            float knobD = Math.Max(4f, trackRect.Height - pad * 2f);
            float knobX = _checked ? (trackRect.Right - pad - knobD) : (trackRect.X + pad);
            float knobY = trackRect.Y + pad;

            using (SolidBrush shadowBr = new SolidBrush(Color.FromArgb(28, 0, 0, 0)))
            {
                e.Graphics.FillEllipse(shadowBr, knobX, knobY + 0.8f, knobD, knobD);
            }
            using (SolidBrush knobBr = new SolidBrush(Color.White))
            {
                e.Graphics.FillEllipse(knobBr, knobX, knobY, knobD, knobD);
            }
        }
    }

    internal sealed class DayPillButton : Control
    {
        private static readonly Color ActiveFill = Color.FromArgb(253, 240, 241);
        private static readonly Color ActiveBorder = Color.FromArgb(196, 26, 33);
        private static readonly Color ActiveText = Color.FromArgb(196, 26, 33);
        private static readonly Color IdleFill = Color.FromArgb(245, 246, 248);
        private static readonly Color IdleHover = Color.FromArgb(236, 239, 244);
        private static readonly Color IdleBorder = Color.FromArgb(228, 232, 238);
        private static readonly Color IdleText = Color.FromArgb(75, 85, 99);
        private static readonly Color DisFill = Color.FromArgb(248, 249, 251);
        private static readonly Color DisActiveFill = Color.FromArgb(250, 238, 239);
        private static readonly Color DisBorder = Color.FromArgb(236, 239, 243);
        private static readonly Color DisText = Color.FromArgb(182, 189, 198);

        private bool _checked = false;
        private bool _hover = false;
        public int CornerRadius { get; set; }
        public event EventHandler CheckedChanged;

        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked != value)
                {
                    _checked = value;
                    Invalidate();
                    if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
                }
            }
        }

        public DayPillButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            CornerRadius = 6;
            Cursor = Cursors.Hand;
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnClick(EventArgs e)
        {
            if (!Enabled) return;
            Checked = !Checked;
            base.OnClick(e);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hover = true;
            if (Enabled) Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Color bg = Parent is RoundedPanel ? ((RoundedPanel)Parent).FillColor : Color.White;
            using (SolidBrush br = new SolidBrush(bg))
            {
                e.Graphics.FillRectangle(br, ClientRectangle);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

            Color fill;
            Color border;
            Color textCol;
            if (!Enabled)
            {
                fill = _checked ? DisActiveFill : DisFill;
                border = DisBorder;
                textCol = _checked ? Color.FromArgb(208, 150, 154) : DisText;
            }
            else if (_checked)
            {
                fill = ActiveFill;
                border = ActiveBorder;
                textCol = ActiveText;
            }
            else
            {
                fill = _hover ? IdleHover : IdleFill;
                border = IdleBorder;
                textCol = IdleText;
            }

            RectangleF rect = new RectangleF(0.5f, 0.5f, Math.Max(1f, Width - 1.5f), Math.Max(1f, Height - 1.5f));
            using (GraphicsPath path = UiDraw.CreateRoundedRect(rect, CornerRadius))
            {
                using (SolidBrush br = new SolidBrush(fill))
                {
                    e.Graphics.FillPath(br, path);
                }
                using (Pen pen = new Pen(border, 1f))
                {
                    e.Graphics.DrawPath(pen, path);
                }
            }

            TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(e.Graphics, Text ?? "", Font, ClientRectangle, textCol, flags);
        }
    }

    internal sealed class StatusPill : Control
    {
        private Color _dotColor = Color.FromArgb(110, 118, 129);
        private Color _pillBg = Color.FromArgb(241, 243, 246);
        private Color _textColor = Color.FromArgb(90, 98, 108);
        private float _dpiScale = 1.0f;

        public StatusPill(float dpiScale)
        {
            _dpiScale = dpiScale > 0 ? dpiScale : 1.0f;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
            Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Bold);
        }

        private int S(int px)
        {
            return (int)Math.Round(px * _dpiScale);
        }

        public void SetState(string text, Color accent)
        {
            Text = text ?? "";
            _dotColor = accent;
            _textColor = accent;
            // 生成低饱和度柔和底色
            int r = (int)Math.Round(accent.R * 0.12 + 255 * 0.88);
            int g = (int)Math.Round(accent.G * 0.12 + 255 * 0.88);
            int b = (int)Math.Round(accent.B * 0.12 + 255 * 0.88);
            _pillBg = Color.FromArgb(Math.Min(255, r), Math.Min(255, g), Math.Min(255, b));

            Size sz = TextRenderer.MeasureText(Text, Font);
            int desiredW = S(10) + S(7) + S(6) + sz.Width + S(8);
            Width = Math.Max(S(72), Math.Min(S(260), desiredW));
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using (SolidBrush bg = new SolidBrush(Color.White))
            {
                e.Graphics.FillRectangle(bg, ClientRectangle);
            }
            RectangleF rect = new RectangleF(0.5f, 0.5f, Math.Max(1f, Width - 1.5f), Math.Max(1f, Height - 1.5f));
            using (GraphicsPath path = UiDraw.CreateRoundedRect(rect, Height / 2f))
            using (SolidBrush br = new SolidBrush(_pillBg))
            {
                e.Graphics.FillPath(br, path);
            }

            int dot = S(7);
            int dotX = S(10);
            int dotY = (Height - dot) / 2;
            using (SolidBrush dbr = new SolidBrush(_dotColor))
            {
                e.Graphics.FillEllipse(dbr, dotX, dotY, dot, dot);
            }
            Rectangle textRect = new Rectangle(dotX + dot + S(5), 0, Math.Max(1, Width - (dotX + dot + S(8))), Height);
            TextRenderer.DrawText(
                e.Graphics,
                Text ?? "",
                Font,
                textRect,
                _textColor,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }
}

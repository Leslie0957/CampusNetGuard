using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CampusNetGuard
{
    internal static class UiTheme
    {
        public static readonly Color BgPage = Color.FromArgb(244, 245, 247);
        public static readonly Color TitleBarBg = Color.FromArgb(241, 243, 246);
        public static readonly Color TitleBarHover = Color.FromArgb(226, 230, 236);
        public static readonly Color TitleBarPress = Color.FromArgb(214, 220, 229);
        public static readonly Color SurfaceCard = Color.White;
        public static readonly Color SurfaceSubtle = Color.FromArgb(245, 246, 248);
        public static readonly Color SurfaceRaised = Color.FromArgb(248, 249, 251);
        public static readonly Color SurfaceTrack = Color.FromArgb(241, 243, 246);
        public static readonly Color SurfaceHover = Color.FromArgb(234, 237, 242);
        public static readonly Color SurfacePress = Color.FromArgb(224, 228, 235);
        public static readonly Color SurfaceDisabled = Color.FromArgb(247, 248, 250);

        public static readonly Color Divider = Color.FromArgb(240, 242, 245);
        public static readonly Color BorderSubtle = Color.FromArgb(226, 230, 236);
        public static readonly Color FocusBorder = Color.FromArgb(148, 163, 184);
        public static readonly Color FocusFill = Color.FromArgb(232, 237, 244);

        public static readonly Color InkPrimary = Color.FromArgb(31, 35, 41);
        public static readonly Color InkSecondary = Color.FromArgb(78, 89, 105);
        public static readonly Color InkMuted = Color.FromArgb(134, 144, 156);
        public static readonly Color InkDisabled = Color.FromArgb(182, 189, 198);

        public static readonly Color BrandRed = Color.FromArgb(196, 26, 33);
        public static readonly Color BrandRedHover = Color.FromArgb(168, 20, 26);
        public static readonly Color BrandRedSoft = Color.FromArgb(254, 242, 242);
        public static readonly Color BrandRedBorder = Color.FromArgb(254, 202, 202);

        public static readonly Color OkGreen = Color.FromArgb(21, 128, 61);
        public static readonly Color OkGreenDot = Color.FromArgb(22, 163, 74);
        public static readonly Color OkGreenHover = Color.FromArgb(17, 112, 53);
        public static readonly Color OkGreenSoft = Color.FromArgb(236, 253, 243);
        public static readonly Color OkGreenBarMuted = Color.FromArgb(167, 219, 191);

        public static readonly Color WarnAmber = Color.FromArgb(194, 112, 8);
        public static readonly Color WarnAmberHover = Color.FromArgb(168, 96, 6);
        public static readonly Color WarnAmberSoft = Color.FromArgb(255, 247, 237);

        public static readonly Color CalmDark = Color.FromArgb(31, 35, 41);
        public static readonly Color CalmDarkHover = Color.FromArgb(51, 58, 68);
        public static readonly Color CalmDarkPress = Color.FromArgb(20, 23, 28);

        // 4-tier restrained typography scale (Microsoft YaHei UI)
        public const string FontFamilyName = "Microsoft YaHei UI";
        public const float SizeTitle = 12.0F;
        public const float SizeMetric = 10.2F;
        public const float SizeBody = 9.2F;
        public const float SizeCaption = 8.4F;

        public static Font CreateFont(float size, bool bold)
        {
            return new Font(FontFamilyName, size, bold ? FontStyle.Bold : FontStyle.Regular);
        }

        public static void StylePrimary(RoundedButton btn, Color fill, Color hover)
        {
            btn.FillColor = fill;
            btn.HoverColor = hover;
            btn.PressColor = hover;
            btn.ForeColor = Color.White;
            btn.HoverForeColor = Color.Empty;
            btn.BorderColor = Color.Transparent;
            btn.HoverBorderColor = Color.Empty;
            btn.BorderWidth = 0f;
            btn.DisabledFillColor = SurfaceDisabled;
            btn.DisabledForeColor = InkDisabled;
        }

        public static void StyleSecondary(RoundedButton btn)
        {
            btn.FillColor = SurfaceSubtle;
            btn.HoverColor = SurfaceHover;
            btn.PressColor = SurfacePress;
            btn.ForeColor = InkSecondary;
            btn.HoverForeColor = InkPrimary;
            btn.BorderColor = Color.Transparent;
            btn.HoverBorderColor = Color.Empty;
            btn.BorderWidth = 0f;
            btn.DisabledFillColor = SurfaceDisabled;
            btn.DisabledForeColor = InkDisabled;
        }

        public static void StyleGhost(RoundedButton btn)
        {
            btn.FillColor = Color.Transparent;
            btn.HoverColor = SurfaceSubtle;
            btn.PressColor = SurfaceHover;
            btn.ForeColor = InkSecondary;
            btn.HoverForeColor = InkPrimary;
            btn.BorderColor = Color.Transparent;
            btn.HoverBorderColor = Color.Empty;
            btn.BorderWidth = 0f;
            btn.DisabledFillColor = Color.Transparent;
            btn.DisabledForeColor = InkDisabled;
        }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public static void ApplyWhiteTitleBar(Form form)
        {
            if (form == null) return;
            form.HandleCreated += delegate
            {
                try
                {
                    int white = 0x00FFFFFF; // COLORREF BGR white
                    DwmSetWindowAttribute(form.Handle, 35, ref white, sizeof(int));
                }
                catch { }
            };
        }

        public static void ApplyRoundedPopup(IntPtr handle)
        {
            if (handle == IntPtr.Zero) return;
            try
            {
                int pref = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(handle, 33, ref pref, sizeof(int));
            }
            catch { }
        }
    }

    internal enum UiIconKind
    {
        None,
        Refresh,
        Eye,
        EyeOff,
        Monitor,
        Phone,
        ChevronDown,
        ChevronUp,
        ChevronLeft,
        ChevronRight,
        ShieldCheck,
        Pause,
        Activity,
        CheckCircle,
        AlertCircle,
        Copy,
        Close,
        WindowMinimize,
        WindowMaximize,
        WindowRestore,
        Logout,
        Power,
        ArrowUpCircle
    }

    internal static class UiIcons
    {
        public static void Draw(Graphics g, UiIconKind kind, RectangleF box, Color color, float strokeWidth)
        {
            if (kind == UiIconKind.None || box.Width <= 1f || box.Height <= 1f) return;

            float side = Math.Min(box.Width, box.Height);
            float s = side / 16f;
            float ox = box.X + (box.Width - side) / 2f;
            float oy = box.Y + (box.Height - side) / 2f;
            float sw = Math.Max(1.25f, strokeWidth);

            Func<float, float, PointF> pt = delegate(float x, float y)
            {
                return new PointF(ox + x * s, oy + y * s);
            };
            Func<float, float, float, float, RectangleF> rc = delegate(float x, float y, float w, float h)
            {
                return new RectangleF(ox + x * s, oy + y * s, w * s, h * s);
            };

            using (Pen pen = new Pen(color, sw))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;

                switch (kind)
                {
                    case UiIconKind.Refresh:
                        g.DrawArc(pen, rc(2.6f, 2.6f, 10.8f, 10.8f), 25f, 290f);
                        g.DrawLines(pen, new PointF[] { pt(13.4f, 2.8f), pt(13.4f, 6.2f), pt(10.0f, 6.2f) });
                        break;

                    case UiIconKind.Eye:
                        g.DrawBezier(pen, pt(1.6f, 8f), pt(4.2f, 3.4f), pt(11.8f, 3.4f), pt(14.4f, 8f));
                        g.DrawBezier(pen, pt(1.6f, 8f), pt(4.2f, 12.6f), pt(11.8f, 12.6f), pt(14.4f, 8f));
                        g.DrawEllipse(pen, rc(6.1f, 6.1f, 3.8f, 3.8f));
                        break;

                    case UiIconKind.EyeOff:
                        g.DrawBezier(pen, pt(1.8f, 8f), pt(4.4f, 3.8f), pt(11.6f, 3.8f), pt(14.2f, 8f));
                        g.DrawBezier(pen, pt(1.8f, 8f), pt(4.4f, 12.2f), pt(11.6f, 12.2f), pt(14.2f, 8f));
                        g.DrawLine(pen, pt(2.6f, 2.6f), pt(13.4f, 13.4f));
                        break;

                    case UiIconKind.Monitor:
                        using (GraphicsPath p = UiDraw.CreateRoundedRect(rc(1.8f, 2.4f, 12.4f, 8.2f), 1.6f * s))
                            g.DrawPath(pen, p);
                        g.DrawLine(pen, pt(8f, 10.7f), pt(8f, 13.4f));
                        g.DrawLine(pen, pt(5.2f, 13.4f), pt(10.8f, 13.4f));
                        break;

                    case UiIconKind.Phone:
                        using (GraphicsPath p = UiDraw.CreateRoundedRect(rc(4.2f, 1.8f, 7.6f, 12.4f), 1.7f * s))
                            g.DrawPath(pen, p);
                        g.DrawLine(pen, pt(6.9f, 11.7f), pt(9.1f, 11.7f));
                        break;

                    case UiIconKind.ChevronDown:
                        g.DrawLines(pen, new PointF[] { pt(4.2f, 6.1f), pt(8f, 9.9f), pt(11.8f, 6.1f) });
                        break;

                    case UiIconKind.ChevronUp:
                        g.DrawLines(pen, new PointF[] { pt(4.2f, 9.9f), pt(8f, 6.1f), pt(11.8f, 9.9f) });
                        break;

                    case UiIconKind.ChevronLeft:
                        g.DrawLines(pen, new PointF[] { pt(9.8f, 4.2f), pt(6.0f, 8f), pt(9.8f, 11.8f) });
                        break;

                    case UiIconKind.ChevronRight:
                        g.DrawLines(pen, new PointF[] { pt(6.2f, 4.2f), pt(10.0f, 8f), pt(6.2f, 11.8f) });
                        break;

                    case UiIconKind.ShieldCheck:
                        using (GraphicsPath sp = new GraphicsPath())
                        {
                            sp.AddLine(pt(8f, 1.8f), pt(13.2f, 3.8f));
                            sp.AddLine(pt(13.2f, 3.8f), pt(13.2f, 7.6f));
                            sp.AddBezier(pt(13.2f, 7.6f), pt(13.2f, 11.1f), pt(10.8f, 13.0f), pt(8f, 14.2f));
                            sp.AddBezier(pt(8f, 14.2f), pt(5.2f, 13.0f), pt(2.8f, 11.1f), pt(2.8f, 7.6f));
                            sp.AddLine(pt(2.8f, 7.6f), pt(2.8f, 3.8f));
                            sp.CloseFigure();
                            g.DrawPath(pen, sp);
                        }
                        g.DrawLines(pen, new PointF[] { pt(5.7f, 8.1f), pt(7.3f, 9.7f), pt(10.5f, 6.4f) });
                        break;

                    case UiIconKind.Pause:
                        using (GraphicsPath p1 = UiDraw.CreateRoundedRect(rc(4.3f, 3.1f, 2.5f, 9.8f), 0.8f * s))
                        using (GraphicsPath p2 = UiDraw.CreateRoundedRect(rc(9.2f, 3.1f, 2.5f, 9.8f), 0.8f * s))
                        {
                            g.DrawPath(pen, p1);
                            g.DrawPath(pen, p2);
                        }
                        break;

                    case UiIconKind.Activity:
                        g.DrawLines(pen, new PointF[]
                        {
                            pt(1.6f, 8.5f), pt(4.3f, 8.5f), pt(6.1f, 3.6f),
                            pt(8.8f, 12.4f), pt(10.8f, 8.5f), pt(14.4f, 8.5f)
                        });
                        break;

                    case UiIconKind.CheckCircle:
                        g.DrawEllipse(pen, rc(2.0f, 2.0f, 12.0f, 12.0f));
                        g.DrawLines(pen, new PointF[] { pt(5.3f, 8.1f), pt(7.2f, 10.0f), pt(10.8f, 6.2f) });
                        break;

                    case UiIconKind.AlertCircle:
                        g.DrawEllipse(pen, rc(2.0f, 2.0f, 12.0f, 12.0f));
                        g.DrawLine(pen, pt(8f, 4.9f), pt(8f, 8.5f));
                        using (SolidBrush br = new SolidBrush(color))
                        {
                            float d = Math.Max(1.8f, 1.8f * s);
                            g.FillEllipse(br, ox + 8f * s - d / 2f, oy + 11.1f * s - d / 2f, d, d);
                        }
                        break;

                    case UiIconKind.Copy:
                        using (GraphicsPath fp = UiDraw.CreateRoundedRect(rc(5.6f, 5.6f, 7.8f, 7.8f), 1.4f * s))
                            g.DrawPath(pen, fp);
                        g.DrawLines(pen, new PointF[]
                        {
                            pt(10.3f, 5.5f), pt(10.3f, 3.6f), pt(3.6f, 3.6f),
                            pt(3.6f, 10.3f), pt(5.5f, 10.3f)
                        });
                        break;

                    case UiIconKind.Close:
                        g.DrawLine(pen, pt(4.2f, 4.2f), pt(11.8f, 11.8f));
                        g.DrawLine(pen, pt(11.8f, 4.2f), pt(4.2f, 11.8f));
                        break;

                    case UiIconKind.WindowMinimize:
                        g.DrawLine(pen, pt(3.5f, 8.2f), pt(12.5f, 8.2f));
                        break;

                    case UiIconKind.WindowMaximize:
                        using (GraphicsPath p = UiDraw.CreateRoundedRect(rc(3.6f, 3.6f, 8.8f, 8.8f), 1.0f * s))
                            g.DrawPath(pen, p);
                        break;

                    case UiIconKind.WindowRestore:
                        using (GraphicsPath p = UiDraw.CreateRoundedRect(rc(3.2f, 5.2f, 7.6f, 7.6f), 0.9f * s))
                            g.DrawPath(pen, p);
                        g.DrawLines(pen, new PointF[]
                        {
                            pt(5.4f, 5.1f), pt(5.4f, 3.3f), pt(12.6f, 3.3f),
                            pt(12.6f, 10.5f), pt(10.9f, 10.5f)
                        });
                        break;

                    case UiIconKind.Logout:
                        g.DrawLines(pen, new PointF[]
                        {
                            pt(6.2f, 2.4f), pt(3.2f, 2.4f), pt(3.2f, 13.6f), pt(6.2f, 13.6f)
                        });
                        g.DrawLines(pen, new PointF[] { pt(10.4f, 4.8f), pt(13.6f, 8.0f), pt(10.4f, 11.2f) });
                        g.DrawLine(pen, pt(6.6f, 8.0f), pt(13.4f, 8.0f));
                        break;

                    case UiIconKind.Power:
                        g.DrawArc(pen, rc(2.6f, 3.2f, 10.8f, 10.8f), -50f, 280f);
                        g.DrawLine(pen, pt(8.0f, 1.8f), pt(8.0f, 7.4f));
                        break;

                    case UiIconKind.ArrowUpCircle:
                        g.DrawEllipse(pen, rc(2.0f, 2.0f, 12.0f, 12.0f));
                        g.DrawLine(pen, pt(8.0f, 11.1f), pt(8.0f, 5.2f));
                        g.DrawLines(pen, new PointF[] { pt(5.3f, 7.6f), pt(8.0f, 4.9f), pt(10.7f, 7.6f) });
                        break;
                }
            }
        }
    }

    internal static class TrayBadgeIcons
    {
        // High-contrast warm amber stands out sharply against the crimson school seal
        // on both dark and light Windows taskbars, without conflicting with online green.
        public static readonly Color UpdateDotColor = Color.FromArgb(245, 158, 11);

        public static Bitmap BuildIconBitmap(Image baseImage, int size, bool showBadge, float opacity)
        {
            int dim = Math.Max(16, size);
            Bitmap bmp = new Bitmap(dim, dim, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);

                float scale = dim / 32f;
                RectangleF iconRect = showBadge
                    ? new RectangleF(0f, 4.5f * scale, 26.5f * scale, 26.5f * scale)
                    : new RectangleF(0f, 0f, dim, dim);

                if (baseImage != null)
                {
                    if (opacity >= 0.99f)
                    {
                        g.DrawImage(baseImage, iconRect);
                    }
                    else
                    {
                        System.Drawing.Imaging.ColorMatrix cm = new System.Drawing.Imaging.ColorMatrix();
                        cm.Matrix33 = Math.Max(0f, Math.Min(1f, opacity));
                        using (System.Drawing.Imaging.ImageAttributes ia = new System.Drawing.Imaging.ImageAttributes())
                        {
                            ia.SetColorMatrix(cm, System.Drawing.Imaging.ColorMatrixFlag.Default, System.Drawing.Imaging.ColorAdjustType.Bitmap);
                            g.DrawImage(baseImage, Rectangle.Round(iconRect), 0, 0, baseImage.Width, baseImage.Height, GraphicsUnit.Pixel, ia);
                        }
                    }
                }

                if (showBadge)
                {
                    float cx = 23.5f * scale;
                    float cy = 8.5f * scale;
                    float outerR = 8.0f * scale;
                    float innerR = 5.6f * scale;

                    using (SolidBrush halo = new SolidBrush(Color.White))
                    {
                        g.FillEllipse(halo, cx - outerR, cy - outerR, outerR * 2f, outerR * 2f);
                    }
                    using (SolidBrush dot = new SolidBrush(UpdateDotColor))
                    {
                        g.FillEllipse(dot, cx - innerR, cy - innerR, innerR * 2f, innerR * 2f);
                    }
                }
            }
            return bmp;
        }

        public static Icon CreateIcon(Image baseImage, int size, bool showBadge, float opacity, out IntPtr rawHicon)
        {
            rawHicon = IntPtr.Zero;
            using (Bitmap bmp = BuildIconBitmap(baseImage, size, showBadge, opacity))
            {
                rawHicon = bmp.GetHicon();
                return Icon.FromHandle(rawHicon);
            }
        }
    }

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
            BorderColor = Color.Transparent;
            BorderWidth = 0f;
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
        public Color HoverBorderColor { get; set; }
        public float BorderWidth { get; set; }
        public Color HoverForeColor { get; set; }
        public Color DisabledFillColor { get; set; }
        public Color DisabledForeColor { get; set; }
        public bool SoftShadow { get; set; }

        public bool ShowDot { get; set; }
        public Color DotColor { get; set; }
        public int DotSize { get; set; }

        public UiIconKind Icon { get; set; }
        public bool IconAfterText { get; set; }
        public int IconSize { get; set; }

        public RoundedButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            CornerRadius = 7;
            FillColor = Color.White;
            HoverColor = UiTheme.SurfaceSubtle;
            PressColor = UiTheme.SurfaceHover;
            BorderColor = Color.Transparent;
            HoverBorderColor = Color.Empty;
            BorderWidth = 0f;
            HoverForeColor = Color.Empty;
            DisabledFillColor = Color.Empty;
            DisabledForeColor = UiTheme.InkDisabled;
            DotSize = 6;
            Icon = UiIconKind.None;
            IconSize = 13;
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
            if (!Enabled)
            {
                if (!DisabledFillColor.IsEmpty) fill = DisabledFillColor;
                else fill = (FillColor == Color.Transparent) ? Color.Transparent : UiTheme.SurfaceDisabled;
            }
            else if (_pressed) fill = PressColor;
            else if (_hover) fill = HoverColor;

            Color border = BorderColor;
            if (Enabled && (_hover || _pressed) && !HoverBorderColor.IsEmpty)
            {
                border = HoverBorderColor;
            }

            RectangleF rect = new RectangleF(0.5f, 0.5f, Math.Max(1f, Width - 1.5f), Math.Max(1f, Height - (SoftShadow ? 2.5f : 1.5f)));
            if (SoftShadow && Enabled && fill != Color.Transparent)
            {
                RectangleF sh = new RectangleF(rect.X, rect.Y + 1.0f, rect.Width, rect.Height);
                using (GraphicsPath shPath = UiDraw.CreateRoundedRect(sh, CornerRadius))
                using (SolidBrush shBr = new SolidBrush(Color.FromArgb(18, 15, 23, 42)))
                {
                    e.Graphics.FillPath(shBr, shPath);
                }
            }

            using (GraphicsPath path = UiDraw.CreateRoundedRect(rect, CornerRadius))
            {
                if (fill != Color.Transparent)
                {
                    using (SolidBrush br = new SolidBrush(fill))
                    {
                        e.Graphics.FillPath(br, path);
                    }
                }
                if (BorderWidth > 0f && border != Color.Transparent && !border.IsEmpty)
                {
                    using (Pen pen = new Pen(border, BorderWidth))
                    {
                        e.Graphics.DrawPath(pen, path);
                    }
                }
            }

            Color textCol = !Enabled
                ? (DisabledForeColor.IsEmpty ? UiTheme.InkDisabled : DisabledForeColor)
                : ((_hover || _pressed) && !HoverForeColor.IsEmpty ? HoverForeColor : ForeColor);

            string txt = Text ?? "";
            TextFormatFlags measureFlags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

            if (Icon != UiIconKind.None)
            {
                float iconDim = Math.Max(10f, Math.Min(IconSize > 0 ? IconSize : 13, Height - 6));
                float stroke = Math.Max(1.3f, iconDim / 9.2f);
                if (string.IsNullOrEmpty(txt))
                {
                    RectangleF iconBox = new RectangleF((Width - iconDim) / 2f, (Height - iconDim) / 2f, iconDim, iconDim);
                    UiIcons.Draw(e.Graphics, Icon, iconBox, textCol, stroke);
                    return;
                }

                Size sz = TextRenderer.MeasureText(e.Graphics, txt, Font, new Size(Width, Height), measureFlags);
                int gap = Math.Max(4, (int)Math.Round(iconDim * 0.36f));
                int totalW = (int)Math.Round(iconDim) + gap + sz.Width;
                int startX = Math.Max(4, (Width - totalW) / 2);
                float iconY = (Height - iconDim) / 2f;

                if (IconAfterText)
                {
                    Rectangle textRect = new Rectangle(startX, 0, sz.Width + 2, Height);
                    TextRenderer.DrawText(e.Graphics, txt, Font, textRect, textCol, measureFlags);
                    RectangleF iconBox = new RectangleF(startX + sz.Width + gap, iconY, iconDim, iconDim);
                    UiIcons.Draw(e.Graphics, Icon, iconBox, textCol, stroke);
                }
                else
                {
                    RectangleF iconBox = new RectangleF(startX, iconY, iconDim, iconDim);
                    UiIcons.Draw(e.Graphics, Icon, iconBox, textCol, stroke);
                    int textX = startX + (int)Math.Round(iconDim) + gap;
                    Rectangle textRect = new Rectangle(textX, 0, Math.Max(1, Width - textX - 2), Height);
                    TextRenderer.DrawText(e.Graphics, txt, Font, textRect, textCol, measureFlags);
                }
                return;
            }

            if (ShowDot)
            {
                Size sz = TextRenderer.MeasureText(e.Graphics, txt, Font, new Size(Width, Height), measureFlags);
                int gap = Math.Max(4, DotSize / 2 + 2);
                int totalW = DotSize + gap + sz.Width;
                int startX = Math.Max(4, (Width - totalW) / 2);
                int dotY = (Height - DotSize) / 2;
                using (SolidBrush dbr = new SolidBrush(DotColor))
                {
                    e.Graphics.FillEllipse(dbr, startX, dotY, DotSize, DotSize);
                }
                Rectangle textRect = new Rectangle(startX + DotSize + gap, 0, Math.Max(1, Width - (startX + DotSize + gap)), Height);
                TextRenderer.DrawText(e.Graphics, txt, Font, textRect, textCol, measureFlags);
            }
            else
            {
                TextRenderer.DrawText(e.Graphics, txt, Font, ClientRectangle, textCol,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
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
        private static readonly Color OnFill = UiTheme.OkGreenDot;
        private static readonly Color OnHover = UiTheme.OkGreen;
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
            Color bg = Color.White;
            if (Parent is RoundedPanel)
            {
                bg = ((RoundedPanel)Parent).FillColor;
            }
            else if (Parent != null && Parent.BackColor != Color.Transparent)
            {
                bg = Parent.BackColor;
            }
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

            using (SolidBrush shadowBr = new SolidBrush(Color.FromArgb(24, 0, 0, 0)))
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
        private static readonly Color ActiveFill = UiTheme.BrandRedSoft;
        private static readonly Color ActiveHover = Color.FromArgb(254, 226, 226);
        private static readonly Color ActiveText = UiTheme.BrandRed;
        private static readonly Color IdleFill = UiTheme.SurfaceSubtle;
        private static readonly Color IdleHover = UiTheme.SurfaceHover;
        private static readonly Color IdleText = UiTheme.InkSecondary;

        private static readonly Color DimActiveFill = Color.FromArgb(234, 237, 242);
        private static readonly Color DimActiveHover = Color.FromArgb(224, 228, 235);
        private static readonly Color DimActiveText = UiTheme.InkSecondary;
        private static readonly Color DimIdleFill = Color.FromArgb(247, 248, 250);
        private static readonly Color DimIdleHover = Color.FromArgb(240, 242, 245);
        private static readonly Color DimIdleText = UiTheme.InkMuted;

        private bool _checked = false;
        private bool _hover = false;
        private bool _dimmed = false;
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

        public bool Dimmed
        {
            get { return _dimmed; }
            set
            {
                if (_dimmed != value)
                {
                    _dimmed = value;
                    Invalidate();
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
            Color textCol;
            if (!Enabled)
            {
                fill = _checked ? DimActiveFill : DimIdleFill;
                textCol = UiTheme.InkDisabled;
            }
            else if (_dimmed)
            {
                fill = _checked ? (_hover ? DimActiveHover : DimActiveFill) : (_hover ? DimIdleHover : DimIdleFill);
                textCol = _checked ? DimActiveText : DimIdleText;
            }
            else if (_checked)
            {
                fill = _hover ? ActiveHover : ActiveFill;
                textCol = ActiveText;
            }
            else
            {
                fill = _hover ? IdleHover : IdleFill;
                textCol = IdleText;
            }

            RectangleF rect = new RectangleF(0.5f, 0.5f, Math.Max(1f, Width - 1.5f), Math.Max(1f, Height - 1.5f));
            using (GraphicsPath path = UiDraw.CreateRoundedRect(rect, CornerRadius))
            using (SolidBrush br = new SolidBrush(fill))
            {
                e.Graphics.FillPath(br, path);
            }

            TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(e.Graphics, Text ?? "", Font, ClientRectangle, textCol, flags);
        }
    }

    internal sealed class StatusPill : Control
    {
        private Color _dotColor = UiTheme.InkMuted;
        private Color _pillBg = UiTheme.SurfaceSubtle;
        private Color _textColor = UiTheme.InkSecondary;
        private bool _showDot = false;
        private float _dpiScale = 1.0f;

        public StatusPill(float dpiScale)
        {
            _dpiScale = dpiScale > 0 ? dpiScale : 1.0f;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
            Font = UiTheme.CreateFont(UiTheme.SizeCaption, true);
        }

        private int S(int px)
        {
            return (int)Math.Round(px * _dpiScale);
        }

        public void SetState(string text, Color accent)
        {
            SetState(text, accent, accent == UiTheme.OkGreen || accent == UiTheme.OkGreenDot);
        }

        public void SetState(string text, Color accent, bool showDot)
        {
            Text = text ?? "";
            _showDot = showDot;
            _dotColor = (accent == UiTheme.OkGreen) ? UiTheme.OkGreenDot : accent;
            _textColor = accent;
            if (accent == UiTheme.OkGreen || accent == UiTheme.OkGreenDot)
            {
                _pillBg = UiTheme.OkGreenSoft;
            }
            else if (accent == UiTheme.InkMuted || accent == UiTheme.InkSecondary)
            {
                _pillBg = UiTheme.SurfaceSubtle;
            }
            else
            {
                int r = (int)Math.Round(accent.R * 0.10 + 255 * 0.90);
                int g = (int)Math.Round(accent.G * 0.10 + 255 * 0.90);
                int b = (int)Math.Round(accent.B * 0.10 + 255 * 0.90);
                _pillBg = Color.FromArgb(Math.Min(255, r), Math.Min(255, g), Math.Min(255, b));
            }

            Size sz = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            int desiredW = _showDot
                ? (S(10) + S(6) + S(6) + sz.Width + S(11))
                : (S(10) + sz.Width + S(10));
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

            TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            if (_showDot)
            {
                int dot = S(6);
                int dotX = S(10);
                int dotY = (Height - dot) / 2;
                using (SolidBrush dbr = new SolidBrush(_dotColor))
                {
                    e.Graphics.FillEllipse(dbr, dotX, dotY, dot, dot);
                }
                Rectangle textRect = new Rectangle(dotX + dot + S(5), 0, Math.Max(1, Width - (dotX + dot + S(8))), Height);
                TextRenderer.DrawText(e.Graphics, Text ?? "", Font, textRect, _textColor, flags);
            }
            else
            {
                Rectangle textRect = new Rectangle(S(8), 0, Math.Max(1, Width - S(16)), Height);
                TextRenderer.DrawText(e.Graphics, Text ?? "", Font, textRect, _textColor, flags | TextFormatFlags.HorizontalCenter);
            }
        }
    }

    internal sealed class VerticalScrollPanel : Panel
    {
        private const int SB_HORZ = 0;
        private const int WM_NCCALCSIZE = 0x0083;
        private const int WM_HSCROLL = 0x0114;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool ShowScrollBar(IntPtr hWnd, int wBar, bool bShow);

        public VerticalScrollPanel()
        {
            DoubleBuffered = true;
        }

        public void HideHorizontalBar()
        {
            if (IsHandleCreated)
            {
                try { ShowScrollBar(Handle, SB_HORZ, false); } catch { }
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HSCROLL) return;
            if (m.Msg == WM_NCCALCSIZE)
            {
                HideHorizontalBar();
            }
            base.WndProc(ref m);
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            HideHorizontalBar();
        }
    }

    internal sealed class TrayMenuItemMeta
    {
        public UiIconKind Icon { get; set; }
        public bool Danger { get; set; }
        public bool Accent { get; set; }

        public TrayMenuItemMeta(UiIconKind icon, bool danger)
            : this(icon, danger, false)
        {
        }

        public TrayMenuItemMeta(UiIconKind icon, bool danger, bool accent)
        {
            Icon = icon;
            Danger = danger;
            Accent = accent;
        }
    }

    internal sealed class TrayHeaderMeta
    {
        public string Status { get; set; }
        public string Detail { get; set; }
        public Color Accent { get; set; }
        public bool ShowDot { get; set; }

        public TrayHeaderMeta()
        {
            Status = "正在检测";
            Detail = "";
            Accent = UiTheme.InkMuted;
            ShowDot = false;
        }
    }

    internal sealed class ModernTrayMenuRenderer : ToolStripRenderer
    {
        private readonly float _dpi;
        private int S(int px) { return (int)Math.Round(px * _dpi); }

        public ModernTrayMenuRenderer(float dpiScale)
        {
            _dpi = dpiScale > 0 ? dpiScale : 1.0f;
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (SolidBrush br = new SolidBrush(Color.White))
            {
                e.Graphics.FillRectangle(br, e.AffectedBounds);
            }
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF rect = new RectangleF(0.5f, 0.5f, Math.Max(1f, e.AffectedBounds.Width - 1.5f), Math.Max(1f, e.AffectedBounds.Height - 1.5f));
            using (GraphicsPath path = UiDraw.CreateRoundedRect(rect, S(6)))
            using (Pen pen = new Pen(UiTheme.BorderSubtle, 1f))
            {
                e.Graphics.DrawPath(pen, path);
            }
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using (Pen pen = new Pen(UiTheme.Divider, 1f))
            {
                e.Graphics.DrawLine(pen, S(12), y, e.Item.Width - S(12), y);
            }
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            TrayHeaderMeta header = e.Item.Tag as TrayHeaderMeta;
            if (header != null)
            {
                RectangleF card = new RectangleF(S(6), S(2), Math.Max(10, e.Item.Width - S(12)), Math.Max(10, e.Item.Height - S(4)));
                using (GraphicsPath path = UiDraw.CreateRoundedRect(card, S(7)))
                using (SolidBrush br = new SolidBrush(UiTheme.SurfaceRaised))
                {
                    g.FillPath(br, path);
                }

                int x = S(16);
                int topY = S(9);
                int lineH = S(19);
                if (header.ShowDot)
                {
                    int dot = S(7);
                    Color dotCol = (header.Accent == UiTheme.OkGreen) ? UiTheme.OkGreenDot : header.Accent;
                    using (SolidBrush dbr = new SolidBrush(dotCol))
                    {
                        g.FillEllipse(dbr, x, topY + (lineH - dot) / 2, dot, dot);
                    }
                    x += dot + S(7);
                }

                TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
                using (Font statusFont = UiTheme.CreateFont(UiTheme.SizeBody, true))
                using (Font detailFont = UiTheme.CreateFont(UiTheme.SizeCaption, false))
                {
                    Rectangle statusRect = new Rectangle(x, topY, Math.Max(10, e.Item.Width - x - S(14)), lineH);
                    TextRenderer.DrawText(g, header.Status ?? "", statusFont, statusRect, header.Accent, flags);

                    Rectangle detailRect = new Rectangle(S(16), topY + lineH + S(2), Math.Max(10, e.Item.Width - S(30)), S(16));
                    TextRenderer.DrawText(g, header.Detail ?? "", detailFont, detailRect, UiTheme.InkMuted, flags);
                }
                return;
            }

            TrayMenuItemMeta meta = e.Item.Tag as TrayMenuItemMeta;
            bool danger = meta != null && meta.Danger;
            bool accent = meta != null && meta.Accent;
            if (e.Item.Enabled && e.Item.Selected)
            {
                RectangleF rect = new RectangleF(S(6), S(1), Math.Max(10, e.Item.Width - S(12)), Math.Max(10, e.Item.Height - S(2)));
                Color bg = (danger || accent) ? UiTheme.BrandRedSoft : UiTheme.SurfaceSubtle;
                using (GraphicsPath path = UiDraw.CreateRoundedRect(rect, S(6)))
                using (SolidBrush br = new SolidBrush(bg))
                {
                    g.FillPath(br, path);
                }
            }

            if (meta != null && meta.Icon != UiIconKind.None)
            {
                Color iconCol = !e.Item.Enabled ? UiTheme.InkDisabled
                    : (accent ? UiTheme.BrandRed
                    : (danger && e.Item.Selected ? UiTheme.BrandRed
                    : (e.Item.Selected ? UiTheme.InkPrimary : UiTheme.InkSecondary)));
                float iconDim = S(14);
                float ix = S(16);
                float iy = (e.Item.Height - iconDim) / 2f;
                UiIcons.Draw(g, meta.Icon, new RectangleF(ix, iy, iconDim, iconDim), iconCol, Math.Max(1.3f, 1.4f * _dpi));
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            if (e.Item.Tag is TrayHeaderMeta) return;
            TrayMenuItemMeta meta = e.Item.Tag as TrayMenuItemMeta;
            bool danger = meta != null && meta.Danger;
            bool accent = meta != null && meta.Accent;
            Color ink = !e.Item.Enabled ? UiTheme.InkDisabled
                : (accent ? UiTheme.BrandRed
                : (danger && e.Item.Selected ? UiTheme.BrandRed : UiTheme.InkPrimary));
            int textX = S(38);
            Rectangle textRect = new Rectangle(textX, 0, Math.Max(10, e.Item.Width - textX - S(14)), e.Item.Height);
            TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, textRect, ink,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }
}

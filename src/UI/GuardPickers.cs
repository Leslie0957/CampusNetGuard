using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CampusNetGuard
{
    internal abstract class GuardPicker : Control, IMessageFilter
    {
        private bool _hover;
        private bool _dimmed;
        protected int ArrowX { get { return Width - Height / 2; } }
        protected int ContentWidth { get { return Width - Height; } }
        protected const TextFormatFlags Center = TextFormatFlags.HorizontalCenter |
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;

        protected virtual bool UsesPartSelection { get { return true; } }
        protected virtual bool IsActiveVisual { get { return Focused; } }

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

        protected Color ActiveTextColor
        {
            get { return _dimmed && !IsActiveVisual ? UiTheme.InkMuted : ForeColor; }
        }

        protected GuardPicker()
        {
            SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.StandardDoubleClick, false);
            BackColor = Color.White;
            ForeColor = UiTheme.InkPrimary;
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        protected void DrawSelection(Graphics g, Rectangle r)
        {
            if (!Focused || !UsesPartSelection) return;
            r.Inflate(0, -Height / 6);
            using (var path = UiDraw.CreateRoundedRect(r, Height / 9f))
            using (var brush = new SolidBrush(UiTheme.FocusFill)) g.FillPath(brush, path);
        }

        protected void ClearSelection()
        {
            var form = FindForm();
            if (form != null && form.ActiveControl == this) form.ActiveControl = null;
        }

        protected virtual bool IsSelectedPart(int x) { return x < ContentWidth; }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) Focus();
            base.OnMouseDown(e);
        }

        // WinForms 在 MouseDown 前就会聚焦。只在已选中时监听下一次按下。
        bool IMessageFilter.PreFilterMessage(ref Message m)
        {
            if (!UsesPartSelection) return false;
            const int LeftDown = 0x201, LeftDoubleClick = 0x203;
            if (m.Msg != LeftDown && m.Msg != LeftDoubleClick) return false;
            if (m.HWnd == Handle)
            {
                int x = (short)(m.LParam.ToInt64() & 0xffff);
                if (!IsSelectedPart(x)) return false;
                ClearSelection();
                return true;
            }
            // 面板和标签等空白区域不会主动接收焦点。
            var target = Control.FromHandle(m.HWnd);
            if (target != null && target.FindForm() == FindForm()) ClearSelection();
            return false;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData != Keys.Escape) return base.ProcessCmdKey(ref msg, keyData);
            ClearSelection();
            return true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            bool active = IsActiveVisual;
            Color fillCol = active ? Color.White
                : _hover ? UiTheme.SurfaceHover
                : (_dimmed ? UiTheme.SurfaceDisabled : UiTheme.SurfaceSubtle);
            float width = Math.Max(1f, Height / 29f);
            RectangleF rect = new RectangleF(width / 2f, width / 2f, Math.Max(1f, Width - width - 1f), Math.Max(1f, Height - width - 1f));
            using (var path = UiDraw.CreateRoundedRect(rect, Height * .25f))
            using (var fill = new SolidBrush(fillCol))
            {
                g.FillPath(fill, path);
                if (active)
                {
                    using (var border = new Pen(UiTheme.FocusBorder, width))
                    {
                        g.DrawPath(border, path);
                    }
                }
            }
        }

        protected void Chevron(Graphics g, float y, int direction)
        {
            float w = Height * .13f, h = w * .52f * direction;
            Color col = _dimmed && !IsActiveVisual ? UiTheme.InkDisabled : UiTheme.InkSecondary;
            using (var pen = new Pen(col, Math.Max(1.3f, Height / 20f)))
            {
                pen.StartCap = pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, new[] { new PointF(ArrowX - w, y - h), new PointF(ArrowX, y + h),
                                          new PointF(ArrowX + w, y - h) });
            }
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys key = keyData & Keys.KeyCode;
            return key == Keys.Up || key == Keys.Down || key == Keys.Left || key == Keys.Right || base.IsInputKey(keyData);
        }
        protected override void OnGotFocus(EventArgs e)
        {
            if (UsesPartSelection) Application.AddMessageFilter(this);
            base.OnGotFocus(e);
            Invalidate();
        }
        protected override void OnLostFocus(EventArgs e)
        {
            if (UsesPartSelection) Application.RemoveMessageFilter(this);
            base.OnLostFocus(e);
            Invalidate();
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing && UsesPartSelection) Application.RemoveMessageFilter(this);
            base.Dispose(disposing);
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
    }

    internal sealed class FlatDropDownRenderer : ToolStripRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (SolidBrush br = new SolidBrush(Color.White))
            {
                e.Graphics.FillRectangle(br, e.AffectedBounds);
            }
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            // Border is painted cleanly inside the hosted custom panel.
        }
    }

    internal sealed class IntervalPopupList : Control
    {
        private readonly string[] _options;
        private readonly Action<int> _onSelect;
        private int _selectedIndex;
        private int _hoverIndex = -1;
        private int _rowHeight = 30;
        private int _pad = 5;

        public IntervalPopupList(string[] options, Action<int> onSelect)
        {
            _options = options;
            _onSelect = onSelect;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
            Cursor = Cursors.Hand;
        }

        public void Prepare(int minWidth, int anchorHeight, Font font, int selectedIndex)
        {
            Font = font;
            _selectedIndex = selectedIndex;
            _hoverIndex = -1;
            _pad = Math.Max(4, anchorHeight / 6);
            _rowHeight = Math.Max(28, anchorHeight + 2);
            int w = Math.Max(minWidth, (int)Math.Round(anchorHeight * 3.85f));
            int h = _pad * 2 + _options.Length * _rowHeight;
            Size = new Size(w, h);
            Invalidate();
        }

        private int HitTest(int y)
        {
            int rel = y - _pad;
            if (rel < 0) return -1;
            int idx = rel / _rowHeight;
            return (idx >= 0 && idx < _options.Length) ? idx : -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = HitTest(e.Y);
            if (idx != _hoverIndex)
            {
                _hoverIndex = idx;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverIndex != -1)
            {
                _hoverIndex = -1;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int idx = HitTest(e.Y);
            if (idx >= 0 && _onSelect != null)
            {
                _onSelect(idx);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.White);

            RectangleF outer = new RectangleF(0.5f, 0.5f, Math.Max(1f, Width - 1.5f), Math.Max(1f, Height - 1.5f));
            using (GraphicsPath borderPath = UiDraw.CreateRoundedRect(outer, 4f))
            using (Pen borderPen = new Pen(UiTheme.BorderSubtle, 1f))
            {
                g.DrawPath(borderPen, borderPath);
            }

            float radius = Math.Max(5f, _rowHeight * 0.2f);
            float checkSize = Math.Max(10f, _rowHeight * 0.36f);
            float stroke = Math.Max(1.4f, _rowHeight / 20f);
            TextFormatFlags textFlags = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;

            for (int i = 0; i < _options.Length; i++)
            {
                int y = _pad + i * _rowHeight;
                bool isSelected = i == _selectedIndex;
                bool isHovered = i == _hoverIndex;
                RectangleF rowRect = new RectangleF(_pad, y + 1f, Math.Max(10f, Width - _pad * 2), Math.Max(10f, _rowHeight - 2f));

                if (isHovered || isSelected)
                {
                    Color bg = isHovered ? UiTheme.SurfaceHover : UiTheme.SurfaceSubtle;
                    using (GraphicsPath path = UiDraw.CreateRoundedRect(rowRect, radius))
                    using (SolidBrush br = new SolidBrush(bg))
                    {
                        g.FillPath(br, path);
                    }
                }

                Color ink = (isSelected || isHovered) ? UiTheme.InkPrimary : UiTheme.InkSecondary;
                Font itemFont = isSelected ? UiTheme.CreateFont(Font.Size, true) : Font;
                try
                {
                    int textLeft = _pad + Math.Max(8, _rowHeight / 3);
                    int textW = Math.Max(10, Width - textLeft - _pad - (int)Math.Ceiling(checkSize) - 8);
                    Rectangle textRect = new Rectangle(textLeft, y, textW, _rowHeight);
                    TextRenderer.DrawText(g, _options[i], itemFont, textRect, ink, textFlags);
                }
                finally
                {
                    if (isSelected && itemFont != Font) itemFont.Dispose();
                }

                if (isSelected)
                {
                    float cx = Width - _pad - Math.Max(8, _rowHeight / 3) - checkSize;
                    float cy = y + (_rowHeight - checkSize) / 2f;
                    using (Pen pen = new Pen(UiTheme.OkGreen, stroke))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        pen.LineJoin = LineJoin.Round;
                        g.DrawLines(pen, new PointF[]
                        {
                            new PointF(cx + checkSize * 0.14f, cy + checkSize * 0.54f),
                            new PointF(cx + checkSize * 0.40f, cy + checkSize * 0.80f),
                            new PointF(cx + checkSize * 0.88f, cy + checkSize * 0.24f)
                        });
                    }
                }
            }
        }
    }

    internal sealed class IntervalPicker : GuardPicker
    {
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_ROUNDSMALL = 3;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private readonly string[] _options = { "30 秒", "60 秒", "2 分钟", "5 分钟" };
        private readonly ToolStripDropDown _dropDown = new ToolStripDropDown();
        private readonly IntervalPopupList _popupList;
        private readonly ToolStripControlHost _popupHost;
        private bool _dismissingMenu;
        private int _index = -1;

        protected override bool UsesPartSelection { get { return false; } }
        protected override bool IsActiveVisual { get { return _dropDown.Visible; } }

        public bool IsDropDownOpen { get { return _dropDown.Visible; } }

        public event EventHandler SelectedIndexChanged;

        public int SelectedIndex
        {
            get { return _index; }
            set
            {
                if (_index == value) return;
                _index = value;
                Text = _options[value];
                Invalidate();
                if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
            }
        }

        public IntervalPicker()
        {
            AccessibleName = "检测周期";
            AccessibleRole = AccessibleRole.ComboBox;

            _popupList = new IntervalPopupList(_options, delegate(int choice)
            {
                SelectedIndex = choice;
                _dropDown.Close(ToolStripDropDownCloseReason.ItemClicked);
            });
            _popupHost = new ToolStripControlHost(_popupList);
            _popupHost.AutoSize = false;
            _popupHost.Margin = Padding.Empty;
            _popupHost.Padding = Padding.Empty;

            _dropDown.AutoSize = true;
            _dropDown.Padding = Padding.Empty;
            _dropDown.Margin = Padding.Empty;
            _dropDown.BackColor = Color.White;
            _dropDown.DropShadowEnabled = true;
            _dropDown.Renderer = new FlatDropDownRenderer();
            _dropDown.Items.Add(_popupHost);
            _dropDown.Opened += delegate
            {
                ApplyRoundedCorners(_dropDown.Handle);
                Invalidate();
            };
            _dropDown.Closed += delegate(object sender, ToolStripDropDownClosedEventArgs e)
            {
                ClearSelection();
                Invalidate();
                if (e.CloseReason != ToolStripDropDownCloseReason.AppClicked) return;
                // 菜单先于控件的 MouseDown 自动收起，避免同一次点击又把它打开。
                _dismissingMenu = true;
                if (IsHandleCreated)
                    BeginInvoke(new MethodInvoker(delegate { _dismissingMenu = false; }));
                else
                    _dismissingMenu = false;
            };
            SelectedIndex = 1;
        }

        private static void ApplyRoundedCorners(IntPtr handle)
        {
            if (handle == IntPtr.Zero) return;
            try
            {
                int pref = DWMWCP_ROUNDSMALL;
                DwmSetWindowAttribute(handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
            }
            catch { }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var bounds = new Rectangle(Height / 6, 0, ContentWidth, Height);
            TextRenderer.DrawText(e.Graphics, Text, Font, bounds, ActiveTextColor, Center);
            Chevron(e.Graphics, Height * .5f, _dropDown.Visible ? -1 : 1);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (_dismissingMenu || _dropDown.Visible)
            {
                if (_dropDown.Visible) _dropDown.Close();
                return;
            }
            ShowOptions();
        }

        internal void ShowOptions()
        {
            _popupList.Prepare(Width, Height, Font, _index);
            _popupHost.Size = _popupList.Size;
            int gap = Math.Max(3, Height / 8);
            int offsetX = Width - _popupList.Width;
            _dropDown.Show(this, new Point(offsetX, Height + gap));
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter || e.KeyCode == Keys.F4 || (e.Alt && e.KeyCode == Keys.Down))
                ShowOptions();
            else if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down)
                SelectedIndex = Math.Max(0, Math.Min(_options.Length - 1, SelectedIndex + (e.KeyCode == Keys.Up ? -1 : 1)));
            else { base.OnKeyDown(e); return; }
            e.SuppressKeyPress = true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _dropDown.Dispose();
                _popupList.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    internal sealed class ScheduleTimePicker : GuardPicker
    {
        private DateTime _value = DateTime.Today;
        private bool _minutes;
        private int _firstDigit = -1;
        private int Middle { get { return ContentWidth / 2 + Height / 10; } }
        public DateTime Value
        {
            get { return _value; }
            set
            {
                if (_value == value) return;
                _value = value;
                Text = value.ToString("HH':'mm");
                Invalidate();
            }
        }

        public ScheduleTimePicker()
        {
            AccessibleName = "定时重登时间";
            AccessibleRole = AccessibleRole.SpinButton;
            _minutes = true;
        }

        private void SetPart(int number)
        {
            Value = Value.Date.AddHours(_minutes ? Value.Hour : number).AddMinutes(_minutes ? number : Value.Minute);
        }
        private void Step(int delta)
        {
            _firstDigit = -1;
            int limit = _minutes ? 60 : 24;
            SetPart(((_minutes ? Value.Minute : Value.Hour) + delta + limit) % limit);
        }
        private void SelectPart(bool minutes)
        {
            _minutes = minutes;
            _firstDigit = -1;
            Invalidate();
        }
        protected override bool IsSelectedPart(int x)
        {
            return x < ContentWidth && (x >= Middle) == _minutes;
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (e.X >= ContentWidth) Step(e.Y < Height / 2 ? 1 : -1);
            else SelectPart(e.X >= Middle);
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (Focused && e.Delta != 0) Step(Math.Sign(e.Delta));
            else base.OnMouseWheel(e);
        }
        protected override void OnLostFocus(EventArgs e)
        {
            _firstDigit = -1;
            base.OnLostFocus(e);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            switch (e.KeyCode)
            {
                case Keys.Left: case Keys.Home: SelectPart(false); break;
                case Keys.Right: case Keys.End: SelectPart(true); break;
                case Keys.Up: Step(1); break;
                case Keys.Down: Step(-1); break;
                case Keys.Enter: case Keys.Escape: ClearSelection(); break;
                default: base.OnKeyDown(e); return;
            }
            e.SuppressKeyPress = true;
        }
        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            if (e.KeyChar == ':') { SelectPart(true); e.Handled = true; return; }
            if (e.KeyChar < '0' || e.KeyChar > '9') { base.OnKeyPress(e); return; }
            e.Handled = true;
            int digit = e.KeyChar - '0', max = _minutes ? 59 : 23;
            int number = _firstDigit < 0 ? digit : _firstDigit * 10 + digit;
            if (number > max) { _firstDigit = -1; return; }
            bool finished = _firstDigit >= 0 || digit > max / 10;
            _firstDigit = finished ? -1 : digit;
            SetPart(number);
            if (finished && !_minutes) SelectPart(true);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            int w = TextRenderer.MeasureText(g, "00", Font, Size.Empty, Center).Width + 2;
            int gap = Math.Max(3, Height / 10);
            var hour = new Rectangle(Middle - w - gap, 0, w, Height);
            var minute = new Rectangle(Middle + gap, 0, w, Height);
            DrawSelection(g, _minutes ? minute : hour);
            Color ink = ActiveTextColor;
            TextRenderer.DrawText(g, Value.Hour.ToString("00"), Font, hour, ink, Center);
            TextRenderer.DrawText(g, ":", Font, new Rectangle(Middle - gap, 0, gap * 2, Height), ink, Center);
            TextRenderer.DrawText(g, Value.Minute.ToString("00"), Font, minute, ink, Center);
            Chevron(g, Height * .33f, -1);
            Chevron(g, Height * .67f, 1);
        }
    }
}

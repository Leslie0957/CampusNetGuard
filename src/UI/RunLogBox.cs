using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CampusNetGuard
{
    internal sealed class RunLogBox : TextBox
    {
        private const int EM_LINESCROLL = 0x00B6;

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr horizontal, IntPtr vertical);

        internal RunLogBox()
        {
            Multiline = true;
            ReadOnly = true;
            ScrollBars = ScrollBars.Vertical;
            BorderStyle = BorderStyle.None;
            BackColor = UiTheme.SurfaceRaised;
            ForeColor = UiTheme.InkSecondary;
            Font = UiTheme.CreateFont(UiTheme.SizeCaption, false);
            // The native multiline edit control rounds line spacing differently from Font.Height.
            using (var probe = new TextBox { Multiline = true, BorderStyle = BorderStyle.None, Font = Font, Text = "A\r\nB" })
            {
                int lineHeight = probe.GetPositionFromCharIndex(3).Y - probe.GetPositionFromCharIndex(0).Y;
                MinimumSize = new Size(0, 4 * (lineHeight > 0 ? lineHeight : Font.Height));
            }
        }

        internal void AppendEntry(string line)
        {
            string[] entries = Lines;
            if (entries.Length > 120)
            {
                string[] trimmed = new string[80];
                Array.Copy(entries, entries.Length - 80, trimmed, 0, 80);
                Lines = trimmed;
            }
            // A trailing newline would scroll a blank fourth row into view.
            AppendText(TextLength == 0 ? line : Environment.NewLine + line);
            ScrollToLatest();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (IsHandleCreated && TextLength > 0 && SelectionStart == TextLength) ScrollToLatest();
        }

        private void ScrollToLatest()
        {
            // ScrollToCaret alone can leave an unfocused, read-only control on an older entry.
            SendMessage(Handle, EM_LINESCROLL, IntPtr.Zero, new IntPtr(GetLineFromCharIndex(TextLength)));
        }
    }
}

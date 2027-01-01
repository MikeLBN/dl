// dl.exe - the floating widget's tooltip in dl's own look (a rounded card in the light or dark theme), in place of
// Windows' plain yellow-gray tooltip. First line semibold, the hint at the end dimmer.
// C# 5 only (built with the csc.exe that ships with Windows).
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Dl
{
    public class WidgetTip : Form
    {
        string[] lines = new string[0];
        readonly Font head = Theme.Semi(9f), body = Theme.UI(9f);

        public WidgetTip()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Theme.Card;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x00000080 /* WS_EX_TOOLWINDOW */ | 0x08000000 /* WS_EX_NOACTIVATE */ | 0x00000008 /* WS_EX_TOPMOST */ | 0x00000020 /* WS_EX_TRANSPARENT */;
                cp.ClassStyle |= 0x00020000;   // CS_DROPSHADOW
                return cp;
            }
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Windows 11: rounded corners like its own tooltips (Windows 10 keeps square ones)
            try { int round = 3; DwmSetWindowAttribute(Handle, 33, ref round, 4); } catch { }
        }

        static float Dpi { get { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX; } }
        int Pad { get { return (int)Math.Round(10 * Dpi / 96f); } }

        /// <summary>The lines to show; the window sizes itself to them.</summary>
        public void SetText(string text)
        {
            var next = (text ?? "").Replace("\r", "").Split('\n');
            if (string.Join("\n", next) == string.Join("\n", lines)) return;
            lines = next;
            int w = 0, h = 0, gap = (int)Math.Round(2 * Dpi / 96f);
            for (int i = 0; i < lines.Length; i++)
            {
                var s = TextRenderer.MeasureText(lines[i], i == 0 ? head : body, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                w = Math.Max(w, s.Width); h += s.Height + (i > 0 ? gap : 0);
            }
            Size = new Size(w + Pad * 2 + 2, h + Pad * 2);
            Invalidate();
        }

        /// <summary>Shows it next to the widget: above it, or below when there's no room, kept on the screen.</summary>
        public void ShowNear(Rectangle widget)
        {
            var work = Screen.FromRectangle(widget).WorkingArea;
            int gap = (int)Math.Round(8 * Dpi / 96f);
            int x = widget.Left + (widget.Width - Width) / 2;
            int y = widget.Top - Height - gap;
            if (y < work.Top) y = widget.Bottom + gap;
            x = Math.Max(work.Left, Math.Min(x, work.Right - Width));
            y = Math.Max(work.Top, Math.Min(y, work.Bottom - Height));
            Location = new Point(x, y);
            if (!Visible) Show();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Card);
            using (var pen = new Pen(Theme.CardBorder)) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            int y = Pad, gap = (int)Math.Round(2 * Dpi / 96f);
            for (int i = 0; i < lines.Length; i++)
            {
                bool first = i == 0, hint = i == lines.Length - 1 && lines.Length > 1;
                var f = first ? head : body;
                var sz = TextRenderer.MeasureText(lines[i], f, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, lines[i], f, new Point(Pad, y), hint ? Theme.Muted : Theme.Text, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                y += sz.Height + gap;
            }
        }

        /// <summary>For tests: the tooltip as a picture.</summary>
        public Bitmap Picture()
        {
            var bmp = new Bitmap(Width, Height);
            using (var g = Graphics.FromImage(bmp)) OnPaint(new PaintEventArgs(g, new Rectangle(0, 0, Width, Height)));
            return bmp;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { head.Dispose(); body.Dispose(); }
            base.Dispose(disposing);
        }
    }
}

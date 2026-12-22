// dl.exe - small custom-drawn controls (cards, flat progress bars, speed graph, log list) and the theme.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Dl
{
    public static class Theme
    {
        // light palette by default; Init() switches to dark when Windows (or settings.ini Theme=dark) says so
        public static bool Dark;
        public static Color Back = Color.FromArgb(0xF3, 0xF3, 0xF3);
        public static Color Card = Color.White;
        public static Color CardBorder = Color.FromArgb(0xE5, 0xE5, 0xE5);
        public static Color Text = Color.FromArgb(0x1B, 0x1B, 0x1B);
        public static Color Muted = Color.FromArgb(0x61, 0x61, 0x61);
        public static Color Track = Color.FromArgb(0xE3, 0xE3, 0xE3);
        public static Color Green = Color.FromArgb(0x10, 0x7C, 0x10);
        public static Color Amber = Color.FromArgb(0x9D, 0x5D, 0x00);
        public static Color Red = Color.FromArgb(0xC4, 0x2B, 0x1C);
        public static Color Gray = Color.FromArgb(0x61, 0x61, 0x61);
        public static Color Button = Color.White;
        public static Color ButtonBorder = Color.FromArgb(0xD1, 0xD1, 0xD1);
        public static Color Chip = Color.FromArgb(0xE6, 0xE6, 0xE6);
        public static Color ChipText = Color.FromArgb(0x3B, 0x3B, 0x3B);

        /// <summary>settings.ini Theme = system (default) | light | dark.  "system" follows Windows' app mode.</summary>
        public static void Init()
        {
            string pref = Settings.Get("Theme", "system").ToLowerInvariant();
            bool dark = pref == "dark";
            if (pref != "dark" && pref != "light")
            {
                try
                {
                    using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    {
                        object v = k != null ? k.GetValue("AppsUseLightTheme") : null;
                        dark = v is int && (int)v == 0;
                    }
                }
                catch { }
            }
            Dark = dark;
            if (!dark) return;
            Back = Color.FromArgb(0x20, 0x20, 0x20);
            Card = Color.FromArgb(0x2B, 0x2B, 0x2B);
            CardBorder = Color.FromArgb(0x3A, 0x3A, 0x3A);
            Text = Color.FromArgb(0xF3, 0xF3, 0xF3);
            Muted = Color.FromArgb(0xA8, 0xA8, 0xA8);
            Track = Color.FromArgb(0x45, 0x45, 0x45);
            Green = Color.FromArgb(0x6C, 0xCB, 0x5F);
            Amber = Color.FromArgb(0xF2, 0xC6, 0x61);
            Red = Color.FromArgb(0xFF, 0x99, 0xA4);
            Gray = Color.FromArgb(0xA8, 0xA8, 0xA8);
            Button = Color.FromArgb(0x37, 0x37, 0x37);
            ButtonBorder = Color.FromArgb(0x4A, 0x4A, 0x4A);
            Chip = Color.FromArgb(0x38, 0x38, 0x38);
            ChipText = Color.FromArgb(0xD8, 0xD8, 0xD8);
        }

        /// <summary>dl's accent: Windows blue (light) / light blue (dark).</summary>
        public static Color AccentColor { get { return Dark ? Color.FromArgb(0x4C, 0xC2, 0xFF) : Color.FromArgb(0x00, 0x67, 0xC0); } }

        /// <summary>Seeding (uploading a finished torrent) is shown in teal.</summary>
        public static Color SeedColor { get { return Dark ? Color.FromArgb(0x4C, 0xC9, 0xB0) : Color.FromArgb(0x0F, 0x7B, 0x6C); } }

        /// <summary>Text on an accent-coloured button: white on the darker light-mode accents, black on the bright dark-mode ones.</summary>
        public static Color OnAccent { get { return Dark ? Color.Black : Color.White; } }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);

        /// <summary>Dark title bar (Windows 10 2004+ / 11).</summary>
        public static void TitleBar(IntPtr hwnd)
        {
            if (!Dark) return;
            try { int on = 1; if (DwmSetWindowAttribute(hwnd, 20, ref on, 4) != 0) DwmSetWindowAttribute(hwnd, 19, ref on, 4); } catch { }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);

        /// <summary>Dark scroll bars / list visuals for a control (and a dark column header for list views).</summary>
        public static void DarkControl(Control c)
        {
            if (!Dark) return;
            Action apply = () =>
            {
                try
                {
                    SetWindowTheme(c.Handle, "DarkMode_Explorer", null);
                    if (c is ListView)
                    {
                        IntPtr header = SendMessage(c.Handle, 0x101F, IntPtr.Zero, IntPtr.Zero);   // LVM_GETHEADER
                        if (header != IntPtr.Zero) SetWindowTheme(header, "DarkMode_ItemsView", null);
                    }
                }
                catch { }
            };
            c.HandleCreated += (s, e) => apply();
            if (c.IsHandleCreated) apply();
        }

        // Windows 11 uses Segoe UI Variable; Windows 10 has Segoe UI
        static System.Collections.Generic.HashSet<string> families;
        static string FirstInstalled(params string[] names)
        {
            if (families == null)
            {
                families = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
                try { using (var ifc = new System.Drawing.Text.InstalledFontCollection()) foreach (var f in ifc.Families) families.Add(f.Name); } catch { }
            }
            foreach (var n in names) if (families.Contains(n)) return n;
            return names[names.Length - 1];
        }
        public static Font UI(float size) { return new Font(FirstInstalled("Segoe UI Variable Text", "Segoe UI"), size, FontStyle.Regular); }
        public static Font Semi(float size) { return new Font(FirstInstalled("Segoe UI Variable Text Semibold", "Segoe UI Semibold"), size, FontStyle.Regular); }
        /// <summary>Windows' own icon font (Segoe Fluent Icons on 11, Segoe MDL2 Assets on 10); null if neither is installed.</summary>
        public static Font Icons(float size)
        {
            string f = FirstInstalled("Segoe Fluent Icons", "Segoe MDL2 Assets", "");
            return f.Length == 0 ? null : new Font(f, size, FontStyle.Regular);
        }
        public const string GlyphPause = "\uE769", GlyphPlay = "\uE768", GlyphClose = "\uE711", GlyphRetry = "\uE72C", GlyphFolder = "\uE838", GlyphDown = "\uE896";
        public static Font Light(float size) { return new Font(FirstInstalled("Segoe UI Variable Display Light", "Segoe UI Light"), size, FontStyle.Regular); }

        public static GraphicsPath Rounded(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <summary>Window icon: rounded square in the accent colour with a white arrow down onto a line.</summary>
        public static Icon MakeIcon()
        {
            using (var bmp = new Bitmap(32, 32))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var b = new SolidBrush(AccentColor))
                    using (var path = Rounded(new RectangleF(1, 1, 30, 30), 6)) g.FillPath(b, path);
                    using (var w = new SolidBrush(Color.White))
                    {
                        g.FillRectangle(w, 13.5f, 6, 5, 10);
                        g.FillPolygon(w, new[] { new PointF(8.5f, 14.5f), new PointF(23.5f, 14.5f), new PointF(16, 22) });
                        g.FillRectangle(w, 8, 24, 16, 2.5f);
                    }
                }
                return Icon.FromHandle(bmp.GetHicon());
            }
        }
    }

    /// <summary>Form with the theme's colours and (in dark mode) a dark title bar.</summary>
    public class ThemedForm : Form
    {
        FormWindowState lastState = FormWindowState.Normal;
        public ThemedForm() { BackColor = Theme.Back; ForeColor = Theme.Text; }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.TitleBar(Handle); }

        // while the window is being resized, Windows paints all of it in one go (WS_EX_COMPOSITED): no smears from
        // rounded cards and labels painting one after another, no half-drawn controls. Afterwards everything is drawn fresh.
        const int GWL_EXSTYLE = -20, WS_EX_COMPOSITED = 0x02000000;
        public bool Composited { get; private set; }
        protected override void OnResizeBegin(EventArgs e) { base.OnResizeBegin(e); SetComposited(true); }
        protected override void OnResizeEnd(EventArgs e) { base.OnResizeEnd(e); SetComposited(false); Invalidate(true); }
        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            // maximize, restore and snapping don't send ResizeBegin/End
            if (WindowState != lastState) { lastState = WindowState; Invalidate(true); }
        }
        void SetComposited(bool on)
        {
            if (!IsHandleCreated) return;
            int ex = Native.GetWindowLong(Handle, GWL_EXSTYLE);
            Native.SetWindowLong(Handle, GWL_EXSTYLE, on ? ex | WS_EX_COMPOSITED : ex & ~WS_EX_COMPOSITED);
            Composited = on;
        }

        /// <summary>The smallest client area that shows every control whole (empty: no need).</summary>
        protected virtual Size ContentMinimum() { return Size.Empty; }

        /// <summary>Raises the minimum window size to what the controls need at this display scaling (never past the screen).</summary>
        public void ApplyContentMinimum()
        {
            var c = ContentMinimum();
            if (c.IsEmpty) return;
            var border = Size - ClientSize;
            var work = Screen.FromControl(this).WorkingArea;
            int w = Math.Min(work.Width, Math.Max(MinimumSize.Width, c.Width + border.Width));
            int h = Math.Min(work.Height, Math.Max(MinimumSize.Height, c.Height + border.Height));
            MinimumSize = new Size(w, h);
        }
    }

    /// <summary>White rounded card on the grey window background.</summary>
    public class Card : Panel
    {
        public Card()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Theme.Back;
            Padding = new Padding(16, 12, 16, 12);
            Margin = new Padding(0, 10, 0, 0);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var path = Theme.Rounded(r, 8))
            using (var b = new SolidBrush(Theme.Card))
            using (var pen = new Pen(Theme.CardBorder))
            {
                e.Graphics.FillPath(b, path);
                e.Graphics.DrawPath(pen, path);
            }
        }
    }

    public enum BarState { Normal = 1, Error = 2, Paused = 3 }

    /// <summary>Rounded progress bar in the mode's colour (red on error, yellow when paused).</summary>
    public class FlatBar : Control
    {
        double value;
        Color barColor = Theme.AccentColor;
        BarState state = BarState.Normal;
        public FlatBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Theme.Card;
        }
        public double Value
        {
            get { return value; }
            set { double v = Math.Max(0, Math.Min(100, value)); if (Math.Abs(v - this.value) > 0.01) { this.value = v; Invalidate(); } }
        }
        public void SetColor(Color c) { if (c == barColor) return; barColor = c; Invalidate(); }
        public void SetState(BarState s) { if (s == state) return; state = s; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            float rad = Height / 2f;
            using (var track = Theme.Rounded(new RectangleF(0, 0, Width - 1, Height - 1), rad))
            using (var b = new SolidBrush(Theme.Track)) g.FillPath(b, track);
            float w = (float)((Width - 1) * value / 100.0);
            Color c = state == BarState.Error ? Theme.Red : state == BarState.Paused ? Theme.Amber : barColor;
            if (w > 0.5f)
                using (var bar = Theme.Rounded(new RectangleF(0, 0, Math.Max(w, Height), Height - 1), rad))
                using (var b = new SolidBrush(c)) g.FillPath(b, bar);
        }
    }

    /// <summary>Speed history - newest sample at the right edge, older ones scroll off to the left.</summary>
    public class SpeedGraph : Control
    {
        public readonly List<double> Samples = new List<double>();
        public int MaxPoints = 300;
        public Color Accent = Theme.AccentColor;
        public SpeedGraph()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Theme.Card;
        }
        public void Add(double v) { Samples.Add(v); if (Samples.Count > MaxPoints) Samples.RemoveAt(0); Invalidate(); }
        public void Clear() { Samples.Clear(); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            using (var bg = Theme.Rounded(new RectangleF(0, 0, Width - 1, Height - 1), 4))
            using (var b = new SolidBrush(Color.FromArgb(14, Accent))) g.FillPath(b, bg);
            int n = Samples.Count;
            if (n < 2) return;
            double max = 1;
            foreach (var s in Samples) if (s > max) max = s;
            float h = Height - 1, w = Width - 1;
            float step = w / (MaxPoints - 1);
            float x0 = w - (n - 1) * step;
            var pts = new PointF[n];
            for (int i = 0; i < n; i++) pts[i] = new PointF(x0 + i * step, (float)(h - Samples[i] / max * (h - 8)));
            var fill = new PointF[n + 2];
            fill[0] = new PointF(x0, h);
            Array.Copy(pts, 0, fill, 1, n);
            fill[n + 1] = new PointF(w, h);
            using (var b = new SolidBrush(Color.FromArgb(52, Accent))) g.FillPolygon(b, fill);
            using (var pen = new Pen(Accent, 1.6f) { LineJoin = LineJoin.Round }) g.DrawLines(pen, pts);
        }
    }

    /// <summary>Log list: coloured glyph + wrapped text per line.</summary>
    public class LogView : ListBox
    {
        readonly List<LogEntry> all = new List<LogEntry>();
        readonly Font bold;
        int lastWidth;
        public LogView()
        {
            DrawMode = DrawMode.OwnerDrawVariable;
            BorderStyle = BorderStyle.None;
            IntegralHeight = false;
            BackColor = Theme.Card;
            SelectionMode = SelectionMode.None;
            ForeColor = Theme.Text;
            Font = Theme.UI(9f);
            bold = Theme.Semi(9f);
            Theme.DarkControl(this);
        }

        public void Append(LogEntry e)
        {
            all.Add(e);
            if (all.Count > 3000) { all.RemoveAt(0); Items.RemoveAt(0); }
            Items.Add(e);
            TopIndex = Math.Max(0, Items.Count - 1);
        }

        static string Glyph(LogKind k)
        {
            switch (k)
            {
                case LogKind.Ok: return "✔";
                case LogKind.Err: return "✖";
                case LogKind.Warn: return "⚠";
                case LogKind.Head: return "▶";
                default: return "•";
            }
        }
        static Color GlyphColor(LogKind k)
        {
            switch (k)
            {
                case LogKind.Ok: return Theme.Green;
                case LogKind.Err: return Theme.Red;
                case LogKind.Warn: return Theme.Amber;
                case LogKind.Head: return Theme.Text;
                default: return Theme.Muted;
            }
        }

        int GlyphWidth { get { return (int)(Font.Height * 1.5); } }

        protected override void OnMeasureItem(MeasureItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count) return;
            var entry = (LogEntry)Items[e.Index];
            var f = entry.Kind == LogKind.Head ? bold : Font;
            int w = Math.Max(50, ClientSize.Width - GlyphWidth - 4);
            var sz = TextRenderer.MeasureText(entry.Text, f, new Size(w, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix);
            e.ItemHeight = Math.Min(255, sz.Height + (entry.Kind == LogKind.Head ? 12 : 4));
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            using (var b = new SolidBrush(BackColor)) e.Graphics.FillRectangle(b, e.Bounds);
            if (e.Index < 0 || e.Index >= Items.Count) return;
            var entry = (LogEntry)Items[e.Index];
            var f = entry.Kind == LogKind.Head ? bold : Font;
            int top = e.Bounds.Top + (entry.Kind == LogKind.Head ? 9 : 2);
            TextRenderer.DrawText(e.Graphics, Glyph(entry.Kind), f, new Point(e.Bounds.Left, top), GlyphColor(entry.Kind), TextFormatFlags.NoPrefix);
            var r = new Rectangle(e.Bounds.Left + GlyphWidth, top, e.Bounds.Width - GlyphWidth - 4, e.Bounds.Bottom - top);
            TextRenderer.DrawText(e.Graphics, entry.Text, f, r, entry.Kind == LogKind.Err ? Theme.Red : Theme.Text,
                                  TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix);
        }

        System.Windows.Forms.Timer remeasure;

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Invalidate();
            if (ClientSize.Width == lastWidth) return;
            // re-measure the wrapped lines for the new width once the width stops changing (not on every step of a drag)
            if (remeasure == null)
            {
                remeasure = new System.Windows.Forms.Timer { Interval = 120 };
                remeasure.Tick += (s, x) => { remeasure.Stop(); Remeasure(); };
            }
            remeasure.Stop(); remeasure.Start();
        }

        public void Remeasure()
        {
            if (ClientSize.Width == lastWidth) return;
            lastWidth = ClientSize.Width;
            bool atEnd = Items.Count == 0 || TopIndex + 1 >= Items.Count - Math.Max(1, ClientSize.Height / Math.Max(1, Font.Height));
            int top = TopIndex;
            BeginUpdate();
            Items.Clear();
            foreach (var x in all) Items.Add(x);
            if (Items.Count > 0) TopIndex = atEnd ? Items.Count - 1 : Math.Min(top, Items.Count - 1);
            EndUpdate();
        }

        protected override void Dispose(bool disposing) { if (disposing) { bold.Dispose(); if (remeasure != null) remeasure.Dispose(); } base.Dispose(disposing); }
    }

    /// <summary>Label that never wraps and shows "..." when the text is too long.</summary>
    public class LineLabel : Label
    {
        public LineLabel(Font font, Color color, int height)
        {
            Font = font; ForeColor = color; AutoSize = false; AutoEllipsis = true; Height = height;
            Dock = DockStyle.Top; UseMnemonic = false; BackColor = Color.Transparent;
            TextAlign = ContentAlignment.MiddleLeft;
        }
    }
}

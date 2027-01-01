// dl.exe - the floating progress widget: a small round window shown while no dl window is in focus (also while dl
// downloads in the background). Inner thick ring = all the downloads, outer thin ring = the fastest one, speed in the middle.
// Drawn as a per-pixel-alpha layered window so the circle has smooth edges; it never takes the focus.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Dl
{
    /// <summary>What the widget shows. Pct and FilePct are 0..100; FilePct below 0 = no current file.</summary>
    public class WidgetState
    {
        public double Pct, FilePct = -1, Speed;
        public bool Paused, Measuring;
        public BarState Bar = BarState.Normal;
        public Color Accent = Theme.AccentColor;
    }

    public class ProgressWidget : Form
    {
        public const int BaseSize = 84;           // diameter at 100 % scaling
        public static bool IsOn { get { return Settings.GetBool("Widget", true); } set { Settings.SetBool("Widget", value); } }

        public event EventHandler Clicked;
        WidgetState state = new WidgetState();
        // the tooltip in dl's own look, shown after the pointer rests on the widget for 400 ms
        readonly WidgetTip tip = new WidgetTip();
        readonly Timer hoverTimer = new Timer { Interval = 400 };
        string tipText = "";
        int tipAt;
        bool hovering;
        Point downAt, formAt;
        bool down, dragged;

        public ProgressWidget()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            // topmost comes from WS_EX_TOPMOST below: setting TopMost here makes WinForms activate the window when it's shown
            Text = "dl progress";
            int px = Px;
            Size = new Size(px, px);
            Location = StartLocation(Size);
            hoverTimer.Tick += (o, e) => { hoverTimer.Stop(); if (hovering && !down) { tip.SetText(tipText); tip.ShowNear(Bounds); } };
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovering = true; hoverTimer.Stop(); hoverTimer.Start(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovering = false; hoverTimer.Stop(); tip.Hide(); }
        protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (!Visible) { hovering = false; hoverTimer.Stop(); tip.Hide(); } }

        /// <summary>Diameter in pixels for the current screen scaling.</summary>
        public static int Px { get { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return (int)Math.Round(BaseSize * g.DpiX / 96f); } }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x00080000 /* WS_EX_LAYERED */ | 0x00000080 /* WS_EX_TOOLWINDOW */ | 0x08000000 /* WS_EX_NOACTIVATE */ | 0x00000008 /* WS_EX_TOPMOST */;
                return cp;
            }
        }

        const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_MOUSEACTIVATE) { m.Result = (IntPtr)MA_NOACTIVATE; return; }
            base.WndProc(ref m);
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Redraw(); }

        /// <summary>New values (3 times a second). Redraws only when something visible changed.</summary>
        public void SetState(WidgetState s, string tooltip)
        {
            bool changed = Differs(state, s);
            state = s;
            if (changed && IsHandleCreated) Redraw();
            // the text changes every few hundred ms (bytes done); once a second is plenty and doesn't flicker
            if (tooltip != tipText && (tipText.Length == 0 || unchecked(Environment.TickCount - tipAt) >= 1000))
            {
                tipText = tooltip; tipAt = Environment.TickCount;
                if (tip.Visible) { tip.SetText(tooltip); tip.ShowNear(Bounds); }
            }
        }

        static bool Differs(WidgetState a, WidgetState b)
        {
            return Math.Abs(a.Pct - b.Pct) >= 0.2 || Math.Abs(a.FilePct - b.FilePct) >= 0.2 || CenterText(a) != CenterText(b)
                || a.Paused != b.Paused || a.Bar != b.Bar || a.Accent != b.Accent || a.Measuring != b.Measuring;
        }

        // ------------------------------------------------------------------ position: remembered, always kept on a screen
        /// <summary>The saved spot, or the bottom-right corner of the main screen's work area; always pulled fully onto a screen.</summary>
        public static Point StartLocation(Size size)
        {
            var areas = new List<Rectangle>();
            foreach (var s in Screen.AllScreens) areas.Add(s.WorkingArea);
            int x = Settings.GetInt("Widget.X", int.MinValue), y = Settings.GetInt("Widget.Y", int.MinValue);
            Point? saved = x == int.MinValue || y == int.MinValue ? (Point?)null : new Point(x, y);
            return Place(saved, size, areas, Screen.PrimaryScreen.WorkingArea, (int)Math.Round(24 * size.Width / (double)BaseSize));
        }

        /// <summary>Where the widget goes: the saved spot moved fully onto the screen it overlaps most (or the nearest one);
        /// without a saved spot, the bottom-right corner of the main work area with a margin.</summary>
        public static Point Place(Point? saved, Size size, IList<Rectangle> areas, Rectangle primary, int margin)
        {
            if (saved == null || areas.Count == 0) return new Point(primary.Right - margin - size.Width, primary.Bottom - margin - size.Height);
            var r = new Rectangle(saved.Value, size);
            Rectangle best = areas[0]; long bestScore = long.MinValue;
            foreach (var a in areas)
            {
                var i = Rectangle.Intersect(a, r);
                long score = i.Width > 0 && i.Height > 0 ? (long)i.Width * i.Height : -Distance(a, r);
                if (score > bestScore) { bestScore = score; best = a; }
            }
            int x = Math.Max(best.Left, Math.Min(best.Right - size.Width, r.X));
            int y = Math.Max(best.Top, Math.Min(best.Bottom - size.Height, r.Y));
            return new Point(x, y);
        }

        static long Distance(Rectangle a, Rectangle r)
        {
            long dx = Math.Max(0, Math.Max(a.Left - r.Right, r.Left - a.Right));
            long dy = Math.Max(0, Math.Max(a.Top - r.Bottom, r.Top - a.Bottom));
            return dx * dx + dy * dy;
        }

        /// <summary>Before showing: back to the saved spot, in case a screen was unplugged or the resolution changed.</summary>
        public void KeepOnScreen() { Location = StartLocation(Size); }

        // ------------------------------------------------------------------ mouse: click opens the downloads, drag moves
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            down = true; dragged = false; downAt = Cursor.Position; formAt = Location;
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!down) return;
            var p = Cursor.Position;
            int dx = p.X - downAt.X, dy = p.Y - downAt.Y;
            if (!dragged && (Math.Abs(dx) > SystemInformation.DragSize.Width / 2 || Math.Abs(dy) > SystemInformation.DragSize.Height / 2)) { dragged = true; hoverTimer.Stop(); tip.Hide(); }
            if (dragged) Location = new Point(formAt.X + dx, formAt.Y + dy);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!down || e.Button != MouseButtons.Left) return;
            down = false; Capture = false;
            if (dragged)
            {
                var areas = new List<Rectangle>();
                foreach (var s in Screen.AllScreens) areas.Add(s.WorkingArea);
                Location = Place(Location, Size, areas, Screen.PrimaryScreen.WorkingArea, 0);
                Settings.Set("Widget.X", Location.X.ToString()); Settings.Set("Widget.Y", Location.Y.ToString());
            }
            else if (Clicked != null) Clicked(this, EventArgs.Empty);
        }

        /// <summary>The hover text: how many run and wait, how far all of them are, the fastest download and the speed.</summary>
        public static string TooltipText(int running, int waiting, int paused, double pct, string sizes, string eta, string fileName, string fileInfo, double speed)
        {
            const string dot = " \u00B7 ";
            var lines = new List<string>();
            var head = new List<string>();
            if (running > 0) head.Add(running + " downloading");
            if (waiting > 0) head.Add(waiting + " waiting");
            if (paused > 0) head.Add(paused + " paused");
            lines.Add("dl" + dot + (head.Count > 0 ? string.Join(", ", head) : "nothing running") + dot + Math.Floor(Math.Max(0, Math.Min(100, pct))).ToString("N0") + "%");
            var prog = new List<string>();
            if (!string.IsNullOrEmpty(sizes)) prog.Add(sizes);
            if (!string.IsNullOrEmpty(eta)) prog.Add(eta);
            if (prog.Count > 0) lines.Add(string.Join(dot, prog));
            if (running == 0 && waiting == 0 && paused > 0) lines.Add("Paused");
            if (!string.IsNullOrEmpty(fileName)) lines.Add("Now: " + fileName + (string.IsNullOrEmpty(fileInfo) ? "" : dot + fileInfo));
            if (speed > 0) lines.Add("Speed: " + Util.Size(speed) + "/s");
            lines.Add("Click to open the downloads, drag to move");
            return string.Join("\n", lines);
        }

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr hwnd, out int pid);

        static readonly int OwnPid = System.Diagnostics.Process.GetCurrentProcess().Id;

        /// <summary>True when the window in front belongs to this dl (the downloads, the shelf, a question box, a folder picker...).</summary>
        public static bool DlHasFocus()
        {
            int pid;
            IntPtr h = GetForegroundWindow();
            if (h == IntPtr.Zero) return false;
            GetWindowThreadProcessId(h, out pid);
            return pid == OwnPid;
        }

        /// <summary>Shown only while something runs or waits, the setting is on and no dl window has the focus.</summary>
        public static bool Shows(bool enabled, bool dlWindowActive, bool busy) { return enabled && busy && !dlWindowActive; }

        // ------------------------------------------------------------------ drawing
        // the middle always uses these two sizes, whatever it says, so the text never changes size
        public const float NumberPt = 12f, WordPt = 7.5f;

        /// <summary>The middle of the widget: a number and the word under it. Speed: "48.2" "MB/s"; before any speed: "37" "%";
        /// paused: "55" "paused"; measuring: "..." and nothing.</summary>
        public static void CenterParts(WidgetState s, out string number, out string word)
        {
            string pct = Math.Floor(Math.Max(0, Math.Min(100, s.Pct))).ToString("0");
            if (s.Paused) { number = pct; word = "paused"; return; }
            if (s.Speed > 0) { SpeedParts(s.Speed, out number, out word); return; }
            if (s.Measuring) { number = "..."; word = ""; return; }
            number = pct; word = "%";
        }

        public static string CenterText(WidgetState s) { string n, w; CenterParts(s, out n, out w); return w.Length > 0 ? n + " " + w : n; }

        /// <summary>A speed in at most three digits: 0.98, 48.2, 812 (the unit moves up instead of the number growing).</summary>
        public static void SpeedParts(double bytesPerSecond, out string number, out string unit)
        {
            string[] units = { "B/s", "KB/s", "MB/s", "GB/s", "TB/s" };
            double v = Math.Max(0, bytesPerSecond);
            int u = 0;
            while (u < units.Length - 1 && Math.Round(v) >= 1000) { v /= 1024; u++; }
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            number = v < 10 ? (u == 0 ? v.ToString("0", ci) : v.ToString("0.00", ci)) : v < 100 ? v.ToString("0.0", ci) : v.ToString("0", ci);
            if (number == "1000") number = "999";
            unit = units[u];
        }

        /// <summary>For tests: the number fits inside the inner ring at this size (pixels).</summary>
        public static bool TextFits(string number, int px)
        {
            float k = px / (float)BaseSize;
            float outerW = 3.5f * k, outerInset = 1.5f * k + 5f * k, innerW = 7f * k, innerInset = outerInset + outerW + 3f * k;
            float inner = px - 2 * (innerInset + innerW) - 4 * k;
            using (var bmp = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(bmp))
            using (var f = Theme.Semi(NumberPt * k / ScaleOf(g)))
                return g.MeasureString(number, f).Width <= inner;
        }

        /// <summary>The widget as a picture with transparent corners (also used by the tests).</summary>
        public static Bitmap Render(WidgetState s, int px)
        {
            float k = px / (float)BaseSize;
            var bmp = new Bitmap(px, px, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                Color ring = s.Bar == BarState.Error ? Theme.Red : s.Paused || s.Bar == BarState.Paused ? Theme.Amber : s.Accent;
                float edge = 1.5f * k;
                var disc = new RectangleF(edge, edge, px - 2 * edge - 1, px - 2 * edge - 1);
                using (var b = new SolidBrush(Color.FromArgb(Theme.Dark ? 245 : 250, Theme.Card))) g.FillEllipse(b, disc);
                using (var p = new Pen(Theme.Dark ? Theme.CardBorder : Color.FromArgb(0xD0, 0xD0, 0xD0), 1f * k)) g.DrawEllipse(p, disc);

                // outer thin ring: current file
                float outerW = 3.5f * k, outerInset = edge + 5f * k;
                DrawRing(g, px, outerInset, outerW, s.FilePct < 0 ? 0 : s.FilePct, Color.FromArgb(Theme.Dark ? 90 : 120, Theme.Track.R, Theme.Track.G, Theme.Track.B), Lighter(ring));
                // inner thick ring: the whole operation
                float innerW = 7f * k, innerInset = outerInset + outerW + 3f * k;
                DrawRing(g, px, innerInset, innerW, s.Pct, Theme.Track, ring);

                // the middle: a number above, its word below, always at the same two sizes and the same places
                string number, word;
                CenterParts(s, out number, out word);
                using (var f1 = Theme.Semi(NumberPt * k / ScaleOf(g)))
                using (var f2 = Theme.UI(WordPt * k / ScaleOf(g)))
                using (var tb = new SolidBrush(s.Paused ? Theme.Amber : Theme.Text))
                using (var mb = new SolidBrush(s.Paused ? Theme.Amber : Theme.Muted))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                {
                    float cy = px / 2f, h1 = f1.GetHeight(g), h2 = f2.GetHeight(g);
                    float y0 = cy - (h1 + h2 - 2 * k) / 2f;
                    g.DrawString(number, f1, tb, new RectangleF(0, y0, px, h1), sf);
                    if (word.Length > 0) g.DrawString(word, f2, mb, new RectangleF(0, y0 + h1 - 2 * k, px, h2), sf);
                }
            }
            return bmp;
        }

        static float ScaleOf(Graphics g) { return g.DpiY / 72f * 72f / 96f; }   // font points are scaled by the bitmap's DPI (96 for a new bitmap)

        static Color Lighter(Color c) { return Theme.Dark ? ControlPaint.Light(c, 0.3f) : ControlPaint.Light(c, 0.25f); }

        static void DrawRing(Graphics g, int px, float inset, float width, double pct, Color track, Color fill)
        {
            float o = inset + width / 2f;
            var r = new RectangleF(o, o, px - 2 * o - 1, px - 2 * o - 1);
            using (var p = new Pen(track, width)) g.DrawEllipse(p, r);
            double v = Math.Max(0, Math.Min(100, pct));
            if (v <= 0.2) return;
            using (var p = new Pen(fill, width) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawArc(p, r, -90f, (float)(360.0 * v / 100.0));
        }

        void Redraw()
        {
            using (var bmp = Render(state, Width))
                SetBitmap(bmp);
        }

        // ------------------------------------------------------------------ layered window plumbing
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; public POINT(int x, int y) { X = x; Y = y; } }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int Cx, Cy; public SIZE(int x, int y) { Cx = x; Cy = y; } }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLENDFUNCTION { public byte Op, Flags, Alpha, Format; }
        [DllImport("user32.dll", SetLastError = true)] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pprSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);

        void SetBitmap(Bitmap bmp)
        {
            IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), hbmp = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                hbmp = bmp.GetHbitmap(Color.FromArgb(0));      // premultiplied 32-bit for UpdateLayeredWindow
                old = SelectObject(mem, hbmp);
                var size = new SIZE(bmp.Width, bmp.Height);
                var src = new POINT(0, 0);
                var dst = new POINT(Left, Top);
                var blend = new BLENDFUNCTION { Op = 0 /* AC_SRC_OVER */, Flags = 0, Alpha = 255, Format = 1 /* AC_SRC_ALPHA */ };
                UpdateLayeredWindow(Handle, screen, ref dst, ref size, mem, ref src, 0, ref blend, 2 /* ULW_ALPHA */);
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, screen);
                if (hbmp != IntPtr.Zero) { SelectObject(mem, old); DeleteObject(hbmp); }
                DeleteDC(mem);
            }
        }

        protected override void OnPaint(PaintEventArgs e) { }
        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { hoverTimer.Dispose(); tip.Dispose(); }
            base.Dispose(disposing);
        }
    }
}

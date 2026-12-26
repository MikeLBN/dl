// dl.exe - the list of downloads: running ones, the queue in its order, finished ones. Each row has its name, a thin
// colored bar, a line with size, speed and time left, and two buttons (pause / resume / retry / open folder, and x).
// C# 5 only (built with the csc.exe that ships with Windows).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace Dl
{
    public class DownloadList : ListBox
    {
        /// <summary>A button or menu item: pause, resume, cancel, forget, retry, folder, open, copy, top, up, down, bottom.</summary>
        public event Action<Download, string> ActionClicked;

        readonly Dictionary<string, Download> rows = new Dictionary<string, Download>();
        readonly Font bold, small;
        readonly Font icons;
        readonly ToolTip tip = new ToolTip { InitialDelay = 500, ReshowDelay = 100 };
        int hover = -1, hoverButton = -1;
        string order = "";

        public DownloadList()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            BorderStyle = BorderStyle.None;
            IntegralHeight = false;
            BackColor = Theme.Card;
            ForeColor = Theme.Text;
            SelectionMode = SelectionMode.None;
            Font = Theme.UI(9.75f);
            bold = Theme.Semi(9.75f);
            small = Theme.UI(8.25f);
            icons = Theme.Icons(10f);
            ItemHeight = 58;
            Theme.DarkControl(this);
        }

        public void FitRowHeight(float scale) { ItemHeight = Math.Max((int)Math.Round(58 * scale), Font.Height + small.Height + (int)Math.Round(26 * scale)); }

        public int Count { get { return Items.Count; } }

        /// <summary>New readings from aria2. The rows are only rebuilt when the order changed; otherwise just repainted.</summary>
        public void SetRows(List<Download> list)
        {
            rows.Clear();
            foreach (var d in list) rows[d.Gid] = d;
            string sig = string.Join(",", list.Select(d => d.Gid));
            if (sig != order)
            {
                order = sig;
                int top = TopIndex;
                BeginUpdate();
                Items.Clear();
                foreach (var d in list) Items.Add(d.Gid);
                if (Items.Count > 0) TopIndex = Math.Max(0, Math.Min(top, Items.Count - 1));
                EndUpdate();
                hover = -1; hoverButton = -1;
            }
            else
            {
                // same rows: repaint only the ones whose picture changed (progress, speed, status) - no flashing
                for (int i = 0; i < Items.Count; i++)
                {
                    Download d;
                    if (!rows.TryGetValue((string)Items[i], out d)) continue;
                    string was;
                    if (painted.TryGetValue(d.Gid, out was) && was == Look(d, i)) continue;
                    var r = GetItemRectangle(i);
                    if (r.IntersectsWith(ClientRectangle)) { Invalidate(r); RowRepaints++; }
                }
            }
            if (painted.Count > Items.Count * 2 + 50) painted.Clear();
        }

        /// <summary>For tests: how many rows SetRows asked to repaint because something on them changed.</summary>
        public int RowRepaints;
        readonly Dictionary<string, string> painted = new Dictionary<string, string>();

        /// <summary>Everything a row shows, as text: when it's the same as last time, the row isn't repainted.</summary>
        string Look(Download d, int index)
        {
            string right, info;
            Describe(d, out right, out info);
            double pct = d.IsComplete || d.IsSeeding ? 100 : d.Pct;
            return d.Status + "|" + d.IsSeeding + "|" + d.Name + "|" + right + "|" + info + "|" + Math.Round(pct * 4) + "|" + (index == hover ? hoverButton : -2);
        }

        public Download RowAt(int i) { if (i < 0 || i >= Items.Count) return null; Download d; return rows.TryGetValue((string)Items[i], out d) ? d : null; }

        // ------------------------------------------------------------------ what a row says
        /// <summary>Right-hand word and the info line of a row. <paramref name="place"/> is the place in the queue (0 = next).</summary>
        public static void Describe(Download d, out string right, out string info)
        {
            string dot = Util.Dot.Trim().Length > 0 ? " \u00B7 " : " - ";
            var parts = new List<string>();
            right = ""; info = "";
            if (d.IsSeeding)
            {
                right = "Seeding";
                parts.Add(Util.Size(d.Total));
                parts.Add(d.UpSpeed > 0 ? "sharing at " + Util.Size(d.UpSpeed) + "/s" : "sharing with others");
                if (d.Uploaded > 0) parts.Add(Util.Size(d.Uploaded) + " shared");
                string stats = Core.StatsLine(d);
                if (stats.Length > 0) parts.Add(stats);
            }
            else if (d.IsActive)
            {
                if (d.IsMetadata) { right = ""; parts.Add("Getting the torrent's details from peers"); parts.Add(d.Connections > 0 ? Peers(d) : "looking for peers"); }
                else
                {
                    right = d.Total > 0 ? Math.Floor(d.Pct).ToString("N0") + "%" : "";
                    parts.Add(d.Total > 0 ? Util.Size(d.Done) + " of " + Util.Size(d.Total) : d.Done > 0 ? Util.Size(d.Done) : "Connecting\u2026");
                    if (d.Speed > 0)
                    {
                        parts.Add(Util.Size(d.Speed) + "/s");
                        if (d.Total > d.Done) parts.Add(Util.Eta((d.Total - d.Done) / (double)d.Speed));
                    }
                    else if (d.IsTorrent && d.Connections == 0) parts.Add("looking for peers");
                    else if (d.Done > 0 || d.Total > 0) parts.Add("waiting for data");
                    if (d.Connections > 0) parts.Add(d.IsTorrent ? Peers(d) : Fmt.Count(d.Connections, "connection", "connections"));
                    if (Schedule.Has(d.Gid) && Schedule.Stop.Length > 0) parts.Add("pauses at " + Schedule.Stop);
                }
            }
            else if (d.IsWaiting)
            {
                right = "Waiting";
                parts.Add(d.Position <= 0 ? "Next in line" : Ordinal(d.Position + 1) + " in line");
                long size = Core.SizeOf(d);
                if (size > 0) parts.Add(d.Done > 0 ? Util.Size(d.Done) + " of " + Util.Size(size) : Util.Size(size));
            }
            else if (d.IsPaused && Schedule.Has(d.Gid))
            {
                right = "Scheduled";
                parts.Add("Starts at " + Schedule.Start + (Schedule.Stop.Length > 0 ? ", pauses at " + Schedule.Stop : ""));
                long size = Core.SizeOf(d);
                if (size > 0) parts.Add(d.Done > 0 ? Util.Size(d.Done) + " of " + Util.Size(size) : Util.Size(size));
            }
            else if (d.IsPaused)
            {
                right = "Paused";
                long size = Core.SizeOf(d);
                parts.Add(size > 0 ? Util.Size(d.Done) + " of " + Util.Size(size) : d.Done > 0 ? Util.Size(d.Done) : "Not started yet");
            }
            else if (d.IsComplete)
            {
                right = "Done";
                string stats = Core.StatsLine(d);
                if (stats.Length > 0) parts.Add(stats);
                else if (d.Total > 0) parts.Add(Util.Size(d.Total));
                parts.Add("in " + d.Dir.Replace('/', '\\'));
            }
            else if (d.IsSkipped && Core.IsAsking(d.Gid)) { right = "Already there"; parts.Add("A file with this name is in " + d.Dir.Replace('/', '\\') + " - waiting for your answer"); }
            else if (d.IsSkipped) { right = "Skipped"; parts.Add("Already in " + d.Dir.Replace('/', '\\')); }
            else if (d.IsError) { right = "Failed"; parts.Add(Download.ErrorText(d.ErrorCode, d.ErrorMessage)); }
            else if (d.IsRemoved) { right = "Cancelled"; }
            info = string.Join(dot, parts);
        }

        /// <summary>"12 peers (9 seeders)".</summary>
        public static string Peers(Download d)
        {
            string p = Fmt.Count(d.Connections, "peer", "peers");
            if (d.Seeders > 0) p += " (" + Fmt.Count(d.Seeders, "seeder", "seeders") + ")";
            return p;
        }

        public static string Ordinal(int n)
        {
            int t = n % 100;
            string suf = t >= 11 && t <= 13 ? "th" : n % 10 == 1 ? "st" : n % 10 == 2 ? "nd" : n % 10 == 3 ? "rd" : "th";
            return n + suf;
        }

        /// <summary>The two buttons of a row (left one may be null): what they do.</summary>
        public static string[] Buttons(Download d)
        {
            if (d.IsSeeding) return new[] { "folder", "forget" };
            if (d.IsActive || d.IsWaiting) return new[] { "pause", "cancel" };
            if (d.IsPaused) return new[] { "resume", "cancel" };
            if (d.IsComplete || d.IsSkipped) return new[] { "folder", "forget" };
            if (d.IsError || d.IsRemoved) return new[] { d.Uris.Count > 0 || d.IsTorrent ? "retry" : null, "forget" };
            return new[] { null, "forget" };
        }

        static string ButtonTip(string a)
        {
            switch (a)
            {
                case "pause": return "Pause";
                case "resume": return "Resume";
                case "cancel": return "Cancel this download (the part already downloaded is deleted)";
                case "forget": return "Remove from the list (the file stays)";
                case "retry": return "Try again";
                case "folder": return "Show in folder";
            }
            return "";
        }

        static Color StateColor(Download d)
        {
            if (d.IsSkipped) return Core.IsAsking(d.Gid) ? Theme.Amber : Theme.Gray;
            if (d.IsError) return Theme.Red;
            if (d.IsPaused) return Schedule.Has(d.Gid) ? Theme.AccentColor : Theme.Amber;
            if (d.IsComplete) return Theme.Green;
            if (d.IsSeeding) return Theme.SeedColor;
            if (d.IsRemoved) return Theme.Gray;
            return Theme.AccentColor;
        }

        // ------------------------------------------------------------------ drawing
        Rectangle ButtonRect(Rectangle row, int which)
        {
            int s = Math.Min(row.Height - 16, Font.Height + 12);
            int right = row.Right - 4 - (1 - which) * (s + 4);
            return new Rectangle(right - s, row.Top + (row.Height - s) / 2, s, s);
        }

        // Windows erases a list's background before it draws the rows, which shows as a flash on every update.
        // dl paints every row completely itself, so only the empty part below the rows is erased.
        const int WM_ERASEBKGND = 0x14;
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_ERASEBKGND)
            {
                try
                {
                    int used = Items.Count > 0 ? GetItemRectangle(Items.Count - 1).Bottom : 0;
                    if (used < ClientSize.Height)
                        using (var g = Graphics.FromHdc(m.WParam))
                        using (var b = new SolidBrush(BackColor)) g.FillRectangle(b, 0, Math.Max(0, used), ClientSize.Width, ClientSize.Height - Math.Max(0, used));
                }
                catch { }
                m.Result = (IntPtr)1;
                return;
            }
            base.WndProc(ref m);
        }

        // a list box only repaints the newly uncovered strip when it grows; the percentage and the buttons sit at the
        // right edge, so the whole list is drawn again whenever its size changes
        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Invalidate(); }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Bounds.Width <= 0 || e.Bounds.Height <= 0) return;
            // each row is drawn off-screen first and then shown in one go
            using (var buf = BufferedGraphicsManager.Current.Allocate(e.Graphics, e.Bounds))
            {
                DrawRow(buf.Graphics, e.Index, e.Bounds);
                buf.Render(e.Graphics);
            }
        }

        // a row is drawn into a buffer that is offset to the row's place: text has to follow that offset,
        // or every row but the first loses its text and buttons
        const TextFormatFlags InBuffer = TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.PreserveGraphicsClipping;

        void DrawRow(Graphics g, int index, Rectangle row)
        {
            using (var b = new SolidBrush(BackColor)) g.FillRectangle(b, row);
            var d = RowAt(index);
            if (d == null) return;
            painted[d.Gid] = Look(d, index);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float k = g.DpiX / 96f;
            if (index == hover)
                using (var p = Theme.Rounded(new RectangleF(row.Left, row.Top + 1, row.Width - 1, row.Height - 2), 6 * k))
                using (var b = new SolidBrush(Color.FromArgb(Theme.Dark ? 22 : 12, Theme.Text))) g.FillPath(b, p);
            if (index > 0 && index != hover && index - 1 != hover)
                using (var pen = new Pen(Color.FromArgb(Theme.Dark ? 40 : 28, Theme.Text))) g.DrawLine(pen, row.Left + 22 * k, row.Top, row.Right - 8 * k, row.Top);

            Color col = StateColor(d);
            string right, info;
            Describe(d, out right, out info);
            var btn0 = ButtonRect(row, 0);
            int textRight = btn0.Left - (int)(10 * k);
            int left = row.Left + (int)(24 * k);
            int top = row.Top + (int)(8 * k);

            // state dot: filled while running or done, a ring while it waits or is paused
            float dd = 8 * k;
            var dotR = new RectangleF(row.Left + 8 * k, top + (Font.Height - dd) / 2f, dd, dd);
            if (d.IsWaiting || d.IsPaused || d.IsRemoved) using (var pen = new Pen(col, 1.6f * k)) g.DrawEllipse(pen, dotR);
            else using (var b = new SolidBrush(col)) g.FillEllipse(b, dotR);

            var nameFont = d.IsActive ? bold : Font;
            int rw = right.Length > 0 ? TextRenderer.MeasureText(g, right, nameFont, new Size(400, 100), TextFormatFlags.NoPadding).Width + 4 : 0;
            TextRenderer.DrawText(g, d.Name, nameFont, new Rectangle(left, top, Math.Max(10, textRight - left - rw - 8), Font.Height), Theme.Text,
                TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | InBuffer);
            if (rw > 0)
                TextRenderer.DrawText(g, right, nameFont, new Rectangle(textRight - rw, top, rw, Font.Height), d.IsActive && !d.IsSeeding ? col : col,
                    TextFormatFlags.NoPrefix | TextFormatFlags.Right | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | InBuffer);

            // thin bar
            float by = top + Font.Height + 5 * k, bh = 4 * k;
            var track = new RectangleF(left, by, textRight - left, bh);
            Fluent.FillRound(g, Theme.Track, track, bh / 2);
            double pct = d.IsComplete || d.IsSeeding ? 100 : d.Pct;
            if (pct > 0.3) Fluent.FillRound(g, col, new RectangleF(left, by, Math.Max(bh, (float)(track.Width * pct / 100.0)), bh), bh / 2);

            TextRenderer.DrawText(g, info, small, new Rectangle(left, (int)(by + bh + 4 * k), Math.Max(10, textRight - left), small.Height + 2),
                d.IsFailed ? Theme.Red : Theme.Muted, TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | InBuffer);

            // buttons
            var acts = Buttons(d);
            for (int i = 0; i < 2; i++)
            {
                if (acts[i] == null) continue;
                var r = ButtonRect(row, i);
                bool hot = index == hover && hoverButton == i;
                bool danger = acts[i] == "cancel" || acts[i] == "forget";
                if (hot)
                    using (var p = Theme.Rounded(new RectangleF(r.X, r.Y, r.Width, r.Height), 4 * k))
                    using (var b = new SolidBrush(danger ? Color.FromArgb(Theme.Dark ? 40 : 24, Theme.Red) : Fluent.FillHover)) g.FillPath(b, p);
                Color gc = hot ? (danger ? Theme.Red : Theme.Text) : Theme.Muted;
                DrawGlyph(g, acts[i], r, gc, k);
            }
        }

        void DrawGlyph(Graphics g, string action, Rectangle r, Color c, float k)
        {
            string glyph = action == "pause" ? Theme.GlyphPause : action == "resume" ? Theme.GlyphPlay : action == "retry" ? Theme.GlyphRetry
                         : action == "folder" ? Theme.GlyphFolder : Theme.GlyphClose;
            if (icons != null)
            {
                TextRenderer.DrawText(g, glyph, icons, r, c, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | InBuffer);
                return;
            }
            // no icon font: simple drawn marks
            int m = r.Width / 3;
            using (var pen = new Pen(c, 1.5f * k))
            using (var b = new SolidBrush(c))
            {
                if (action == "pause") { g.FillRectangle(b, r.Left + m, r.Top + m, 2.5f * k, r.Height - 2 * m); g.FillRectangle(b, r.Right - m - 2.5f * k, r.Top + m, 2.5f * k, r.Height - 2 * m); }
                else if (action == "resume") g.FillPolygon(b, new[] { new PointF(r.Left + m, r.Top + m), new PointF(r.Right - m, r.Top + r.Height / 2f), new PointF(r.Left + m, r.Bottom - m) });
                else if (action == "retry") g.DrawArc(pen, r.Left + m, r.Top + m, r.Width - 2 * m, r.Height - 2 * m, 40, 290);
                else if (action == "folder") g.DrawRectangle(pen, r.Left + m, r.Top + m + 1, r.Width - 2 * m, r.Height - 2 * m - 2);
                else { g.DrawLine(pen, r.Left + m, r.Top + m, r.Right - m, r.Bottom - m); g.DrawLine(pen, r.Right - m, r.Top + m, r.Left + m, r.Bottom - m); }
            }
        }

        // ------------------------------------------------------------------ mouse
        void SetHover(int index, int button)
        {
            if (index == hover && button == hoverButton) return;
            if (hover >= 0 && hover < Items.Count) Invalidate(GetItemRectangle(hover));
            hover = index; hoverButton = button;
            if (hover >= 0 && hover < Items.Count) Invalidate(GetItemRectangle(hover));
            var d = RowAt(index);
            string t = d != null && button >= 0 ? ButtonTip(Buttons(d)[button]) : d != null && d.IsFailed ? Download.FailureLine(d.ErrorCode, d.ErrorMessage) : "";
            tip.SetToolTip(this, t);
            Cursor = button >= 0 ? Cursors.Hand : Cursors.Default;
        }

        int HitButton(int i, Point p)
        {
            var d = RowAt(i);
            if (d == null) return -1;
            var acts = Buttons(d);
            var row = GetItemRectangle(i);
            for (int b = 0; b < 2; b++) if (acts[b] != null && ButtonRect(row, b).Contains(p)) return b;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int i = IndexFromPoint(e.Location);
            if (i == ListBox.NoMatches || i >= Items.Count || !GetItemRectangle(i).Contains(e.Location)) { SetHover(-1, -1); return; }
            SetHover(i, HitButton(i, e.Location));
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); SetHover(-1, -1); }

        void Fire(Download d, string action) { var h = ActionClicked; if (h != null && d != null && action != null) h(d, action); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int i = IndexFromPoint(e.Location);
            if (i == ListBox.NoMatches || i >= Items.Count || !GetItemRectangle(i).Contains(e.Location)) return;
            var d = RowAt(i);
            if (e.Button == MouseButtons.Right) { ShowMenu(d, e.Location); return; }
            if (e.Button != MouseButtons.Left) return;
            int b = HitButton(i, e.Location);
            if (b >= 0) Fire(d, Buttons(d)[b]);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            int i = IndexFromPoint(e.Location);
            var d = RowAt(i);
            if (d != null && HitButton(i, e.Location) < 0 && (d.IsComplete || d.IsSeeding)) Fire(d, "open");
        }

        /// <summary>Everything that can be done with one download, on right-click.</summary>
        void ShowMenu(Download d, Point at)
        {
            var menu = new ContextMenuStrip { Renderer = new FluentMenuRenderer(), Font = Font, ShowImageMargin = false, BackColor = Theme.Card, ForeColor = Theme.Text };
            Action<string, string, bool> add = (text, action, on) =>
            {
                if (!on) return;
                var mi = new ToolStripMenuItem(text) { Padding = new Padding(0, 3, 0, 3) };
                mi.Click += (s, e) => Fire(d, action);
                menu.Items.Add(mi);
            };
            bool finished = d.IsComplete || d.IsSeeding;
            add("Open", "open", finished && d.Paths.Count == 1);
            add("Show in folder", "folder", true);
            add("Pause", "pause", d.IsActive && !d.IsSeeding || d.IsWaiting);
            add("Resume", "resume", d.IsPaused);
            add("Try again", "retry", (d.IsFailed || d.IsRemoved) && (d.Uris.Count > 0 || d.IsTorrent));
            if (d.IsWaiting || d.IsPaused)
            {
                menu.Items.Add(new ToolStripSeparator());
                add("Move to the top of the queue", "top", true);
                add("Move up", "up", d.Position > 0);
                add("Move down", "down", true);
                add("Move to the end of the queue", "bottom", true);
            }
            menu.Items.Add(new ToolStripSeparator());
            add("Copy link", "copy", d.Link.Length > 0);
            add(d.Unfinished ? "Cancel download" : d.IsSeeding ? "Stop seeding and remove from the list" : "Remove from the list", d.Unfinished ? "cancel" : "forget", true);
            menu.Closed += (s, e) => BeginInvoke(new Action(menu.Dispose));
            menu.Show(this, at);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { bold.Dispose(); small.Dispose(); if (icons != null) icons.Dispose(); tip.Dispose(); }
            base.Dispose(disposing);
        }
    }
}

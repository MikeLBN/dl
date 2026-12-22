// dl.exe - the shelf ("dl -shelf", or Add links in the downloads window): drop or paste links, magnet links, .torrent
// and .metalink files, as often as you like, then download all of them - into your downloads folder, a folder you
// choose, or added paused. It can also catch every link you copy while it's open.
// C# 5 only (built with the csc.exe that ships with Windows).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace Dl
{
    /// <summary>Links out of a drag and drop or the clipboard: Firefox's and Chrome's link formats, text, and files.</summary>
    public static class DropData
    {
        static readonly string[] LinkFormats = { "text/x-moz-url", "UniformResourceLocatorW", "UniformResourceLocator" };

        public static bool HasLinks(IDataObject d)
        {
            if (d == null) return false;
            try
            {
                if (d.GetDataPresent(DataFormats.FileDrop)) return true;
                foreach (var f in LinkFormats) if (d.GetDataPresent(f)) return true;
                return d.GetDataPresent(DataFormats.UnicodeText) || d.GetDataPresent(DataFormats.Text);
            }
            catch { return false; }
        }

        public static DragDropEffects Effect(DragDropEffects allowed)
        {
            if ((allowed & DragDropEffects.Copy) != 0) return DragDropEffects.Copy;
            if ((allowed & DragDropEffects.Link) != 0) return DragDropEffects.Link;
            return allowed & (DragDropEffects.Move | DragDropEffects.Copy | DragDropEffects.Link);
        }

        static string Read(IDataObject d, string format, Encoding enc)
        {
            try
            {
                object o = d.GetData(format);
                var s = o as string;
                if (s != null) return s;
                var ms = o as MemoryStream;
                if (ms != null) return enc.GetString(ms.ToArray()).TrimEnd('\0');
            }
            catch { }
            return null;
        }

        public static List<LinkItem> Extract(IDataObject d)
        {
            var list = new List<LinkItem>();
            if (d == null) return list;
            try
            {
                if (d.GetDataPresent(DataFormats.FileDrop))
                {
                    var files = d.GetData(DataFormats.FileDrop) as string[];
                    if (files != null) Links.AddNew(list, Links.FromFiles(files));
                    if (list.Count > 0) return list;
                }
                string moz = Read(d, "text/x-moz-url", Encoding.Unicode);
                if (moz != null) foreach (var u in Links.FromMozUrl(moz)) Links.AddNew(list, new[] { new LinkItem(LinkKind.Uri, u) });
                if (list.Count > 0) return list;
                string url = Read(d, "UniformResourceLocatorW", Encoding.Unicode) ?? Read(d, "UniformResourceLocator", Encoding.Default);
                if (url != null && Links.IsLink(url.Trim())) { list.Add(new LinkItem(LinkKind.Uri, url.Trim())); return list; }
                string text = Read(d, DataFormats.UnicodeText, Encoding.Unicode) ?? Read(d, DataFormats.Text, Encoding.Default);
                if (text != null) foreach (var u in Links.FindLinks(text)) Links.AddNew(list, new[] { new LinkItem(LinkKind.Uri, u) });
            }
            catch { }
            return list;
        }

        public static List<LinkItem> FromClipboard()
        {
            try { return Extract(Clipboard.GetDataObject()); } catch { return new List<LinkItem>(); }
        }
    }

    /// <summary>The links on the shelf, each with an x that takes it off.</summary>
    public class ShelfList : ListBox
    {
        public event Action<LinkItem> RemoveClicked;
        int hover = -1;
        bool hoverX;

        public ShelfList()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            BorderStyle = BorderStyle.None;
            IntegralHeight = false;
            BackColor = Theme.Card;
            ForeColor = Theme.Text;
            SelectionMode = SelectionMode.None;
            Theme.DarkControl(this);
        }

        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); ItemHeight = Font.Height + 12; }
        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Invalidate(); }

        Rectangle XRect(Rectangle row) { int s = row.Height - 8; return new Rectangle(row.Right - s - 2, row.Top + 4, s, s); }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            var g = e.Graphics;
            using (var b = new SolidBrush(BackColor)) g.FillRectangle(b, e.Bounds);
            if (e.Index < 0 || e.Index >= Items.Count) return;
            var item = (LinkItem)Items[e.Index];
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (e.Index == hover)
                using (var p = Theme.Rounded(new RectangleF(e.Bounds.Left, e.Bounds.Top + 1, e.Bounds.Width - 1, e.Bounds.Height - 2), 4))
                using (var b = new SolidBrush(Color.FromArgb(Theme.Dark ? 22 : 12, Theme.Text))) g.FillPath(b, p);

            // a small arrow mark: blue for links, teal for magnets and torrents
            int h = e.Bounds.Height, cy = e.Bounds.Top + h / 2, d = Font.Height / 2 + 2;
            Color mc = item.IsMagnet || item.Kind == LinkKind.Torrent ? Theme.SeedColor : item.Kind == LinkKind.Metalink ? Theme.Amber : Theme.AccentColor;
            float mx = e.Bounds.Left + 6, mw = d * 1.0f;
            using (var pen = new Pen(mc, 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                g.DrawLine(pen, mx + mw / 2, cy - d / 2f, mx + mw / 2, cy + d / 2f - 2);
                g.DrawLines(pen, new[] { new PointF(mx + 1, cy), new PointF(mx + mw / 2, cy + d / 2f - 1), new PointF(mx + mw - 1, cy) });
                g.DrawLine(pen, mx, cy + d / 2f + 1.5f, mx + mw, cy + d / 2f + 1.5f);
            }

            var x = XRect(e.Bounds);
            int left = (int)(mx + mw) + 10;
            string name = item.Name, where = item.Where;
            var nameSize = TextRenderer.MeasureText(g, name, Font, new Size(10000, h), TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            int room = x.Left - 8 - left;
            var nameRect = new Rectangle(left, e.Bounds.Top, Math.Min(nameSize.Width + 2, room), h);
            TextRenderer.DrawText(g, name, Font, nameRect, Theme.Text, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            if (nameRect.Right + 40 < x.Left)
                TextRenderer.DrawText(g, where, Font, new Rectangle(nameRect.Right + 12, e.Bounds.Top, x.Left - 8 - nameRect.Right - 12, h), Theme.Muted,
                    TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);

            bool hot = e.Index == hover && hoverX;
            if (hot)
                using (var p = Theme.Rounded(new RectangleF(x.X, x.Y, x.Width, x.Height), 4))
                using (var b = new SolidBrush(Color.FromArgb(Theme.Dark ? 40 : 24, Theme.Red))) g.FillPath(b, p);
            int m = x.Width / 3;
            using (var pen = new Pen(hot ? Theme.Red : Theme.Muted, 1.5f))
            {
                g.DrawLine(pen, x.Left + m, x.Top + m, x.Right - m, x.Bottom - m);
                g.DrawLine(pen, x.Right - m, x.Top + m, x.Left + m, x.Bottom - m);
            }
        }

        void SetHover(int index, bool onX)
        {
            if (index == hover && onX == hoverX) return;
            if (hover >= 0 && hover < Items.Count) Invalidate(GetItemRectangle(hover));
            hover = index; hoverX = onX;
            if (hover >= 0 && hover < Items.Count) Invalidate(GetItemRectangle(hover));
            Cursor = onX ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int i = IndexFromPoint(e.Location);
            if (i == ListBox.NoMatches || i >= Items.Count) { SetHover(-1, false); return; }
            SetHover(i, XRect(GetItemRectangle(i)).Contains(e.Location));
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); SetHover(-1, false); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            int i = IndexFromPoint(e.Location);
            if (i == ListBox.NoMatches || i >= Items.Count || !XRect(GetItemRectangle(i)).Contains(e.Location)) return;
            hover = -1;
            var h = RemoveClicked;
            if (h != null) h((LinkItem)Items[i]);
        }
    }

    /// <summary>The drop area: a dashed outline while empty, the accent color while something is dragged over it.</summary>
    public class DropCard : Card
    {
        public bool Empty = true, Highlight;
        protected override void ScaleControl(SizeF factor, BoundsSpecified specified) { base.ScaleControl(factor, specified & ~BoundsSpecified.Height); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Back);
            float k = g.DpiX / 96f;
            var r = new RectangleF(1, 1, Width - 3, Height - 3);
            using (var path = Theme.Rounded(r, 8 * k))
            {
                using (var b = new SolidBrush(Highlight ? Color.FromArgb(Theme.Dark ? 40 : 24, Theme.AccentColor) : Theme.Card)) g.FillPath(b, path);
                using (var pen = new Pen(Highlight ? Theme.AccentColor : Empty ? Fluent.StrokeStrong : Theme.CardBorder, (Highlight || Empty ? 1.5f : 1f) * k))
                {
                    if (Empty && !Highlight) pen.DashPattern = new[] { 4f, 3f };
                    g.DrawPath(pen, path);
                }
            }
        }
    }

    public class ShelfForm : CardsForm
    {
        readonly List<LinkItem> items = new List<LinkItem>();
        readonly DropCard drop;
        readonly ShelfList list;
        readonly Panel emptyView, fullView;
        readonly Label countLabel, status, actionsHeading;
        readonly FlowLayoutPanel actions;
        readonly FluentButton clear;
        readonly FluentTextBox typed;
        readonly ToggleSwitch catchBox;
        readonly OptionCard here;
        readonly HashSet<Control> hooked = new HashSet<Control>();
        bool listening;

        public ShelfForm() : base("dl - Shelf", new Size(620, 640))
        {
            SuspendLayout();
            MinimizeBox = true;
            MinimumSize = new Size(460, 300);
            KeyPreview = true;
            Title("Shelf");
            status = Note("Drop links, magnet links, .torrent and .metalink files here, or paste them, as often as you like. Then download all of them.");

            drop = new DropCard { Margin = new Padding(0, 4, 0, 4), Padding = new Padding(12) };
            emptyView = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Card };
            var emptyTitle = new Label { Text = "Drop links here\r\nor press Ctrl+V to paste them", Font = Theme.Light(16f), AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.Muted, BackColor = Theme.Card, UseMnemonic = false };
            var cli = new LinkLabel { Text = "dl works from the command line too - see the examples", Dock = DockStyle.Bottom, Height = 28, TextAlign = ContentAlignment.MiddleCenter, BackColor = Theme.Card,
                                      LinkColor = Theme.AccentColor, ActiveLinkColor = Theme.AccentColor, VisitedLinkColor = Theme.AccentColor, LinkBehavior = LinkBehavior.HoverUnderline, UseMnemonic = false };
            cli.LinkClicked += (s, e) => DlContext.Current.OpenOver(this, new HelpForm(null));
            emptyView.Controls.Add(emptyTitle); emptyView.Controls.Add(cli);

            fullView = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Card, Visible = false };
            var head = new Panel { Dock = DockStyle.Top, Height = 36, BackColor = Theme.Card };
            countLabel = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = Theme.Semi(10f), BackColor = Theme.Card, ForeColor = Theme.Text, UseMnemonic = false };
            clear = new FluentButton("Clear") { Dock = DockStyle.Right, BackColor = Theme.Card, Margin = Padding.Empty };
            head.Controls.Add(countLabel); head.Controls.Add(clear);
            list = new ShelfList { Dock = DockStyle.Fill, Font = Font };
            fullView.Controls.Add(list); fullView.Controls.Add(head);
            drop.Controls.Add(fullView); drop.Controls.Add(emptyView);
            List.Controls.Add(drop);

            // type or paste one link
            var field = new FieldCard();
            typed = new FluentTextBox("") { Dock = DockStyle.Fill, Font = Font, BackColor = Theme.Card };
            var addOne = new FluentButton("Add") { Dock = DockStyle.Right, Margin = Padding.Empty, BackColor = Theme.Card };
            var paste = new FluentButton("Paste") { Dock = DockStyle.Right, Margin = Padding.Empty, BackColor = Theme.Card };
            field.Controls.Add(typed); field.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8, BackColor = Theme.Card }); field.Controls.Add(paste);
            field.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8, BackColor = Theme.Card }); field.Controls.Add(addOne);
            field.Height = (int)(Font.Height * 2.0) + field.Padding.Vertical;
            addOne.Width = addOne.GetPreferredSize(Size.Empty).Width; paste.Width = paste.GetPreferredSize(Size.Empty).Width;
            List.Controls.Add(field);
            Note("Type or paste a link and press Enter. Text with several links in it works too.");

            actionsHeading = new Label { Text = "Download them", Font = Theme.Semi(10.5f), AutoSize = true, Margin = new Padding(2, 14, 0, 8), UseMnemonic = false };
            List.Controls.Add(actionsHeading);
            actions = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Margin = Padding.Empty, Padding = Padding.Empty };
            List.Controls.Add(actions);
            here = new OptionCard("Download", "Into " + DaemonOptions.DownloadDir) { Height = 58, Margin = new Padding(0, 0, 6, 6), Font = Font };
            var pick = new OptionCard("Download to\u2026", "Choose the folder") { Height = 58, Margin = new Padding(0, 0, 6, 6), Font = Font };
            var later = new OptionCard("Add paused", "In the queue, start them later") { Height = 58, Margin = new Padding(0, 0, 6, 6), Font = Font };
            var first = new OptionCard("Download first", "Ahead of everything waiting") { Height = 58, Margin = new Padding(0, 0, 6, 6), Font = Font };
            var night = new OptionCard("Schedule\u2026", "Download at night - " + Schedule.Describe()) { Height = 58, Margin = new Padding(0, 0, 6, 6), Font = Font };
            actions.Controls.Add(here); actions.Controls.Add(pick); actions.Controls.Add(later); actions.Controls.Add(first); actions.Controls.Add(night);
            here.Click += (s, e) => Run(new Core.AddOptions());
            pick.Click += (s, e) =>
            {
                string dir = FolderPicker.Pick("Download " + Links.Describe(items) + " - choose the folder", "Download here", "download");
                if (!string.IsNullOrEmpty(dir)) Run(new Core.AddOptions { Dir = dir });
            };
            later.Click += (s, e) => Run(new Core.AddOptions { Paused = true });
            first.Click += (s, e) => Run(new Core.AddOptions { First = true });
            night.Click += (s, e) =>
            {
                using (var d = new ScheduleDialog(Links.Describe(items)))
                {
                    d.StartPosition = FormStartPosition.CenterParent;
                    if (TopMost) d.TopMost = true;
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    Schedule.SetWindow(d.StartAt, d.StopAt);
                }
                Run(new Core.AddOptions { Scheduled = true });
            };

            // footer: keep on top and catching copied links on the left, the downloads and Settings on the right
            var toggles = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty, Padding = new Padding(0, 4, 0, 0) };
            var top = new ToggleSwitch("Keep on top", Settings.GetBool("Shelf.OnTop", false)) { AutoSize = true, Font = Font, Margin = new Padding(0, 0, 18, 0) };
            catchBox = new ToggleSwitch("Catch copied links", Settings.GetBool("Shelf.Catch", false)) { AutoSize = true, Font = Font, Margin = Padding.Empty };
            tooltip.SetToolTip(catchBox, "While the shelf is open, every link you copy (Ctrl+C, Copy link) lands on it");
            toggles.Controls.Add(top); toggles.Controls.Add(catchBox);
            top.CheckedChanged += (s, e) => { TopMost = top.Checked; Settings.SetBool("Shelf.OnTop", top.Checked); };
            catchBox.CheckedChanged += (s, e) => { Settings.SetBool("Shelf.Catch", catchBox.Checked); Listen(catchBox.Checked); };
            TopMost = top.Checked;
            Footer.Controls.Add(toggles);
            var downloads = AddButton("Downloads", false);
            var settings = AddButton("Settings", false);
            downloads.Click += (s, e) => DlContext.Current.ShowMain();
            settings.Click += (s, e) => DlContext.Current.OpenOver(this, new SettingsForm());

            clear.Click += (s, e) => { items.Clear(); ShowItems(); };
            list.RemoveClicked += p => { items.Remove(p); ShowItems(); };
            addOne.Click += (s, e) => AddTyped();
            paste.Click += (s, e) => PasteClipboard();
            typed.Box.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { AddTyped(); e.Handled = e.SuppressKeyPress = true; } };

            HookDrop(this);
            ResumeLayout(false);
            items.AddRange(LoadSaved());
            ShowItems();
        }

        readonly ToolTip tooltip = new ToolTip();

        static string SavedFile { get { return Path.Combine(AppPaths.Data, "shelf.txt"); } }

        /// <summary>What was on the shelf when it was last closed (it comes back the next time).</summary>
        public static List<LinkItem> LoadSaved()
        {
            var list = new List<LinkItem>();
            try { if (File.Exists(SavedFile)) Links.AddNew(list, File.ReadAllLines(SavedFile, Encoding.UTF8).Select(LinkItem.Deserialize)); }
            catch { }
            return list;
        }

        void Save()
        {
            try
            {
                if (items.Count == 0) File.Delete(SavedFile);
                else File.WriteAllLines(SavedFile, items.Select(i => i.Serialize()), new UTF8Encoding(false));
            }
            catch { }
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); if (catchBox.Checked) Listen(true); }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (IsHandleCreated) Listen(Visible && catchBox.Checked);
            if (Visible) { here.Invalidate(); }
        }

        // ------------------------------------------------------------------ catching copied links
        void Listen(bool on)
        {
            if (!IsHandleCreated || on == listening) return;
            listening = on;
            if (on) Native.AddClipboardFormatListener(Handle); else Native.RemoveClipboardFormatListener(Handle);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_CLIPBOARDUPDATE && listening && Visible)
            {
                var found = DropData.FromClipboard().Where(i => i.Kind == LinkKind.Uri).ToList();
                int n = Links.AddNew(items, found);
                if (n > 0) { ShowItems(); Say("Caught " + Fmt.Count(n, "copied link", "copied links") + ".", Theme.Green); }
            }
            base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            Save();
            if (e.CloseReason == CloseReason.UserClosing && DlContext.Current != null && !DlContext.Current.Exiting)
            {
                e.Cancel = true;
                DlContext.Current.CloseWindow(this);
                return;
            }
            Listen(false);
            base.OnFormClosing(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.V && !typed.Box.Focused) { PasteClipboard(); e.Handled = true; }
            base.OnKeyDown(e);
        }

        void PasteClipboard()
        {
            var found = DropData.FromClipboard();
            if (found.Count == 0) { Say("There are no links in the clipboard.", Theme.Amber); return; }
            AddItems(found);
        }

        void AddTyped()
        {
            string t = typed.Text.Trim();
            if (t.Length == 0) return;
            var found = new List<LinkItem>();
            var one = Links.Classify(t);
            if (one != null) found.Add(one);
            else foreach (var u in Links.FindLinks(t)) found.Add(new LinkItem(LinkKind.Uri, u));
            if (found.Count == 0) { Say("That isn't a link dl can download (http, https, ftp, sftp or magnet).", Theme.Amber); return; }
            typed.Text = "";
            AddItems(found);
        }

        void Say(string text, Color c) { status.Text = text; status.ForeColor = c; }

        // ------------------------------------------------------------------ dropping
        void HookDrop(Control c)
        {
            if (c == null || !hooked.Add(c)) return;
            c.AllowDrop = true;
            c.DragEnter += OnDragOver;
            c.DragOver += OnDragOver;
            c.DragLeave += (s, e) => SetHighlight(false);
            c.DragDrop += OnDrop;
            foreach (Control child in c.Controls) HookDrop(child);
            c.ControlAdded += (s, e) => HookDrop(e.Control);
        }

        void OnDragOver(object sender, DragEventArgs e)
        {
            bool ok = DropData.HasLinks(e.Data);
            e.Effect = ok ? DropData.Effect(e.AllowedEffect) : DragDropEffects.None;
            SetHighlight(ok);
        }

        void SetHighlight(bool on)
        {
            if (drop.Highlight == on) return;
            drop.Highlight = on;
            drop.Invalidate(true);
        }

        void OnDrop(object sender, DragEventArgs e)
        {
            SetHighlight(false);
            var found = DropData.Extract(e.Data);
            if (found.Count == 0) { Say("Nothing to download in that - dl takes links, magnet links, .torrent and .metalink files.", Theme.Amber); return; }
            AddItems(found);
            Activate();
        }

        /// <summary>Adds links and files to the shelf (each once).</summary>
        public void AddItems(IEnumerable<LinkItem> add)
        {
            var l = add.ToList();
            int n = Links.AddNew(items, l);
            Say(n == 0 ? "Already on the shelf." : n == l.Count ? "Drop or paste more to add them, or download these." : (l.Count - n) + " were on the shelf already.", n == 0 ? Theme.Amber : Theme.Muted);
            ShowItems();
        }

        public int Count { get { return items.Count; } }

        void ShowItems()
        {
            bool any = items.Count > 0;
            drop.Empty = !any;
            emptyView.Visible = !any;
            fullView.Visible = any;
            actionsHeading.Visible = actions.Visible = any;
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var p in items) list.Items.Add(p);
            list.EndUpdate();
            countLabel.Text = any ? Links.Describe(items) + " on the shelf" : "";
            Save();
            FitWidths();
            drop.Invalidate(true);
            if (IsHandleCreated) FitHeight();
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            FitHeight();
        }

        /// <summary>As tall as what's on it: small while empty, growing as links and the actions appear (never past the screen).</summary>
        public void FitHeight()
        {
            int content = List.GetPreferredSize(new Size(List.ClientSize.Width, 0)).Height;
            int want = content + Footer.Height + (Height - ClientSize.Height);
            var work = Screen.FromControl(this).WorkingArea;
            int h = Math.Max(MinimumSize.Height, Math.Min(want, work.Height));
            if (h == Height) return;
            int top = Math.Max(work.Top, Math.Min(Top, work.Bottom - h));
            Bounds = new Rectangle(Left, top, Width, h);
            FitWidths();
        }

        protected override void OnFit(int w)
        {
            if (drop == null) return;
            int rows = Math.Min(Math.Max(items.Count, 1), 8);
            int listH = rows * (Font.Height + 12) + 36 + drop.Padding.Vertical + 4;
            drop.Height = items.Count == 0 ? Math.Max(Font.Height * 8, 150) : listH;
            if (actions == null) return;
            int cw = w >= 460 ? (w - 6) / 2 : w;
            foreach (Control c in actions.Controls) c.Width = cw;
            actions.MaximumSize = new Size(w + 6, 0);
        }

        // ------------------------------------------------------------------ downloading them
        void Run(Core.AddOptions opt)
        {
            if (items.Count == 0) return;
            var send = items.ToList();
            Core.Add(send, opt);
            items.Clear();
            ShowItems();
            Say("Sent " + Links.Describe(send) + " to the downloads.", Theme.Green);
            // one dl window at a time: the downloads take the shelf's place
            DlContext.Current.ShowMain();
        }
    }
}

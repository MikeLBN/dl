// dl.exe - the downloads window: overall progress with the speed graph, the list (queue) with a pause / x on each
// row, and the log. Links dropped on it or pasted with Ctrl+V start downloading straight away.
// C# 5 only (built with the csc.exe that ships with Windows).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Dl
{
    public class MainForm : ThemedForm
    {
        LineLabel titleLbl, subLbl, phaseLbl, statusLbl, listTitle;
        Label pctLbl, speedLbl, resultLbl, emptyLbl;
        LinkLabel clearLink;
        SpeedGraph graph;
        FlatBar bar;
        DownloadList list;
        LogView log;
        FluentButton addBtn, pauseBtn, folderBtn, closeBtn;
        ToggleSwitch closeOnDoneBox, onTopBox;
        SpeedLimitDropdown limitBox;
        TableLayoutPanel root;
        FlowLayoutPanel toggles, footerButtons;
        readonly ToolTip tip = new ToolTip();
        readonly System.Windows.Forms.Timer timer;
        readonly TaskbarProgress taskbar = new TaskbarProgress();
        readonly HashSet<Control> hooked = new HashSet<Control>();

        Snapshot shown;
        int eventIndex, batchShown = -1;
        bool wasBusy, frozen, missingShown;
        double closeAt = -1;
        readonly Stopwatch clock = Stopwatch.StartNew();


        public MainForm()
        {
            BuildUi();
            timer = new System.Windows.Forms.Timer { Interval = 250 };
            timer.Tick += (s, e) => Tick();
        }

        // ------------------------------------------------------------------ layout
        void BuildUi()
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = Theme.UI(9.75f);
            Text = "dl - Downloads";
            Icon = Theme.MakeIcon();
            ClientSize = new Size(700, 720);
            MinimumSize = new Size(560, 520);
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;

            root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(20, 14, 20, 16), BackColor = Theme.Back };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 194));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 64));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 36));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));

            // header
            var header = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0) };
            subLbl = new LineLabel(Theme.UI(9.75f), Theme.Muted, 22);
            titleLbl = new LineLabel(Theme.Semi(15f), Theme.Text, 34) { Text = "Downloads" };
            header.Controls.Add(subLbl); header.Controls.Add(titleLbl);
            root.Controls.Add(header, 0, 0);

            // overall card
            var card = new Card { Dock = DockStyle.Fill };
            var statusRow = new Panel { Dock = DockStyle.Top, Height = 26, BackColor = Theme.Card };
            speedLbl = new Label { Dock = DockStyle.Right, AutoSize = true, Font = Theme.Semi(9.75f), TextAlign = ContentAlignment.MiddleRight, Padding = new Padding(12, 4, 0, 0), UseMnemonic = false, ForeColor = Theme.AccentColor };
            statusLbl = new LineLabel(Theme.UI(9.75f), Theme.Muted, 24) { Dock = DockStyle.Fill };
            statusRow.Controls.Add(statusLbl); statusRow.Controls.Add(speedLbl);
            bar = new FlatBar { Dock = DockStyle.Top, Height = 10 };
            graph = new SpeedGraph { Dock = DockStyle.Top, Height = 64 };
            var phaseRow = new Panel { Dock = DockStyle.Top, Height = 40, BackColor = Theme.Card };
            pctLbl = new Label { Dock = DockStyle.Right, Width = 110, Font = Theme.Light(19.5f), TextAlign = ContentAlignment.MiddleRight, Text = "", UseMnemonic = false };
            phaseLbl = new LineLabel(Theme.Semi(11.25f), Theme.Text, 40) { Dock = DockStyle.Fill, Text = "Starting aria2\u2026" };
            phaseRow.Controls.Add(phaseLbl); phaseRow.Controls.Add(pctLbl);
            AddStack(card, phaseRow, Spacer(6), graph, Spacer(8), bar, Spacer(6), statusRow);
            root.Controls.Add(card, 0, 1);

            // the downloads
            var listCard = new Card { Dock = DockStyle.Fill, Padding = new Padding(12, 8, 8, 8) };
            var listHead = new Panel { Dock = DockStyle.Top, Height = 24, BackColor = Theme.Card };
            clearLink = new LinkLabel { Text = "Clear finished", Dock = DockStyle.Right, AutoSize = true, TextAlign = ContentAlignment.MiddleRight, BackColor = Theme.Card, Visible = false,
                                        LinkColor = Theme.AccentColor, ActiveLinkColor = Theme.AccentColor, VisitedLinkColor = Theme.AccentColor, LinkBehavior = LinkBehavior.HoverUnderline, UseMnemonic = false, Padding = new Padding(0, 3, 4, 0) };
            listTitle = new LineLabel(Theme.Semi(9f), Theme.Muted, 24) { Dock = DockStyle.Fill, Text = "Queue", Padding = new Padding(4, 0, 0, 0) };
            listHead.Controls.Add(listTitle); listHead.Controls.Add(clearLink);
            list = new DownloadList { Dock = DockStyle.Fill };
            emptyLbl = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.Muted, BackColor = Theme.Card, Font = Theme.Light(13f), UseMnemonic = false,
                                   Text = "Drop links on this window or press Ctrl+V to download them.\r\nAdd links opens the shelf, where you can collect them first." };
            listCard.Controls.Add(list); listCard.Controls.Add(emptyLbl); listCard.Controls.Add(listHead);
            root.Controls.Add(listCard, 0, 2);
            list.ActionClicked += OnRowAction;
            clearLink.LinkClicked += (s, e) => Core.ClearFinished();

            // log
            var logCard = new Card { Dock = DockStyle.Fill, Padding = new Padding(12, 8, 6, 8) };
            log = new LogView { Dock = DockStyle.Fill };
            logCard.Controls.Add(log);
            root.Controls.Add(logCard, 0, 3);

            // toggles and the speed limit
            toggles = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(0, 8, 0, 4), Margin = new Padding(0), BackColor = Theme.Back };
            closeOnDoneBox = new ToggleSwitch("Close when done", Settings.GetBool("CloseOnDone", false)) { AutoSize = true, Margin = new Padding(2, 4, 26, 0), ForeColor = Theme.Text };
            onTopBox = new ToggleSwitch("Keep on top", Settings.GetBool("OnTop", false)) { AutoSize = true, Margin = new Padding(0, 4, 26, 0), ForeColor = Theme.Text };
            limitBox = new SpeedLimitDropdown(Settings.GetInt("LimitKB", 0), "No speed limit", "Download speed limit") { Margin = new Padding(0) };
            toggles.Controls.Add(closeOnDoneBox); toggles.Controls.Add(onTopBox); toggles.Controls.Add(limitBox);
            root.Controls.Add(toggles, 0, 4);

            // footer
            var footer = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 10, 0, 0), BackColor = Theme.Back };
            var buttons = footerButtons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Theme.Back };
            addBtn = new FluentButton("Add links\u2026") { Margin = new Padding(0) };
            pauseBtn = new FluentButton("Pause all");
            folderBtn = new FluentButton("Open folder");
            closeBtn = new FluentButton("Close");
            var settingsBtn = new FluentButton("Settings");
            buttons.Controls.Add(addBtn); buttons.Controls.Add(pauseBtn); buttons.Controls.Add(folderBtn); buttons.Controls.Add(settingsBtn); buttons.Controls.Add(closeBtn);
            addBtn.SetAccent(true, Theme.AccentColor);
            resultLbl = new Label { Dock = DockStyle.Fill, Font = Theme.Semi(9f), TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false, AutoEllipsis = true, Padding = new Padding(0, 0, 8, 0) };
            footer.Controls.Add(resultLbl); footer.Controls.Add(buttons);
            root.Controls.Add(footer, 0, 5);

            Controls.Add(root);
            ResumeLayout(false);
            PerformLayout();

            closeOnDoneBox.CheckedChanged += (s, e) =>
            {
                Settings.SetBool("CloseOnDone", closeOnDoneBox.Checked);
                if (!closeOnDoneBox.Checked && closeAt >= 0) { closeAt = -1; resultLbl.Text = ""; }
            };
            onTopBox.CheckedChanged += (s, e) => { TopMost = onTopBox.Checked; Settings.SetBool("OnTop", onTopBox.Checked); };
            limitBox.LimitChanged += (s, e) => Core.SetLimit(limitBox.KB);
            limitBox.Size = new Size(Math.Max(160, limitBox.GetPreferredSize(Size.Empty).Width), limitBox.GetPreferredSize(Size.Empty).Height);
            addBtn.Click += (s, e) => { if (Core.Missing) DlContext.Current.SetUpAria2(); else DlContext.Current.ShowShelf(null); };
            pauseBtn.Click += (s, e) =>
            {
                var snap = Core.Last;
                if (snap.Running + snap.Queued > 0) Core.PauseAll(); else Core.ResumeAll();
            };
            folderBtn.Click += (s, e) => OpenFolder(DaemonOptions.DownloadDir, null);
            settingsBtn.Click += (s, e) => DlContext.Current.OpenOver(this, new SettingsForm());
            closeBtn.Click += (s, e) => Close();
            HookDrop(this);
        }

        static Control Spacer(int h) { return new Panel { Dock = DockStyle.Top, Height = h, BackColor = Theme.Card }; }

        /// <summary>Stacks controls top to bottom (Dock=Top stacks in reverse order of adding).</summary>
        static void AddStack(Control parent, params Control[] items)
        {
            for (int i = items.Length - 1; i >= 0; i--) { items[i].Dock = DockStyle.Top; parent.Controls.Add(items[i]); }
        }

        float DeviceScale { get { using (var g = CreateGraphics()) return g.DpiX / 96f; } }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            TopMost = onTopBox.Checked;
            list.FitRowHeight(DeviceScale);
            ApplyContentMinimum();
            // never taller or wider than the screen above the taskbar (small screens, 150 % scaling)
            var work = Screen.FromControl(this).WorkingArea;
            int w = Math.Min(Width, work.Width), h = Math.Min(Height, work.Height);
            Bounds = new Rectangle(Math.Max(work.Left, Math.Min(Left, work.Right - w)), Math.Max(work.Top, Math.Min(Top, work.Bottom - h)), w, h);
            Tick();
            timer.Start();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // the window is only hidden: dl decides whether to keep downloading in the background or to quit
            if (e.CloseReason == CloseReason.UserClosing && DlContext.Current != null && !DlContext.Current.Exiting)
            {
                e.Cancel = true;
                closeAt = -1;
                DlContext.Current.CloseWindow(this);
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible) return;
            limitBox.KB = Settings.GetInt("LimitKB", 0);   // Settings may have changed it while this window was hidden
            Tick();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.V)
            {
                var items = DropData.FromClipboard();
                if (items.Count > 0) { AddNow(items); e.Handled = true; }
                else Result("There are no links in the clipboard.", Theme.Muted);
            }
            base.OnKeyDown(e);
        }

        // ------------------------------------------------------------------ dropping links on the window
        void HookDrop(Control c)
        {
            if (c == null || !hooked.Add(c)) return;
            c.AllowDrop = true;
            c.DragEnter += OnDragOver;
            c.DragOver += OnDragOver;
            c.DragDrop += OnDrop;
            foreach (Control child in c.Controls) HookDrop(child);
            c.ControlAdded += (s, e) => HookDrop(e.Control);
        }

        void OnDragOver(object sender, DragEventArgs e) { e.Effect = DropData.HasLinks(e.Data) ? DropData.Effect(e.AllowedEffect) : DragDropEffects.None; }

        void OnDrop(object sender, DragEventArgs e)
        {
            var items = DropData.Extract(e.Data);
            if (items.Count == 0) { Result("Nothing to download in what was dropped - dl takes links, magnet links, .torrent and .metalink files.", Theme.Amber); return; }
            AddNow(items);
            Activate();
        }

        void AddNow(List<LinkItem> items)
        {
            Core.Add(items, new Core.AddOptions());
            Result("Added " + Links.Describe(items) + " - saving to " + DaemonOptions.DownloadDir, Theme.Green);
        }

        void Result(string text, Color c) { resultLbl.Text = text; resultLbl.ForeColor = c; tip.SetToolTip(resultLbl, text); }

        // ------------------------------------------------------------------ row buttons and menu
        void OnRowAction(Download d, string action)
        {
            switch (action)
            {
                case "pause": Core.Pause(d); break;
                case "resume": Core.Resume(d); break;
                case "retry": Core.Retry(d); break;
                case "forget": Core.Forget(d); break;
                case "top": case "up": case "down": case "bottom": Core.Move(d, action); break;
                case "folder": OpenFolder(d.Dir.Replace('/', '\\'), d.Target); break;
                case "open":
                    try { Process.Start(new ProcessStartInfo(d.Target) { UseShellExecute = true }); }
                    catch (Exception ex) { Result("Couldn't open " + d.Name + ": " + ex.Message, Theme.Red); }
                    break;
                case "copy":
                    try { Clipboard.SetText(d.Link); Result("Link copied", Theme.Muted); } catch { }
                    break;
                case "cancel":
                    if (MessageBox.Show(this, "Cancel " + d.Name + "?\r\n\r\nThe part that's already downloaded is deleted.", "dl", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                        Core.Cancel(d);
                    break;
            }
        }

        /// <summary>Explorer at the folder, with the file selected when there is one.</summary>
        public static void OpenFolder(string dir, string file)
        {
            try
            {
                if (!string.IsNullOrEmpty(file) && (File.Exists(file) || Directory.Exists(file))) Process.Start("explorer.exe", "/select,\"" + file + "\"");
                else if (!string.IsNullOrEmpty(dir)) { Directory.CreateDirectory(dir); Process.Start("explorer.exe", "\"" + dir + "\""); }
            }
            catch { }
        }

        /// <summary>A new reading or log line came in: show it without waiting for the timer.</summary>
        public void RefreshNow() { if (Visible) Tick(); }

        // ------------------------------------------------------------------ 4 times a second
        void Tick()
        {
            if (frozen) return;
            try
            {
                foreach (var e in Core.EventsFrom(ref eventIndex)) log.Append(e);
                var s = Core.Last;
                if (Core.StartError != null) { ShowStartError(); return; }
                if (!s.Ok) { if (s.Error.Length > 0) { phaseLbl.Text = "aria2 isn't answering"; phaseLbl.ForeColor = Theme.Red; statusLbl.Text = s.Error; } return; }
                if (missingShown) { missingShown = false; addBtn.Text = "Add links\u2026"; pauseBtn.Enabled = true; }
                bool fresh = !ReferenceEquals(s, shown);
                shown = s;
                Show(s, fresh);
            }
            catch (Exception ex) { statusLbl.Text = "Display error: " + ex.Message; }
        }

        void ShowStartError()
        {
            missingShown = true;
            titleLbl.Text = Core.Missing ? "dl needs aria2" : "aria2 couldn't start";
            subLbl.Text = Core.Missing ? "Set up aria2 gets it from GitHub, or lets you choose an aria2c.exe you have" : Aria2Daemon.ExePath;
            addBtn.Text = "Set up aria2\u2026";
            phaseLbl.Text = Core.Missing ? "aria2 isn't set up yet" : "Downloads can't run"; phaseLbl.ForeColor = Core.Missing ? Theme.Amber : Theme.Red;
            statusLbl.Text = (Core.StartError ?? "").Replace("\r\n", " ");
            tip.SetToolTip(statusLbl, Core.StartError);
            bar.SetState(BarState.Error);
            pauseBtn.Enabled = false;
            taskbar.State(Handle, TaskbarState.Error);
        }

        void Show(Snapshot s, bool fresh)
        {
            var rows = s.Rows();
            list.SetRows(rows);
            emptyLbl.Visible = rows.Count == 0;
            list.Visible = rows.Count > 0;
            int finished = s.Stopped.Count;
            clearLink.Visible = finished > 0;

            int running = s.Running, queued = s.Queued, paused = s.PausedCount, failed = s.Stopped.Count(d => d.IsFailed), skipped = s.Stopped.Count(d => d.IsSkipped), scheduled = Schedule.Waiting(s);
            bool busy = running + queued > 0;
            long done, total; int unknown;
            Core.Progress(s, out done, out total, out unknown);
            double pct = total > 0 ? done * 100.0 / total : 0;

            // a new batch starts with a fresh graph; within one, the graph carries on from one download to the next
            if (Core.BatchNumber != batchShown) { batchShown = Core.BatchNumber; graph.Clear(); }
            if (fresh && busy) graph.Add(s.Speed);

            var parts = new List<string>();
            if (running > 0) parts.Add(running + " downloading");
            if (queued > 0) parts.Add(queued + " waiting");
            if (paused - scheduled > 0) parts.Add((paused - scheduled) + " paused");
            if (scheduled > 0) parts.Add(scheduled + " scheduled");
            if (s.Seeding > 0) parts.Add(s.Seeding + " seeding");
            listTitle.Text = rows.Count == 0 ? "Queue" : "Queue" + Util.Dot + (parts.Count > 0 ? string.Join(", ", parts) : Fmt.Count(finished, "finished", "finished"));

            string phase; Color col = Theme.Text;
            if (busy) phase = running > 0 ? "Downloading" : "Waiting to start";
            else if (paused > 0 && scheduled == paused) { phase = "Scheduled - " + Fmt.Count(scheduled, "download starts", "downloads start") + " at " + Schedule.Start; col = Theme.AccentColor; }
            else if (paused > 0) { phase = "Paused"; col = Theme.Amber; }
            else if (rows.Count == 0) phase = "Nothing to download";
            else if (failed > 0) { phase = Fmt.Count(failed, "download failed", "downloads failed"); col = Theme.Red; }
            else { phase = "Completed"; col = Theme.Green; }
            phaseLbl.Text = phase; phaseLbl.ForeColor = col;

            if (busy || paused > 0)
            {
                int active = running + queued + paused - scheduled;
                titleLbl.Text = active == 0 ? Fmt.Count(scheduled, "download", "downloads") + " scheduled" : active == 1 ? "Downloading 1 file" : "Downloading " + active + " files";
                subLbl.Text = "To " + DaemonOptions.DownloadDir + (s.Seeding > 0 ? Util.Dot + s.Seeding + " seeding" : "");
            }
            else
            {
                titleLbl.Text = "Downloads";
                subLbl.Text = rows.Count == 0 ? "Drop links here, or press Ctrl+V to paste them" : "Saved to " + DaemonOptions.DownloadDir;
            }

            bar.Value = busy || paused > 0 ? pct : (total > 0 ? pct : 0);
            bar.SetState(paused > 0 && !busy && scheduled < paused ? BarState.Paused : !busy && failed > 0 ? BarState.Error : BarState.Normal);
            bar.SetColor(!busy && rows.Count > 0 && failed == 0 && paused == 0 ? Theme.Green : Theme.AccentColor);
            pctLbl.Text = total > 0 && (busy || paused > 0) ? Math.Floor(pct).ToString("N0") + "%" : !busy && rows.Count > 0 && paused == 0 && total > 0 ? "100%" : "";

            var st = new List<string>();
            bool finishedBatch = !busy && rows.Count > 0 && paused == 0;
            int bFiles; long bFetched; double bSecs;
            bool batchStats = finishedBatch && Core.BatchStats(s, out bFiles, out bFetched, out bSecs);
            if (total > 0 && !batchStats) st.Add(Util.Size(done) + " of " + Util.Size(total) + (unknown > 0 ? " (+" + unknown + " of unknown size)" : ""));
            int measuring = Core.Measuring(s);
            if (busy && measuring > 0) st.Add("measuring " + Fmt.Count(measuring, "waiting download", "waiting downloads") + "\u2026");
            else if (busy && s.Speed > 0 && total > done) st.Add(Util.Eta((total - done) / (double)s.Speed));
            string avg = "";
            if (!busy && rows.Count > 0 && paused == 0)
            {
                int files; long fetched; double secs;
                string count = Fmt.Count(s.Stopped.Count(d => d.IsComplete && !d.IsMetadata), "file downloaded", "files downloaded") + (skipped > 0 ? ", " + skipped + " skipped (already there)" : "") + (failed > 0 ? ", " + failed + " failed" : "");
                // the queue's total once it has finished, like rc: "3 files downloaded: 6.20 GB in 2 min 05 s at 50.8 MB/s average"
                if (Core.BatchStats(s, out files, out fetched, out secs))
                {
                    count += ": " + Util.Stats(fetched, 0, secs).Substring("Downloaded ".Length);
                    if (secs >= 0.5 && fetched > 0) avg = "average " + Util.Size(fetched / secs) + "/s";
                }
                st.Add(count);
            }
            statusLbl.Text = string.Join(Util.Dot, st);
            speedLbl.Text = busy ? Util.Size(s.Speed) + "/s" : s.UpSpeed > 0 ? "\u2191 " + Util.Size(s.UpSpeed) + "/s" : avg;

            pauseBtn.Enabled = busy || paused > 0;
            pauseBtn.Text = !busy && paused > 0 ? (scheduled == paused ? "Start now" : "Resume all") : "Pause all";

            Text = busy ? string.Format("{0:N0}% - dl{1}", Math.Floor(pct), queued > 0 ? " (" + queued + " waiting)" : "") : paused > 0 ? (scheduled == paused ? "Scheduled " + Schedule.Start + " - dl" : "Paused - dl") : "dl - Downloads";
            if (busy) { taskbar.State(Handle, total > 0 ? TaskbarState.Normal : TaskbarState.Indeterminate); taskbar.Value(Handle, pct); }
            else if (paused > 0) { taskbar.State(Handle, TaskbarState.Paused); taskbar.Value(Handle, pct); }
            else taskbar.State(Handle, TaskbarState.None);

            // close when done: once a batch has finished without problems
            double now = clock.Elapsed.TotalSeconds;
            if (wasBusy && !busy && paused == 0 && failed == 0 && closeOnDoneBox.Checked && closeAt < 0) closeAt = now + 4;
            wasBusy = busy;
            if (closeAt >= 0)
            {
                if (busy || !closeOnDoneBox.Checked) closeAt = -1;
                else
                {
                    int left = (int)Math.Ceiling(closeAt - now);
                    if (left <= 0) { closeAt = -1; DlContext.Current.CloseWindow(this); return; }
                    Result("Everything is downloaded. Closing in " + left + " s - switch off 'Close when done' to keep it open", Theme.Green);
                }
            }
        }

        /// <summary>Wide enough for the footer buttons and the toggles in one row, tall enough for the header, the progress card,
        /// the toggles, the buttons, and a few rows of the queue and the log.</summary>
        protected override Size ContentMinimum()
        {
            float k = DeviceScale;
            int w = root.Padding.Horizontal + Math.Max(footerButtons.GetPreferredSize(Size.Empty).Width + (int)(40 * k), toggles.GetPreferredSize(Size.Empty).Width);
            var rows = root.GetRowHeights();
            int fixedRows = rows[0] + rows[1] + toggles.GetPreferredSize(Size.Empty).Height + toggles.Margin.Vertical + rows[5];
            int h = root.Padding.Vertical + fixedRows + (int)(200 * k);
            return new Size(w, h);
        }

        /// <summary>For tests: the smallest size the window can be made.</summary>
        public Size ContentMinimumForTest() { return ContentMinimum(); }

        /// <summary>For tests: show a reading without aria2.</summary>
        public void ShowForTest(Snapshot s) { frozen = true; list.FitRowHeight(DeviceScale); Show(s, true); }
        public void LogForTest(LogKind k, string t) { log.Append(new LogEntry(k, t)); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { timer.Dispose(); tip.Dispose(); }
            base.Dispose(disposing);
        }
    }
}

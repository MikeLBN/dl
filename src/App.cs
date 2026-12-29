// dl.exe - the running dl: one window on screen at a time (the downloads or the shelf), the floating widget while
// no dl window has the focus, requests from other dl.exe starts, and when to keep running in the background or quit.
// C# 5 only (built with the csc.exe that ships with Windows).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Dl
{
    public class DlContext : ApplicationContext
    {
        public static DlContext Current;
        public bool Exiting { get; private set; }

        MainForm main;
        ShelfForm shelf;
        Form front;                       // the dl window on screen (downloads or shelf), null in the background
        int modal;                        // Settings / help / a question is open
        ProgressWidget widget;
        readonly Timer timer;
        readonly Stopwatch clock = Stopwatch.StartNew();
        bool everReady, askedAria2;
        readonly Control ui = new Control();          // brings news from the background threads to this one
        readonly System.Threading.EventWaitHandle wake;
        readonly System.Threading.RegisteredWaitHandle wakeWait;
        int refreshing;

        public DlContext()
        {
            Current = this;
            timer = new Timer { Interval = 300 };
            timer.Tick += (s, e) => Tick();
            timer.Start();
            // the timer is only the fallback: requests and new readings show as they come in
            var h = ui.Handle;
            Core.Updated += RefreshSoon;
            try
            {
                wake = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset, Inbox.WakeName);
                wakeWait = System.Threading.ThreadPool.RegisterWaitForSingleObject(wake, (s, timedOut) => RefreshSoon(), null, -1, false);
            }
            catch { }
            Microsoft.Win32.SystemEvents.SessionEnding += (s, e) => Core.Stop();
        }

        /// <summary>Updates the windows now (from any thread; several calls at once count as one).</summary>
        void RefreshSoon()
        {
            if (Exiting || System.Threading.Interlocked.Exchange(ref refreshing, 1) == 1) return;
            try
            {
                ui.BeginInvoke(new Action(() =>
                {
                    System.Threading.Interlocked.Exchange(ref refreshing, 0);
                    if (Exiting) return;
                    if (main != null && !main.IsDisposed) main.RefreshNow();
                    Tick();
                }));
            }
            catch { System.Threading.Interlocked.Exchange(ref refreshing, 0); }
        }

        // ------------------------------------------------------------------ requests (this start, and later ones from the inbox)
        public void Handle(Request r)
        {
            switch (r.Command)
            {
                case "quit": Quit(); return;
                case "pause-all": Core.PauseAll(); return;
                case "resume-all": Core.ResumeAll(); return;
                case "shelf": ShowShelf(r.Links); return;
                case "settings": ShowFront(); OpenOver(front, new SettingsForm()); return;
                case "show": ShowMain(); return;
                case "update": ShowFront(); Updater.CheckAndUpdate(front, true); return;
                case "add":
                    Core.Add(r.Links, Core.AddOptions.From(r));
                    ShowMain();
                    return;
                default:
                    // dl on its own: the downloads when there are any, else the shelf to collect links on
                    var s = Core.Last;
                    bool downloads = s.Ok ? s.Rows().Count > 0 : SessionHasDownloads();
                    if (front != null) ShowFront();
                    else if (downloads && ShelfForm.LoadSaved().Count == 0) ShowMain();
                    else ShowShelf(null);
                    return;
            }
        }

        /// <summary>aria2's saved queue has unfinished downloads from last time (they come back when aria2 starts).</summary>
        static bool SessionHasDownloads()
        {
            try { return System.IO.File.Exists(Aria2Daemon.SessionFile) && new System.IO.FileInfo(Aria2Daemon.SessionFile).Length > 0; } catch { return false; }
        }

        // ------------------------------------------------------------------ windows
        static void Place(Form f, Form near)
        {
            f.StartPosition = FormStartPosition.Manual;
            if (near != null && near.Visible) { f.Location = near.Location; return; }
            var work = Screen.PrimaryScreen.WorkingArea;
            f.Location = new Point(work.Left + (work.Width - f.Width) / 2, work.Top + (work.Height - f.Height) / 2);
        }

        void Bring(Form f)
        {
            if (f.WindowState == FormWindowState.Minimized) f.WindowState = FormWindowState.Normal;
            if (!f.Visible) f.Show();
            f.Activate();
            try { Native.SetForegroundWindow(f.Handle); } catch { }
        }

        public void ShowFront() { if (front != null) Bring(front); else ShowMain(); }

        public void ShowMain()
        {
            if (main == null || main.IsDisposed) { main = new MainForm(); Place(main, front); }
            else if (front != null && front != main) main.Location = front.Location;
            if (front != null && front != main) front.Hide();
            front = main;
            Bring(main);
        }

        public void ShowShelf(IEnumerable<LinkItem> add)
        {
            // a new shelf each time, so it shows the current downloads folder; what's on it comes back from shelf.txt
            if (shelf == null || shelf.IsDisposed || !shelf.Visible)
            {
                if (shelf != null && !shelf.IsDisposed) { Exiting = true; shelf.Close(); shelf.Dispose(); Exiting = false; }
                shelf = new ShelfForm();
                Place(shelf, front);
            }
            if (add != null) shelf.AddItems(add);
            if (front != null && front != shelf) front.Hide();
            front = shelf;
            Bring(shelf);
        }

        /// <summary>Settings or the command-line help take the window's place while they're open, so there's one dl window
        /// to deal with; afterwards the window comes back.</summary>
        public void OpenOver(Form owner, Form f)
        {
            modal++;
            try
            {
                using (f)
                {
                    f.StartPosition = FormStartPosition.Manual;
                    f.Location = owner != null && owner.Visible ? owner.Location : f.Location;
                    f.ShowInTaskbar = true;
                    if (owner != null) owner.Hide();
                    f.ShowDialog();
                }
            }
            finally { modal--; }
            if (owner != null && !owner.IsDisposed && front == owner) Bring(owner);
        }

        /// <summary>The user closed a dl window. With downloads still running dl asks (or does what Settings say):
        /// keep downloading in the background, or quit - unfinished downloads continue the next time dl starts.</summary>
        public void CloseWindow(Form f)
        {
            var s = Core.Last;
            bool busy = s.Running + s.Queued > 0;
            if (busy)
            {
                string pref = Settings.Get("OnClose", "ask");
                if (pref == "ask")
                {
                    modal++;
                    try
                    {
                        using (var d = new CloseDialog(s.Running + s.Queued))
                        {
                            d.StartPosition = FormStartPosition.CenterParent;
                            if (d.ShowDialog(f) != DialogResult.OK) return;
                            pref = d.Choice;
                            if (d.Remember) Settings.Set("OnClose", pref);
                        }
                    }
                    finally { modal--; }
                }
                if (pref == "quit") { Quit(); return; }
                f.Hide();
                if (front == f) front = null;
                Core.Event(LogKind.Info, "Downloading in the background" + (ProgressWidget.IsOn ? " - the floating circle shows the progress; click it to open the downloads" : " - start dl again to see the downloads"));
                return;
            }
            f.Hide();
            if (front == f) front = null;
            int waiting = Schedule.Waiting(s);
            if (waiting > 0)
            {
                string when = "at " + Schedule.Start + (Schedule.NextStart(DateTime.Now, Schedule.Start).Date > DateTime.Today ? " tonight" : "");
                Core.Event(LogKind.Info, "Waiting in the background: " + Fmt.Count(waiting, "scheduled download starts", "scheduled downloads start") + " " + when);
                UpdateTray(s);
                try { tray.ShowBalloonTip(5000, "dl is waiting", Fmt.Count(waiting, "download starts", "downloads start") + " " + when + ". Leave the PC on. Click here to see them.", ToolTipIcon.Info); } catch { }
            }
            if (!KeepRunning(s)) Quit();
        }

        // ------------------------------------------------------------------ the icon by the clock while scheduled downloads wait
        NotifyIcon tray;

        void UpdateTray(Snapshot s)
        {
            int waiting = s.Ok ? Schedule.Waiting(s) : 0;
            bool show = front == null && waiting > 0 && !Exiting;
            if (!show) { if (tray != null && tray.Visible) tray.Visible = false; return; }
            if (tray == null)
            {
                tray = new NotifyIcon { Icon = Theme.MakeIcon() };
                var menu = new ContextMenuStrip { Renderer = new FluentMenuRenderer(), BackColor = Theme.Card, ForeColor = Theme.Text, Font = Theme.UI(9.75f) };
                int px; using (var g = Graphics.FromHwnd(IntPtr.Zero)) px = (int)Math.Round(16 * g.DpiX / 96f);
                menu.ImageScalingSize = new Size(px, px);
                menu.Items.Add("Open the downloads", FluentIcons.Bitmap("arrow_download", px, Theme.Text), (x, e) => ShowMain());
                menu.Items.Add("Start them now", FluentIcons.Bitmap("play", px, Theme.Text), (x, e) => { Core.ResumeAll(); ShowMain(); });
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("Quit dl", FluentIcons.Bitmap("power", px, Theme.Text), (x, e) => Quit());
                tray.ContextMenuStrip = menu;
                tray.MouseClick += (x, e) => { if (e.Button == MouseButtons.Left) ShowMain(); };
                tray.BalloonTipClicked += (x, e) => ShowMain();
            }
            string text = "dl - " + Fmt.Count(waiting, "download starts", "downloads start") + " at " + Schedule.Start;
            tray.Text = text.Length > 63 ? text.Substring(0, 63) : text;
            if (!tray.Visible) tray.Visible = true;
        }

        /// <summary>"dl needs aria2" over the window in front; once aria2 is there, dl starts it.</summary>
        public void SetUpAria2()
        {
            var owner = front;
            if (owner == null) { ShowMain(); owner = front; }
            string result = null;
            modal++;
            try
            {
                using (var f = new Aria2Form())
                {
                    f.StartPosition = FormStartPosition.CenterParent;
                    if (f.ShowDialog(owner) == DialogResult.OK) result = f.Result;
                }
            }
            finally { modal--; }
            if (result != null) Core.RestartDaemon();
        }

        /// <summary>Ends this dl and starts it again (portable mode switched on or off): aria2 stops with its queue saved,
        /// <paramref name="between"/> moves the files, and the new dl shows the downloads.</summary>
        public void Restart(Action between)
        {
            Exiting = true;
            timer.Stop();
            Core.Stop();
            try { between(); }
            catch (Exception ex) { MessageBox.Show("dl couldn't move its settings:\r\n\r\n" + ex.Message, "dl", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            try { Process.Start(new ProcessStartInfo(System.IO.Path.Combine(AppPaths.ExeDir, "dl.exe"), "-show -wait") { UseShellExecute = false, WorkingDirectory = AppPaths.ExeDir }); } catch { }
            Environment.Exit(0);
        }

        bool KeepRunning(Snapshot s)
        {
            if (Core.StartError != null) return false;
            return s.Running + s.Queued > 0 || (s.Seeding > 0 && Settings.GetBool("Seed", false)) || Schedule.Waiting(s) > 0;
        }

        public void Quit()
        {
            if (Exiting) return;
            Exiting = true;
            timer.Stop();
            try { if (widget != null) { widget.Hide(); widget.Dispose(); } } catch { }
            try { if (tray != null) { tray.Visible = false; tray.Dispose(); } } catch { }
            foreach (var f in new Form[] { main, shelf }) try { if (f != null && !f.IsDisposed) { f.Hide(); } } catch { }
            Core.Stop();
            ExitThread();
        }

        // ------------------------------------------------------------------ 3 times a second
        void Tick()
        {
            if (Exiting) return;
            try
            {
                foreach (var r in Inbox.Take()) { Handle(r); if (Exiting) return; }
                var s = Core.Last;
                if (s.Ok) everReady = true;
                // no aria2c.exe yet: offer to get one, once per start (the downloads window has a button for later)
                if (Core.Missing && !askedAria2 && modal == 0 && front != null) { askedAria2 = true; SetUpAria2(); return; }
                // a file with the same name is already there (Settings: ask each time): one question at a time
                if (modal == 0 && Core.AsksWaiting > 0) { AskExisting(); return; }
                UpdateWidget(s);
                UpdateTray(s);
                // in the background with nothing left to do: quit
                if (front == null && modal == 0 && everReady && clock.Elapsed.TotalSeconds > 5 && !KeepRunning(s) && Core.AsksWaiting == 0) Quit();
                if (front == null && modal == 0 && Core.StartError != null && !Core.Missing) Quit();
                if (front == null && modal == 0 && Core.Missing && askedAria2) Quit();
            }
            catch (Exception ex) { Log.Write("warn", "tick: " + ex.Message); }
        }

        void AskExisting()
        {
            var d = Core.NextAsk();
            if (d == null) return;
            modal++;
            try
            {
                using (var f = new ExistsDialog(d.Name, d.Dir.Replace('/', '\\'), Core.AsksWaiting))
                {
                    var owner = front != null && front.Visible ? front : null;
                    f.StartPosition = owner != null ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen;
                    f.ShowDialog(owner);
                    Core.Resolve(d, f.Choice, f.ForAll);
                }
            }
            finally { modal--; }
        }

        void UpdateWidget(Snapshot s)
        {
            // scheduled downloads waiting for the night don't bring up the circle (the icon by the clock shows them)
            bool busy = s.Ok && s.Unfinished - Schedule.Waiting(s) > 0;
            bool show = ProgressWidget.Shows(ProgressWidget.IsOn, ProgressWidget.DlHasFocus(), busy);
            if (!show)
            {
                if (widget != null && widget.Visible) widget.Hide();
                return;
            }
            if (widget == null || widget.IsDisposed)
            {
                widget = new ProgressWidget();
                widget.Clicked += (o, e) => ShowMain();
            }
            long done, total; int unknown;
            Core.Progress(s, out done, out total, out unknown);
            var first = s.Active.Where(d => !d.IsSeeding && !d.IsMetadata).OrderByDescending(d => d.Speed).FirstOrDefault();
            int running = s.Running, queued = s.Queued, paused = s.PausedCount - Schedule.Waiting(s);
            bool allPaused = running + queued == 0 && paused > 0;
            var ws = new WidgetState
            {
                Pct = total > 0 ? done * 100.0 / total : 0,
                FilePct = first != null && first.Total > 0 ? first.Pct : -1,
                Speed = allPaused ? 0 : s.Speed,
                Paused = allPaused,
                Measuring = running > 0 && s.Speed == 0,
                Accent = Theme.AccentColor,
            };
            string eta = !allPaused && s.Speed > 0 && total > done && Core.Measuring(s) == 0 ? Util.Eta((total - done) / (double)s.Speed) : "";
            string text = ProgressWidget.TooltipText(running, queued, paused, ws.Pct, total > 0 ? Util.Size(done) + " of " + Util.Size(total) : "", eta,
                                                     first != null ? first.Name : "", first != null && first.Total > 0 ? Math.Floor(first.Pct) + "% of " + Util.Size(first.Total) : "", ws.Speed);
            widget.SetState(ws, text);
            if (!widget.Visible) { widget.KeepOnScreen(); widget.Show(); }
        }

        protected override void ExitThreadCore()
        {
            if (!Exiting) { Exiting = true; Core.Stop(); }
            base.ExitThreadCore();
        }
    }
}

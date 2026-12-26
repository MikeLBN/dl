// dl.exe - small windows: the command-line help (each example copies itself on click) and the question when the
// window is closed while downloads run.
// C# 5 only (built with the csc.exe that ships with Windows).
using System;
using System.Drawing;
using System.Windows.Forms;

namespace Dl
{
    /// <summary>One example command: click it to copy it. Shows "Copied" for a moment.</summary>
    public class CommandCard : Control
    {
        readonly string command, note;
        bool hover, copied;
        readonly Timer timer = new Timer { Interval = 1500 };
        public CommandCard(string command, string note)
        {
            this.command = command; this.note = note;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            Cursor = Cursors.Hand;
            Margin = new Padding(0, 0, 0, 4);
            timer.Tick += (s, e) => { timer.Stop(); copied = false; Invalidate(); };
            AccessibleName = command;
            AccessibleDescription = note;
        }
        public string Command { get { return command; } }
        Font Mono { get { return new Font("Consolas", Font.SizeInPoints); } }
        void Fit()
        {
            using (var m = Mono) Height = m.Height + (note.Length > 0 ? Font.Height : 0) + Font.Height + 4;
        }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Fit(); }
        protected override void OnCreateControl() { base.OnCreateControl(); Fit(); }
        protected override void ScaleControl(SizeF factor, BoundsSpecified specified) { base.ScaleControl(factor, specified & ~BoundsSpecified.Height); Fit(); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { Copy(); e.Handled = true; } base.OnKeyDown(e); }
        protected override void OnClick(EventArgs e) { Focus(); Copy(); base.OnClick(e); }
        protected override void Dispose(bool disposing) { if (disposing) timer.Dispose(); base.Dispose(disposing); }

        public void Copy()
        {
            try { Clipboard.SetText(command); } catch { return; }
            copied = true; Invalidate();
            timer.Stop(); timer.Start();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Back);
            float k = Fluent.Scale(g);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Fluent.FillRound(g, hover ? Fluent.FillHover : Theme.Card, r, 6 * k);
            Fluent.DrawRound(g, Theme.CardBorder, r, 6 * k, 1f);
            int pad = (int)(16 * k);
            string badge = copied ? "Copied" : "Copy";
            int isz = Font.Height, gap = (int)(6 * k);
            int bw = TextRenderer.MeasureText(badge, Font).Width + isz + gap + pad;
            int top = Font.Height / 2 + 2;
            using (var m = Mono)
            {
                TextRenderer.DrawText(g, command, m, new Rectangle(pad, top, Width - pad * 2 - bw, m.Height), Theme.Text,
                    TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
                if (note.Length > 0)
                    TextRenderer.DrawText(g, note, Font, new Rectangle(pad, top + m.Height, Width - pad * 2 - bw, Font.Height), Theme.Muted,
                        TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            }
            Color bc = copied ? Theme.Green : (hover ? Theme.AccentColor : Theme.Muted);
            int bx = Width - pad - bw + pad / 2;
            FluentIcons.Draw(g, copied ? "checkmark" : "copy", new RectangleF(bx, (Height - isz) / 2f, isz, isz), bc);
            TextRenderer.DrawText(g, badge, Font, new Rectangle(bx + isz + gap, 0, bw - isz - gap, Height), bc,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix);
            if (Focused && ShowFocusCues) Fluent.FocusRing(g, this, 6 * k);
        }
    }

    /// <summary>Command-line documentation (and an error, if the command line was wrong). Each example copies itself on click.</summary>
    public class HelpForm : CardsForm
    {
        public HelpForm(string error) : base("dl - Command line", new Size(720, 760))
        {
            SuspendLayout();
            Title("dl on the command line");
            if (!string.IsNullOrEmpty(error))
                List.Controls.Add(new Label { Text = error, ForeColor = Theme.Red, Font = Theme.Semi(9.75f), AutoSize = true, MaximumSize = new Size(640, 0), Margin = new Padding(2, 4, 0, 6), UseMnemonic = false });
            Note("Click an example to copy it. Use dl.exe with its full path if dl isn't on your PATH (Setup can add it). " +
                 "If dl is already open, the links go to it and its window comes to the front.");

            Heading("Download");
            Example("dl \"https://example.com/file.iso\"", "Into your downloads folder (set it in Settings)");
            Example("dl \"magnet:?xt=urn:btih:...\"", "Magnet links, and .torrent or .metalink files by their path");
            Example("dl -dir \"D:\\ISO\" \"https://example.com/a.iso\" \"https://example.com/b.iso\"", "Into that folder (? or -pick opens the folder picker)");
            Example("dl -out \"debian.iso\" \"https://example.com/download?id=42\"", "Save one download under that name");
            Example("dl @\"D:\\links.txt\"", "Every link in a text file (one per line; lines starting with # are skipped)");

            Heading("The queue");
            Example("dl -paused \"https://example.com/big.zip\"", "Add it paused - resume it in the list when you want");
            Example("dl -first \"https://example.com/urgent.pdf\"", "Put it at the front of the queue");
            Example("dl -pause-all", "Pause every download   (-resume-all starts them again)");

            Heading("aria2 options");
            Example("dl -connections 16 \"https://example.com/file.iso\"", "Connections per download, 1 to 16 (default from Settings)");
            Example("dl -opt max-download-limit=2M \"https://example.com/file.iso\"", "Any aria2 option for these downloads; repeat -opt for more");
            Example("dl -opt header=\"Cookie: a=b\" -opt referer=https://example.com/ \"https://example.com/f.zip\"", "Headers, referer, user name (http-user=...) and the like");

            Heading("dl itself");
            Example("dl", "The shelf, or the downloads when there are any");
            Example("dl -shelf", "The shelf, to collect links first");
            Example("dl -show", "The downloads window");
            Example("dl -settings", "Downloads folder, downloads at once, connections, speed limit, window");
            Example("dl -setup", "Choose what's installed: Start menu, PATH, magnet links, torrent files");
            Example("dl -update", "Download and install the newest release");
            Example("dl -quit", "Stop dl and aria2 - unfinished downloads continue next time");
            Example("dl -uninstall", "Remove dl");

            var copyAll = AddButton("Copy all as text", false);
            var close = AddButton("Close", true);
            Buttons.Controls.SetChildIndex(close, 0);
            close.Margin = Padding.Empty; copyAll.Margin = new Padding(8, 0, 0, 0);
            CancelButton = close;
            close.Click += (s, e) => Close();
            copyAll.Click += (s, e) => { try { Clipboard.SetText(CommandLine.Usage.Replace("\r\n", "\n").Replace("\n", "\r\n")); } catch { } };
            ResumeLayout(false);
            FitWidths();
        }

        void Example(string command, string note)
        {
            var c = new CommandCard(command, note) { Font = Font };
            List.Controls.Add(c);
        }
    }

    /// <summary>The window was closed while downloads run: keep downloading in the background, or quit.</summary>
    public class CloseDialog : CardsForm
    {
        public string Choice = "background";
        readonly ToggleSwitch remember;
        public bool Remember { get { return remember.Checked; } }

        public CloseDialog(int running) : base("dl", new Size(560, 400))
        {
            SuspendLayout();
            ShowInTaskbar = false;
            Title(running == 1 ? "1 download isn't finished" : running + " downloads aren't finished");
            bool resume = Settings.GetBool("ResumeOnStart", true);
            var bg = new OptionCard("Keep downloading in the background",
                ProgressWidget.IsOn ? "The floating circle shows the progress; click it to open the downloads" : "Start dl again to see the downloads") { Height = 60, Margin = new Padding(0, 6, 0, 6), Font = Font };
            var quit = new OptionCard("Quit dl", resume ? "Unfinished downloads continue the next time dl starts" : "Unfinished downloads wait in the list until you resume them") { Height = 60, Margin = new Padding(0, 0, 0, 6), Font = Font };
            List.Controls.Add(bg); List.Controls.Add(quit);
            remember = new ToggleSwitch("", false) { ShowLabel = false, AutoSize = true, Font = Font };
            List.Controls.Add(new SettingCard("Don't ask again", "Change it later in Settings > Window", remember));
            bg.Click += (s, e) => { Choice = "background"; DialogResult = DialogResult.OK; Close(); };
            quit.Click += (s, e) => { Choice = "quit"; DialogResult = DialogResult.OK; Close(); };
            var cancel = AddButton("Cancel", false);
            CancelButton = cancel;
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            ResumeLayout(false);
            FitWidths();
        }

        protected override void OnFit(int w) { foreach (Control c in List.Controls) if (c is OptionCard) c.Width = w; }
    }
}

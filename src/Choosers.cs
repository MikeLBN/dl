// dl.exe - small choosers: a speed limit you can type yourself, and what to do with a file that already exists.
// C# 5 only (built with the csc.exe that ships with Windows).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Dl
{
    /// <summary>A speed limit: no limit, a few common ones, the one typed last, and "Custom…" to type your own.</summary>
    public class SpeedLimitDropdown : FluentDropdown
    {
        public static readonly long[] Presets = { 256, 512, 1024, 2048, 5120, 10240, 20480, 51200 };
        readonly string none, title;
        long kb;
        bool busy;
        public event EventHandler LimitChanged;

        public SpeedLimitDropdown(long current, string noLimit, string promptTitle) : base(new[] { noLimit }, 0)
        {
            none = noLimit; title = promptTitle;
            kb = Math.Max(0, current);
            Rebuild();
            SelectedIndexChanged += (s, e) => Picked();
        }

        public long KB { get { return kb; } set { kb = Math.Max(0, value); Rebuild(); } }

        List<long> Values()
        {
            var v = new List<long> { 0 };
            v.AddRange(Presets);
            if (kb > 0 && !Presets.Contains(kb)) v.Add(kb);
            return v;
        }

        public string Name(long v) { return v <= 0 ? none : "Limit " + Util.Speed(v); }

        void Rebuild()
        {
            var v = Values();
            var names = v.Select(Name).ToList();
            names.Add("Custom\u2026");
            busy = true;
            SetItems(names.ToArray(), v.IndexOf(kb));
            busy = false;
        }

        void Picked()
        {
            if (busy) return;
            var v = Values();
            long chosen;
            if (SelectedIndex < v.Count) chosen = v[SelectedIndex];
            else
            {
                long? typed = SpeedPrompt.Ask(FindForm(), title, kb);
                if (typed == null) { Rebuild(); return; }   // cancelled: back to what it was
                chosen = typed.Value;
            }
            bool changed = chosen != kb;
            kb = chosen;
            Rebuild();
            if (changed) { var h = LimitChanged; if (h != null) h(this, EventArgs.Empty); }
        }

        public override Size GetPreferredSize(Size proposed)
        {
            var p = base.GetPreferredSize(proposed);
            return new Size(Math.Max(p.Width, TextRenderer.MeasureText("Limit 100.0 MB/s", Font).Width + Font.Height * 3), p.Height);
        }
    }

    /// <summary>Type a speed: a number, KB/s or MB/s.</summary>
    public class SpeedPrompt : CardsForm
    {
        readonly FluentTextBox number;
        readonly FluentDropdown unit;
        readonly Label problem;
        public long KB = -1;

        public SpeedPrompt(string title, long current) : base("dl - " + title, new Size(460, 300))
        {
            SuspendLayout();
            ShowInTaskbar = false;
            MinimumSize = new Size(400, 280);
            Title(title);
            Note("Type the most it may use, for all downloads together.");
            var card = new FieldCard();
            bool mb = current >= 1024 || current <= 0;
            number = new FluentTextBox(current > 0 ? (mb ? (current / 1024.0).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : current.ToString()) : "") { Dock = DockStyle.Fill, Font = Font, BackColor = Theme.Card };
            unit = new FluentDropdown(new[] { "KB/s", "MB/s" }, mb ? 1 : 0) { Dock = DockStyle.Right, Font = Font, BackColor = Theme.Card };
            unit.Width = unit.GetPreferredSize(Size.Empty).Width;
            card.Controls.Add(number); card.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8, BackColor = Theme.Card }); card.Controls.Add(unit);
            List.Controls.Add(card);
            problem = Note("");
            problem.ForeColor = Theme.Red;
            var ok = AddButton("Set limit", true);
            var cancel = AddButton("Cancel", false);
            AcceptButton = ok; CancelButton = cancel;
            ok.Click += (s, e) =>
            {
                long v = Util.ParseSpeedKB(number.Text, unit.SelectedIndex == 1);
                if (v <= 0) { problem.Text = "Type a number above 0, like 500 KB/s or 2.5 MB/s."; return; }
                KB = v; DialogResult = DialogResult.OK; Close();
            };
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            Shown += (s, e) => { number.Box.Focus(); number.Box.SelectAll(); };
            ResumeLayout(false);
            FitWidths();
        }

        public static long? Ask(IWin32Window owner, string title, long current)
        {
            using (var p = new SpeedPrompt(title, current))
            {
                p.StartPosition = owner != null ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen;
                if (owner is Form && ((Form)owner).TopMost) p.TopMost = true;
                return p.ShowDialog(owner) == DialogResult.OK ? p.KB : (long?)null;
            }
        }
    }

    /// <summary>A file with the same name is already in the folder: replace it, keep both, or skip this download.</summary>
    public class ExistsDialog : CardsForm
    {
        public string Choice = "skip";
        readonly ToggleSwitch all;
        public bool ForAll { get { return all.Checked; } }

        public ExistsDialog(string name, string folder, int more) : base("dl - File already exists", new Size(580, 470))
        {
            SuspendLayout();
            TopMost = true;
            Title(name + " is already there");
            Note("A file with this name is already in " + folder + ".");
            var replace = new OptionCard("Replace it", "Download it again over the file that's there") { Height = 60, Margin = new Padding(0, 6, 0, 6), Font = Font };
            var both = new OptionCard("Keep both", "Save the new one under a numbered name, like " + Numbered(name)) { Height = 60, Margin = new Padding(0, 0, 0, 6), Font = Font };
            var skip = new OptionCard("Skip it", "Keep the file that's there and don't download this one") { Height = 60, Margin = new Padding(0, 0, 0, 6), Font = Font };
            List.Controls.Add(replace); List.Controls.Add(both); List.Controls.Add(skip);
            all = new ToggleSwitch("", false) { ShowLabel = false, AutoSize = true, Font = Font };
            List.Controls.Add(new SettingCard(more > 0 ? "Do the same for the other " + Fmt.Count(more, "file", "files") : "Do the same for other files that already exist",
                                              "Until dl closes. Settings > Downloads sets it for good", all));
            replace.Click += (s, e) => Pick("replace");
            both.Click += (s, e) => Pick("rename");
            skip.Click += (s, e) => Pick("skip");
            var cancel = AddButton("Skip", false);
            CancelButton = cancel;
            cancel.Click += (s, e) => Pick("skip");
            ResumeLayout(false);
            FitWidths();
        }

        void Pick(string c) { Choice = c; DialogResult = DialogResult.OK; Close(); }

        public static string Numbered(string name)
        {
            string ext = System.IO.Path.GetExtension(name);
            return ext.Length > 0 && ext.Length < name.Length ? name.Substring(0, name.Length - ext.Length) + ".1" + ext : name + ".1";
        }

        protected override void OnFit(int w) { foreach (Control c in List.Controls) if (c is OptionCard) c.Width = w; }
    }

    /// <summary>When scheduled downloads run: start at a time, and pause at a time (or let them finish).</summary>
    public class ScheduleDialog : CardsForm
    {
        readonly FluentDropdown startBox, stopBox;
        readonly string[] times = Schedule.Times();
        public string StartAt { get { return times[startBox.SelectedIndex]; } }
        public string StopAt { get { return stopBox.SelectedIndex == 0 ? "" : times[stopBox.SelectedIndex - 1]; } }

        public ScheduleDialog(string what) : base("dl - Schedule", new Size(580, 470))
        {
            SuspendLayout();
            ShowInTaskbar = false;
            Title("Schedule " + what);
            Note("They wait in the queue, paused, and download at the time you choose - at night, when nobody needs the connection.");
            int si = Array.IndexOf(times, Schedule.Start), ei = Array.IndexOf(times, Schedule.Stop);
            startBox = Drop(times, si < 0 ? 2 : si);
            List.Controls.Add(new SettingCard("Start at", "Every day at this time, until they're all downloaded", startBox));
            var stops = new List<string> { "Don't pause - let them finish" };
            stops.AddRange(times);
            stopBox = Drop(stops.ToArray(), Schedule.Stop.Length == 0 ? 0 : ei < 0 ? 15 : ei + 1);
            List.Controls.Add(new SettingCard("Pause at", "What isn't finished by then pauses and carries on the next night", stopBox));
            Note("Leave the PC on. dl waits in the background (its icon is by the clock) and keeps the PC from going to sleep until then - Settings > Keep the PC awake. "
                 + "Already scheduled downloads use the new times too.");
            var ok = AddButton("Schedule", true);
            var cancel = AddButton("Cancel", false);
            AcceptButton = ok; CancelButton = cancel;
            ok.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            ResumeLayout(false);
            FitWidths();
        }

        FluentDropdown Drop(string[] items, int index)
        {
            var d = new FluentDropdown(items, index) { Font = Font };
            d.Size = new Size(Math.Max(120, d.GetPreferredSize(Size.Empty).Width), d.GetPreferredSize(Size.Empty).Height);
            return d;
        }
    }
}

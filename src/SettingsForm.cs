// dl.exe - Settings (dl -settings), laid out like Windows 11 Settings: cards with a description and the control on the right.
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
    public class SettingsForm : CardsForm
    {
        readonly FluentTextBox folder, extra;
        readonly FluentDropdown atOnce, conns, existing, theme, onClose, ipv6, seedRatio, seedTime;
        readonly SpeedLimitDropdown limit, upLimit;
        readonly List<Control> seedCards = new List<Control>();
        public static readonly string[] ExistingModes = { "rename", "replace", "skip", "ask" };
        public static readonly double[] Ratios = { 0, 0.5, 1, 1.5, 2, 3, 5 };
        public static readonly int[] SeedTimes = { 0, 15, 30, 60, 120, 360, 720, 1440, 10080 };

        public static string RatioName(double r) { return r <= 0 ? "No ratio limit" : "At ratio " + r.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture); }
        public static string MinutesName(int m)
        {
            if (m <= 0) return "No time limit";
            if (m % 10080 == 0) return Fmt.Count(m / 10080, "week", "weeks");
            if (m % 1440 == 0) return Fmt.Count(m / 1440, "day", "days");
            if (m % 60 == 0) return Fmt.Count(m / 60, "hour", "hours");
            return Fmt.Count(m, "minute", "minutes");
        }
        static readonly string[] IPv6Modes = { "auto", "on", "off" };
        readonly ToggleSwitch resume, awake, seed, wClose, wTop, wWidget, portable;
        readonly FluentTextBox aria2Path;
        readonly Label aria2Note;
        bool aria2Changed;
        public static readonly int[] AtOnce = { 1, 2, 3, 4, 5, 6, 8, 10 };
        public static readonly int[] Conns = { 1, 2, 4, 8, 16 };
        static readonly string[] Themes = { "system", "light", "dark" };
        static readonly string[] OnClose = { "ask", "background", "quit" };

        static int Index(int[] list, int v) { int i = Array.IndexOf(list, v); if (i >= 0) return i; for (i = 0; i < list.Length; i++) if (list[i] >= v) return i; return list.Length - 1; }

        public SettingsForm() : base("dl - Settings", new Size(660, 760))
        {
            SuspendLayout();
            MinimizeBox = true;
            Title("Settings");
            var help = new LinkLabel { Text = "dl works from the command line too - see the examples", AutoSize = true, Margin = new Padding(2, 2, 0, 4), LinkColor = Theme.AccentColor, ActiveLinkColor = Theme.AccentColor,
                                       VisitedLinkColor = Theme.AccentColor, LinkBehavior = LinkBehavior.HoverUnderline, UseMnemonic = false };
            help.LinkClicked += (s, e) => { using (var h = new HelpForm(null)) { h.StartPosition = FormStartPosition.CenterParent; h.ShowDialog(this); } };
            List.Controls.Add(help);

            Heading("Downloads");
            var card = new FieldCard();
            folder = new FluentTextBox(DaemonOptions.DownloadDir) { Dock = DockStyle.Fill, Font = Font, BackColor = Theme.Card };
            var browse = new FluentButton("Browse...") { Dock = DockStyle.Right, Margin = Padding.Empty, BackColor = Theme.Card };
            card.Controls.Add(folder); card.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8, BackColor = Theme.Card }); card.Controls.Add(browse);
            card.Height = (int)(Font.Height * 2.0) + card.Padding.Vertical;
            browse.Width = browse.GetPreferredSize(Size.Empty).Width;
            browse.Click += (s, e) => { string p = FolderPicker.Pick("Downloads folder - choose where dl saves downloads", "Choose", "downloads"); if (!string.IsNullOrEmpty(p)) folder.Text = p; };
            List.Controls.Add(card);
            Note("Where downloads go unless you choose another folder (Download to\u2026 on the shelf, or -dir on the command line).");

            atOnce = Drop(AtOnce.Select(n => n == 1 ? "1 at a time" : n + " at once").ToArray(), Index(AtOnce, Settings.GetInt("MaxDownloads", 3)));
            List.Controls.Add(new SettingCard("Downloads at once", "The rest wait in the queue, in its order", atOnce));
            conns = Drop(Conns.Select(n => n == 1 ? "1 connection" : n + " connections").ToArray(), Index(Conns, Settings.GetInt("Connections", 8)));
            List.Controls.Add(new SettingCard("Connections per download", "More connections are often faster; some servers allow only a few", conns));
            limit = Limit(Settings.GetInt("LimitKB", 0), "No speed limit", "Download speed limit");
            List.Controls.Add(new SettingCard("Speed limit", "For all downloads together (also in the downloads window). Custom… lets you type your own", limit));
            int ex = Array.IndexOf(ExistingModes, Settings.Get("Existing", "rename"));
            existing = Drop(new[] { "Keep both - name the new one file.1.ext", "Replace it", "Skip it - keep the file that's there", "Ask each time" }, ex < 0 ? 0 : ex);
            List.Controls.Add(new SettingCard("When a file with the same name exists", "", existing));
            int v6 = Array.IndexOf(IPv6Modes, Settings.Get("IPv6", "auto"));
            ipv6 = Drop(new[] { "Automatic", "Always use it", "Never - IPv4 only" }, v6 < 0 ? 0 : v6);
            List.Controls.Add(new SettingCard("IPv6", Network.HasIPv6Route() ? "This PC has IPv6. Automatic: if a server can't be reached over IPv6, dl switches to IPv4" : "This PC has no IPv6 route, so Automatic connects over IPv4", ipv6));
            resume = Row("Continue unfinished downloads when dl starts", "Otherwise they wait, paused, until you resume them", Settings.GetBool("ResumeOnStart", true));
            awake = Row("Keep the PC awake while downloading", "Windows doesn't go to sleep while something downloads (the screen can still turn off)", Settings.GetBool("KeepAwake", true));

            Heading("Torrents");
            seed = Row("Keep seeding after a torrent finishes", "Share it with others until a limit below is reached or you remove it from the list (off: stop as soon as it's downloaded)", Settings.GetBool("Seed", false));
            double ratio = Settings.GetDouble("SeedRatio", 0);
            var rv = Ratios.ToList(); if (!rv.Contains(ratio)) rv.Add(ratio);
            seedRatio = Drop(rv.Select(RatioName).ToArray(), rv.IndexOf(ratio));
            seedRatio.Tag = rv;
            seedCards.Add(new SettingCard("Stop seeding at a share ratio", "1.0 = when you've uploaded as much as you downloaded", seedRatio));
            int mins = Settings.GetInt("SeedMinutes", 0);
            var tv = SeedTimes.ToList(); if (!tv.Contains(mins)) tv.Add(mins);
            seedTime = Drop(tv.Select(MinutesName).ToArray(), tv.IndexOf(mins));
            seedTime.Tag = tv;
            seedCards.Add(new SettingCard("Stop seeding after", "Whichever comes first, the ratio or the time", seedTime));
            upLimit = Limit(Settings.GetInt("UpLimitKB", 0), "No upload limit", "Upload speed limit");
            seedCards.Add(new SettingCard("Upload speed limit", "For all torrents together. Custom… lets you type your own", upLimit));
            foreach (var c in seedCards) { c.Visible = seed.Checked; List.Controls.Add(c); }
            seed.CheckedChanged += (s, e) => { foreach (var c in seedCards) c.Visible = seed.Checked; FitWidths(); };

            Heading("Window");
            int ti = Array.IndexOf(Themes, Settings.Get("Theme", "system").ToLowerInvariant());
            theme = Drop(new[] { "Same as Windows", "Light", "Dark" }, ti < 0 ? 0 : ti);
            List.Controls.Add(new SettingCard("Theme", "Takes effect the next time a dl window opens", theme));
            wClose = Row("Close when done", "The downloads window closes 4 seconds after everything has downloaded", Settings.GetBool("CloseOnDone", false));
            wTop = Row("Keep on top", "The downloads window stays above other windows", Settings.GetBool("OnTop", false));
            wWidget = Row("Floating progress widget", "While downloads run and no dl window is in front, a small circle shows the progress; click it to open the downloads", ProgressWidget.IsOn);
            int oc = Array.IndexOf(OnClose, Settings.Get("OnClose", "ask"));
            onClose = Drop(new[] { "Ask", "Keep downloading in the background", "Quit" }, oc < 0 ? 0 : oc);
            List.Controls.Add(new SettingCard("Closing the window while downloading", "Quitting saves the queue: unfinished downloads continue next time", onClose));

            Heading("aria2");
            var found = Aria2Locator.Find();
            string running = Core.Daemon != null && Core.Daemon.Version.Length > 0 ? "aria2 " + Core.Daemon.Version + ": " : "";
            aria2Note = Note(found != null ? running + found.Path + " (" + found.Where + ")" : "No aria2c.exe found yet - choose one below, or get it from GitHub.");
            if (found == null) aria2Note.ForeColor = Theme.Amber;
            var pathCard = new FieldCard();
            aria2Path = new FluentTextBox(Settings.Get("Aria2Path", "")) { Dock = DockStyle.Fill, Font = Font, BackColor = Theme.Card };
            var pickExe = new FluentButton("Browse...") { Dock = DockStyle.Right, Margin = Padding.Empty, BackColor = Theme.Card };
            var getIt = new FluentButton("Get from GitHub") { Dock = DockStyle.Right, Margin = Padding.Empty, BackColor = Theme.Card };
            pathCard.Controls.Add(aria2Path); pathCard.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8, BackColor = Theme.Card }); pathCard.Controls.Add(pickExe);
            pathCard.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8, BackColor = Theme.Card }); pathCard.Controls.Add(getIt);
            pathCard.Height = (int)(Font.Height * 2.0) + pathCard.Padding.Vertical;
            pickExe.Width = pickExe.GetPreferredSize(Size.Empty).Width; getIt.Width = getIt.GetPreferredSize(Size.Empty).Width;
            List.Controls.Add(pathCard);
            Note("Leave it empty and dl finds aria2c.exe by itself: next to dl.exe, in the aria2 folder dl downloads it to, or on PATH.");
            pickExe.Click += (s, e) =>
            {
                using (var d = new OpenFileDialog { Title = "Choose aria2c.exe", Filter = "aria2c.exe|aria2c.exe|Programs (*.exe)|*.exe", CheckFileExists = true })
                    if (d.ShowDialog(this) == DialogResult.OK) aria2Path.Text = d.FileName;
            };
            getIt.Click += (s, e) =>
            {
                using (var f = new Aria2Form())
                {
                    f.StartPosition = FormStartPosition.CenterParent;
                    if (f.ShowDialog(this) == DialogResult.OK)
                    {
                        aria2Path.Text = Settings.Get("Aria2Path", "");
                        var now = Aria2Locator.Find();
                        if (now != null) { aria2Note.Text = now.Path + " (" + now.Where + ")"; aria2Note.ForeColor = Theme.Muted; }
                        aria2Changed = true;
                    }
                }
            };
            var extraCard = new FieldCard();
            extra = new FluentTextBox(Settings.Get("Aria2Extra", "")) { Dock = DockStyle.Fill, Font = Font, BackColor = Theme.Card };
            extraCard.Controls.Add(extra);
            extraCard.Height = (int)(Font.Height * 2.0) + extraCard.Padding.Vertical;
            List.Controls.Add(extraCard);
            Note("Extra aria2 options for every download, like  --user-agent=Mozilla/5.0  --all-proxy=http://proxy:8080. Saving a new aria2 or new options restarts aria2; running downloads continue after a moment.");

            Heading("Portable");
            portable = Row("Portable mode", "Keep the settings in dl.ini and the queue, shelf and logs in dl-data, next to dl.exe in " + AppPaths.ExeDir, AppPaths.Portable);
            Note(AppPaths.Portable ? "Now portable: everything is in dl's folder. Switch it off to move the settings to your user profile (%LOCALAPPDATA%\\dl)."
                                   : "Now in your user profile (" + AppPaths.Data + "). Switching it on moves the settings and the queue into dl's folder; dl restarts.");

            Heading("Installation");
            var setupBtn = new FluentButton("Open Setup") { Font = Font };
            setupBtn.Size = setupBtn.GetPreferredSize(Size.Empty);
            string dir = Installer.InstallDir;
            List.Controls.Add(new SettingCard(dir != null ? "Installed in " + dir : AppPaths.Portable ? "Portable, not installed" : "Not installed", "Start menu, PATH, magnet links and torrent files - or uninstall", setupBtn));
            setupBtn.Click += (s, e) =>
            {
                try { Process.Start(new ProcessStartInfo(Path.Combine(AppPaths.ExeDir, "dl.exe"), "-setup") { UseShellExecute = false, WorkingDirectory = AppPaths.ExeDir }); } catch { }
            };

            var save = AddButton("Save", true);
            var cancel = AddButton("Cancel", false);
            var update = new FluentButton("Check for updates") { Dock = DockStyle.Left, Margin = Padding.Empty };
            Footer.Controls.Add(update);
            AcceptButton = save; CancelButton = cancel;
            save.Click += (s, e) => { if (SaveAll()) { DialogResult = DialogResult.OK; Close(); } };
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            update.Click += (s, e) => Updater.CheckAndUpdate(this, DlContext.Current != null);
            ResumeLayout(false);
            FitWidths();
        }

        SpeedLimitDropdown Limit(long kb, string none, string title)
        {
            var d = new SpeedLimitDropdown(kb, none, title) { Font = Font };
            d.Size = new Size(Math.Max(170, d.GetPreferredSize(Size.Empty).Width), d.GetPreferredSize(Size.Empty).Height);
            return d;
        }

        FluentDropdown Drop(string[] items, int index)
        {
            var d = new FluentDropdown(items, index) { Font = Font };
            d.Size = new Size(Math.Max(170, d.GetPreferredSize(Size.Empty).Width), d.GetPreferredSize(Size.Empty).Height);
            return d;
        }

        bool SaveAll()
        {
            string dir = Environment.ExpandEnvironmentVariables(folder.Text.Trim().Trim('"'));
            if (dir.Length == 0 || !Path.IsPathRooted(dir))
            {
                MessageBox.Show(this, "Enter the full path of the downloads folder, for example\r\n" + Native.DownloadsFolder, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            try { Directory.CreateDirectory(dir); }
            catch (Exception ex) { MessageBox.Show(this, "The folder can't be used:\r\n\r\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return false; }
            string oldExtra = Settings.Get("Aria2Extra", ""), oldPath = Settings.Get("Aria2Path", ""), oldV6 = Settings.Get("IPv6", "auto");
            string newPath = aria2Path.Text.Trim().Trim('"');
            if (newPath.Length > 0 && !File.Exists(Environment.ExpandEnvironmentVariables(newPath)) && !File.Exists(Path.Combine(Environment.ExpandEnvironmentVariables(newPath), "aria2c.exe")))
            {
                MessageBox.Show(this, "There's no aria2c.exe at\r\n" + newPath + "\r\n\r\nLeave the field empty to let dl find it.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            if (portable.Checked != AppPaths.Portable && Environment.GetEnvironmentVariable("DL_DATA") == null)
            {
                string why = portable.Checked ? AppPaths.CanWrite(AppPaths.ExeDir) : null;
                if (why != null) { MessageBox.Show(this, "dl can't write in its own folder, so it can't be portable there:\r\n" + AppPaths.ExeDir + "\r\n\r\n" + why, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return false; }
            }
            Settings.Set("DownloadDir", string.Equals(dir.TrimEnd('\\'), Native.DownloadsFolder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ? "" : dir);
            Settings.Set("MaxDownloads", AtOnce[atOnce.SelectedIndex].ToString());
            Settings.Set("Connections", Conns[conns.SelectedIndex].ToString());
            Settings.Set("LimitKB", limit.KB.ToString());
            Settings.Set("Existing", ExistingModes[existing.SelectedIndex]);
            Core.ResetExistingForAll();
            Settings.Set("SeedRatio", ((List<double>)seedRatio.Tag)[seedRatio.SelectedIndex].ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture));
            Settings.Set("SeedMinutes", ((List<int>)seedTime.Tag)[seedTime.SelectedIndex].ToString());
            Settings.Set("UpLimitKB", upLimit.KB.ToString());
            Settings.SetBool("ResumeOnStart", resume.Checked);
            Settings.SetBool("KeepAwake", awake.Checked);
            Settings.SetBool("Seed", seed.Checked);
            Settings.Set("Theme", Themes[theme.SelectedIndex]);
            Settings.SetBool("CloseOnDone", wClose.Checked);
            Settings.SetBool("OnTop", wTop.Checked);
            ProgressWidget.IsOn = wWidget.Checked;
            Settings.Set("OnClose", OnClose[onClose.SelectedIndex]);
            Settings.Set("Aria2Extra", extra.Text.Trim());
            Settings.Set("Aria2Path", newPath);
            Settings.Set("IPv6", IPv6Modes[ipv6.SelectedIndex]);
            bool restartAria2 = aria2Changed || newPath != oldPath || extra.Text.Trim() != oldExtra || IPv6Modes[ipv6.SelectedIndex] != oldV6;
            if (portable.Checked != AppPaths.Portable && Environment.GetEnvironmentVariable("DL_DATA") == null && DlContext.Current != null)
            {
                bool on = portable.Checked;
                if (MessageBox.Show(this, (on ? "dl moves its settings and queue into " + AppPaths.ExeDir : "dl moves its settings and queue into " + AppPaths.DefaultData) +
                                    " and restarts. Running downloads continue after a moment.", Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return false;
                string exeDir = AppPaths.ExeDir, data = AppPaths.Data, local = AppPaths.DefaultData;
                DlContext.Current.Restart(() => { if (on) PortableMode.Enable(exeDir, data); else PortableMode.Disable(exeDir, local); });
                return true;
            }
            if (restartAria2 && (Core.Ready || Core.StartError != null) && DlContext.Current != null) Core.RestartDaemon();
            else if (Core.Ready) Core.ApplySettings();
            return true;
        }
    }
}

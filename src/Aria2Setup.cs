// dl.exe - finding aria2c.exe (not shipped with dl): the one chosen in Settings, one next to dl.exe, one dl downloaded,
// or one on PATH. If there's none, dl offers to download the official Windows build from aria2's GitHub releases.
// C# 5 only (built with the csc.exe that ships with Windows).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Dl
{
    public class Aria2Found
    {
        public string Path, Where;
        public override string ToString() { return Path + " (" + Where + ")"; }
    }

    public class Aria2MissingException : Exception
    {
        public Aria2MissingException() : base("aria2c.exe wasn't found: not chosen in Settings, not next to dl.exe and not on PATH.") { }
    }

    public static class Aria2Locator
    {
        public const string Exe = "aria2c.exe";
        public const string Marker = "downloaded-by-dl.txt";

        /// <summary>The first aria2c.exe of: Settings, next to dl.exe, dl's own aria2 folders, PATH. null if there's none.</summary>
        public static Aria2Found Find(string setting, string exeDir, string dataDir, IEnumerable<string> pathDirs)
        {
            if (!string.IsNullOrWhiteSpace(setting))
            {
                string s = Environment.ExpandEnvironmentVariables(setting.Trim().Trim('"'));
                if (Directory.Exists(s)) s = System.IO.Path.Combine(s, Exe);
                if (File.Exists(s)) return new Aria2Found { Path = System.IO.Path.GetFullPath(s), Where = "chosen in Settings" };
            }
            foreach (var c in new[] { System.IO.Path.Combine(exeDir, Exe), System.IO.Path.Combine(exeDir, "aria2", Exe), System.IO.Path.Combine(dataDir, "aria2", Exe) })
                if (File.Exists(c))
                    return new Aria2Found { Path = c, Where = File.Exists(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(c), Marker)) ? "downloaded by dl" : "next to dl.exe" };
            foreach (var d in pathDirs)
            {
                try
                {
                    string c = System.IO.Path.Combine(d, Exe);
                    if (File.Exists(c)) return new Aria2Found { Path = c, Where = "on PATH" };
                }
                catch { }
            }
            return null;
        }

        public static Aria2Found Find() { return Find(Settings.Get("Aria2Path", ""), AppPaths.ExeDir, AppPaths.Data, PathDirs()); }

        /// <summary>PATH as this process sees it, plus the user's and the system's PATH as they are now (something installed a
        /// moment ago, with winget or scoop, isn't in this process's copy yet).</summary>
        public static List<string> PathDirs()
        {
            var raw = new List<string> { Environment.GetEnvironmentVariable("PATH") ?? "" };
            try { using (var k = Registry.CurrentUser.OpenSubKey("Environment")) if (k != null) raw.Add(k.GetValue("Path") as string ?? ""); } catch { }
            try { using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Environment")) if (k != null) raw.Add(k.GetValue("Path") as string ?? ""); } catch { }
            var dirs = new List<string>();
            foreach (var r in raw)
                foreach (var part in r.Split(';'))
                {
                    string d = Environment.ExpandEnvironmentVariables(part.Trim().Trim('"'));
                    if (d.Length > 0 && !dirs.Contains(d, StringComparer.OrdinalIgnoreCase)) dirs.Add(d);
                }
            return dirs;
        }

        /// <summary>Where dl saves aria2 it downloads: an aria2 folder next to dl.exe, or in dl's data folder if dl's own folder is read-only.</summary>
        public static string DownloadDir
        {
            get { return AppPaths.CanWrite(AppPaths.ExeDir) == null ? System.IO.Path.Combine(AppPaths.ExeDir, "aria2") : System.IO.Path.Combine(AppPaths.Data, "aria2"); }
        }
    }

    /// <summary>Downloads the official aria2 Windows build from aria2's GitHub releases and checks it against its known checksum.</summary>
    public static class Aria2Getter
    {
        public const string Version = "1.37.0";
        public const string ZipName = "aria2-1.37.0-win-64bit-build1.zip";
        public const string Url = "https://github.com/aria2/aria2/releases/download/release-1.37.0/" + ZipName;
        public const string Sha256 = "67d015301eef0b612191212d564c5bb0a14b5b9c4796b76454276a4d28d9b288";

        /// <summary>Downloads and unpacks aria2c.exe (with its license files) into <paramref name="targetDir"/>; returns its path.
        /// <paramref name="progress"/> gets short status lines.</summary>
        public static string Get(string targetDir, Action<string> progress)
        {
            if (!Environment.Is64BitOperatingSystem) throw new Exception("The aria2 build on GitHub is for 64-bit Windows. Get a 32-bit aria2c.exe yourself and choose it in Settings.");
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dl-aria2-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tmp);
            try
            {
                string zip = System.IO.Path.Combine(tmp, ZipName);
                using (var wc = new WebClient())
                {
                    wc.Headers[HttpRequestHeader.UserAgent] = "dl.exe";
                    if (progress != null) wc.DownloadProgressChanged += (s, e) => progress("Downloading aria2 " + Version + "\u2026 " + Util.Size(e.BytesReceived) + (e.TotalBytesToReceive > 0 ? " of " + Util.Size(e.TotalBytesToReceive) : ""));
                    var done = new ManualResetEvent(false);
                    Exception err = null;
                    wc.DownloadFileCompleted += (s, e) => { err = e.Error; done.Set(); };
                    wc.DownloadFileAsync(new Uri(Url), zip);
                    if (!done.WaitOne(TimeSpan.FromMinutes(5))) { wc.CancelAsync(); throw new Exception("The download from GitHub took more than 5 minutes."); }
                    if (err != null) throw new Exception("Couldn't download aria2 from GitHub: " + err.Message);
                }
                if (progress != null) progress("Checking the download\u2026");
                string hash;
                using (var sha = SHA256.Create()) using (var f = File.OpenRead(zip)) hash = BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
                if (hash != Sha256) throw new Exception("The file from GitHub isn't the aria2 " + Version + " build dl expects (its checksum differs), so dl didn't use it.");
                string x = System.IO.Path.Combine(tmp, "x");
                ZipFile.ExtractToDirectory(zip, x);
                string exe = Directory.GetFiles(x, Aria2Locator.Exe, SearchOption.AllDirectories).FirstOrDefault();
                if (exe == null) throw new Exception("The aria2 download doesn't contain aria2c.exe.");
                string from = System.IO.Path.GetDirectoryName(exe);
                Directory.CreateDirectory(targetDir);
                foreach (var name in new[] { Aria2Locator.Exe, "COPYING", "AUTHORS", "LICENSE.OpenSSL" })
                {
                    string src = System.IO.Path.Combine(from, name);
                    if (!File.Exists(src)) continue;
                    string dst = System.IO.Path.Combine(targetDir, name);
                    // a running aria2c.exe can't be overwritten, but can be renamed
                    if (File.Exists(dst)) File.Move(dst, dst + ".old-" + DateTime.Now.Ticks);
                    File.Copy(src, dst);
                }
                File.WriteAllText(System.IO.Path.Combine(targetDir, Aria2Locator.Marker),
                    "aria2 " + Version + " for 64-bit Windows, downloaded by dl on " + DateTime.Now.ToString("yyyy-MM-dd") + " from\r\n" + Url +
                    "\r\n\r\naria2 is free software (GNU GPL version 2 or later, see COPYING). Source: https://github.com/aria2/aria2\r\n");
                try { foreach (var old in Directory.GetFiles(targetDir, "*.old-*")) try { File.Delete(old); } catch { } } catch { }
                return System.IO.Path.Combine(targetDir, Aria2Locator.Exe);
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }
    }

    /// <summary>"dl needs aria2": download it from GitHub, choose an aria2c.exe, or look again after installing it.</summary>
    public class Aria2Form : CardsForm
    {
        readonly Label status;
        readonly List<OptionCard> cards = new List<OptionCard>();
        bool busy;

        public Aria2Form() : base("dl - aria2", new Size(600, 520))
        {
            SuspendLayout();
            ShowInTaskbar = true;
            var found = Aria2Locator.Find();
            Title(found == null ? "dl needs aria2" : "aria2");
            Note(found == null
                ? "aria2 does the downloading. dl looked in Settings, next to dl.exe and on PATH and didn't find aria2c.exe."
                : "dl uses " + found.Path + " (" + found.Where + ").");
            string dir = Aria2Locator.DownloadDir;
            Add("Download aria2 from GitHub", "aria2 " + Aria2Getter.Version + " for 64-bit Windows (2.4 MB) from github.com/aria2/aria2, into " + dir, GetIt);
            Add("Choose aria2c.exe\u2026", "If you already have aria2 somewhere", ChooseIt);
            Add("Look again", "After installing it yourself, for example with  winget install aria2.aria2  or  scoop install aria2", LookAgain);
            status = new Label { AutoSize = true, ForeColor = Theme.Muted, UseMnemonic = false, MaximumSize = new Size(560, 0), Margin = new Padding(2, 8, 0, 4) };
            List.Controls.Add(status);
            var cancel = AddButton("Close", false);
            CancelButton = cancel;
            cancel.Click += (s, e) => { if (!busy) Close(); };
            ResumeLayout(false);
            FitWidths();
        }

        /// <summary>The aria2c.exe that was set up, when the window ends with OK.</summary>
        public string Result;

        void Add(string title, string note, Action click)
        {
            var c = new OptionCard(title, note) { Height = 60, Margin = new Padding(0, 6, 0, 0), Font = Font };
            c.Click += (s, e) => { if (!busy) click(); };
            cards.Add(c);
            List.Controls.Add(c);
        }

        protected override void OnFit(int w) { foreach (var c in cards) c.Width = w; }

        void Say(string text, Color c) { status.Text = text; status.ForeColor = c; }

        void Done(string path, string how)
        {
            Result = path;
            Say(how + ": " + path, Theme.Green);
            DialogResult = DialogResult.OK;
            var t = new System.Windows.Forms.Timer { Interval = 900 };
            t.Tick += (s, e) => { t.Dispose(); Close(); };
            t.Start();
        }

        void GetIt()
        {
            busy = true;
            UseWaitCursor = true;
            Say("Downloading aria2 " + Aria2Getter.Version + " from GitHub\u2026", Theme.Muted);
            string dir = Aria2Locator.DownloadDir;
            var th = new Thread(() =>
            {
                string path = null, error = null;
                try { path = Aria2Getter.Get(dir, msg => { try { BeginInvoke(new Action(() => Say(msg, Theme.Muted))); } catch { } }); }
                catch (Exception ex) { error = ex.Message; }
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        busy = false; UseWaitCursor = false;
                        if (path != null)
                        {
                            // a copy chosen earlier in Settings would win over the new one
                            string chosen = Settings.Get("Aria2Path", "");
                            if (chosen.Length > 0 && !File.Exists(Environment.ExpandEnvironmentVariables(chosen))) Settings.Set("Aria2Path", "");
                            Done(path, "aria2 " + Aria2Getter.Version + " is ready");
                        }
                        else Say(error, Theme.Red);
                    }));
                }
                catch { }
            }) { IsBackground = true, Name = "dl get aria2" };
            th.Start();
        }

        void ChooseIt()
        {
            using (var d = new OpenFileDialog { Title = "Choose aria2c.exe", Filter = "aria2c.exe|aria2c.exe|Programs (*.exe)|*.exe", CheckFileExists = true })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                if (!d.FileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) { Say("Choose aria2c.exe.", Theme.Amber); return; }
                Settings.Set("Aria2Path", d.FileName);
                Done(d.FileName, "dl uses");
            }
        }

        void LookAgain()
        {
            var f = Aria2Locator.Find();
            if (f == null) { Say("Still not found. A new PATH entry counts once the installer has finished; dl reads PATH again each time you click.", Theme.Amber); return; }
            Done(f.Path, "Found " + f.Where);
        }
    }
}

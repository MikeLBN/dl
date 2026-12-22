// dl.exe - Setup (dl -setup, or dl.exe started from the unzipped download): choose what to install, change it later,
// or uninstall. Plus the uninstall dialog.
// C# 5 only (built with the csc.exe that ships with Windows).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace Dl
{
    public class SetupForm : CardsForm
    {
        readonly string installedDir = Installer.InstallDir;
        readonly bool manage;                      // this dl.exe is the installed one: change parts / uninstall
        readonly FluentTextBox folder;
        readonly ToggleSwitch startMenu, apps, path, magnet, files;
        readonly FluentButton go;
        OptionCard portableCard;

        protected override void OnFit(int w) { if (portableCard != null) portableCard.Width = w; }

        /// <summary>Portable: dl.ini next to dl.exe, nothing added to Windows. dl starts from here with the shelf.</summary>
        void GoPortable()
        {
            string dir = AppPaths.ExeDir;
            string why = AppPaths.CanWrite(dir);
            if (why != null)
            {
                MessageBox.Show(this, "dl can't write in this folder, so it can't be portable here:\r\n" + dir + "\r\n\r\n" + why + "\r\n\r\nMove dl.exe to a folder you can write to (a USB stick, D:\\Tools...) and start it again.", "dl - Setup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            try { PortableMode.Enable(dir, null); }
            catch (Exception ex) { MessageBox.Show(this, "Couldn't set up portable mode:\r\n\r\n" + ex.Message, "dl - Setup", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
            try { Process.Start(new ProcessStartInfo(Path.Combine(dir, "dl.exe"), "-shelf") { UseShellExecute = false, WorkingDirectory = dir }); } catch { }
            DialogResult = DialogResult.OK;
            Close();
        }

        public SetupForm() : base("dl - Setup", new Size(640, 680))
        {
            SuspendLayout();
            manage = Installer.RunningInstalled;
            var c = Components.Current();
            string version = Updater.CurrentVersion;

            if (manage)
            {
                Title("dl setup");
                Note("dl " + version + " is installed in " + installedDir + ". Choose what it adds to Windows, then Apply.");
            }
            else if (installedDir != null)
            {
                Title("Install dl " + version);
                Note("dl " + (Installer.InstalledVersion ?? "") + " is installed in " + installedDir + ". Installing replaces it with this version; your settings and unfinished downloads stay.");
            }
            else
            {
                Title("Install dl " + version);
                Note("dl is installed for your user only, so no admin rights are needed. Choose the folder and what dl adds to Windows - or use it portable, below.");
                Heading("Install folder");
                var card = new FieldCard();
                folder = new FluentTextBox(Installer.DefaultDir) { Dock = DockStyle.Fill, Font = Font, BackColor = Theme.Card };
                var browse = new FluentButton("Browse...") { Dock = DockStyle.Right, Margin = Padding.Empty, BackColor = Theme.Card };
                card.Controls.Add(folder); card.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8, BackColor = Theme.Card }); card.Controls.Add(browse);
                card.Height = (int)(Font.Height * 2.0) + card.Padding.Vertical;
                browse.Width = browse.GetPreferredSize(Size.Empty).Width;
                browse.Click += (s, e) =>
                {
                    string p = FolderPicker.Pick("Install dl - choose the folder", "Install here", "install");
                    if (!string.IsNullOrEmpty(p)) folder.Text = p;
                };
                List.Controls.Add(card);
            }

            Heading("Opening links and files");
            magnet = Row("Magnet links", "Clicking a magnet link in the browser hands it to dl (the browser may ask the first time)", c.Magnet);
            files = Row(".torrent and .metalink files", "dl shows up in Open with, and in Settings > Apps > Default apps, for these files", c.Files);

            Heading("Shortcuts");
            startMenu = Row("Start menu", "A dl entry that opens the shelf (or the downloads, when there are any)", c.StartMenu);
            path = Row("Add dl to PATH", "Type dl <link> in any Command Prompt or PowerShell window (new windows; for your user only)", c.OnPath);
            apps = Row("Installed apps", "List dl in Windows Settings > Apps, so it can be uninstalled from there", c.InstalledApps);

            if (!manage && !AppPaths.Portable)
            {
                Heading("Or don't install");
                var port = new OptionCard("Use dl portable, from this folder", "Nothing is added to Windows; the settings stay in dl.ini next to dl.exe in " + AppPaths.ExeDir) { Height = 60, Margin = new Padding(0, 0, 0, 4), Font = Font };
                portableCard = port;
                List.Controls.Add(port);
                port.Click += (s, e) => GoPortable();
            }

            Heading("aria2");
            var found = Aria2Locator.Find();
            Note(found != null ? "dl will use " + found.Path + " (" + found.Where + ")."
                               : "dl downloads with aria2, which isn't included. dl finds aria2c.exe on PATH or next to dl.exe; if there's none, it offers to get it from aria2's GitHub releases the first time it starts.");

            if (manage)
            {
                Heading("Remove");
                var un = new FluentButton("Uninstall") { Font = Font };
                un.Size = un.GetPreferredSize(Size.Empty);
                List.Controls.Add(new SettingCard("Uninstall dl", "Removes everything above and deletes dl's program files. Your downloads stay.", un));
                un.Click += (s, e) => RunUninstall(this);
            }

            go = AddButton(manage ? "Apply" : "Install", true);
            var cancel = AddButton(manage ? "Close" : "Cancel", false);
            AcceptButton = go; CancelButton = cancel;
            go.Click += (s, e) => DoInstall();
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            ResumeLayout(false);
            FitWidths();
        }

        Components Chosen()
        {
            return new Components { StartMenu = startMenu.Checked, OnPath = path.Checked, InstalledApps = apps.Checked, Magnet = magnet.Checked, Files = files.Checked };
        }

        void DoInstall()
        {
            string dest = installedDir;
            if (folder != null)
            {
                dest = Environment.ExpandEnvironmentVariables(folder.Text.Trim().Trim('"'));
                if (dest.Length == 0 || !Path.IsPathRooted(dest))
                {
                    MessageBox.Show(this, "Enter the full path of a folder, for example\r\n" + Installer.DefaultDir, "dl - Setup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }
            var log = new List<string>();
            go.Enabled = false;
            Cursor = Cursors.WaitCursor;
            try
            {
                if (manage) Installer.Apply(dest, Chosen(), log);
                else Installer.Install(AppPaths.ExeDir, dest, Chosen(), log);
            }
            catch (Exception ex)
            {
                Cursor = Cursors.Default;
                go.Enabled = true;
                MessageBox.Show(this, (manage ? "Could not apply the changes" : "Installation failed") + ":\r\n\r\n" + ex.Message +
                                (log.Count > 0 ? "\r\n\r\nDone before that:\r\n  " + string.Join("\r\n  ", log) : ""),
                                "dl - Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            Cursor = Cursors.Default;

            if (manage)
            {
                MessageBox.Show(this, log.Count == 0 ? "Nothing changed." : "Done:\r\n\r\n  " + string.Join("\r\n  ", log), "dl - Setup", MessageBoxButtons.OK, MessageBoxIcon.Information);
                DialogResult = DialogResult.OK;
                Close();
                return;
            }
            string exe = Path.Combine(dest, "dl.exe");
            var answer = MessageBox.Show(this, "dl " + Updater.CurrentVersion + " is installed in " + dest + ".\r\n\r\n  " + string.Join("\r\n  ", log) +
                                         "\r\n\r\nOpen dl's shelf now?", "dl - Setup", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (answer == DialogResult.Yes)
                try { Process.Start(new ProcessStartInfo(exe, "-shelf -wait") { UseShellExecute = false, WorkingDirectory = dest }); } catch { }
            DialogResult = DialogResult.OK;
            Close();
        }

        /// <summary>Asks what to remove, stops a running dl, then uninstalls. Ends this process afterwards, so dl.exe itself can be deleted.</summary>
        public static void RunUninstall(IWin32Window owner)
        {
            if (Installer.InstallDir == null)
            {
                MessageBox.Show(owner, "dl isn't installed.", "dl - Uninstall", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            bool data;
            using (var d = new UninstallDialog())
            {
                if ((owner != null ? d.ShowDialog(owner) : d.ShowDialog()) != DialogResult.OK) return;
                data = d.RemoveData;
            }
            Program.StopRunning(10000);
            var log = new List<string>();
            try { Installer.Uninstall(data, true, log); }
            catch (Exception ex)
            {
                MessageBox.Show(owner, "Uninstalling failed:\r\n\r\n" + ex.Message, "dl - Uninstall", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            MessageBox.Show(owner, "dl is uninstalled. Your downloads are where they were.\r\n\r\n  " + string.Join("\r\n  ", log), "dl - Uninstall", MessageBoxButtons.OK, MessageBoxIcon.Information);
            Environment.Exit(0);
        }
    }

    public class UninstallDialog : CardsForm
    {
        readonly ToggleSwitch data;
        public bool RemoveData { get { return data.Checked; } }

        public UninstallDialog() : base("dl - Uninstall", new Size(600, 380))
        {
            SuspendLayout();
            ShowInTaskbar = true;
            Title("Uninstall dl");
            Note("This stops dl, removes the Start menu entry, dl from PATH, the magnet link and torrent file handlers and the Installed apps entry, and deletes dl's program files from " + Installer.InstallDir + ". Downloaded files are not touched.");
            Heading("Also remove");
            data = Row("Settings, logs and the saved queue", "Unfinished downloads are forgotten (their partly downloaded files stay). Keep them if you plan to install dl again.", false);
            var ok = AddButton("Uninstall", true);
            var cancel = AddButton("Cancel", false);
            CancelButton = cancel;
            ok.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            ResumeLayout(false);
            FitWidths();
        }
    }
}

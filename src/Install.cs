// dl.exe - installing, changing and removing dl (per user, no admin): program files, Start menu entry, PATH,
// magnet links and .torrent / .metalink files opening in dl, and the entry in Windows' Installed apps list.
// C# 5 only (built with the csc.exe that ships with Windows).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Win32;

namespace Dl
{
    /// <summary>What the setup window installs. The program files are always installed.</summary>
    public class Components
    {
        public bool StartMenu = true;          // Start menu > dl
        public bool OnPath = true;             // the install folder on the user's PATH, so "dl <link>" works in any command line
        public bool InstalledApps = true;      // Settings > Apps > Installed apps (uninstall from there)
        public bool Magnet = true;             // magnet: links open in dl
        public bool Files = true;              // .torrent, .metalink and .meta4 files can open in dl

        /// <summary>What is set up now (for an existing install), or the defaults.</summary>
        public static Components Current()
        {
            var c = new Components();
            if (Installer.InstallDir == null) return c;
            c.StartMenu = File.Exists(Installer.StartMenuLink);
            c.OnPath = UserPath.Contains(Installer.InstallDir);
            c.InstalledApps = Installer.HasAppsEntry;
            c.Magnet = Associations.MagnetRegistered;
            c.Files = Associations.FilesRegistered;
            return c;
        }
    }

    public static class Installer
    {
        public const string AppsKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\dl";
        public const string DlKey = @"Software\dl";

        /// <summary>The files that make up dl (aria2c.exe only when it was put next to dl.exe).</summary>
        public static readonly string[] Files = { "dl.exe", "aria2c.exe", "README.md", "LICENSE" };
        /// <summary>Files of older versions (v1.0.0 came with aria2), removed on uninstall.</summary>
        static readonly string[] OldFiles = { "aria2-COPYING.txt", "aria2-LICENSE.OpenSSL.txt", "aria2-AUTHORS.txt" };

        public static string DefaultDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "dl"); }
        }

        public static string StartMenuLink
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "dl.lnk"); }
        }

        /// <summary>Where dl is installed, or null.</summary>
        public static string InstallDir
        {
            get
            {
                foreach (var d in new[] { RegValue(AppsKey, "InstallLocation"), RegValue(DlKey, "InstallDir") })
                {
                    try { if (!string.IsNullOrEmpty(d) && File.Exists(Path.Combine(d, "dl.exe"))) return d.TrimEnd('\\'); } catch { }
                }
                return null;
            }
        }

        /// <summary>True when this dl.exe is the installed one.</summary>
        public static bool RunningInstalled
        {
            get { var d = InstallDir; return d != null && SameDir(d, AppPaths.ExeDir); }
        }

        /// <summary>The dl.exe that shortcuts and file types should point to: the installed one, else this one.</summary>
        public static string Exe { get { return Path.Combine(InstallDir ?? AppPaths.ExeDir, "dl.exe"); } }

        public static string InstalledVersion
        {
            get
            {
                var d = InstallDir;
                if (d == null) return null;
                try { var v = FileVersionInfo.GetVersionInfo(Path.Combine(d, "dl.exe")).FileVersion; return v == "0.0.0" ? "development build" : "v" + v; }
                catch { return null; }
            }
        }

        public static bool HasAppsEntry { get { return RegValue(AppsKey, "DisplayName") != null; } }

        public static bool SameDir(string a, string b)
        {
            try { return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        public static string RegValue(string key, string name)
        {
            try { using (var k = Registry.CurrentUser.OpenSubKey(key)) return k != null ? k.GetValue(name) as string : null; }
            catch { return null; }
        }

        /// <summary>Copies dl from <paramref name="sourceDir"/> to <paramref name="destDir"/> (nothing to copy if they're the same)
        /// and sets up the chosen parts.</summary>
        public static void Install(string sourceDir, string destDir, Components c, List<string> log)
        {
            destDir = destDir.TrimEnd('\\');
            Directory.CreateDirectory(destDir);
            if (!SameDir(sourceDir, destDir))
            {
                if (!File.Exists(Path.Combine(sourceDir, "dl.exe"))) throw new Exception("dl.exe was not found in " + sourceDir);
                foreach (var name in Files)
                {
                    string src = Path.Combine(sourceDir, name);
                    if (!File.Exists(src)) continue;
                    string dst = Path.Combine(destDir, name);
                    // a running dl.exe or aria2c.exe can't be overwritten, but can be renamed
                    if (File.Exists(dst)) File.Move(dst, dst + ".old-" + DateTime.Now.Ticks);
                    File.Copy(src, dst);
                }
                // aria2 that dl downloaded next to this dl.exe comes along
                string a2 = Path.Combine(sourceDir, "aria2"), a2dest = Path.Combine(destDir, "aria2");
                if (File.Exists(Path.Combine(a2, Aria2Locator.Marker)) && !File.Exists(Path.Combine(a2dest, Aria2Locator.Exe)))
                {
                    Directory.CreateDirectory(a2dest);
                    foreach (var f in Directory.GetFiles(a2)) File.Copy(f, Path.Combine(a2dest, Path.GetFileName(f)), true);
                }
                log.Add("Copied dl to " + destDir);
            }
            using (var k = Registry.CurrentUser.CreateSubKey(DlKey)) k.SetValue("InstallDir", destDir);
            Apply(destDir, c, log);
        }

        /// <summary>Adds or removes each part so that what's installed matches <paramref name="c"/>.</summary>
        public static void Apply(string dir, Components c, List<string> log)
        {
            string exe = Path.Combine(dir, "dl.exe");

            bool hadStart = File.Exists(StartMenuLink);
            if (c.StartMenu)
            {
                ShellLink.Write(StartMenuLink, exe, "", dir, "dl - downloads with aria2: the shelf, the queue and settings");
                if (!hadStart) log.Add("Added dl to the Start menu");
            }
            else if (hadStart) { try { File.Delete(StartMenuLink); } catch { } log.Add("Removed dl from the Start menu"); }

            bool hadMagnet = Associations.MagnetRegistered;
            if (c.Magnet) { string note = Associations.RegisterMagnet(exe); if (!hadMagnet) log.Add(note); }
            else if (hadMagnet) { Associations.UnregisterMagnet(); log.Add("Magnet links no longer open in dl"); }

            bool hadFiles = Associations.FilesRegistered;
            if (c.Files) { Associations.RegisterFiles(exe); if (!hadFiles) log.Add("Added dl to Open with for .torrent and .metalink files"); }
            else if (hadFiles) { Associations.UnregisterFiles(); log.Add("Removed dl from Open with for .torrent and .metalink files"); }
            Associations.RegisterApp(exe, c.Magnet, c.Files);

            bool hadPath = UserPath.Contains(dir);
            if (c.OnPath) { if (!hadPath) { UserPath.Add(dir); log.Add("Added dl to PATH (new command windows can run dl)"); } }
            else if (hadPath) { UserPath.Remove(dir); log.Add("Removed dl from PATH"); }

            bool hadApps = HasAppsEntry;
            if (c.InstalledApps) { WriteAppsEntry(dir); if (!hadApps) log.Add("Added dl to Installed apps"); }
            else if (hadApps) { try { Registry.CurrentUser.DeleteSubKeyTree(AppsKey, false); } catch { } log.Add("Removed dl from Installed apps"); }
        }

        /// <summary>Settings > Apps > Installed apps: name, version, size, and Uninstall / Modify that run dl.exe.</summary>
        public static void WriteAppsEntry(string dir)
        {
            string exe = Path.Combine(dir, "dl.exe");
            long bytes = 0;
            foreach (var n in Files) { try { var fi = new FileInfo(Path.Combine(dir, n)); if (fi.Exists) bytes += fi.Length; } catch { } }
            string version = "";
            try { version = FileVersionInfo.GetVersionInfo(exe).FileVersion ?? ""; } catch { }
            using (var k = Registry.CurrentUser.CreateSubKey(AppsKey))
            {
                k.SetValue("DisplayName", "dl");
                k.SetValue("DisplayVersion", version);
                k.SetValue("Publisher", "MikeLBN");
                k.SetValue("DisplayIcon", exe + ",0");
                k.SetValue("InstallLocation", dir);
                k.SetValue("UninstallString", "\"" + exe + "\" -uninstall");
                k.SetValue("ModifyPath", "\"" + exe + "\" -setup");
                k.SetValue("URLInfoAbout", "https://github.com/" + Updater.Repo);
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                k.SetValue("EstimatedSize", (int)Math.Max(1, bytes / 1024), RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        /// <summary>After an update: keep the version in Installed apps current.</summary>
        public static void RefreshAppsEntry()
        {
            var d = InstallDir;
            if (d != null && HasAppsEntry) try { WriteAppsEntry(d); } catch { }
        }

        /// <summary>Removes everything dl set up. The program files are deleted after this process ends (dl.exe can't delete
        /// itself while it runs). Downloaded files are never touched.</summary>
        public static void Uninstall(bool removeData, bool deleteFilesAfterExit, List<string> log)
        {
            string dir = InstallDir;
            if (dir == null) throw new InvalidOperationException("dl isn't installed.");
            try { if (File.Exists(StartMenuLink)) { File.Delete(StartMenuLink); log.Add("Removed dl from the Start menu"); } } catch { }
            if (Associations.MagnetRegistered) { Associations.UnregisterMagnet(); log.Add("Magnet links no longer open in dl"); }
            if (Associations.FilesRegistered) { Associations.UnregisterFiles(); log.Add("Removed dl from Open with for .torrent and .metalink files"); }
            Associations.UnregisterApp();
            try { Registry.CurrentUser.DeleteSubKeyTree(AppsKey, false); } catch { }
            log.Add("Removed dl from Installed apps");
            try { if (UserPath.Contains(dir)) { UserPath.Remove(dir); log.Add("Removed dl from PATH"); } } catch { }
            if (removeData)
            {
                try { Registry.CurrentUser.DeleteSubKeyTree(DlKey, false); } catch { }
                string data = AppPaths.DefaultData;
                try { if (Directory.Exists(data)) { Directory.Delete(data, true); log.Add("Deleted dl's settings, logs and saved queue"); } } catch { }
            }
            else
            {
                try { using (var k = Registry.CurrentUser.OpenSubKey(DlKey, true)) if (k != null) k.DeleteValue("InstallDir", false); } catch { }
            }
            if (deleteFilesAfterExit) { DeleteFilesAfterExit(dir); log.Add("dl's files in " + dir + " are deleted once this window closes (with the aria2 that dl downloaded there)"); }
        }

        /// <summary>A hidden cmd.exe waits until this dl.exe has ended, deletes dl's own files and then the folder if it's empty.
        /// Only dl's files are deleted, so a folder like C:\Tools keeps everything else in it.</summary>
        static void DeleteFilesAfterExit(string dir)
        {
            var names = Files.Concat(OldFiles).Select(n => "\"" + Path.Combine(dir, n) + "\"").ToList();
            names.Add("\"" + Path.Combine(dir, "*.old-*") + "\"");
            string del = "del /f /q " + string.Join(" ", names) + " 2>nul";
            // the aria2 folder only when dl made it (it holds the marker file)
            string a2 = Path.Combine(dir, "aria2");
            if (File.Exists(Path.Combine(a2, Aria2Locator.Marker))) del += " & rd /s /q \"" + a2 + "\" 2>nul";
            string cmd = "for /l %i in (1,1,30) do @(ping -n 2 127.0.0.1 >nul & " + del + " & if not exist \"" + Path.Combine(dir, "dl.exe") + "\" (rd \"" + dir + "\" 2>nul & exit /b 0))";
            try
            {
                Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c \"" + cmd + "\"")
                {
                    UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                    WorkingDirectory = Path.GetTempPath()
                });
            }
            catch { }
        }
    }

    /// <summary>magnet: links and .torrent / .metalink / .meta4 files, for the current user. dl is registered as an app that can
    /// open them (so it's listed in Windows' Default apps and in Open with). For magnet links it also becomes the handler when
    /// no other app has one; another app's handler is remembered and put back when dl's is removed.</summary>
    public static class Associations
    {
        const string Classes = @"Software\Classes\";
        public static readonly string[] Extensions = { ".torrent", ".metalink", ".meta4" };
        const string MagnetProgId = "dl.magnet", TorrentProgId = "dl.torrent", MetalinkProgId = "dl.metalink";
        const string Capabilities = Installer.DlKey + @"\Capabilities";

        static string Command(string exe) { return "\"" + exe + "\" \"%1\""; }

        static void WriteProgId(string progId, string name, string exe, bool url)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(Classes + progId))
            {
                k.SetValue("", name);
                if (url) k.SetValue("URL Protocol", "");
                using (var i = k.CreateSubKey("DefaultIcon")) i.SetValue("", exe + ",0");
                using (var c = k.CreateSubKey(@"shell\open\command")) c.SetValue("", Command(exe));
            }
        }

        public static bool MagnetRegistered { get { return Installer.RegValue(Classes + MagnetProgId + @"\shell\open\command", "") != null; } }

        /// <summary>Returns a line for the setup log that says what happened.</summary>
        public static string RegisterMagnet(string exe)
        {
            WriteProgId(MagnetProgId, "Magnet link (dl)", exe, true);
            string current = Installer.RegValue(Classes + @"magnet\shell\open\command", "");
            if (current != null && current.IndexOf("dl.exe", StringComparison.OrdinalIgnoreCase) < 0)
            {
                // another app opens magnet links: remember it, so it comes back if dl's handler is removed
                using (var k = Registry.CurrentUser.CreateSubKey(Installer.DlKey)) k.SetValue("MagnetOther", current);
            }
            WriteProgId("magnet", "URL:Magnet link", exe, true);
            return "Magnet links open in dl (a browser may ask the first time which app to use)";
        }

        public static void UnregisterMagnet()
        {
            Registry.CurrentUser.DeleteSubKeyTree(Classes + MagnetProgId, false);
            string other = Installer.RegValue(Installer.DlKey, "MagnetOther");
            string cmd = Installer.RegValue(Classes + @"magnet\shell\open\command", "");
            if (other != null)
            {
                using (var c = Registry.CurrentUser.CreateSubKey(Classes + @"magnet\shell\open\command")) c.SetValue("", other);
                using (var k = Registry.CurrentUser.OpenSubKey(Installer.DlKey, true)) if (k != null) k.DeleteValue("MagnetOther", false);
            }
            else if (cmd != null && cmd.IndexOf("dl.exe", StringComparison.OrdinalIgnoreCase) >= 0)
                Registry.CurrentUser.DeleteSubKeyTree(Classes + "magnet", false);
        }

        public static bool FilesRegistered { get { return Installer.RegValue(Classes + TorrentProgId + @"\shell\open\command", "") != null; } }

        public static void RegisterFiles(string exe)
        {
            WriteProgId(TorrentProgId, "Torrent file (dl)", exe, false);
            WriteProgId(MetalinkProgId, "Metalink file (dl)", exe, false);
            foreach (var ext in Extensions)
                using (var k = Registry.CurrentUser.CreateSubKey(Classes + ext + @"\OpenWithProgids"))
                    k.SetValue(ext == ".torrent" ? TorrentProgId : MetalinkProgId, new byte[0], RegistryValueKind.None);
            Native.SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);   // SHCNE_ASSOCCHANGED
        }

        public static void UnregisterFiles()
        {
            Registry.CurrentUser.DeleteSubKeyTree(Classes + TorrentProgId, false);
            Registry.CurrentUser.DeleteSubKeyTree(Classes + MetalinkProgId, false);
            foreach (var ext in Extensions)
                using (var k = Registry.CurrentUser.OpenSubKey(Classes + ext + @"\OpenWithProgids", true))
                    if (k != null) { k.DeleteValue(TorrentProgId, false); k.DeleteValue(MetalinkProgId, false); }
            Native.SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
        }

        /// <summary>Windows' Default apps list: dl and what it can open.</summary>
        public static void RegisterApp(string exe, bool magnet, bool files)
        {
            if (!magnet && !files) { UnregisterApp(); return; }
            using (var k = Registry.CurrentUser.CreateSubKey(Capabilities))
            {
                k.SetValue("ApplicationName", "dl");
                k.SetValue("ApplicationDescription", "Downloads with aria2: links, magnet links, torrents and metalinks");
                using (var f = k.CreateSubKey("FileAssociations"))
                    foreach (var ext in Extensions) { if (files) f.SetValue(ext, ext == ".torrent" ? TorrentProgId : MetalinkProgId); else f.DeleteValue(ext, false); }
                using (var u = k.CreateSubKey("URLAssociations")) { if (magnet) u.SetValue("magnet", MagnetProgId); else u.DeleteValue("magnet", false); }
            }
            using (var r = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications")) r.SetValue("dl", Capabilities);
        }

        public static void UnregisterApp()
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(Capabilities, false); } catch { }
            try { using (var r = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", true)) if (r != null) r.DeleteValue("dl", false); } catch { }
        }
    }

    /// <summary>The user's own PATH (HKCU\Environment), the same list Windows Settings > Environment Variables edits.</summary>
    public static class UserPath
    {
        const string Key = "Environment";

        static string Raw(out RegistryValueKind kind)
        {
            kind = RegistryValueKind.ExpandString;
            using (var k = Registry.CurrentUser.OpenSubKey(Key))
            {
                if (k == null) return "";
                object v = k.GetValue("Path", null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (v == null) return "";
                kind = k.GetValueKind("Path");
                return v as string ?? "";
            }
        }

        static bool Same(string entry, string dir)
        {
            string e = Environment.ExpandEnvironmentVariables(entry.Trim().Trim('"')).TrimEnd('\\');
            return e.Length > 0 && string.Equals(e, dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        public static bool Contains(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            try { RegistryValueKind kind; return Raw(out kind).Split(';').Any(e => Same(e, dir)); } catch { return false; }
        }

        public static void Add(string dir)
        {
            RegistryValueKind kind;
            string raw = Raw(out kind);
            if (raw.Split(';').Any(e => Same(e, dir))) return;
            string value = raw.TrimEnd(';');
            Write((value.Length > 0 ? value + ";" : "") + dir.TrimEnd('\\'), kind);
        }

        public static void Remove(string dir)
        {
            RegistryValueKind kind;
            string raw = Raw(out kind);
            var kept = raw.Split(';').Where(e => e.Length > 0 && !Same(e, dir)).ToList();
            Write(string.Join(";", kept), kind);
        }

        static void Write(string value, RegistryValueKind kind)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(Key))
            {
                if (value.Length == 0) k.DeleteValue("Path", false);
                else k.SetValue("Path", value, kind == RegistryValueKind.String ? RegistryValueKind.String : RegistryValueKind.ExpandString);
            }
            // tell Explorer and other programs, so command windows opened from now on see the new PATH
            UIntPtr result;
            Native.SendMessageTimeout(new IntPtr(0xFFFF), 0x001A, UIntPtr.Zero, "Environment", 0x0002, 3000, out result);   // HWND_BROADCAST, WM_SETTINGCHANGE, SMTO_ABORTIFHUNG
        }
    }

    /// <summary>.lnk files through Windows' own WScript.Shell.</summary>
    public static class ShellLink
    {
        static object Open(string lnk, out Type t)
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(type);
            object sc = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
            t = sc.GetType();
            return sc;
        }

        public static void Write(string lnk, string target, string args, string workDir, string description)
        {
            Type t;
            object sc = Open(lnk, out t);
            t.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { target });
            t.InvokeMember("Arguments", BindingFlags.SetProperty, null, sc, new object[] { args ?? "" });
            t.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { workDir ?? "" });
            t.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { description ?? "" });
            t.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
        }

        /// <summary>Target and arguments of an existing shortcut; false if it can't be read.</summary>
        public static bool Read(string lnk, out string target, out string args)
        {
            target = args = null;
            try
            {
                Type t;
                object sc = Open(lnk, out t);
                target = t.InvokeMember("TargetPath", BindingFlags.GetProperty, null, sc, null) as string;
                args = t.InvokeMember("Arguments", BindingFlags.GetProperty, null, sc, null) as string;
                return !string.IsNullOrEmpty(target);
            }
            catch { return false; }
        }
    }
}

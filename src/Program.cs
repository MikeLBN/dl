// dl.exe - entry point. The first dl.exe runs aria2 and the windows; every later start hands its request to that one.
// C# 5 only (built with the csc.exe that ships with Windows).
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace Dl
{
    public static class Program
    {
        static Mutex mutex;

        [STAThread]
        public static int Main()
        {
            try { Native.SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Theme.Init();
            Updater.CleanupOldFiles();

            var parsed = CommandLine.Parse(CommandLine.CurrentArgs());
            foreach (var f in parsed.TempFiles) { try { File.Delete(f); } catch { } }
            if (parsed.Error != null) { Application.Run(new HelpForm(parsed.Error)); return 2; }

            switch (parsed.Command)
            {
                case "help": Application.Run(new HelpForm(null)); return 0;
                case "setup": Application.Run(new SetupForm()); return 0;
                case "uninstall": SetupForm.RunUninstall(null); return 0;
                case "update":
                    if (IsRunning()) { Forward(new Request { Command = "update" }); return 0; }
                    Updater.CheckAndUpdate(null, false);
                    return 0;
            }

            // dl.exe on its own from a folder it isn't installed in (the unzipped download), and not portable there: Setup
            if (parsed.NoArgs && !Installer.RunningInstalled && !AppPaths.Portable) { Application.Run(new SetupForm()); return 0; }

            var r = parsed.Request;
            if (r.Pick)
            {
                string picked = FolderPicker.Pick("Download " + Links.Describe(r.Links) + " - choose the folder", "Download here", "download");
                if (string.IsNullOrEmpty(picked)) return 0;           // cancelled
                r.Dir = picked; r.Pick = false;
            }

            mutex = new Mutex(false, Inbox.MutexName);
            if (!Enter(parsed.Wait ? 10000 : 0))
            {
                if (r.Command == "quit") { Inbox.Post(r); return 0; }
                // another dl runs aria2: hand the request over and let it come to the front
                string file = Forward(r);
                // it may have been closing right then - if nobody picks the request up, take over
                bool mine = false;
                for (int i = 0; i < 100 && !mine && File.Exists(file); i++) mine = Enter(50);
                if (!mine) return 0;
                if (!File.Exists(file)) { mutex.ReleaseMutex(); return 0; }      // it was read after all
                r = null;                       // the request is in the inbox: this dl reads it from there
            }
            if (r != null && r.Command == "quit") { mutex.ReleaseMutex(); return 0; }
            Run(r);
            return 0;
        }

        static bool Enter(int ms)
        {
            try { return mutex.WaitOne(ms); }
            catch (AbandonedMutexException) { return true; }      // the last dl ended without letting go
        }

        static bool IsRunning()
        {
            using (var m = new Mutex(false, Inbox.MutexName))
            {
                bool mine;
                try { mine = m.WaitOne(0); } catch (AbandonedMutexException) { mine = true; }
                if (mine) m.ReleaseMutex();
                return !mine;
            }
        }

        static string Forward(Request r)
        {
            try { Native.AllowSetForegroundWindow(-1); } catch { }   // ASFW_ANY: the running dl may bring its window to the front
            return Inbox.Post(r);
        }

        static void Run(Request first)
        {
            Log.Header("dl " + Updater.CurrentVersion + " started");
            Core.Start();
            var ctx = new DlContext();
            if (first != null) ctx.Handle(first);
            else foreach (var q in Inbox.Take()) ctx.Handle(q);
            try { Application.Run(ctx); }
            finally
            {
                Core.Stop();
                try { mutex.ReleaseMutex(); } catch { }
            }
        }

        /// <summary>Asks a running dl to quit (it saves the queue and stops aria2) and waits until it has.</summary>
        public static bool StopRunning(int ms)
        {
            if (!IsRunning()) return true;
            Inbox.Post(new Request { Command = "quit" });
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms) { if (!IsRunning()) return true; Thread.Sleep(50); }
            return false;
        }
    }
}

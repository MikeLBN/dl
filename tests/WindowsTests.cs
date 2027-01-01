// Windows-only tests for dl.exe: real aria2 downloads from a small web server in this process (queue order, pause,
// cancel deleting the partial file, a failed download, the saved queue), dl's own Core, install / uninstall, and
// pictures of every window (build\shots) so their layout can be checked from the CI log.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Dl;
using Microsoft.Win32;

/// <summary>Tiny HTTP server for the tests: GET / HEAD with Range, 404, and slow files (paths starting /slow/).</summary>
class TestServer : IDisposable
{
    readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
    public readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>();
    public int Port;
    volatile bool stop;

    public TestServer()
    {
        listener.Start();
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        new Thread(() =>
        {
            while (!stop)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); } catch { break; }
                new Thread(() => Serve(c)) { IsBackground = true }.Start();
            }
        }) { IsBackground = true }.Start();
    }

    public string Url(string path) { return "http://127.0.0.1:" + Port + path; }

    void Serve(TcpClient c)
    {
        try
        {
            using (c)
            using (var s = c.GetStream())
            {
                var head = new StringBuilder();
                int b;
                while ((b = s.ReadByte()) >= 0)
                {
                    head.Append((char)b);
                    if (head.Length > 8192) return;
                    if (head.ToString().EndsWith("\r\n\r\n")) break;
                }
                var lines = head.ToString().Split(new[] { "\r\n" }, StringSplitOptions.None);
                var first = lines[0].Split(' ');
                if (first.Length < 2) return;
                string method = first[0], path = first[1];
                byte[] data;
                if (!Files.TryGetValue(path, out data))
                {
                    Write(s, "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                    return;
                }
                long from = 0, to = data.Length - 1;
                bool range = false;
                foreach (var l in lines)
                    if (l.StartsWith("Range: bytes=", StringComparison.OrdinalIgnoreCase))
                    {
                        var r = l.Substring(13).Split('-');
                        long.TryParse(r[0], out from);
                        if (r.Length > 1 && r[1].Length > 0) long.TryParse(r[1], out to);
                        range = true;
                    }
                to = Math.Min(to, data.Length - 1);
                long len = Math.Max(0, to - from + 1);
                string h = (range ? "HTTP/1.1 206 Partial Content\r\nContent-Range: bytes " + from + "-" + to + "/" + data.Length + "\r\n" : "HTTP/1.1 200 OK\r\n") +
                           "Content-Length: " + len + "\r\nAccept-Ranges: bytes\r\nContent-Type: application/octet-stream\r\nConnection: close\r\n\r\n";
                Write(s, h);
                if (method == "HEAD") return;
                bool slow = path.StartsWith("/slow/");
                int chunk = slow ? 16 * 1024 : 64 * 1024;
                for (long p = from; p <= to && !stop; p += chunk)
                {
                    int n = (int)Math.Min(chunk, to - p + 1);
                    s.Write(data, (int)p, n);
                    if (slow) Thread.Sleep(40);
                }
            }
        }
        catch { }
    }

    static void Write(Stream s, string text) { var b = Encoding.ASCII.GetBytes(text); s.Write(b, 0, b.Length); }

    public void Dispose() { stop = true; try { listener.Stop(); } catch { } }
}

static partial class Tests
{
    static bool Until(Func<bool> cond, double seconds)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < seconds) { try { if (cond()) return true; } catch { } Thread.Sleep(100); }
        try { return cond(); } catch { return false; }
    }

    static byte[] RandomBytes(int n, int seed) { var b = new byte[n]; new Random(seed).NextBytes(b); return b; }

    static bool SameFile(string path, byte[] data) { try { return File.Exists(path) && File.ReadAllBytes(path).SequenceEqual(data); } catch { return false; } }

    // ------------------------------------------------------------------ aria2 itself
    static void Aria2Tests()
    {
        // dl doesn't ship aria2: get it from GitHub the way "Download aria2 from GitHub" does
        string got = null;
        try { got = Aria2Getter.Get(Path.Combine(AppPaths.ExeDir, "aria2"), null); } catch (Exception ex) { Check(false, "get aria2: " + ex.Message); }
        Check(got != null && File.Exists(got) && File.Exists(Path.Combine(AppPaths.ExeDir, "aria2", Aria2Locator.Marker)) && File.Exists(Path.Combine(AppPaths.ExeDir, "aria2", "COPYING")),
              "get aria2: aria2c.exe " + Aria2Getter.Version + " downloaded from GitHub, checksum checked, with its license");
        var found = Aria2Locator.Find();
        Check(found != null && found.Where == "downloaded by dl", "get aria2: dl finds it (" + found + ")");
        string dir = Path.Combine(dataDir, "downloads");
        Directory.CreateDirectory(dir);
        using (var srv = new TestServer())
        {
            var slow = RandomBytes(3 * 1024 * 1024, 1); srv.Files["/slow/big.bin"] = slow;
            var one = RandomBytes(200 * 1024, 2); srv.Files["/one.bin"] = one;
            var two = RandomBytes(300 * 1024, 3); srv.Files["/two.bin"] = two;
            var d = new Aria2Daemon();
            d.Start(new DaemonOptions { Dir = dir, MaxDownloads = 1, Connections = 1 });
            try
            {
                Check(d.Version.Length > 0, "aria2: started and answers (version " + d.Version + ")");
                var rpc = d.Rpc;
                var opt = new Dictionary<string, string> { { "dir", dir } };
                string a = rpc.AddUri(new[] { srv.Url("/slow/big.bin") }, opt, -1);
                string b = rpc.AddUri(new[] { srv.Url("/one.bin") }, opt, -1);
                string c = rpc.AddUri(new[] { srv.Url("/two.bin") }, opt, -1);
                Check(Until(() => rpc.Snapshot().Active.Any(x => x.Gid == a), 10), "queue: the first one runs");
                var s = rpc.Snapshot();
                Eq(b + "," + c, string.Join(",", s.Waiting.Select(x => x.Gid)), "queue: one at a time, the others wait in order");
                rpc.ChangePosition(c, 0, "POS_SET");
                Eq(c, rpc.Snapshot().Waiting[0].Gid, "queue: moved to the top");
                rpc.Pause(b);
                Check(Until(() => rpc.Status(b).IsPaused, 5), "queue: a waiting download paused");

                // cancel the running one: stopped, partial file and .aria2 control file deleted
                Check(Until(() => File.Exists(Path.Combine(dir, "big.bin.aria2")), 10), "cancel: aria2 writes a control file while it downloads");
                rpc.Remove(a);
                Download gone = null;
                Check(Until(() => (gone = rpc.Status(a)).IsRemoved, 10), "cancel: download removed");
                rpc.RemoveResult(a);
                int n = Core.DeletePartial(gone);
                Check(n >= 1 && !File.Exists(Path.Combine(dir, "big.bin")) && !File.Exists(Path.Combine(dir, "big.bin.aria2")), "cancel: the partly downloaded file is deleted");

                Check(Until(() => rpc.Status(c).IsComplete, 30), "queue: the next one (moved to the top) downloads");
                Check(SameFile(Path.Combine(dir, "two.bin"), two), "download: file content is exact");
                Check(rpc.Status(b).IsPaused, "queue: the paused one stays paused");
                rpc.Unpause(b);
                Check(Until(() => rpc.Status(b).IsComplete, 30) && SameFile(Path.Combine(dir, "one.bin"), one), "queue: resumed and downloaded");
                Eq(0, Core.DeletePartial(rpc.Status(b)), "cancel rules: a finished file is never deleted");
                Check(File.Exists(Path.Combine(dir, "one.bin")), "cancel rules: the finished file is still there");

                // the same name again: the new one gets another name, the old one stays
                string again = rpc.AddUri(new[] { srv.Url("/one.bin") }, opt, -1);
                Check(Until(() => rpc.Status(again).IsComplete, 30), "existing file: second download finished");
                Check(File.Exists(Path.Combine(dir, "one.1.bin")) && SameFile(Path.Combine(dir, "one.bin"), one), "existing file: kept, the new one is one.1.bin");

                // a link that isn't there
                string missing = rpc.AddUri(new[] { srv.Url("/nothing.bin") }, opt, -1);
                Download err = null;
                Check(Until(() => (err = rpc.Status(missing)).IsError, 30), "404: download failed");
                Check(err != null && (err.ErrorCode == "3" || err.ErrorCode == "4"), "404: aria2's code for not found (" + (err != null ? err.ErrorCode + " " + err.ErrorMessage : "") + ")");
                string right, info; DownloadList.Describe(err, out right, out info);
                Check(right == "Failed" && info.Contains("wasn't found"), "404: the row says the file wasn't found  [" + info + "]");

                // the queue is saved: a paused download comes back after aria2 restarts
                string kept = rpc.AddUri(new[] { srv.Url("/slow/big.bin") }, new Dictionary<string, string> { { "dir", dir }, { "pause", "true" } }, -1);
                Check(Until(() => rpc.Status(kept).IsPaused, 5), "session: added paused");
            }
            finally { d.Stop(); }
            Check(File.Exists(Aria2Daemon.SessionFile) && File.ReadAllText(Aria2Daemon.SessionFile).Contains("/slow/big.bin"), "session: the unfinished download is saved");
            var d2 = new Aria2Daemon();
            d2.Start(new DaemonOptions { Dir = dir, MaxDownloads = 1, Connections = 1, ResumeOnStart = false, NoIPv6 = true });
            Check(d2.Running && d2.NoIPv6, "aria2: starts IPv4-only (--disable-ipv6)");
            try
            {
                var s2 = d2.Rpc.Snapshot();
                Check(s2.Waiting.Any(x => x.Link.EndsWith("/slow/big.bin") && x.IsPaused), "session: back after a restart, still paused");
            }
            finally { d2.Stop(); }
            try { File.Delete(Aria2Daemon.SessionFile); } catch { }
            Check(!d.Running && !d2.Running, "aria2: stopped when asked");
        }
    }

    // ------------------------------------------------------------------ a real torrent (reported, never fails the build:
    // whether peers answer a cloud runner is up to the internet)
    static void TorrentTrial()
    {
        string dir = Path.Combine(dataDir, "torrent");
        Directory.CreateDirectory(dir);
        string torrentUrl = null;
        try
        {
            using (var wc = new WebClient())
            {
                string list = wc.DownloadString("https://cdimage.debian.org/debian-cd/current/amd64/bt-cd/");
                var m = System.Text.RegularExpressions.Regex.Match(list, "href=\"(debian-[0-9.]+-amd64-netinst\\.iso\\.torrent)\"");
                if (m.Success) torrentUrl = "https://cdimage.debian.org/debian-cd/current/amd64/bt-cd/" + m.Groups[1].Value;
            }
        }
        catch (Exception ex) { Console.WriteLine("INFO  torrent: couldn't read Debian's torrent list: " + ex.Message); }
        if (torrentUrl == null) { Console.WriteLine("INFO  torrent: no Debian netinst torrent found, skipped"); return; }
        var d = new Aria2Daemon();
        try
        {
            d.Start(new DaemonOptions { Dir = dir, MaxDownloads = 1, Connections = 8, Seed = false, NoIPv6 = !Network.HasIPv6Route() });
            var rpc = d.Rpc;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            rpc.AddUri(new[] { torrentUrl }, new Dictionary<string, string> { { "dir", dir } }, -1);
            double firstPeer = -1, firstByte = -1;
            long done = 0; int peers = 0, seeders = 0;
            string row = "";
            while (sw.Elapsed.TotalSeconds < 90)
            {
                Thread.Sleep(500);
                var snap = rpc.Snapshot();
                var t = snap.All.FirstOrDefault(x => x.IsTorrent && !x.IsMetadata);
                if (t == null) continue;
                peers = t.Connections; seeders = t.Seeders; done = t.Done;
                if (firstPeer < 0 && t.Connections > 0) firstPeer = sw.Elapsed.TotalSeconds;
                if (firstByte < 0 && t.Done > 0) firstByte = sw.Elapsed.TotalSeconds;
                string right; DownloadList.Describe(t, out right, out row);
                if (firstByte >= 0 && sw.Elapsed.TotalSeconds - firstByte > 10) break;
            }
            Console.WriteLine("INFO  torrent: " + Path.GetFileName(torrentUrl) + ": first peer after " + (firstPeer < 0 ? "never" : firstPeer.ToString("N1") + " s")
                              + ", first data after " + (firstByte < 0 ? "never" : firstByte.ToString("N1") + " s") + ", " + Util.Size(done) + " in " + sw.Elapsed.TotalSeconds.ToString("N0")
                              + " s, " + peers + " peers (" + seeders + " seeders)  row: [" + row + "]");
        }
        catch (Exception ex) { Console.WriteLine("INFO  torrent: " + ex.Message); }
        finally
        {
            d.Stop();
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    static void SeedOptionsTest()
    {
        var d = new Aria2Daemon();
        try
        {
            d.Start(new DaemonOptions { Dir = dataDir, Seed = true, SeedRatio = 1.5, SeedMinutes = 120, UpLimitKB = 512, Existing = "ask" });
            Check(d.Version.Length > 0, "aria2: starts with seeding limits, an upload limit and ask-for-existing-files");
            d.Rpc.ChangeGlobalOption(new DaemonOptions { Seed = true }.Global());
            Check(true, "aria2: takes the seeding settings while running");
        }
        catch (Exception ex) { Check(false, "aria2: seeding options - " + ex.Message); }
        finally { d.Stop(); }
    }

    // ------------------------------------------------------------------ dl's Core (what the windows use)
    static void CoreTests()
    {
        string dir = Path.Combine(dataDir, "core");
        Settings.Set("DownloadDir", dir);
        Settings.Set("MaxDownloads", "2");
        try { File.Delete(Aria2Daemon.SessionFile); } catch { }
        using (var srv = new TestServer())
        {
            var one = RandomBytes(500 * 1024, 4); srv.Files["/files/report%20final.pdf"] = one;
            var slow = RandomBytes(2 * 1024 * 1024, 5); srv.Files["/slow/c.bin"] = slow;
            srv.Files["/slow/timed.bin"] = RandomBytes(1024 * 1024, 6);
            Core.Start();
            try
            {
                Check(Until(() => Core.Ready, 20), "core: aria2 started");
                Core.Add(new[] { new LinkItem(LinkKind.Uri, srv.Url("/files/report%20final.pdf")) }, new Core.AddOptions());
                Check(Until(() => Core.Last.Stopped.Any(x => x.IsComplete), 30), "core: downloaded");
                Check(SameFile(Path.Combine(dir, "report final.pdf"), one), "core: into the downloads folder from Settings, name decoded");
                int from = 0;
                var ev = Core.EventsFrom(ref from);
                Check(ev.Any(e => e.Kind == LogKind.Ok && e.Text.StartsWith("Downloaded report final.pdf")), "core: log says it was downloaded");
                var quick = Core.Last.Stopped.First(x => x.IsComplete);
                Check(Core.StatsLine(quick).StartsWith("Downloaded 500 KB in "), "core: a quick download gets its stats too  [" + Core.StatsLine(quick) + "]");

                // the same file again, with Settings > "When a file with the same name exists" on skip, then ask
                long before = new FileInfo(Path.Combine(dir, "report final.pdf")).Length;
                Settings.Set("Existing", "skip"); Core.ApplySettings();
                Thread.Sleep(500);
                Core.Add(new[] { new LinkItem(LinkKind.Uri, srv.Url("/files/report%20final.pdf")) }, new Core.AddOptions());
                Check(Until(() => Core.Last.Stopped.Any(x => x.IsSkipped), 20), "existing file, skip: the download is skipped");
                Check(!File.Exists(Path.Combine(dir, "report final.1.pdf")) && new FileInfo(Path.Combine(dir, "report final.pdf")).Length == before, "existing file, skip: the file there is untouched, no copy made");
                Check(Until(() => { int f3 = from; return Core.EventsFrom(ref f3).Any(e => e.Text.StartsWith("Skipped report final.pdf")); }, 5), "existing file, skip: the log says it was skipped");
                Core.Forget(Core.Last.Stopped.First(x => x.IsSkipped));
                Check(Until(() => !Core.Last.Stopped.Any(x => x.IsSkipped), 10) && File.Exists(Path.Combine(dir, "report final.pdf")), "existing file, skip: removing the row keeps the file");
                Settings.Set("Existing", "ask"); Core.ApplySettings();
                Thread.Sleep(500);
                Core.Add(new[] { new LinkItem(LinkKind.Uri, srv.Url("/files/report%20final.pdf")) }, new Core.AddOptions());
                Check(Until(() => Core.AsksWaiting > 0, 20), "existing file, ask: dl asks");
                var ask = Core.NextAsk();
                Check(ask != null && Core.IsAsking(ask.Gid), "existing file, ask: the row waits for the answer");
                Core.Resolve(ask, "rename", false);
                bool kept = Until(() => File.Exists(Path.Combine(dir, "report final.1.pdf")) && SameFile(Path.Combine(dir, "report final.1.pdf"), one), 30);
                if (!kept)
                {
                    int f5 = 0;
                    var all = Core.EventsFrom(ref f5);
                    foreach (var e in all.Skip(Math.Max(0, all.Count - 12))) Console.WriteLine("      log: " + e.Text);
                    foreach (var x in Core.Last.All) Console.WriteLine("      row: " + x.Name + " " + x.Status + " " + x.ErrorCode + " " + x.ErrorMessage);
                    foreach (var f in Directory.GetFiles(dir)) Console.WriteLine("      file: " + Path.GetFileName(f) + " " + new FileInfo(f).Length);
                }
                Check(kept, "existing file, ask, keep both: the new one is saved as report final.1.pdf");
                Settings.Set("Existing", "rename"); Core.ApplySettings();
                Core.ClearFinished();
                Thread.Sleep(800);

                // a waiting download's size is measured before it starts, so the total covers it
                Check(Core.ProbeSize(srv.Url("/slow/c.bin"), null) == slow.Length, "size: the server tells the size of a waiting download (" + Core.ProbeSize(srv.Url("/slow/c.bin"), null) + ")");
                Check(Core.ProbeSize(srv.Url("/nothing-here.bin"), null) < 0, "size: a missing file has no size");
                srv.Files["/files/later.bin"] = RandomBytes(700 * 1024, 8);
                Core.Add(new[] { new LinkItem(LinkKind.Uri, srv.Url("/files/later.bin")) }, new Core.AddOptions { Paused = true });
                Check(Until(() => Core.Last.Waiting.Any(x => x.IsPaused && Core.SizeOf(x) == 700 * 1024), 15), "size: a paused download's size is measured and shown before it starts");
                long pd, pt; int pu;
                Core.Progress(Core.Last, out pd, out pt, out pu);
                Check(pt >= 700 * 1024, "total: the paused download's size is in the total (" + Util.Size(pt) + ")");
                Core.Cancel(Core.Last.Waiting.First(x => x.IsPaused && Core.SizeOf(x) == 700 * 1024));
                Thread.Sleep(800);

                // scheduled: outside its time it waits paused; inside it, it downloads
                int nowMin = DateTime.Now.Hour * 60 + DateTime.Now.Minute;
                Schedule.SetWindow(Schedule.Hhmm(nowMin + 120), Schedule.Hhmm(nowMin + 180));
                srv.Files["/files/night.bin"] = RandomBytes(300 * 1024, 7);
                Core.Add(new[] { new LinkItem(LinkKind.Uri, srv.Url("/files/night.bin")) }, new Core.AddOptions { Scheduled = true });
                Check(Until(() => Core.Last.Waiting.Any(x => x.IsPaused && Schedule.Has(x.Gid)), 10), "schedule: added paused, waiting for its time");
                Thread.Sleep(2000);
                Check(Core.Last.Waiting.Any(x => x.IsPaused && Schedule.Has(x.Gid)) && !File.Exists(Path.Combine(dir, "night.bin")), "schedule: doesn't start before its time");
                Schedule.SetWindow(Schedule.Hhmm(nowMin - 1), Schedule.Hhmm(nowMin + 60));
                Check(Until(() => File.Exists(Path.Combine(dir, "night.bin")) && Core.Last.Stopped.Any(x => x.IsComplete && x.Name == "night.bin"), 20), "schedule: starts once its time has come");
                Check(Schedule.Count == 0, "schedule: finished downloads leave the schedule");
                Check(Until(() => { int f4 = from; return Core.EventsFrom(ref f4).Any(e => e.Text.Contains("scheduled download")); }, 3), "schedule: the log says it started");
                Schedule.Clear();

                // a download that takes a few seconds: its row and its log line say how long it took and the average speed
                Core.Add(new[] { new LinkItem(LinkKind.Uri, srv.Url("/slow/timed.bin")) }, new Core.AddOptions());
                Check(Until(() => Core.Last.Stopped.Any(x => x.IsComplete && x.Name == "timed.bin"), 30), "core: timed download finished");
                var timed = Core.Last.Stopped.First(x => x.IsComplete && x.Name == "timed.bin");
                long tf, tt; double ts;
                Check(Core.StatsFor(timed.Gid, out tf, out tt, out ts) && tf == 1024 * 1024 && ts > 1 && ts < 20, "core: stats count the bytes and the downloading time (" + ts.ToString("N1") + " s)");
                string right, info;
                DownloadList.Describe(timed, out right, out info);
                Check(right == "Done" && info.StartsWith("Downloaded 1.0 MB in ") && info.Contains("/s average"), "core: the finished row shows its stats  [" + info + "]");
                Check(Until(() => { int f2 = from; return Core.EventsFrom(ref f2).Any(e => e.Text.StartsWith("Downloaded timed.bin to ") && e.Text.Contains("/s average")); }, 5), "core: the log line has the stats");
                int bf; long bb; double bs;
                Check(Until(() => Core.BatchStats(Core.Last, out bf, out bb, out bs) && bf >= 1 && bb >= 1024 * 1024, 15), "core: the finished queue has total stats");

                Core.Add(new[] { new LinkItem(LinkKind.Uri, srv.Url("/slow/c.bin")) }, new Core.AddOptions { Paused = true, Out = "renamed.bin" });
                Check(Until(() => Core.Last.Waiting.Any(x => x.IsPaused), 10), "core: added paused");
                var p = Core.Last.Waiting.First(x => x.IsPaused);
                Core.Resume(p);
                Check(Until(() => Core.Last.Active.Any(x => x.Gid == p.Gid && x.Name == "renamed.bin"), 10), "core: resumed, under the name it was given");
                long done, total; int unknown;
                Core.Progress(Core.Last, out done, out total, out unknown);
                Check(total > 0, "core: overall progress counts this batch (" + Util.Size(done) + " of " + Util.Size(total) + ")");
                Core.Cancel(Core.Last.Active.First(x => x.Gid == p.Gid));
                Check(Until(() => !Core.Last.All.Any(x => x.Gid == p.Gid), 15), "core: cancelled and gone from the list");
                Check(Until(() => !File.Exists(Path.Combine(dir, "renamed.bin")), 5), "core: cancelled file deleted");
                Core.ClearFinished();
                Check(Until(() => Core.Last.Stopped.Count == 0, 10), "core: Clear finished empties the finished part of the list");
            }
            finally { Core.Stop(); }
        }
        Settings.Set("DownloadDir", "");
        Settings.Set("MaxDownloads", "3");
    }

    // ------------------------------------------------------------------ install / uninstall
    static void SetupTestsOnWindows()
    {
        string root = Path.Combine(dataDir, "setup");
        Directory.CreateDirectory(root);
        string pathBefore = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User) ?? "";
        const string MagnetCmd = @"Software\Classes\magnet\shell\open\command";
        string otherBefore = Installer.RegValue(MagnetCmd, "");
        // another torrent app had magnet links: it must come back after dl is removed
        using (var k = Registry.CurrentUser.CreateSubKey(MagnetCmd)) k.SetValue("", "\"C:\\Other\\other.exe\" \"%1\"");
        string dest = Path.Combine(root, "Programs", "dl");
        var log = new List<string>();
        Installer.Install(AppPaths.ExeDir, dest, new Components(), log);
        Check(File.Exists(Path.Combine(dest, "dl.exe")), "install: dl.exe copied");
        Check(File.Exists(Path.Combine(dest, "aria2", "aria2c.exe")), "install: the aria2 dl downloaded comes along");
        Check(Installer.InstallDir != null && Installer.SameDir(Installer.InstallDir, dest), "install: found as installed");
        Check(File.Exists(Installer.StartMenuLink), "install: Start menu entry");
        Check(UserPath.Contains(dest), "install: on PATH");
        Check(Installer.HasAppsEntry, "install: Installed apps entry");
        string mc = Installer.RegValue(MagnetCmd, "");
        Check(mc != null && mc.Contains(Path.Combine(dest, "dl.exe")), "install: magnet links open in dl");
        Check(Installer.RegValue(@"Software\Classes\.torrent\OpenWithProgids", "dl.torrent") != null || Registry.CurrentUser.OpenSubKey(@"Software\Classes\.torrent\OpenWithProgids").GetValueNames().Contains("dl.torrent"), "install: dl in Open with for .torrent");
        Check(Installer.RegValue(@"Software\RegisteredApplications", "dl") != null, "install: listed for Default apps");
        var cur = Components.Current();
        Check(cur.StartMenu && cur.OnPath && cur.InstalledApps && cur.Magnet && cur.Files, "install: Setup sees every part as installed");

        log.Clear();
        Installer.Apply(dest, new Components { StartMenu = false, OnPath = false, InstalledApps = true, Magnet = false, Files = false }, log);
        Check(!File.Exists(Installer.StartMenuLink) && !UserPath.Contains(dest), "apply: Start menu and PATH removed");
        Eq("\"C:\\Other\\other.exe\" \"%1\"", Installer.RegValue(MagnetCmd, ""), "apply: magnet links back to the other app");
        Check(!Associations.FilesRegistered, "apply: Open with entries removed");
        Installer.Apply(dest, new Components(), log);

        File.WriteAllText(Path.Combine(dest, "mine.txt"), "not dl's");
        Installer.Uninstall(false, true, log);
        Check(Until(() => !File.Exists(Path.Combine(dest, "dl.exe")), 20), "uninstall: dl.exe deleted after the process");
        Check(Until(() => !Directory.Exists(Path.Combine(dest, "aria2")), 10) && File.Exists(Path.Combine(dest, "mine.txt")), "uninstall: dl's aria2 folder deleted, other files kept");
        Check(Installer.InstallDir == null && !Installer.HasAppsEntry && !File.Exists(Installer.StartMenuLink), "uninstall: nothing left registered");
        Eq("\"C:\\Other\\other.exe\" \"%1\"", Installer.RegValue(MagnetCmd, ""), "uninstall: the other app's magnet handler is back");
        Eq(pathBefore.TrimEnd(';'), (Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User) ?? "").TrimEnd(';'), "uninstall: PATH as it was");

        if (otherBefore == null) Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\magnet", false);
        else using (var k = Registry.CurrentUser.CreateSubKey(MagnetCmd)) k.SetValue("", otherBefore);
    }

    // ------------------------------------------------------------------ windows: build them, lay them out, take pictures
    static void Shot(Form f, string name)
    {
        try
        {
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(0, 0);
            f.ShowInTaskbar = false;
            f.Show();
            for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(20); }
            var work = Screen.FromControl(f).WorkingArea;
            Check(work.Contains(f.Bounds), "window: " + name + " fits the screen above the taskbar (" + f.Bounds + " in " + work + ")");
            var cf = f as CardsForm;
            if (cf != null) Check(cf.LastCardVisibleAtEnd(), "window: " + name + " scrolls far enough to show its last card");
            var col = f.Controls.OfType<FlowLayoutPanel>().FirstOrDefault(p => p.AutoScroll);
            if (col != null) { col.AutoScrollPosition = Point.Empty; for (int i = 0; i < 5; i++) Application.DoEvents(); }
            string dir = Path.Combine(AppPaths.ExeDir, "shots");
            Directory.CreateDirectory(dir);
            int total = col != null ? col.DisplayRectangle.Height : 0, view = col != null ? col.ClientSize.Height : 0;
            for (int part = 0, y = 0; part < 6; part++, y += Math.Max(100, view - 60))
            {
                if (col != null) { col.AutoScrollPosition = new Point(0, y); for (int i = 0; i < 5; i++) Application.DoEvents(); }
                using (var bmp = new Bitmap(f.Width, f.Height))
                {
                    f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                    bmp.Save(Path.Combine(dir, name + (part == 0 ? "" : "-" + (part + 1)) + ".png"), ImageFormat.Png);
                }
                if (col == null || y + view >= total) break;
            }
            Check(true, "window: " + name + " opens and lays out");
        }
        catch (Exception ex) { Check(false, "window: " + name + " - " + ex); }
        finally { try { f.Hide(); f.Dispose(); } catch { } }
    }

    // ------------------------------------------------------------------ resizing: nothing cut off at the smallest size
    /// <summary>Controls that stick out of their parent (or start left of it), and fixed siblings that overlap.
    /// Columns that scroll are left out: there the cards' width is checked instead.</summary>
    static List<string> Clipped(Control parent)
    {
        var bad = new List<string>();
        var kids = parent.Controls.Cast<Control>().Where(c => c.Visible).ToList();
        bool scrolls = parent is ScrollableControl && ((ScrollableControl)parent).AutoScroll;
        foreach (var c in kids)
        {
            string id = c.GetType().Name + (c.Text.Length > 0 ? " '" + c.Text + "'" : "");
            if (scrolls)
            {
                if ((c is Card || c is CommandCard) && c.Width > parent.ClientSize.Width) bad.Add(id + " wider than its column");
            }
            else
            {
                var pr = parent.ClientRectangle;
                if (c.Left < -1 || c.Top < -1 || c.Right > pr.Right + 1 || c.Bottom > pr.Bottom + 1) bad.Add(id + " " + c.Bounds + " outside " + parent.GetType().Name + " " + pr);
            }
            bad.AddRange(Clipped(c));
        }
        if (!scrolls && !(parent is FlowLayoutPanel) && !(parent is TableLayoutPanel))
        {
            var fixedOnes = kids.Where(c => c.Dock != DockStyle.Fill && c.Width > 2 && c.Height > 2).ToList();
            for (int i = 0; i < fixedOnes.Count; i++)
                for (int j = i + 1; j < fixedOnes.Count; j++)
                    if (Rectangle.Intersect(fixedOnes[i].Bounds, fixedOnes[j].Bounds).Width > 2 && Rectangle.Intersect(fixedOnes[i].Bounds, fixedOnes[j].Bounds).Height > 2)
                        bad.Add(fixedOnes[i].GetType().Name + " '" + fixedOnes[i].Text + "' overlaps " + fixedOnes[j].GetType().Name + " '" + fixedOnes[j].Text + "'");
        }
        return bad;
    }

    /// <summary>Shrinks a window to its smallest size: everything still shows whole. Then a big size, then the smallest again.</summary>
    static void ResizeTest(Form f, string name)
    {
        try
        {
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(0, 0);
            f.ShowInTaskbar = false;
            f.Show();
            for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(20); }
            var work = Screen.FromControl(f).WorkingArea;
            f.Size = new Size(work.Width, work.Height);
            for (int i = 0; i < 5; i++) { Application.DoEvents(); Thread.Sleep(20); }
            var big = Clipped(f);
            Check(big.Count == 0, "resize: " + name + " at full screen shows everything  " + string.Join("; ", big.Take(4)));
            f.Size = new Size(1, 1);   // Windows stops it at the minimum size
            for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(20); }
            Check(f.Size == f.MinimumSize, "resize: " + name + " stops at its minimum size " + f.MinimumSize);
            var small = Clipped(f);
            Check(small.Count == 0, "resize: " + name + " at its smallest (" + f.Size + ") cuts nothing off  " + string.Join("; ", small.Take(4)));
            string dir = Path.Combine(AppPaths.ExeDir, "shots");
            Directory.CreateDirectory(dir);
            using (var bmp = new Bitmap(f.Width, f.Height))
            {
                f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                bmp.Save(Path.Combine(dir, name + "-smallest.png"), ImageFormat.Png);
            }
        }
        catch (Exception ex) { Check(false, "resize: " + name + " - " + ex); }
        finally { try { f.Hide(); f.Dispose(); } catch { } }
    }

    static Snapshot SampleSnapshot(double speedWave)
    {
        var s = new Snapshot { Ok = true, Speed = (long)(18 * 1048576 * speedWave) };
        s.Active.Add(Http("a1", "active", 4700L * 1048576, 1830L * 1048576, (long)(12.4 * 1048576 * speedWave), "C:/Users/you/Downloads/ubuntu-24.04.1-desktop-amd64.iso"));
        s.Active.Add(Http("a2", "active", 860L * 1048576, 610L * 1048576, (long)(5.6 * 1048576 * speedWave), "C:/Users/you/Downloads/Blender 4.3 Windows x64.zip"));
        var w1 = Http("w1", "waiting", 1200L * 1048576, 0, 0, "C:/Users/you/Downloads/Fedora-Workstation-41.iso"); w1.Position = 0; s.Waiting.Add(w1);
        var w2 = Http("w2", "waiting", 0, 0, 0, ""); w2.Uris.Clear(); w2.Uris.Add("https://example.com/files/manual.pdf"); w2.Position = 1; s.Waiting.Add(w2);
        var p = Http("p1", "paused", 300L * 1048576, 120L * 1048576, 0, "C:/Users/you/Downloads/podcast-archive.zip"); p.Position = 2; s.Waiting.Add(p);
        s.Stopped.Add(Http("c1", "complete", 34L * 1048576, 34L * 1048576, 0, "C:/Users/you/Downloads/vlc-3.0.21-win64.exe"));
        Core.SetStatsForTest("c1", 34L * 1048576, 34L * 1048576, 3.2);
        var e = Http("e1", "error", 0, 0, 0, "C:/Users/you/Downloads/old-driver.exe"); e.ErrorCode = "3"; e.ErrorMessage = "Resource not found"; s.Stopped.Add(e);
        return s;
    }

    static void WindowTests(string suffix)
    {
        // the downloads window with a sample queue (no aria2): running, waiting, paused, done and failed rows
        Settings.Set("DownloadDir", @"C:\Users\you\Downloads");   // the pictures show a neutral folder
        var main = new MainForm();
        var s0 = SampleSnapshot(1);
        Core.Track(s0);
        for (int i = 0; i < 80; i++) main.ShowForTest(SampleSnapshot(0.6 + 0.4 * Math.Sin(i / 7.0) + 0.1 * Math.Sin(i * 1.7)));
        main.LogForTest(LogKind.Info, "Added: ubuntu-24.04.1-desktop-amd64.iso  (releases.ubuntu.com)");
        main.LogForTest(LogKind.Ok, "Downloaded vlc-3.0.21-win64.exe to C:\\Users\\you\\Downloads - 34.0 MB in 3 s at 10.6 MB/s average");
        main.LogForTest(LogKind.Err, "old-driver.exe: The file wasn't found on the server  (aria2: Resource not found)");
        Shot(main, "downloads-" + suffix);
        var empty = new MainForm();
        empty.ShowForTest(new Snapshot { Ok = true });
        Shot(empty, "downloads-empty-" + suffix);

        Shot(new ShelfForm(), "shelf-empty-" + suffix);
        var shelf = new ShelfForm();
        shelf.AddItems(new[]
        {
            new LinkItem(LinkKind.Uri, "https://releases.ubuntu.com/24.04/ubuntu-24.04.1-desktop-amd64.iso"),
            new LinkItem(LinkKind.Uri, "https://download.blender.org/release/Blender4.3/blender-4.3.2-windows-x64.zip"),
            new LinkItem(LinkKind.Uri, "magnet:?xt=urn:btih:ABCDEF0123456789ABCDEF0123456789ABCDEF01&dn=Debian+12.8+DVD"),
            new LinkItem(LinkKind.Uri, "ftp://ftp.example.com/pub/archive/photos-2026.tar.gz"),
        });
        Shot(shelf, "shelf-" + suffix);
        try { File.Delete(Path.Combine(AppPaths.Data, "shelf.txt")); } catch { }

        Shot(new SettingsForm(), "settings-" + suffix);
        Shot(new SetupForm(), "setup-" + suffix);
        Shot(new HelpForm(null), "help-" + suffix);
        Shot(new HelpForm("This isn't a link (http, https, ftp, sftp, magnet) or a .torrent / .metalink file: example"), "help-error-" + suffix);
        Shot(new CloseDialog(3), "close-" + suffix);
        Shot(new Aria2Form(), "aria2-" + suffix);
        Shot(new UninstallDialog(), "uninstall-" + suffix);

        var sl = new SpeedLimitDropdown(700, "No speed limit", "Download speed limit");
        Check(sl.SelectedText == "Limit 700 KB/s" && sl.Count == 1 + SpeedLimitDropdown.Presets.Length + 2, "speed limit: a typed limit shows in the list, with Custom… last");
        sl.KB = 1024;
        Check(sl.SelectedText == "Limit 1.0 MB/s" && sl.Count == 1 + SpeedLimitDropdown.Presets.Length + 1, "speed limit: a preset needs no extra line");
        sl.Dispose();
        var prompt = new SpeedPrompt("Download speed limit", 2560);
        Shot(prompt, "speed-prompt-" + suffix);
        Shot(new ScheduleDialog("3 links and 1 magnet link"), "schedule-" + suffix);
        Shot(new ExistsDialog("ubuntu-24.04.1-desktop-amd64.iso", @"C:\Users\you\Downloads", 2), "exists-" + suffix);
        Settings.SetBool("Seed", true);
        Shot(new SettingsForm(), "settings-seeding-" + suffix);
        Settings.SetBool("Seed", false);

        var rmain = new MainForm();
        rmain.ShowForTest(SampleSnapshot(1));
        ResizeTest(rmain, "downloads-" + suffix);
        var rshelf = new ShelfForm();
        rshelf.AddItems(new[] { new LinkItem(LinkKind.Uri, "https://releases.ubuntu.com/24.04/ubuntu-24.04.1-desktop-amd64.iso") });
        ResizeTest(rshelf, "shelf-" + suffix);
        try { File.Delete(Path.Combine(AppPaths.Data, "shelf.txt")); } catch { }
        ResizeTest(new SettingsForm(), "settings-" + suffix);
        Settings.Set("DownloadDir", "");
    }

    /// <summary>Every Fluent icon draws, and a sheet of them is saved with the other pictures.</summary>
    static void IconSheet(string suffix)
    {
        var names = FluentIcons.Names.OrderBy(n => n).ToList();
        int cell = 96, cols = 6, rows = (names.Count + cols - 1) / cols;
        using (var bmp = new Bitmap(cols * cell, rows * cell))
        using (var g = Graphics.FromImage(bmp))
        using (var f = Theme.UI(7.5f))
        {
            g.Clear(Theme.Back);
            for (int i = 0; i < names.Count; i++)
            {
                int x = (i % cols) * cell, y = (i / cols) * cell;
                FluentIcons.Draw(g, names[i], new RectangleF(x + 32, y + 14, 32, 32), Theme.Text);
                TextRenderer.DrawText(g, names[i], f, new Rectangle(x, y + 54, cell, 30), Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
                int ink = 0;
                using (var one = FluentIcons.Bitmap(names[i], 20, Color.Black))
                    for (int yy = 0; yy < 20; yy++) for (int xx = 0; xx < 20; xx++) if (one.GetPixel(xx, yy).A > 128) ink++;
                Check(ink > 10, "icon: " + names[i] + " draws (" + ink + " px)");
            }
            string dir = Path.Combine(AppPaths.ExeDir, "shots");
            Directory.CreateDirectory(dir);
            bmp.Save(Path.Combine(dir, "icons-" + suffix + ".png"), ImageFormat.Png);
        }
    }

    static void WidgetWindowTests(string suffix)
    {
        try
        {
            int px = ProgressWidget.Px;
            var states = new[]
            {
                new WidgetState { Pct = 37, FilePct = 64, Speed = 18.2 * 1048576 },
                new WidgetState { Pct = 82, FilePct = 15, Speed = 812 * 1024 },
                new WidgetState { Pct = 55, FilePct = 90, Paused = true },
                new WidgetState { Pct = 20, FilePct = -1, Measuring = true },
            };
            string dir = Path.Combine(AppPaths.ExeDir, "shots");
            Directory.CreateDirectory(dir);
            int big = px * 2, gap = 16;
            using (var strip = new Bitmap(states.Length * (big + gap) + gap, big + 2 * gap))
            using (var g = Graphics.FromImage(strip))
            {
                g.Clear(Theme.Back);
                using (var b = new SolidBrush(Theme.Dark ? Color.FromArgb(0x10, 0x30, 0x50) : Color.FromArgb(0xC8, 0xDC, 0xF0)))
                    g.FillRectangle(b, 0, strip.Height / 2, strip.Width, strip.Height / 2);
                for (int i = 0; i < states.Length; i++)
                    using (var w = ProgressWidget.Render(states[i], big))
                    {
                        if (i == 0)
                        {
                            Check(w.GetPixel(1, 1).A == 0, "widget: corners are see-through (" + suffix + ")");
                            Check(w.GetPixel(big / 2, big / 2).A > 200, "widget: middle is solid (" + suffix + ")");
                        }
                        g.DrawImage(w, gap + i * (big + gap), gap);
                    }
                strip.Save(Path.Combine(dir, "widget-" + suffix + ".png"), ImageFormat.Png);
            }
            using (var tip = new WidgetTip())
            {
                tip.SetText(ProgressWidget.TooltipText(2, 3, 0, 37, "1.2 GB of 3.4 GB", "4 min left", "linuxmint-22-cinnamon-64bit.iso", "64%", 18.2 * 1048576));
                Check(tip.Width > 150 && tip.Height > 60, "widget tooltip: sized to its text (" + tip.Width + "x" + tip.Height + ")");
                using (var pic = tip.Picture())
                {
                    Check(pic.GetPixel(pic.Width / 2, pic.Height - 3).ToArgb() == Theme.Card.ToArgb(), "widget tooltip: themed background (" + suffix + ")");
                    pic.Save(Path.Combine(dir, "widget-tip-" + suffix + ".png"), ImageFormat.Png);
                }
            }
            using (var host = new Form { Text = "dl widget test host", StartPosition = FormStartPosition.Manual, Location = new Point(100, 100), Size = new Size(300, 200), ShowInTaskbar = false })
            using (var w = new ProgressWidget())
            {
                host.Show(); host.Activate();
                for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(20); }
                w.SetState(states[0], "dl \u00B7 2 downloading \u00B7 37%\nClick to open the downloads, drag to move");
                w.KeepOnScreen();
                w.Show();
                for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(20); }
                Check(w.Visible && w.Width == px && w.Height == px, "widget: window opens at " + px + " px (" + suffix + ")");
                Check(Form.ActiveForm != w, "widget: showing it doesn't take the focus (" + suffix + ")");
                Check(Screen.FromControl(w).WorkingArea.Contains(w.Bounds), "widget: on the screen above the taskbar (" + suffix + ")");
                w.Hide(); host.Close();
            }
        }
        catch (Exception ex) { Check(false, "widget: " + suffix + " - " + ex); }
    }

    /// <summary>The queue must not flash: an update with the same values repaints no row, a change repaints only that row.</summary>
    static void ListRepaintTests()
    {
        using (var f = new Form { ClientSize = new Size(600, 400), StartPosition = FormStartPosition.Manual, Location = new Point(0, 0), ShowInTaskbar = false })
        {
            var list = new DownloadList { Dock = DockStyle.Fill };
            f.Controls.Add(list);
            f.Show();
            var rows = SampleSnapshot(1).Rows();
            list.SetRows(rows);
            for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(20); }
            list.RowRepaints = 0;
            list.SetRows(SampleSnapshot(1).Rows());
            for (int i = 0; i < 5; i++) Application.DoEvents();
            Eq(0, list.RowRepaints, "queue: an update with nothing new repaints no row (no flashing)");
            var changed = SampleSnapshot(1).Rows();
            changed[0].Done += 50L * 1048576;
            list.SetRows(changed);
            Eq(1, list.RowRepaints, "queue: a download that moved on repaints only its own row");
            for (int i = 0; i < 5; i++) Application.DoEvents();
            list.RowRepaints = 0;
            list.SetRows(changed);
            Eq(0, list.RowRepaints, "queue: once repainted, the same values don't repaint it again");

            // every row has its text, not only the first (each row is drawn in its own buffer, offset to its place)
            list.Invalidate(); list.Update();
            using (var bmp = new Bitmap(list.Width, list.Height))
            {
                list.DrawToBitmap(bmp, new Rectangle(0, 0, list.Width, list.Height));
                var bg = list.BackColor;
                for (int row = 0; row < Math.Min(4, list.Items.Count); row++)
                {
                    var r = list.GetItemRectangle(row);
                    if (r.Bottom > list.Height) break;
                    int ink = 0;
                    for (int y = r.Top + 4; y < r.Top + 4 + list.Font.Height + 4 && y < bmp.Height; y++)
                        for (int x = r.Left + 30; x < Math.Min(r.Left + 230, bmp.Width); x++)
                        {
                            var c = bmp.GetPixel(x, y);
                            if (Math.Abs(c.R - bg.R) + Math.Abs(c.G - bg.G) + Math.Abs(c.B - bg.B) > 120) ink++;
                        }
                    Check(ink > 30, "queue: row " + (row + 1) + " shows its name (" + ink + " text pixels)");
                }
            }
            f.Hide();
        }
    }

    static void AllWindowTests()
    {
        ListRepaintTests();
        Application.EnableVisualStyles();
        Theme.Init();
        WindowTests("light");
        WidgetWindowTests("light");
        IconSheet("light");
        Settings.Set("Theme", "dark");
        Theme.Init();
        WindowTests("dark");
        WidgetWindowTests("dark");
        IconSheet("dark");
        Settings.Set("Theme", "system");
    }

    // ------------------------------------------------------------------ widget logic (any system)
    static void WidgetLogicTests()
    {
        Check(ProgressWidget.Shows(true, false, true), "widget: shows while downloading and no dl window is in focus");
        Check(!ProgressWidget.Shows(true, true, true), "widget: hidden while a dl window is in focus");
        Check(!ProgressWidget.Shows(false, false, true), "widget: hidden when switched off in Settings");
        Check(!ProgressWidget.Shows(true, false, false), "widget: hidden when nothing is left to download");
        var size = new Size(84, 84);
        var mainArea = new Rectangle(0, 0, 1920, 1040);
        Eq(new Point(1920 - 24 - 84, 1040 - 24 - 84), ProgressWidget.Place(null, size, new List<Rectangle> { mainArea }, mainArea, 24), "widget: first time in the bottom-right corner");
        Eq(new Point(1920 - 84, 1040 - 84), ProgressWidget.Place(new Point(5000, 3000), size, new List<Rectangle> { mainArea }, mainArea, 24), "widget: spot on an unplugged screen comes back");
        Eq("55 paused", ProgressWidget.CenterText(new WidgetState { Paused = true, Pct = 55.2, Speed = 1000 }), "widget: middle says paused under the percent");
        Eq("40 %", ProgressWidget.CenterText(new WidgetState { Pct = 40.7 }), "widget: middle shows the percent while there's no speed");
        Eq("...", ProgressWidget.CenterText(new WidgetState { Measuring = true }), "widget: middle while measuring");
        string n, u;
        ProgressWidget.SpeedParts(1003 * 1024, out n, out u); Eq("0.98 MB/s", n + " " + u, "widget: speed in three digits (0.98 MB/s)");
        ProgressWidget.SpeedParts(48.2 * 1048576, out n, out u); Eq("48.2 MB/s", n + " " + u, "widget: speed 48.2 MB/s");
        ProgressWidget.SpeedParts(812 * 1024, out n, out u); Eq("812 KB/s", n + " " + u, "widget: speed 812 KB/s");
        bool narrow = true, fits = true;
        for (double v = 1; v < 5e12; v *= 1.37)
        {
            ProgressWidget.SpeedParts(v, out n, out u);
            if (n.Length > 4) { narrow = false; Console.WriteLine("      too long: " + n + " " + u); }
            foreach (float scale in new[] { 1f, 1.25f, 1.5f, 1.75f })
                if (!ProgressWidget.TextFits(n, (int)Math.Round(ProgressWidget.BaseSize * scale))) { fits = false; Console.WriteLine("      doesn't fit: " + n + " at " + scale); }
        }
        Check(narrow, "widget: a speed is never more than four characters");
        Check(fits && ProgressWidget.TextFits("100", ProgressWidget.BaseSize) && ProgressWidget.TextFits("...", ProgressWidget.BaseSize), "widget: the number fits inside the ring at 100-175% scaling, at one fixed size");
        string t = ProgressWidget.TooltipText(2, 3, 1, 37.4, "1.2 GB of 3.4 GB", "2 min 10 s left", "ubuntu.iso", "54% of 4.7 GB", 18 * 1048576);
        var lines = t.Split('\n');
        Eq("dl \u00B7 2 downloading, 3 waiting, 1 paused \u00B7 37%", lines[0], "tooltip: counts and percent");
        Eq("1.2 GB of 3.4 GB \u00B7 2 min 10 s left", lines[1], "tooltip: sizes and time left");
        Eq("Now: ubuntu.iso \u00B7 54% of 4.7 GB", lines[2], "tooltip: the fastest download");
        Check(lines[3].StartsWith("Speed: "), "tooltip: speed");
        Eq("Click to open the downloads, drag to move", lines[lines.Length - 1], "tooltip: what a click does");
        Check(ProgressWidget.TooltipText(0, 0, 2, 50, "", "", "", "", 0).Contains("\nPaused"), "tooltip: all paused");
    }
}

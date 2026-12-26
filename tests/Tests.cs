// Tests for dl.exe. Build: see build.bat.  Run: Tests.exe  (exit code 0 = all passed)
// The logic tests run anywhere; the aria2 tests run real downloads from a small web server in this process, and the
// window tests build every window and save pictures of them (build\shots). Those need Windows.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using Dl;

static partial class Tests
{
    static int passed, failed;
    static string dataDir;

    static void Check(bool cond, string name)
    {
        if (cond) { passed++; Console.WriteLine("PASS  " + name); }
        else { failed++; Console.WriteLine("FAIL  " + name); }
    }

    static void Eq(object expected, object actual, string name)
    {
        bool ok = Equals(expected, actual);
        if (ok) { passed++; Console.WriteLine("PASS  " + name); }
        else { failed++; Console.WriteLine("FAIL  " + name + "   expected [" + expected + "]  got [" + actual + "]"); }
    }

    static ParsedArgs P(params string[] args) { return CommandLine.Parse(args); }

    [STAThread]
    static int Main()
    {
        // settings, logs and aria2's session go to a folder of the tests' own
        dataDir = Path.Combine(Path.GetTempPath(), "dl-tests-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(dataDir);
        Environment.SetEnvironmentVariable("DL_DATA", dataDir);

        Run("links", LinkTests);
        Run("command line", CommandLineTests);
        Run("requests and inbox", RequestTests);
        Run("aria2 model", ModelTests);
        Run("aria2 arguments", ArgumentTests);
        Run("rows", RowTests);
        Run("schedule", ScheduleTests);
        Run("total progress", ProgressTests);
        Run("widget", WidgetLogicTests);
        Run("portable and finding aria2", PlaceTests);
        if (Environment.OSVersion.Platform == PlatformID.Win32NT)
        {
            Run("aria2 downloads", Aria2Tests);
            Run("seeding options", SeedOptionsTest);
            Run("core", CoreTests);
            Run("torrent (real, from the internet - only reported)", TorrentTrial);
            Run("setup", SetupTestsOnWindows);
            Run("windows", AllWindowTests);
        }
        else Console.WriteLine("(aria2, setup and window tests skipped - not Windows)");
        try { Directory.Delete(dataDir, true); } catch { }
        Console.WriteLine();
        Console.WriteLine(failed == 0 ? "ALL PASSED (" + passed + ")" : failed + " FAILED, " + passed + " passed");
        return failed == 0 ? 0 : 1;
    }

    static void Run(string name, Action a)
    {
        Console.WriteLine("---- " + name);
        try { a(); } catch (Exception ex) { Check(false, name + " crashed: " + ex); }
    }

    // ------------------------------------------------------------------ links
    static void LinkTests()
    {
        var f = Links.FindLinks("Get it here: https://example.com/a.iso. Or (see https://example.com/b_(1).zip), and ftp://srv/x.tar.gz!\nAgain https://example.com/a.iso");
        Eq(3, f.Count, "find: three different links");
        Eq("https://example.com/a.iso", f[0], "find: sentence full stop dropped");
        Eq("https://example.com/b_(1).zip", f[1], "find: brackets inside the link kept, the closing one around it dropped");
        Eq("ftp://srv/x.tar.gz", f[2], "find: ftp link, ! dropped");
        var m = Links.FindLinks("magnet:?xt=urn:btih:ABCDEF0123456789ABCDEF0123456789ABCDEF01&dn=Debian+12&tr=udp%3A%2F%2Ftracker");
        Check(m.Count == 1 && m[0].StartsWith("magnet:?xt="), "find: magnet link");
        Eq(0, Links.FindLinks("no links here, just www.example.com").Count, "find: text without a scheme isn't a link");

        var moz = Links.FromMozUrl("https://example.com/file.zip\nThe file\r\nhttps://example.com/two.zip\nTwo\0");
        Check(moz.Count == 2 && moz[1] == "https://example.com/two.zip", "firefox link drag: links read, titles skipped");

        Eq("ubuntu 24.04.iso", Links.NameOf("https://example.com/dl/ubuntu%2024.04.iso?token=1#x"), "name: decoded last part, query left out");
        Eq("example.com", Links.NameOf("https://example.com/"), "name: the server when the path is empty");
        Eq("folder", Links.NameOf("https://example.com/folder/"), "name: trailing slash");
        Eq("Debian 12", Links.NameOf("magnet:?xt=urn:btih:ABCDEF0123456789&dn=Debian+12"), "name: magnet dn=");
        Eq("Magnet link abcdef01\u2026", Links.NameOf("magnet:?xt=urn:btih:ABCDEF0123456789ABCD"), "name: magnet without dn= uses the hash");

        Check(Links.Classify("HTTPS://EXAMPLE.COM/x") != null, "classify: scheme in capitals");
        Check(Links.Classify("example.com/x") == null, "classify: no scheme -> not a link");
        Check(Links.Classify("C:\\nothing\\here.torrent") == null, "classify: missing torrent file -> null");
        string t = Path.Combine(dataDir, "a.torrent"); File.WriteAllText(t, "d4:infod4:name1:aee");
        var ti = Links.Classify(t);
        Check(ti != null && ti.Kind == LinkKind.Torrent, "classify: existing .torrent file");
        string url = Path.Combine(dataDir, "site.url"); File.WriteAllText(url, "[InternetShortcut]\r\nURL=https://example.com/f.bin\r\n");
        string txt = Path.Combine(dataDir, "list.txt"); File.WriteAllText(txt, "one https://a.example/1.bin two https://a.example/2.bin");
        var files = Links.FromFiles(new[] { t, url, txt, Path.Combine(dataDir, "other.jpg") });
        Eq(4, files.Count, "dropped files: torrent + shortcut + two links from text, picture skipped");

        var li = new LinkItem(LinkKind.Uri, "https://example.com/a b.zip");
        Check(li.Equals(LinkItem.Deserialize(li.Serialize())), "link item: saved and read back");
        var list = new List<LinkItem>();
        Eq(2, Links.AddNew(list, new[] { li, new LinkItem(LinkKind.Uri, "magnet:?xt=urn:btih:1"), li }), "add: each link once");
        Eq("1 link and 1 magnet link", Links.Describe(list), "describe: kinds");
        Eq("example.com", li.Where, "where: the server");
    }

    // ------------------------------------------------------------------ command line
    static void CommandLineTests()
    {
        var t = CommandLine.Tokenize("\"C:\\Tools\\dl.exe\" -dir \"D:\\My Downloads\\\" \"https://example.com/a?x=1&y=2\" magnet:?xt=urn:btih:1");
        Eq(5, t.Count, "tokenize: count");
        Eq("https://example.com/a?x=1&y=2", t[3], "tokenize: & inside quotes");

        var r = P("https://example.com/a.iso");
        Check(r.Error == null && r.Request.Command == "add" && r.Request.Links.Count == 1, "parse: a link = add");
        Eq("open", P().Request.Command, "parse: nothing = open");
        Check(P().NoArgs, "parse: no arguments");
        r = P("-dir", "//server/share/", "https://example.com/a.iso", "https://example.com/b.iso");
        Eq("\\\\server\\share", r.Request.Dir, "parse: -dir normalized");
        Eq(2, r.Request.Links.Count, "parse: two links");
        Check(P("-dir", "?", "https://e.com/a").Request.Pick, "parse: -dir ? = pick");
        Check(P("-pick", "https://e.com/a").Request.Pick, "parse: -pick");
        Eq("x.iso", P("-out", "x.iso", "https://e.com/a").Request.Out, "parse: -out");
        Check(P("-out", "x.iso", "https://e.com/a", "https://e.com/b").Error != null, "parse: -out with two links -> error");
        Check(P("-out", "a\\b.iso", "https://e.com/a").Error != null, "parse: -out with a folder -> error");
        Eq(16, P("-connections", "16", "https://e.com/a").Request.Connections, "parse: -connections 16");
        Check(P("-connections", "17", "https://e.com/a").Error != null, "parse: -connections 17 -> error");
        r = P("-opt", "max-download-limit=2M", "-opt", "--header=Cookie: a=b", "https://e.com/a");
        Check(r.Request.Options.Count == 2 && r.Request.Options[1].Key == "header" && r.Request.Options[1].Value == "Cookie: a=b", "parse: -opt (twice, -- and = in the value)");
        Check(P("-opt", "novalue", "https://e.com/a").Error != null, "parse: -opt without = -> error");
        r = P("-paused", "-first", "https://e.com/a");
        Check(r.Request.Paused && r.Request.First, "parse: -paused -first");
        Check(P("-frobnicate").Error != null, "parse: unknown option -> error");
        Check(P("not-a-link").Error != null, "parse: not a link -> error");
        Eq("shelf", P("-shelf").Request.Command, "parse: -shelf");
        r = P("-shelf", "https://e.com/a");
        Check(r.Request.Command == "shelf" && r.Request.Links.Count == 1, "parse: -shelf with a link");
        Eq("show", P("-show").Request.Command, "parse: -show");
        Eq("quit", P("/quit").Request.Command, "parse: /quit");
        Eq("pause-all", P("-pause-all").Request.Command, "parse: -pause-all");
        Eq("setup", P("-setup").Command, "parse: -setup is dl's own");
        Eq("help", P("-?").Command, "parse: -?");
        Check(P("-show", "-wait").Wait, "parse: -wait");

        string list = Path.Combine(dataDir, "dl-list-test.txt");
        File.WriteAllText(list, "# my list\r\nhttps://e.com/1.bin\r\n\r\nsee https://e.com/2.bin here\r\nhttps://e.com/1.bin\r\n", Encoding.Unicode);
        r = P("@" + list);
        Check(r.Error == null && r.Request.Links.Count == 2, "parse: @list (UTF-16, comment, duplicate, link inside text)");
        Check(r.TempFiles.Contains(list), "parse: dl-list file marked for deletion");
        string empty = Path.Combine(dataDir, "empty.txt"); File.WriteAllText(empty, "nothing");
        Check(P("@" + empty).Error != null, "parse: list without links -> error");
    }

    static void RequestTests()
    {
        var r = new Request { Command = "add", Dir = "D:\\X=Y", Paused = true, First = true, Out = "a.iso", Connections = 4 };
        r.Links.Add(new LinkItem(LinkKind.Uri, "https://example.com/a?b=c"));
        r.Links.Add(new LinkItem(LinkKind.Torrent, "D:\\Zażółć\\t.torrent"));
        r.Options.Add(new KeyValuePair<string, string>("header", "X-A: b=c"));
        var b = Request.Deserialize(r.Serialize());
        Check(b.Command == "add" && b.Dir == "D:\\X=Y" && b.Paused && b.First && b.Out == "a.iso" && b.Connections == 4, "request: options round trip");
        Check(b.Links.Count == 2 && b.Links[1].Kind == LinkKind.Torrent && b.Links[1].Value == "D:\\Zażółć\\t.torrent", "request: links round trip (Polish letters)");
        Check(b.Options.Count == 1 && b.Options[0].Value == "X-A: b=c", "request: aria2 option round trip");

        Inbox.Take();
        string f1 = Inbox.Post(new Request { Command = "show" });
        System.Threading.Thread.Sleep(5);
        Inbox.Post(r);
        Check(File.Exists(f1), "inbox: request file written");
        var got = Inbox.Take();
        Check(got.Count == 2 && got[0].Command == "show" && got[1].Command == "add", "inbox: read oldest first");
        Eq(0, Inbox.Take().Count, "inbox: empty after reading");
    }

    // ------------------------------------------------------------------ the download model
    static Dictionary<string, object> D(params object[] kv)
    {
        var d = new Dictionary<string, object>();
        for (int i = 0; i < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
        return d;
    }

    public static Download Http(string gid, string status, long total, long done, long speed, string path)
    {
        return Download.From(D("gid", gid, "status", status, "totalLength", total.ToString(), "completedLength", done.ToString(), "downloadSpeed", speed.ToString(),
            "connections", "4", "dir", "D:/Downloads", "files", new object[] { D("path", path, "selected", "true", "uris", new object[] { D("uri", "https://example.com/" + Path.GetFileName(path), "status", "used") }) }));
    }

    static void ModelTests()
    {
        var d = Http("a1", "active", 1000, 250, 100, "D:/Downloads/file.iso");
        Eq("file.iso", d.Name, "model: name from the file");
        Eq(25.0, d.Pct, "model: percent");
        Eq("D:\\Downloads\\file.iso", d.Target, "model: target path with backslashes");
        Check(d.Unfinished && !d.IsSeeding, "model: running = unfinished");
        Eq("https://example.com/file.iso", d.Link, "model: link");

        var meta = Download.From(D("gid", "m1", "status", "complete", "followedBy", new object[] { "t1" }, "infoHash", "abc",
            "files", new object[] { D("path", "[METADATA]Debian", "uris", new object[0]) }));
        Check(meta.IsMetadata && meta.IsTorrent, "model: magnet metadata step");
        var tor = Download.From(D("gid", "t1", "status", "active", "seeder", "true", "totalLength", "100", "completedLength", "100", "infoHash", "abc", "dir", "D:/T",
            "bittorrent", D("info", D("name", "Debian 12")), "files", new object[] { D("path", "D:/T/Debian 12/a.iso", "selected", "true"), D("path", "D:/T/Debian 12/b.txt", "selected", "true") }));
        Eq("Debian 12", tor.Name, "model: torrent name");
        Check(tor.IsSeeding && !tor.Unfinished, "model: finished torrent sharing = seeding, not unfinished");
        Eq("D:\\T\\Debian 12", tor.Target, "model: torrent with several files -> its folder");
        var nofile = Download.From(D("gid", "n1", "status", "waiting", "files", new object[] { D("path", "", "uris", new object[] { D("uri", "https://e.com/get?id=1") }) }));
        Eq("get", nofile.Name, "model: no file name yet -> name from the link");

        var s = new Snapshot { Ok = true };
        s.Active.Add(d); s.Active.Add(Download.From(D("gid", "m2", "status", "active", "followedBy", new object[] { "x" }, "files", new object[] { D("path", "[METADATA]x") })));
        s.Waiting.Add(Http("w1", "waiting", 0, 0, 0, "")); s.Waiting.Add(Http("p1", "paused", 10, 5, 0, "D:/Downloads/p.bin"));
        s.Stopped.Add(Http("old", "complete", 10, 10, 0, "D:/Downloads/old.bin")); s.Stopped.Add(meta); s.Stopped.Add(Http("new", "error", 0, 0, 0, ""));
        var rows = s.Rows();
        Eq("a1,w1,p1,new,old", string.Join(",", rows.Select(x => x.Gid)), "rows: running, queue in order, finished newest first; metadata steps hidden");
        Check(s.Unfinished == 3 && s.Running == 1 && s.Queued == 1 && s.PausedCount == 1, "snapshot: counts");

        Eq("The file wasn't found on the server", Download.ErrorText("3", "Resource not found"), "error: 404 in plain words");
        Eq("Something odd", Download.ErrorText("99", "Something odd"), "error: unknown code -> aria2's message");
        string raw = "Network problem has occurred. cause:A socket operation was attempted to an unreachable network.\r\n";
        Eq("Network problem has occurred. Cause: A socket operation was attempted to an unreachable network.", Download.TidyMessage(raw), "error: aria2's message on one line, space after cause:");
        Eq("The server's network can't be reached from this PC", Download.ErrorText("1", raw), "error: unreachable network in plain words");
        string line = Download.FailureLine("1", raw);
        Check(line.EndsWith("unreachable network.)") && line.IndexOf('\n') < 0 && line.IndexOf("cause:A") < 0, "error: log line on one line, bracket closed on it  [" + line + "]");
        Eq("Bad uri=http://e.com/a", Download.TidyMessage("Bad uri=http://e.com/a"), "error: links in aria2's message left alone");
        Check(Download.Unreachable(raw) && !Download.Unreachable("Resource not found"), "error: unreachable network recognized");
        Eq("Network problem - the connection broke or couldn't be made", Download.ErrorText("1", "Network problem has occurred. cause:Connection reset"), "error: other network problems in plain words");
        Eq("The file wasn't found on the server", Download.FailureLine("3", ""), "error: no aria2 message -> no brackets");
        var row = Download.From(D("gid", "x", "status", "error", "errorCode", "1", "errorMessage", raw));
        Eq("Network problem has occurred. Cause: A socket operation was attempted to an unreachable network.", row.ErrorMessage, "error: message tidied when read");
    }

    static void ArgumentTests()
    {
        var o = new DaemonOptions { Dir = "D:\\My Downloads\\", MaxDownloads = 2, Connections = 16, LimitKB = 512, Replace = true, Seed = false, ResumeOnStart = false, Extra = "--user-agent=X" };
        string a = Aria2Daemon.Arguments(o, 6801, "s3cret", 1234, true);
        Check(a.Contains("--rpc-listen-all=false") && a.Contains("--rpc-secret=s3cret") && a.Contains("--rpc-listen-port=6801"), "aria2: RPC on this PC only, with the secret");
        Check(a.Contains("\"--dir=D:\\My Downloads\\.\""), "aria2: folder with a space quoted, trailing \\ safe");
        Check(a.Contains("--stop-with-process=1234"), "aria2: ends with dl");
        Check(a.Contains("--max-concurrent-downloads=2") && a.Contains("--split=16") && a.Contains("--max-connection-per-server=16"), "aria2: queue and connections");
        Check(a.Contains("--max-overall-download-limit=512K"), "aria2: speed limit");
        Check(a.Contains("--allow-overwrite=true") && a.Contains("--auto-file-renaming=false"), "aria2: replace existing files");
        Check(a.Contains("--seed-time=0"), "aria2: no seeding");
        Check(a.Contains("--input-file=") && a.Contains("--pause=true"), "aria2: saved queue read back, paused at start");
        Check(a.EndsWith(" --user-agent=X"), "aria2: extra options last");
        Check(a.Contains("--max-tries=8") && a.Contains("--retry-wait=5") && a.Contains("--connect-timeout=30"), "aria2: retries a broken connection before giving up");
        Check(!a.Contains("--disable-ipv6"), "aria2: IPv6 allowed by default");
        Check(a.Contains("--seed-time=0"), "aria2: no seeding when it's off");
        var seeding = new DaemonOptions { Seed = true };
        string sa = Aria2Daemon.Arguments(seeding, 1, "s", 1, false);
        Check(sa.Contains("--seed-ratio=0.0") && sa.Contains("--seed-time=5256000") && sa.Contains("--max-overall-upload-limit=0"), "seeding: no limits = seed until removed  [" + sa + "]");
        seeding.SeedRatio = 1.5; seeding.SeedMinutes = 120; seeding.UpLimitKB = 512;
        sa = Aria2Daemon.Arguments(seeding, 1, "s", 1, false);
        Check(sa.Contains("--seed-ratio=1.5") && sa.Contains("--seed-time=120") && sa.Contains("--max-overall-upload-limit=512K"), "seeding: ratio, time and upload limit");
        Check(seeding.Global()["seed-ratio"] == "1.5" && seeding.Global()["seed-time"] == "120" && seeding.Global()["max-overall-upload-limit"] == "512K", "seeding: the same when Settings are saved while aria2 runs");
        foreach (var mode in new[] { "skip", "ask" })
        {
            string m = Aria2Daemon.Arguments(new DaemonOptions { Existing = mode }, 1, "s", 1, false);
            Check(m.Contains("--auto-file-renaming=false") && m.Contains("--allow-overwrite=false"), "existing file, " + mode + ": aria2 neither renames nor replaces (it stops, and dl skips or asks)");
        }
        Check(Aria2Daemon.Arguments(new DaemonOptions(), 1, "s", 1, false).Contains("--auto-file-renaming=true"), "existing file: keep both by default");
        Check(a.Contains("--file-allocation=falloc"), "aria2: big files get their space at once, not after writing zeros");
        Check(a.Contains("--dht-file-path=") && a.Contains("dht.dat") && a.Contains("--dht-entry-point=") && a.Contains("--bt-enable-lpd=true") && a.Contains("--enable-peer-exchange=true"), "aria2: torrents start faster (DHT kept between runs, local peers, peer exchange)");
        Check(a.Contains("--enable-dht6=true"), "aria2: DHT over IPv6 too when IPv6 is used");
        o.NoIPv6 = true;
        string a4 = Aria2Daemon.Arguments(o, 1, "s", 1, false);
        Check(a4.Contains("--disable-ipv6=true") && !a4.Contains("--enable-dht6") && a4.Contains("--enable-dht=true"), "aria2: IPv4 only when asked, DHT stays on over IPv4");
        Check(!Network.UseIPv4Only("on") && Network.UseIPv4Only("off"), "IPv6 setting: always / never");
        Check(Network.IsGlobal(IPAddress.Parse("2a01:110::1")) && !Network.IsGlobal(IPAddress.Parse("fe80::1")) && !Network.IsGlobal(IPAddress.Parse("fd00::5"))
              && !Network.IsGlobal(IPAddress.Parse("2001:0:5ef5:79fd::1")) && !Network.IsGlobal(IPAddress.Parse("10.0.0.1")), "IPv6: only global addresses count (not link-local, private, Teredo or IPv4)");
        Console.WriteLine("      this PC has an IPv6 route: " + Network.HasIPv6Route());
        var g = o.Global();
        Check(g["max-overall-download-limit"] == "512K" && g["dir"] == "D:\\My Downloads\\" && g["seed-time"] == "0", "aria2: options Settings change while it runs");
        var opt = new Core.AddOptions { Dir = "E:\\X", Out = "n.iso", Connections = 3, Paused = true };
        opt.Options.Add(new KeyValuePair<string, string>("referer", "https://e.com/"));
        var ao = opt.Aria2(true);
        Check(ao["dir"] == "E:\\X" && ao["out"] == "n.iso" && ao["split"] == "3" && ao["pause"] == "true" && ao["referer"] == "https://e.com/", "add: options for one download");
        Check(!opt.Aria2(false).ContainsKey("out"), "add: no file name for several downloads");
    }

    static string Touch(string path) { Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllText(path, "x"); return path; }

    static void PlaceTests()
    {
        string root = Path.Combine(dataDir, "place");
        string exe = Path.Combine(root, "usb", "dl"), local = Path.Combine(root, "local");
        Directory.CreateDirectory(exe);
        var p = AppPaths.Resolve(exe, null, local);
        Check(!p.Portable && p.Data == Path.Combine(local, "dl") && p.SettingsFile == Path.Combine(local, "dl", "settings.ini"), "place: user profile without dl.ini");
        Directory.CreateDirectory(Path.Combine(local, "dl"));
        File.WriteAllText(Path.Combine(local, "dl", "settings.ini"), "MaxDownloads=5\r\n");
        File.WriteAllText(Path.Combine(local, "dl", "session.txt"), "https://e.com/a\n");
        PortableMode.Enable(exe, Path.Combine(local, "dl"));
        p = AppPaths.Resolve(exe, null, local);
        Check(p.Portable && p.SettingsFile == Path.Combine(exe, "dl.ini") && p.Data == Path.Combine(exe, "dl-data"), "portable: dl.ini next to dl.exe, data in dl-data");
        Check(File.ReadAllText(Path.Combine(exe, "dl.ini")).Contains("MaxDownloads=5") && File.Exists(Path.Combine(exe, "dl-data", "session.txt")), "portable: settings and queue moved in");
        Check(AppPaths.Resolve(exe, "T:\\tests", local).Data == "T:\\tests", "place: DL_DATA wins");
        File.AppendAllText(Path.Combine(exe, "dl.ini"), "Theme=dark\r\n");
        PortableMode.Disable(exe, Path.Combine(local, "dl"));
        Check(!AppPaths.Resolve(exe, null, local).Portable && !Directory.Exists(Path.Combine(exe, "dl-data")), "portable off: dl.ini and dl-data gone");
        Check(File.ReadAllText(Path.Combine(local, "dl", "settings.ini")).Contains("Theme=dark"), "portable off: settings changed while portable go back to the profile");
        string fresh = Path.Combine(root, "fresh");
        Directory.CreateDirectory(fresh);
        PortableMode.Enable(fresh, null);
        Check(File.Exists(Path.Combine(fresh, "dl.ini")) && File.ReadAllText(Path.Combine(fresh, "dl.ini")).Length == 0, "portable from Setup: starts with empty settings");
        Check(AppPaths.CanWrite(fresh) == null, "portable: write check");
        Check(Inbox.Hash("c:\\a") != Inbox.Hash("c:\\b") && Inbox.Hash("x") == Inbox.Hash("x"), "one dl per data folder: different folders, different names");

        // finding aria2c.exe: Settings, next to dl.exe, dl's own aria2 folders, PATH - in that order
        string ex = Path.Combine(root, "exe"), data = Path.Combine(root, "data"), pathDir = Path.Combine(root, "bin"), own = Path.Combine(root, "own", "aria2c.exe");
        Directory.CreateDirectory(ex);
        Check(Aria2Locator.Find("", ex, data, new[] { pathDir }) == null, "find aria2: nothing anywhere -> null");
        Touch(Path.Combine(pathDir, "aria2c.exe"));
        var f = Aria2Locator.Find("", ex, data, new[] { Path.Combine(root, "nope"), pathDir });
        Check(f != null && f.Where == "on PATH", "find aria2: on PATH");
        Touch(Path.Combine(data, "aria2", "aria2c.exe")); Touch(Path.Combine(data, "aria2", Aria2Locator.Marker));
        f = Aria2Locator.Find("", ex, data, new[] { pathDir });
        Check(f != null && f.Where == "downloaded by dl", "find aria2: the one dl downloaded comes before PATH");
        Touch(Path.Combine(ex, "aria2c.exe"));
        f = Aria2Locator.Find("", ex, data, new[] { pathDir });
        Check(f != null && f.Where == "next to dl.exe" && f.Path == Path.Combine(ex, "aria2c.exe"), "find aria2: next to dl.exe first");
        Touch(own);
        f = Aria2Locator.Find(own, ex, data, new[] { pathDir });
        Check(f != null && f.Where == "chosen in Settings", "find aria2: the one chosen in Settings wins");
        f = Aria2Locator.Find(Path.GetDirectoryName(own), ex, data, new[] { pathDir });
        Check(f != null && f.Where == "chosen in Settings", "find aria2: a folder chosen in Settings works too");
        f = Aria2Locator.Find(Path.Combine(root, "gone.exe"), ex, data, new[] { pathDir });
        Check(f != null && f.Where == "next to dl.exe", "find aria2: a chosen file that's gone -> look elsewhere");
    }

    static void ProgressTests()
    {
        Schedule.Clear();
        Core.NewBatchForTest();
        long mb = 1048576;
        var snap = new Snapshot { Ok = true };
        snap.Active.Add(Http("p1", "active", 100 * mb, 50 * mb, mb, "D:/a.iso"));
        snap.Waiting.Add(Http("p2", "waiting", 200 * mb, 0, 0, "D:/b.iso"));
        var paused = Http("p3", "paused", 100 * mb, 0, 0, "D:/c.iso"); snap.Waiting.Add(paused);
        var unknown = Http("p4", "waiting", 0, 0, 0, "D:/d.iso"); snap.Waiting.Add(unknown);
        Core.Track(snap);
        long done, total; int unk;
        Core.Progress(snap, out done, out total, out unk);
        Check(total == 400 * mb && done == 50 * mb && unk == 1, "total: running, waiting and paused all count; one has no size yet  (" + Util.Size(done) + " of " + Util.Size(total) + ", " + unk + " unknown)");
        // something added midway: the total grows, the bar steps back
        var late = Http("p5", "waiting", 100 * mb, 0, 0, "D:/e.iso"); snap.Waiting.Add(late);
        Core.Track(snap);
        Core.Progress(snap, out done, out total, out unk);
        Check(total == 500 * mb, "total: a download added midway counts at once");
        // finished, then taken off the list with Clear finished: still counted
        snap.Active.Clear(); snap.Stopped.Add(Http("p1", "complete", 100 * mb, 100 * mb, 0, "D:/a.iso"));
        Core.Track(snap);
        snap.Stopped.Clear();
        Core.Track(snap);
        Core.Progress(snap, out done, out total, out unk);
        Check(total == 500 * mb && done == 100 * mb, "total: a finished download still counts after Clear finished  (" + Util.Size(done) + " of " + Util.Size(total) + ")");
        // failed: its part stays unfilled (like rc); skipped: doesn't count
        var failed = Http("p2", "error", 200 * mb, 20 * mb, 0, "D:/b.iso"); failed.ErrorCode = "3";
        snap.Waiting.RemoveAll(x => x.Gid == "p2"); snap.Stopped.Add(failed);
        var skipped = Http("p6", "error", 50 * mb, 0, 0, "D:/f.iso"); skipped.ErrorCode = "13"; snap.Stopped.Add(skipped);
        Core.Track(snap);
        Core.Progress(snap, out done, out total, out unk);
        Check(total == 500 * mb && done == 100 * mb, "total: a failed download leaves a gap, a skipped one doesn't count  (" + Util.Size(done) + " of " + Util.Size(total) + ")");
        // scheduled for the night: not part of today's total until it starts
        Schedule.Add(new[] { "p3" });
        Core.Progress(snap, out done, out total, out unk);
        Check(total == 400 * mb, "total: a scheduled download waiting for its time doesn't count");
        Schedule.Clear();
        Core.NewBatchForTest();
    }

    static void ScheduleTests()
    {
        var day = new DateTime(2026, 12, 22);
        Check(Schedule.InWindow(day.AddHours(2), "01:00", "07:00") && !Schedule.InWindow(day.AddHours(8), "01:00", "07:00") && !Schedule.InWindow(day.AddHours(0.5), "01:00", "07:00"), "schedule: 01:00 to 07:00");
        Check(Schedule.InWindow(day.AddHours(23.5), "22:00", "06:00") && Schedule.InWindow(day.AddHours(3), "22:00", "06:00") && !Schedule.InWindow(day.AddHours(12), "22:00", "06:00"), "schedule: across midnight");
        Check(Schedule.InWindow(day.AddHours(5), "01:00", "") && !Schedule.InWindow(day.AddHours(14), "01:00", ""), "schedule: no pause time = run from the start time on");
        Eq(day.AddDays(1).AddHours(1), Schedule.NextStart(day.AddHours(8.5), "01:00"), "schedule: next start is tomorrow night");
        Eq(day.AddHours(23), Schedule.NextStart(day.AddHours(8.5), "23:00"), "schedule: next start later today");
        Eq(48, Schedule.Times().Length, "schedule: every half hour");
        Eq("01:00 to 07:00", Schedule.Describe("01:00", "07:00"), "schedule: described");
        Eq("from 01:00 until done", Schedule.Describe("01:00", ""), "schedule: described without a pause");

        Schedule.Clear();
        Schedule.SetWindow("01:00", "07:00");
        Schedule.Add(new[] { "s1" });
        var resumed = new List<string>(); var paused = new List<string>(); var said = new List<string>();
        Action<string> r = g => resumed.Add(g), p = g => paused.Add(g), l = t => said.Add(t);
        var snap = new Snapshot { Ok = true };
        var s1 = Http("s1", "paused", 100, 0, 0, "D:/big.iso"); snap.Waiting.Add(s1);
        Schedule.Tick(snap, day.AddHours(20), true, r, p, l);
        Check(resumed.Count == 0 && Schedule.Has("s1") && Schedule.Waiting(snap) == 1, "schedule: waits in the evening");
        string right, info;
        DownloadList.Describe(s1, out right, out info);
        Check(right == "Scheduled" && info.StartsWith("Starts at 01:00, pauses at 07:00"), "row: scheduled  [" + info + "]");
        Schedule.Tick(snap, day.AddHours(25), true, r, p, l);
        Check(resumed.Contains("s1") && said.Any(t => t.Contains("starting 1 scheduled download")), "schedule: starts at 01:00");
        snap.Waiting.Clear(); var s1a = Http("s1", "active", 100, 10, 5, "D:/big.iso"); snap.Active.Add(s1a);
        Schedule.Tick(snap, day.AddHours(26), true, r, p, l);
        Check(paused.Count == 0 && Schedule.Has("s1"), "schedule: keeps running in the night");
        Schedule.Tick(snap, day.AddHours(31), true, r, p, l);
        Check(paused.Contains("s1") && Schedule.Has("s1"), "schedule: pauses at 07:00, still scheduled for the next night");
        Schedule.Tick(snap, day.AddHours(33), true, r, p, l);
        Check(!Schedule.Has("s1"), "schedule: started by hand during the day = no longer scheduled");
        Schedule.Add(new[] { "m1" });
        snap = new Snapshot { Ok = true };
        var m1 = Http("m1", "complete", 1, 1, 0, ""); m1.IsTorrent = true; m1.IsMetadata = true; m1.FollowedBy.Add("t1"); snap.Stopped.Add(m1);
        var t1 = Http("t1", "paused", 100, 0, 0, "D:/linux.iso"); t1.IsTorrent = true; t1.Following = "m1"; snap.Waiting.Add(t1);
        Schedule.Tick(snap, day.AddHours(34), true, r, p, l);
        Check(Schedule.Has("t1") && !Schedule.Has("m1"), "schedule: a magnet's real download is scheduled too");
        snap.Waiting.Clear();
        Schedule.Tick(snap, day.AddHours(34.1), true, r, p, l);
        Check(Schedule.Count == 0, "schedule: gone from the list = no longer scheduled");
        Schedule.Clear();
    }

    static void RowTests()
    {
        string right, info;
        DownloadList.Describe(Http("a", "active", 100 * 1048576L, 25 * 1048576L, 5 * 1048576L, "D:/x.iso"), out right, out info);
        Eq("25%", right, "row: percent");
        Check(info.StartsWith("25.0 MB of 100.0 MB") && info.Contains("5.0 MB/s") && info.Contains("left") && info.Contains("4 connections"), "row: sizes, speed, time left, connections  [" + info + "]");
        var w = Http("w", "waiting", 0, 0, 0, ""); w.Position = 0;
        DownloadList.Describe(w, out right, out info);
        Check(right == "Waiting" && info == "Next in line", "row: next in line");
        w.Position = 2; DownloadList.Describe(w, out right, out info);
        Eq("3rd in line", info, "row: 3rd in line");
        DownloadList.Describe(Http("e", "error", 0, 0, 0, ""), out right, out info);
        Check(right == "Failed", "row: failed");
        var tor = Http("t1", "active", 2900L * 1048576, 0, 0, "D:/linuxmint.iso"); tor.IsTorrent = true; tor.Connections = 0;
        DownloadList.Describe(tor, out right, out info);
        Check(info.Contains("looking for peers"), "row: a torrent with no peers yet says it's looking for them  [" + info + "]");
        tor.Connections = 12; tor.Seeders = 9; tor.Speed = 3 * 1048576; tor.Done = 10 * 1048576;
        DownloadList.Describe(tor, out right, out info);
        Check(info.Contains("12 peers (9 seeders)"), "row: torrent peers and seeders  [" + info + "]");
        var meta = Http("m1", "active", 0, 0, 0, ""); meta.IsTorrent = true; meta.IsMetadata = true; meta.Connections = 0;
        DownloadList.Describe(meta, out right, out info);
        Check(info.StartsWith("Getting the torrent's details from peers") && info.Contains("looking for peers"), "row: magnet link still getting its details  [" + info + "]");

        var skipped = Http("sk", "error", 100, 0, 0, "D:/Downloads/a.iso"); skipped.ErrorCode = "13"; skipped.ErrorMessage = "File already exists";
        DownloadList.Describe(skipped, out right, out info);
        Check(right == "Skipped" && info == "Already in D:\\Downloads" && skipped.IsSkipped && !skipped.IsFailed, "row: a file that was already there is skipped, not failed  [" + info + "]");
        Check(DownloadList.Buttons(skipped)[0] == "folder", "row: a skipped file shows its folder");
        Eq("a.1.iso", ExistsDialog.Numbered("a.iso"), "existing file: the numbered name");
        Eq(500L, Util.ParseSpeedKB("500", false), "speed typed: 500 KB/s");
        Eq(2560L, Util.ParseSpeedKB("2.5", true), "speed typed: 2.5 MB/s");
        Eq(2560L, Util.ParseSpeedKB(" 2,5 ", true), "speed typed: 2,5 MB/s (comma)");
        Check(Util.ParseSpeedKB("fast", true) < 0 && Util.ParseSpeedKB("0", false) < 0 && Util.ParseSpeedKB("-3", true) < 0, "speed typed: not a number above 0 is refused");
        Eq("1 hour", SettingsForm.MinutesName(60), "seeding time: 1 hour");
        Eq("1 week", SettingsForm.MinutesName(10080), "seeding time: 1 week");
        Eq("At ratio 1.0", SettingsForm.RatioName(1), "seeding ratio name");

        // finished stats, like rc's "average ..." line
        Eq("43 s", Util.Took(43.2), "took: seconds");
        Eq("2 min 05 s", Util.Took(125), "took: minutes");
        Eq("1 h 03 min", Util.Took(3790), "took: hours");
        Eq("under a second", Util.Took(0.3), "took: quick");
        long gb = (long)(2.11 * 1073741824);
        Eq("Downloaded 2.11 GB in 43 s at 50.2 MB/s average", Util.Stats(gb, gb, 43), "stats: like rc");
        Eq("Downloaded 500 KB in under a second", Util.Stats(512000, 512000, 0.2), "stats: too quick for an average");
        Eq("Downloaded the last 1.00 GB of 2.11 GB in 20 s at 51.2 MB/s average", Util.Stats(1073741824L, gb, 20), "stats: carried on from an earlier part");
        var done = Http("st1", "complete", gb, gb, 0, "D:/Downloads/mint.iso");
        DownloadList.Describe(done, out right, out info);
        Check(right == "Done" && info.StartsWith("2.11 GB") && info.Contains("in D:\\Downloads"), "row: finished without stats shows the size  [" + info + "]");
        Core.SetStatsForTest("st1", gb, gb, 43);
        DownloadList.Describe(done, out right, out info);
        Check(info.StartsWith("Downloaded 2.11 GB in 43 s at 50.2 MB/s average") && info.EndsWith("in D:\\Downloads"), "row: finished row shows its stats  [" + info + "]");
        Eq("Downloaded mint.iso to D:\\Downloads - 2.11 GB in 43 s at 50.2 MB/s average", Core.FinishedLine(done, " to D:\\Downloads"), "log: finished line has the stats");
        Eq("Downloaded x.iso (100.0 MB) to D:\\", Core.FinishedLine(Http("nost", "complete", 100 * 1048576L, 100 * 1048576L, 0, "D:/x.iso"), " to D:\\"), "log: finished line without stats");
        Eq("11th", DownloadList.Ordinal(11), "ordinal: 11th");
        Eq("22nd", DownloadList.Ordinal(22), "ordinal: 22nd");
        Check(DownloadList.Buttons(Http("a", "active", 1, 0, 0, ""))[0] == "pause" && DownloadList.Buttons(Http("p", "paused", 1, 0, 0, ""))[0] == "resume", "row: pause / resume button");
        Check(DownloadList.Buttons(Http("c", "complete", 1, 1, 0, "D:/c"))[1] == "forget" && DownloadList.Buttons(Http("a", "waiting", 1, 0, 0, ""))[1] == "cancel", "row: x forgets finished, cancels unfinished");
        Check(DownloadList.Buttons(Http("e", "error", 1, 0, 0, ""))[0] == "retry", "row: failed with a link can be retried");
    }
}

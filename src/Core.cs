// dl.exe - the running dl: owns aria2c, reads its state twice a second, turns changes into log lines, and runs
// what the windows ask for (add, pause, cancel, reorder...) one after another on a background thread.
// C# 5 only (built with the csc.exe that ships with Windows).
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;

namespace Dl
{
    public static class Core
    {
        public static Aria2Daemon Daemon;
        public static volatile string StartError;          // aria2 couldn't be started - the window says why
        public static volatile bool Missing;               // ... because there's no aria2c.exe (dl offers to get one)
        public static volatile bool Ready;
        static readonly Stopwatch readyFor = new Stopwatch();   // how long aria2 has been answering (a scheduled download missing from its list is gone)
        static volatile Snapshot last = new Snapshot();
        public static Snapshot Last { get { return last; } }

        static readonly BlockingCollection<Action> work = new BlockingCollection<Action>();
        static Thread poller, worker;
        static readonly AutoResetEvent pollNow = new AutoResetEvent(false);
        static volatile int quickPolls;

        /// <summary>There's something new to show (a reading, a log line). Raised on background threads.</summary>
        public static event Action Updated;
        static void RaiseUpdated() { var u = Updated; if (u != null) try { u(); } catch { } }

        /// <summary>Reads aria2's state now and once more a moment later, instead of at the next half second.</summary>
        static void PollSoon() { quickPolls = 2; pollNow.Set(); }

        static volatile bool stopping;
        static readonly object logGate = new object();
        static readonly List<LogEntry> events = new List<LogEntry>();
        static int eventsDropped;

        // what was added in this run, by aria2's id (to retry a magnet or torrent that failed)
        static readonly ConcurrentDictionary<string, LinkItem> sources = new ConcurrentDictionary<string, LinkItem>();
        static readonly ConcurrentDictionary<string, AddOptions> addedWith = new ConcurrentDictionary<string, AddOptions>();

        // the batch: everything added since the list last had nothing left to do (overall progress, speed graph)
        static readonly HashSet<string> batch = new HashSet<string>();
        static readonly Stopwatch clock = Stopwatch.StartNew();
        static double idleSince = -1;
        public static int BatchNumber { get; private set; }

        // how long each download took and how much came in, for the "Downloaded 2.11 GB in 43 s at 49.0 MB/s average" lines.
        // aria2 doesn't keep times, so dl counts the time a download spends downloading (paused time doesn't count).
        public class Timing
        {
            public double Active, AddedAt = -1, Seconds;
            public long StartDone = -1, Fetched, Total;
            public bool Finished, Started;   // Started: data has come in (the clock runs from then on)
        }
        static readonly ConcurrentDictionary<string, Timing> timing = new ConcurrentDictionary<string, Timing>();
        static double lastMeasure = -1, batchActive;
        static bool batchStarted;

        /// <summary>The stats of a finished download, or false while it isn't finished or dl didn't see it download.</summary>
        public static bool StatsFor(string gid, out long fetched, out long total, out double secs)
        {
            Timing t; fetched = total = 0; secs = 0;
            if (gid == null || !timing.TryGetValue(gid, out t) || !t.Finished) return false;
            fetched = t.Fetched; total = t.Total; secs = t.Seconds;
            return true;
        }

        /// <summary>The row's and the log's finished line for a download, or "" when there are no stats for it.</summary>
        public static string StatsLine(Download d)
        {
            long fetched, total; double secs;
            return d != null && StatsFor(d.Gid, out fetched, out total, out secs) ? Util.Stats(fetched, total, secs) : "";
        }

        /// <summary>For tests: put stats on a download as if dl had watched it.</summary>
        public static void SetStatsForTest(string gid, long fetched, long total, double secs)
        {
            timing[gid] = new Timing { Finished = true, Fetched = fetched, Total = total, Seconds = secs, StartDone = total - fetched };
        }

        /// <summary>Counts downloading time for every download in a reading, and notes the stats of the ones that just finished.</summary>
        static void Measure(Snapshot s)
        {
            double t = clock.Elapsed.TotalSeconds;
            double dt = lastMeasure < 0 ? 0 : Math.Min(t - lastMeasure, 5);
            lastMeasure = t;
            // the queue's clock starts when data first comes in (not while torrents look for peers), then runs while anything downloads
            lock (batch)
            {
                if (!batchStarted && s.Speed > 0) batchStarted = true;
                else if (batchStarted && s.Running > 0) batchActive += dt;
            }
            foreach (var d in s.All)
            {
                if (d.IsMetadata) continue;
                var tm = timing.GetOrAdd(d.Gid, g => new Timing());
                if (tm.Finished) continue;
                if (tm.StartDone == -2 && tm.AddedAt >= 0) tm.StartDone = 0;
                if (tm.StartDone == -1)
                {
                    // added in this run: it started from nothing, and the time before this first reading counts too
                    if (tm.AddedAt >= 0) tm.StartDone = 0;
                    else tm.StartDone = d.IsComplete || d.IsSeeding ? -2 : d.Done;
                }
                // a download's clock starts when its speed first goes above 0 (a torrent finding peers, a slow server
                // answering, waiting in the queue don't count), then runs while it downloads; paused time never counts
                if (!tm.Started)
                {
                    if (d.Speed > 0 || (tm.StartDone >= 0 && d.Done > tm.StartDone)) tm.Started = true;
                }
                else if (d.IsActive && !d.IsSeeding) tm.Active += dt;
                if ((d.IsComplete || d.IsSeeding) && tm.StartDone != -2)
                {
                    tm.Finished = true;
                    if (tm.Started) tm.Active += dt;   // it downloaded during the last interval too
                    tm.Total = d.Total > 0 ? d.Total : d.Done;
                    tm.Fetched = Math.Max(0, tm.Total - Math.Max(0, tm.StartDone));
                    // finished between two readings without being seen downloading: the time since it was added
                    tm.Seconds = tm.Active > 0 ? tm.Active : tm.AddedAt >= 0 ? t - tm.AddedAt : 0;
                    // whatever finishes belongs to the batch, also a quick one that never showed as downloading
                    lock (batch)
                    {
                        if (idleSince >= 0 && t - idleSince > 10) { NewBatch(); idleSince = t; }
                        batch.Add(d.Gid);
                    }
                }
            }
        }

        /// <summary>The batch's stats once it has finished: files downloaded, bytes that came in, and downloading time.</summary>
        public static bool BatchStats(Snapshot s, out int files, out long fetched, out double secs)
        {
            files = 0; fetched = 0;
            lock (batch)
            {
                secs = batchActive;
                foreach (var d in s.All)
                {
                    if (!batch.Contains(d.Gid) || d.IsMetadata) continue;
                    Timing tm;
                    if (!timing.TryGetValue(d.Gid, out tm) || !tm.Finished) continue;
                    files++; fetched += tm.Fetched;
                    if (secs <= 0) secs = tm.Seconds;
                }
            }
            return files > 0;
        }

        // ------------------------------------------------------------------ start and stop
        /// <summary>Starts aria2 (in the background, so the window can show at once) and the reading loop.</summary>
        public static void Start()
        {
            Schedule.Load();
            worker = new Thread(WorkLoop) { IsBackground = true, Name = "dl actions" };
            worker.Start();
            poller = new Thread(PollLoop) { IsBackground = true, Name = "dl aria2 status" };
            poller.Start();
            Post(StartDaemon);
        }

        static void StartDaemon()
        {
            try
            {
                var d = new Aria2Daemon();
                var o = DaemonOptions.FromSettings();
                d.Start(o);
                if (o.NoIPv6) Log.Write("info", "aria2 uses IPv4 only (" + (Network.IPv6Failed ? "IPv6 failed in this run" : Settings.Get("IPv6", "auto") == "off" ? "Settings" : "no IPv6 route on this PC") + ")");
                Daemon = d;
                StartError = null; Missing = false;
                Ready = true;
                readyFor.Restart();
                Log.Write("info", "aria2 " + d.Version + " started: " + d.UsedExe);
            }
            catch (Aria2MissingException ex)
            {
                Missing = true;
                StartError = ex.Message;
                Event(LogKind.Warn, "dl needs aria2: " + ex.Message);
            }
            catch (Exception ex)
            {
                StartError = ex.Message;
                Event(LogKind.Err, "aria2 couldn't be started: " + ex.Message);
            }
        }

        /// <summary>Stops aria2 (its queue is saved) and starts it again - after aria2 was set up, or its path or extra
        /// options changed. Running downloads pause for a moment and continue.</summary>
        public static void RestartDaemon()
        {
            Post(() =>
            {
                Ready = false;
                var old = Daemon;
                Daemon = null;
                if (old != null) old.Stop();
                StartError = null; Missing = false;
                StartDaemon();
                if (Ready) Event(LogKind.Info, "aria2 " + Daemon.Version + " running: " + Daemon.UsedExe);
            });
        }

        /// <summary>Saves the queue and stops aria2. Unfinished downloads continue the next time dl starts.</summary>
        public static void Stop()
        {
            if (stopping) return;
            stopping = true;
            var d = Daemon;
            Ready = false;
            if (d != null) d.Stop();
            Native.KeepAwake(false);
            Log.Write("info", "dl stopped");
        }

        public static Rpc Rpc { get { var d = Daemon; return d != null ? d.Rpc : null; } }

        /// <summary>Runs an action on the background thread, after the ones before it. Errors become log lines.</summary>
        public static void Post(Action a) { if (!work.IsAddingCompleted) work.Add(a); }

        static void WorkLoop()
        {
            foreach (var a in work.GetConsumingEnumerable())
            {
                try { a(); }
                catch (Exception ex) { Event(LogKind.Err, ex.Message); }
                PollSoon();             // show what it did right away
                RaiseUpdated();
            }
        }

        // ------------------------------------------------------------------ the log the window shows
        public static void Event(LogKind kind, string text)
        {
            lock (logGate)
            {
                events.Add(new LogEntry(kind, text));
                if (events.Count > 2000) { events.RemoveAt(0); eventsDropped++; }
            }
            Log.Write(kind == LogKind.Err ? "err" : kind == LogKind.Warn ? "warn" : kind == LogKind.Ok ? "ok" : "info", text);
        }

        /// <summary>The log lines from number <paramref name="from"/> on (numbers keep counting when old lines drop off).</summary>
        public static List<LogEntry> EventsFrom(ref int from)
        {
            lock (logGate)
            {
                int start = Math.Max(0, from - eventsDropped);
                var list = start < events.Count ? events.GetRange(start, events.Count - start) : new List<LogEntry>();
                from = eventsDropped + events.Count;
                return list;
            }
        }

        // ------------------------------------------------------------------ reading aria2's state
        static void PollLoop()
        {
            // empty at first: a download that's already finished at the first reading still gets its log line
            var before = new Dictionary<string, Download>();
            int failures = 0;
            while (!stopping)
            {
                pollNow.WaitOne(quickPolls > 0 ? 100 : 500);
                if (quickPolls > 0) quickPolls--;
                var rpc = Rpc;
                if (rpc == null || !Ready) continue;
                Snapshot s;
                try { s = rpc.Snapshot(); failures = 0; }
                catch (Exception ex)
                {
                    if (stopping) break;
                    if (++failures == 6)
                    {
                        bool dead = Daemon != null && !Daemon.Running;
                        Event(LogKind.Err, dead ? "aria2 stopped unexpectedly. Close dl and start it again - unfinished downloads continue from where they were."
                                                : "aria2 isn't answering: " + ex.Message);
                        last = new Snapshot { Ok = false, Error = dead ? "aria2 stopped" : ex.Message };
                    }
                    continue;
                }
                var now = s.All.ToDictionary(d => d.Gid);
                Measure(s);
                Changes(before, now);
                Schedule.Tick(s, DateTime.Now, readyFor.Elapsed.TotalSeconds > 30,
                    g => Post(() => { var r = WaitReady(); if (r != null) try { r.Unpause(g); } catch { } }),
                    g => Post(() => { var r = WaitReady(); if (r != null) try { r.Pause(g); } catch { } }),
                    t => Event(LogKind.Info, t));
                before = now;
                TrackBatch(s);
                StartProbes(s);
                last = s;
                RaiseUpdated();
                // also while scheduled downloads wait for their time: a sleeping PC wouldn't start them
                Native.KeepAwake((s.Running > 0 || Schedule.Waiting(s) > 0) && Settings.GetBool("KeepAwake", true));
            }
        }

        /// <summary>Log lines for what changed since the last reading: finished, failed, stopped seeding.</summary>
        static void Changes(Dictionary<string, Download> before, Dictionary<string, Download> now)
        {
            foreach (var d in now.Values)
            {
                Download old;
                // a new one that is already finished or failed (a quick download between two readings) is reported too
                if (before.TryGetValue(d.Gid, out old) && old.Status == d.Status && old.IsSeeding == d.IsSeeding) continue;
                if (old == null) old = new Download();
                if (d.IsComplete && !d.IsMetadata)
                    Event(LogKind.Ok, FinishedLine(d, " to " + d.Dir.Replace('/', '\\')));
                else if (d.IsComplete && d.IsMetadata)
                    Event(LogKind.Info, "Got the torrent's details for " + d.Name + " - its files download next");
                else if (d.IsSeeding && !old.IsSeeding)
                    Event(LogKind.Ok, FinishedLine(d, " - now seeding (sharing it with others)"));
                else if (d.IsSkipped) Existing(d);
                else if (d.IsError)
                {
                    Event(LogKind.Err, d.Name + ": " + Download.FailureLine(d.ErrorCode, d.ErrorMessage));
                    // aria2 tried an IPv6 address this PC can't reach: switch aria2 to IPv4 and try again, once per run
                    var daemon = Daemon;
                    if (Download.Unreachable(d.ErrorMessage) && daemon != null && !daemon.NoIPv6 && Settings.Get("IPv6", "auto") == "auto" && !Network.IPv6Failed)
                    {
                        Network.IPv6Failed = true;
                        Event(LogKind.Info, "This PC can't reach the server over IPv6 - dl switched aria2 to IPv4 and tries " + d.Name + " again");
                        RestartDaemon();
                        Retry(d);
                    }
                }
            }
        }

        /// <summary>"Downloaded name to dir - 2.11 GB in 43 s at 49.0 MB/s average", or with just the size when there are no stats.</summary>
        public static string FinishedLine(Download d, string where)
        {
            string stats = StatsLine(d);
            if (stats.Length > 0) return "Downloaded " + d.Name + where + " - " + stats.Substring("Downloaded ".Length);
            return "Downloaded " + d.Name + (d.Total > 0 ? " (" + Util.Size(d.Total) + ")" : "") + where;
        }

        static void TrackBatch(Snapshot s)
        {
            double t = clock.Elapsed.TotalSeconds;
            lock (batch)
            {
                // scheduled downloads waiting for the night don't keep the day's batch going
                bool busy = s.Unfinished - Schedule.Waiting(s) > 0;
                if (busy)
                {
                    // a new batch when work starts again more than 10 s after everything had finished
                    if (idleSince >= 0 && t - idleSince > 10) NewBatch();
                    idleSince = -1;
                    foreach (var d in s.All) if (d.Unfinished || d.IsSeeding) batch.Add(d.Gid);
                }
                else if (idleSince < 0) idleSince = t;
                // what's done (or failed) stays counted, even after Clear finished takes it off the list
                foreach (var d in s.All)
                    if (batch.Contains(d.Gid) && !d.IsMetadata && (d.IsComplete || d.IsSeeding || d.IsFailed || d.IsRemoved))
                    {
                        long size = SizeOf(d);
                        if (size > 0) ended[d.Gid] = new KeyValuePair<long, bool>(size, d.IsComplete || d.IsSeeding);
                    }
            }
        }

        static void NewBatch() { batch.Clear(); ended.Clear(); batchActive = 0; batchStarted = false; BatchNumber++; }

        // downloads of this batch that ended: size, and whether it was downloaded (false: failed or canceled, its part stays a gap)
        static readonly Dictionary<string, KeyValuePair<long, bool>> ended = new Dictionary<string, KeyValuePair<long, bool>>();

        /// <summary>For tests: count a reading into the batch as the reading loop does.</summary>
        public static void Track(Snapshot s) { TrackBatch(s); }

        /// <summary>For tests: start over with an empty batch.</summary>
        public static void NewBatchForTest() { lock (batch) { NewBatch(); idleSince = -1; } }

        /// <summary>Overall progress of this batch, the whole queue: what's downloading, what waits (with the size dl measured for it
        /// before it starts), what's paused, what finished (even after Clear finished). Failed and canceled downloads keep their
        /// part unfilled, like rc. Scheduled downloads waiting for their time and skipped ones (already there) don't count.
        /// unknown: how many have no size yet (a magnet before it has the torrent's details, a server that doesn't say).</summary>
        public static void Progress(Snapshot s, out long done, out long total, out int unknown)
        {
            done = total = 0; unknown = 0;
            lock (batch)
            {
                var seen = new HashSet<string>();
                foreach (var d in s.All)
                {
                    if (!batch.Contains(d.Gid) || (d.IsMetadata && d.FollowedBy.Count > 0)) continue;
                    seen.Add(d.Gid);
                    if (d.IsSkipped) continue;
                    if (d.IsPaused && Schedule.Has(d.Gid)) continue;
                    long size = SizeOf(d);
                    if (size <= 0) { if (!d.IsComplete && !d.IsFailed && !d.IsRemoved) unknown++; continue; }
                    total += size;
                    if (d.IsFailed || d.IsRemoved) continue;
                    done += d.IsComplete || d.IsSeeding ? size : Math.Min(d.Done, size);
                }
                foreach (var e in ended)
                {
                    if (seen.Contains(e.Key) || !batch.Contains(e.Key)) continue;
                    total += e.Value.Key;
                    if (e.Value.Value) done += e.Value.Key;
                }
            }
        }

        // ------------------------------------------------------------------ sizes of waiting downloads (aria2 only knows once it starts)
        static readonly ConcurrentDictionary<string, long> probed = new ConcurrentDictionary<string, long>();   // 0 = being measured, -1 = can't tell
        static int probing;

        /// <summary>A download's size: aria2's, or for one that hasn't started yet the size the server told dl. 0 = not known.</summary>
        public static long SizeOf(Download d)
        {
            if (d.Total > 0) return d.Total;
            long p;
            return probed.TryGetValue(d.Gid, out p) && p > 0 ? p : 0;
        }

        /// <summary>Waiting downloads still being measured (the time left waits for them).</summary>
        public static int Measuring(Snapshot s)
        {
            long p;
            return s.All.Count(d => (d.IsWaiting || d.IsPaused) && d.Total <= 0 && probed.TryGetValue(d.Gid, out p) && p == 0);
        }

        /// <summary>Asks the servers of waiting downloads how big their files are, a few at a time, once each.</summary>
        static void StartProbes(Snapshot s)
        {
            foreach (var d in s.All)
            {
                if (!(d.IsWaiting || d.IsPaused) || d.Total > 0 || d.IsTorrent || d.IsMetadata || d.Uris.Count == 0) continue;
                if (Volatile.Read(ref probing) >= 3) return;
                if (!probed.TryAdd(d.Gid, 0)) continue;
                string gid = d.Gid, url = d.Uris[0];
                AddOptions opt;
                var extra = addedWith.TryGetValue(gid, out opt) ? opt.Options : new List<KeyValuePair<string, string>>();
                Interlocked.Increment(ref probing);
                ThreadPool.QueueUserWorkItem(x =>
                {
                    try { long n = ProbeSize(url, extra); probed[gid] = n > 0 ? n : -1; }
                    catch { probed[gid] = -1; }
                    finally { Interlocked.Decrement(ref probing); }
                });
            }
        }

        /// <summary>The size of the file at a link, from the server (HTTP HEAD, or the first byte's range; FTP SIZE). -1 if it doesn't say.</summary>
        public static long ProbeSize(string url, IList<KeyValuePair<string, string>> options)
        {
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return -1;
            if (u.Scheme == "ftp")
            {
                var f = (FtpWebRequest)WebRequest.Create(u);
                f.Method = WebRequestMethods.Ftp.GetFileSize; f.Timeout = 15000; f.UsePassive = true;
                if (string.IsNullOrEmpty(u.UserInfo)) f.Credentials = new NetworkCredential("anonymous", "anonymous@");
                using (var r = (FtpWebResponse)f.GetResponse()) return r.ContentLength;
            }
            if (u.Scheme != "http" && u.Scheme != "https") return -1;
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
            foreach (var method in new[] { "HEAD", "GET" })
            {
                try
                {
                    var q = (HttpWebRequest)WebRequest.Create(u);
                    q.Method = method; q.Timeout = 15000; q.ReadWriteTimeout = 15000; q.AllowAutoRedirect = true;
                    q.UserAgent = "aria2/" + (Daemon != null && Daemon.Version.Length > 0 ? Daemon.Version : "1.37.0");
                    if (method == "GET") q.AddRange(0, 0);
                    foreach (var o in options ?? new List<KeyValuePair<string, string>>())
                    {
                        if (o.Key == "user-agent") q.UserAgent = o.Value;
                        else if (o.Key == "referer") q.Referer = o.Value;
                        else if (o.Key == "header") { int c = o.Value.IndexOf(':'); if (c > 0) try { q.Headers[o.Value.Substring(0, c).Trim()] = o.Value.Substring(c + 1).Trim(); } catch { } }
                    }
                    using (var r = (HttpWebResponse)q.GetResponse())
                    {
                        if (method == "GET")
                        {
                            // "bytes 0-0/12345"
                            string cr = r.Headers["Content-Range"] ?? "";
                            int slash = cr.LastIndexOf('/');
                            long n;
                            if (slash > 0 && long.TryParse(cr.Substring(slash + 1), out n)) return n;
                            return r.StatusCode == HttpStatusCode.OK && r.ContentLength > 1 ? r.ContentLength : -1;
                        }
                        if (r.ContentLength > 0) return r.ContentLength;
                    }
                }
                catch (WebException) { }
            }
            return -1;
        }

        // ------------------------------------------------------------------ what the windows ask for
        public class AddOptions
        {
            public string Dir = "", Out = "";
            public bool Paused, First, Scheduled;   // Scheduled: added paused, started by the schedule
            public int Connections;
            public List<KeyValuePair<string, string>> Options = new List<KeyValuePair<string, string>>();

            public static AddOptions From(Request r)
            {
                return new AddOptions { Dir = r.Dir, Out = r.Out, Paused = r.Paused, First = r.First, Connections = r.Connections, Options = r.Options };
            }

            public Dictionary<string, string> Aria2(bool forOne)
            {
                var o = new Dictionary<string, string>();
                o["dir"] = Dir.Length > 0 ? Dir : DaemonOptions.DownloadDir;
                if (forOne && Out.Length > 0) o["out"] = Out;
                // aria2 may have been started paused (Settings: don't resume at start) - new downloads start unless asked not to
                o["pause"] = Paused || Scheduled ? "true" : "false";
                if (Connections > 0) { o["split"] = Connections.ToString(); o["max-connection-per-server"] = Connections.ToString(); }
                foreach (var kv in Options) o[kv.Key] = kv.Value;
                return o;
            }
        }

        /// <summary>Adds the links and files to aria2's queue. Returns at once; log lines say what happened.</summary>
        public static void Add(IList<LinkItem> items, AddOptions opt)
        {
            if (items == null || items.Count == 0) return;
            var list = items.ToList();
            Post(() =>
            {
                var rpc = WaitReady();
                if (rpc == null) { Event(LogKind.Err, "Not added - aria2 isn't running: " + StartError); return; }
                string dir = opt.Dir.Length > 0 ? opt.Dir : DaemonOptions.DownloadDir;
                try { Directory.CreateDirectory(dir); } catch { }
                // the front of the queue keeps the order they were given in
                int pos = opt.First ? 0 : -1, added = 0;
                foreach (var item in list)
                {
                    try
                    {
                        var o = opt.Aria2(list.Count == 1);
                        string gid;
                        if (item.Kind == LinkKind.Torrent) gid = rpc.AddTorrent(File.ReadAllBytes(item.Value), o, pos);
                        else if (item.Kind == LinkKind.Metalink) gid = string.Join(",", rpc.AddMetalink(File.ReadAllBytes(item.Value), o, pos));
                        else gid = rpc.AddUri(new[] { item.Value }, o, pos);
                        double at = clock.Elapsed.TotalSeconds;
                        foreach (var g in gid.Split(',')) { sources[g] = item; addedWith[g] = opt; timing.GetOrAdd(g, x => new Timing()).AddedAt = at; }
                        if (opt.Scheduled) Schedule.Add(gid.Split(','));
                        if (pos >= 0) pos++;
                        added++;
                        Event(LogKind.Info, (opt.Scheduled ? "Scheduled (" + Schedule.Describe() + "): " : opt.Paused ? "Added paused: " : "Added: ") + item.Name + (item.Kind == LinkKind.Uri && !item.IsMagnet ? "  (" + item.Where + ")" : ""));
                    }
                    catch (Exception ex) { Event(LogKind.Err, "Couldn't add " + item.Name + ": " + ex.Message); }
                }
                if (added > 1) Event(LogKind.Head, Fmt.Count(added, "download", "downloads") + " added" + (opt.First ? " at the front of the queue" : "") + " - saving to " + dir);
            });
        }

        /// <summary>The RPC client once aria2 is up (waits up to 20 s while it starts); null if it couldn't start.</summary>
        static Rpc WaitReady()
        {
            for (int i = 0; i < 200 && !Ready && StartError == null; i++) Thread.Sleep(100);
            return Ready ? Rpc : null;
        }

        public static void Pause(Download d) { Post(() => { var r = WaitReady(); if (r != null) r.Pause(d.Gid); Event(LogKind.Info, "Paused " + d.Name); }); }
        public static void Resume(Download d) { Post(() => { var r = WaitReady(); if (r != null) r.Unpause(d.Gid); Event(LogKind.Info, "Resumed " + d.Name); }); }

        public static void PauseAll()
        {
            Post(() =>
            {
                var r = WaitReady(); if (r == null) return;
                r.PauseAll();
                // forcePauseAll leaves the waiting ones alone - pause them too, so nothing starts by itself
                foreach (var d in Last.Waiting.Where(x => x.IsWaiting)) try { r.Pause(d.Gid); } catch { }
                Event(LogKind.Info, "Paused all downloads");
            });
        }

        public static void ResumeAll() { Post(() => { var r = WaitReady(); if (r != null) r.UnpauseAll(); Event(LogKind.Info, "Resumed all downloads"); }); }

        /// <summary>Moves a waiting download in the queue: "top", "up", "down" or "bottom".</summary>
        public static void Move(Download d, string where)
        {
            Post(() =>
            {
                var r = WaitReady(); if (r == null) return;
                switch (where)
                {
                    case "top": r.ChangePosition(d.Gid, 0, "POS_SET"); break;
                    case "up": r.ChangePosition(d.Gid, -1, "POS_CUR"); break;
                    case "down": r.ChangePosition(d.Gid, 1, "POS_CUR"); break;
                    default: r.ChangePosition(d.Gid, 0, "POS_END"); break;
                }
            });
        }

        /// <summary>Stops a download that isn't finished and deletes what it had downloaded so far (only files aria2 was still
        /// working on - the ones with a .aria2 control file next to them).</summary>
        public static void Cancel(Download d)
        {
            Post(() =>
            {
                var r = WaitReady(); if (r == null) return;
                try { r.Remove(d.Gid); } catch (Aria2Exception) { }
                // wait until aria2 has really let go of the files
                for (int i = 0; i < 250; i++)
                {
                    Download now = null;
                    try { now = r.Status(d.Gid); } catch { break; }
                    if (now == null || now.IsRemoved || now.IsComplete || now.IsError) { if (now != null) d = now; break; }
                    Thread.Sleep(20);
                }
                try { r.RemoveResult(d.Gid); } catch { }
                int deleted = DeletePartial(d);
                Event(LogKind.Info, "Cancelled " + d.Name + (deleted > 0 ? " - deleted the part that was downloaded" : ""));
            });
        }

        /// <summary>Deletes the unfinished files of a download; a finished file (no .aria2 file beside it) is never deleted.</summary>
        public static int DeletePartial(Download d)
        {
            int n = 0;
            var files = new List<string>(d.Paths);
            string target = d.Target;
            string control = target.Length > 0 ? target + ".aria2" : "";
            bool unfinished = control.Length > 0 && File.Exists(control);
            if (!unfinished) return 0;
            foreach (var f in files) { try { if (File.Exists(f)) { File.Delete(f); n++; } } catch { } }
            try { File.Delete(control); } catch { }
            // a torrent's own folder, if it's now empty
            if (d.IsTorrent && d.Paths.Count > 1 && Directory.Exists(target))
                try { foreach (var sub in Directory.GetDirectories(target, "*", SearchOption.AllDirectories).OrderByDescending(x => x.Length)) if (!Directory.EnumerateFileSystemEntries(sub).Any()) Directory.Delete(sub); if (!Directory.EnumerateFileSystemEntries(target).Any()) Directory.Delete(target); } catch { }
            return n;
        }

        /// <summary>Takes a finished, failed or cancelled download off the list. Its file stays.</summary>
        public static void Forget(Download d)
        {
            Post(() =>
            {
                var r = WaitReady(); if (r == null) return;
                if (d.IsSeeding) { try { r.Remove(d.Gid); } catch { } Thread.Sleep(300); Event(LogKind.Info, "Stopped seeding " + d.Name + " - the files stay"); }
                try { r.RemoveResult(d.Gid); } catch { }
                if (d.IsFailed) DeletePartial(d);   // never for a skipped one: the file there isn't ours
            });
        }

        public static void ClearFinished()
        {
            Post(() =>
            {
                var r = WaitReady(); if (r == null) return;
                r.PurgeResults();
            });
        }

        /// <summary>Downloads a failed one again: the same link into the same folder under the same name.
        /// aria2 continues from what's already there when the server allows it.</summary>
        public static void Retry(Download d) { Retry(d, null); }

        static void Retry(Download d, string option, string value = null)
        {
            LinkItem src;
            if (!sources.TryGetValue(d.Gid, out src)) src = d.Uris.Count > 0 ? new LinkItem(LinkKind.Uri, d.Uris[0]) : null;
            if (src == null) { Event(LogKind.Warn, "dl doesn't know where " + d.Name + " came from, so it can't try again. Add the link again."); return; }
            AddOptions was;
            var opt = addedWith.TryGetValue(d.Gid, out was) ? new AddOptions { Connections = was.Connections, Options = new List<KeyValuePair<string, string>>(was.Options) } : new AddOptions();
            if (option != null) opt.Options.Add(new KeyValuePair<string, string>(option, value));
            opt.Dir = d.Dir.Replace('/', '\\');
            if (!d.IsTorrent && d.Paths.Count == 1) opt.Out = Util.Leaf(d.Paths[0]);
            Post(() => { var r = WaitReady(); if (r != null) try { r.RemoveResult(d.Gid); } catch { } });
            Add(new[] { src }, opt);
        }

        // ------------------------------------------------------------------ a file with the same name is already there
        static readonly ConcurrentQueue<Download> asks = new ConcurrentQueue<Download>();
        static readonly ConcurrentDictionary<string, bool> asking = new ConcurrentDictionary<string, bool>();
        static volatile string existingForAll;   // "Do the same for the others" until dl closes

        /// <summary>aria2 didn't download it because the file is already there (Settings: skip or ask): skip it, or ask.</summary>
        static void Existing(Download d)
        {
            string mode = existingForAll ?? Settings.Get("Existing", "rename");
            string dir = d.Dir.Replace('/', '\\');
            if (mode == "ask")
            {
                if (!asking.TryAdd(d.Gid, true)) return;
                asks.Enqueue(d);
                Event(LogKind.Info, d.Name + " is already in " + dir + " - dl asks what to do");
            }
            else if (mode == "replace" || mode == "rename") Resolve(d, mode, false);
            else Event(LogKind.Info, "Skipped " + d.Name + ": it's already in " + dir);
        }

        /// <summary>The next file to ask about (the windows ask one at a time), or null.</summary>
        public static Download NextAsk() { Download d; return asks.TryDequeue(out d) ? d : null; }
        public static int AsksWaiting { get { return asks.Count; } }
        public static bool IsAsking(string gid) { return gid != null && asking.ContainsKey(gid); }

        /// <summary>The answer for a file that's already there: replace it, keep both (the new one gets a number), or skip.</summary>
        public static void Resolve(Download d, string choice, bool forAll)
        {
            bool was;
            asking.TryRemove(d.Gid, out was);
            if (forAll) existingForAll = choice;
            string dir = d.Dir.Replace('/', '\\');
            if (choice == "replace") { Event(LogKind.Info, "Downloading " + d.Name + " again, over the file in " + dir); Retry(d, "allow-overwrite", "true"); }
            else if (choice == "rename") { Event(LogKind.Info, "Downloading " + d.Name + " again under a numbered name, keeping the file in " + dir); Retry(d, "auto-file-renaming", "true"); }
            else Event(LogKind.Info, "Skipped " + d.Name + ": it's already in " + dir);
            if (forAll) { Download next; while (asks.TryDequeue(out next)) Resolve(next, choice, false); }
        }

        /// <summary>Settings were saved: aria2 takes the new values for the queue, speed limit and new downloads at once.</summary>
        public static void ApplySettings()
        {
            Post(() =>
            {
                var r = WaitReady(); if (r == null) return;
                r.ChangeGlobalOption(DaemonOptions.FromSettings().Global());
                Event(LogKind.Info, "Settings applied");
            });
        }

        public static void SetLimit(long kb)
        {
            Settings.Set("LimitKB", kb.ToString());
            Post(() =>
            {
                var r = WaitReady(); if (r == null) return;
                r.ChangeGlobalOption(new Dictionary<string, string> { { "max-overall-download-limit", kb > 0 ? kb + "K" : "0" } });
                Event(LogKind.Info, kb > 0 ? "Speed limit: " + Util.Size(kb * 1024.0) + "/s" : "No speed limit");
            });
        }

        /// <summary>For tests: the existing-file choice for the rest of this run.</summary>
        public static void ResetExistingForAll() { existingForAll = null; }
    }
}

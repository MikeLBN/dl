// dl.exe - the running dl: owns aria2c, reads its state twice a second, turns changes into log lines, and runs
// what the windows ask for (add, pause, cancel, reorder...) one after another on a background thread.
// C# 5 only (built with the csc.exe that ships with Windows).
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace Dl
{
    public static class Core
    {
        public static Aria2Daemon Daemon;
        public static volatile string StartError;          // aria2 couldn't be started - the window says why
        public static volatile bool Missing;               // ... because there's no aria2c.exe (dl offers to get one)
        public static volatile bool Ready;
        static volatile Snapshot last = new Snapshot();
        public static Snapshot Last { get { return last; } }

        static readonly BlockingCollection<Action> work = new BlockingCollection<Action>();
        static Thread poller, worker;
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

        // ------------------------------------------------------------------ start and stop
        /// <summary>Starts aria2 (in the background, so the window can show at once) and the reading loop.</summary>
        public static void Start()
        {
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
                Thread.Sleep(500);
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
                Changes(before, now);
                before = now;
                TrackBatch(s);
                last = s;
                Native.KeepAwake(s.Running > 0 && Settings.GetBool("KeepAwake", true));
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
                    Event(LogKind.Ok, "Downloaded " + d.Name + (d.Total > 0 ? " (" + Util.Size(d.Total) + ")" : "") + " to " + d.Dir.Replace('/', '\\'));
                else if (d.IsComplete && d.IsMetadata)
                    Event(LogKind.Info, "Got the torrent's details for " + d.Name + " - its files download next");
                else if (d.IsSeeding && !old.IsSeeding)
                    Event(LogKind.Ok, "Downloaded " + d.Name + (d.Total > 0 ? " (" + Util.Size(d.Total) + ")" : "") + " - now seeding (sharing it with others)");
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

        static void TrackBatch(Snapshot s)
        {
            double t = clock.Elapsed.TotalSeconds;
            lock (batch)
            {
                bool busy = s.Unfinished > 0;
                if (busy)
                {
                    // a new batch when work starts again more than 10 s after everything had finished
                    if (idleSince >= 0 && t - idleSince > 10) { batch.Clear(); BatchNumber++; }
                    idleSince = -1;
                    foreach (var d in s.All) if (d.Unfinished || d.IsSeeding) batch.Add(d.Gid);
                }
                else if (idleSince < 0) idleSince = t;
            }
        }

        /// <summary>For tests: count a reading into the batch as the reading loop does.</summary>
        public static void Track(Snapshot s) { TrackBatch(s); }

        /// <summary>Overall progress of this batch: bytes done and bytes in all, and how many have no size yet.</summary>
        public static void Progress(Snapshot s, out long done, out long total, out int unknown)
        {
            done = total = 0; unknown = 0;
            lock (batch)
            {
                foreach (var d in s.All)
                {
                    if (!batch.Contains(d.Gid) || (d.IsMetadata && d.FollowedBy.Count > 0)) continue;
                    if (d.IsError || d.IsRemoved) continue;
                    if (d.Total <= 0) { if (!d.IsComplete) unknown++; continue; }
                    total += d.Total; done += Math.Min(d.Done, d.Total);
                }
            }
        }

        // ------------------------------------------------------------------ what the windows ask for
        public class AddOptions
        {
            public string Dir = "", Out = "";
            public bool Paused, First;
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
                o["pause"] = Paused ? "true" : "false";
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
                        foreach (var g in gid.Split(',')) { sources[g] = item; addedWith[g] = opt; }
                        if (pos >= 0) pos++;
                        added++;
                        Event(LogKind.Info, (opt.Paused ? "Added paused: " : "Added: ") + item.Name + (item.Kind == LinkKind.Uri && !item.IsMagnet ? "  (" + item.Where + ")" : ""));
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
                for (int i = 0; i < 50; i++)
                {
                    Download now = null;
                    try { now = r.Status(d.Gid); } catch { break; }
                    if (now == null || now.IsRemoved || now.IsComplete || now.IsError) { if (now != null) d = now; break; }
                    Thread.Sleep(100);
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
                if (d.IsError) DeletePartial(d);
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
        public static void Retry(Download d)
        {
            LinkItem src;
            if (!sources.TryGetValue(d.Gid, out src)) src = d.Uris.Count > 0 ? new LinkItem(LinkKind.Uri, d.Uris[0]) : null;
            if (src == null) { Event(LogKind.Warn, "dl doesn't know where " + d.Name + " came from, so it can't try again. Add the link again."); return; }
            AddOptions was;
            var opt = addedWith.TryGetValue(d.Gid, out was) ? new AddOptions { Connections = was.Connections, Options = was.Options } : new AddOptions();
            opt.Dir = d.Dir.Replace('/', '\\');
            if (!d.IsTorrent && d.Paths.Count == 1) opt.Out = Util.Leaf(d.Paths[0]);
            Post(() => { var r = WaitReady(); if (r != null) try { r.RemoveResult(d.Gid); } catch { } });
            Add(new[] { src }, opt);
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
    }
}

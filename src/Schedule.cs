// dl.exe - scheduled downloads: added paused, started at a set time (at night), and optionally paused again in the
// morning; what isn't finished carries on the next night. dl keeps running in the background until then.
// C# 5 only (built with the csc.exe that ships with Windows).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Dl
{
    public static class Schedule
    {
        static readonly object gate = new object();
        static readonly HashSet<string> gids = new HashSet<string>();
        static string start = "01:00", stop = "07:00";    // stop "" = don't pause, let them finish
        static bool? lastIn;
        static DateTime quietUntil = DateTime.MinValue;
        static string file;

        public static string Start { get { lock (gate) return start; } }
        public static string Stop { get { lock (gate) return stop; } }
        static string FilePath { get { return Path.Combine(AppPaths.Data, "schedule.txt"); } }

        /// <summary>Every half hour of the day: 00:00, 00:30 … 23:30.</summary>
        public static string[] Times()
        {
            var t = new List<string>();
            for (int m = 0; m < 24 * 60; m += 30) t.Add(Hhmm(m));
            return t.ToArray();
        }

        public static string Hhmm(int minutes) { minutes = ((minutes % 1440) + 1440) % 1440; return (minutes / 60).ToString("00") + ":" + (minutes % 60).ToString("00"); }

        /// <summary>"01:30" as minutes after midnight; -1 when it isn't a time.</summary>
        public static int Minutes(string hhmm)
        {
            DateTime t;
            if (!DateTime.TryParseExact((hhmm ?? "").Trim(), new[] { "H:mm", "HH:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) return -1;
            return t.Hour * 60 + t.Minute;
        }

        /// <summary>Whether downloads may run now: from start until stop (across midnight too). With no stop, for 12 hours from start.</summary>
        public static bool InWindow(DateTime now, string startAt, string stopAt)
        {
            int s = Minutes(startAt); if (s < 0) return false;
            int e = Minutes(stopAt); if (e < 0) e = (s + 720) % 1440;
            int m = now.Hour * 60 + now.Minute;
            if (s == e) return true;
            return s < e ? m >= s && m < e : m >= s || m < e;
        }

        /// <summary>When the window opens next (today or tomorrow).</summary>
        public static DateTime NextStart(DateTime now, string startAt)
        {
            int s = Math.Max(0, Minutes(startAt));
            var t = now.Date.AddMinutes(s);
            return t > now ? t : t.AddDays(1);
        }

        /// <summary>"01:00 to 07:00", or "from 01:00 until done".</summary>
        public static string Describe(string startAt, string stopAt)
        {
            return Minutes(stopAt) < 0 ? "from " + startAt + " until done" : startAt + " to " + stopAt;
        }
        public static string Describe() { return Describe(Start, Stop); }

        public static void Load()
        {
            lock (gate)
            {
                file = FilePath;
                gids.Clear();
                start = Settings.Get("Schedule.Start", "01:00");
                stop = Settings.Get("Schedule.Stop", "07:00");
                lastIn = null;
                try
                {
                    if (!File.Exists(file)) return;
                    foreach (var line in File.ReadAllLines(file))
                    {
                        string l = line.Trim();
                        if (l.Length == 0) continue;
                        if (l.StartsWith("start=")) start = l.Substring(6);
                        else if (l.StartsWith("stop=")) stop = l.Substring(5);
                        else gids.Add(l);
                    }
                }
                catch (Exception ex) { Log.Write("warn", "schedule: " + ex.Message); }
            }
        }

        static void Save()
        {
            try
            {
                string f = file ?? FilePath;
                if (gids.Count == 0) { if (File.Exists(f)) File.Delete(f); return; }
                var lines = new List<string> { "start=" + start, "stop=" + stop };
                lines.AddRange(gids);
                File.WriteAllLines(f, lines);
            }
            catch (Exception ex) { Log.Write("warn", "schedule: " + ex.Message); }
        }

        /// <summary>The times for scheduled downloads (all of them share one window); remembered for next time too.</summary>
        public static void SetWindow(string startAt, string stopAt)
        {
            lock (gate)
            {
                start = Minutes(startAt) >= 0 ? startAt : "01:00";
                stop = Minutes(stopAt) >= 0 ? stopAt : "";
                lastIn = null;     // the next reading starts or pauses them as the new times say
                Settings.Set("Schedule.Start", start);
                Settings.Set("Schedule.Stop", stop);
                Save();
            }
        }

        public static void Add(IEnumerable<string> newGids)
        {
            lock (gate)
            {
                foreach (var g in newGids) gids.Add(g);
                lastIn = null;     // scheduled while the window is already open: they start at once
                Save();
            }
        }

        public static void Remove(string gid) { lock (gate) { if (gids.Remove(gid)) Save(); } }
        public static bool Has(string gid) { lock (gate) return gid != null && gids.Contains(gid); }
        public static int Count { get { lock (gate) return gids.Count; } }

        /// <summary>Scheduled downloads that wait (paused) for their time.</summary>
        public static int Waiting(Snapshot s) { return s.All.Count(d => d.IsPaused && Has(d.Gid)); }

        /// <summary>For tests: forget everything (and the file).</summary>
        public static void Clear() { lock (gate) { gids.Clear(); lastIn = null; Save(); } }

        /// <summary>Called with every reading of aria2: opens the window (resume), closes it (pause), keeps the list tidy.
        /// settled: aria2 has been running long enough that a scheduled download missing from the list is really gone.</summary>
        public static void Tick(Snapshot s, DateTime now, bool settled, Action<string> resume, Action<string> pause, Action<string> log)
        {
            List<string> toResume = null, toPause = null;
            string say = null;
            lock (gate)
            {
                if (gids.Count == 0) { lastIn = null; return; }
                bool changed = false;
                var byGid = s.All.ToDictionary(d => d.Gid);
                // a magnet's or a .torrent link's real download follows the scheduled one: it's scheduled too
                foreach (var d in s.All)
                    if (!gids.Contains(d.Gid) && ((d.Following.Length > 0 && gids.Contains(d.Following)) || (d.BelongsTo.Length > 0 && gids.Contains(d.BelongsTo)))) { gids.Add(d.Gid); changed = true; }
                // finished, failed, cancelled or seeding: done with the schedule
                foreach (var g in gids.ToList())
                {
                    Download d;
                    if (byGid.TryGetValue(g, out d)) { if (d.IsComplete || d.IsError || d.IsRemoved || d.IsSeeding) { gids.Remove(g); changed = true; } }
                    else if (settled) { gids.Remove(g); changed = true; }
                }
                var mine = s.All.Where(d => gids.Contains(d.Gid)).ToList();
                bool inWin = InWindow(now, start, stop);
                if (lastIn != inWin)
                {
                    if (inWin)
                    {
                        toResume = mine.Where(d => d.IsPaused).Select(d => d.Gid).ToList();
                        if (toResume.Count > 0) say = "It's " + Hhmm(now.Hour * 60 + now.Minute) + ": starting " + Fmt.Count(toResume.Count, "scheduled download", "scheduled downloads") + (Minutes(stop) >= 0 ? " (they pause at " + stop + " if they aren't finished)" : "");
                    }
                    else if (Minutes(stop) >= 0)
                    {
                        toPause = mine.Where(d => (d.IsActive && !d.IsSeeding) || d.IsWaiting).Select(d => d.Gid).ToList();
                        if (toPause.Count > 0) say = "It's " + stop + ": paused " + Fmt.Count(toPause.Count, "scheduled download", "scheduled downloads") + " - they carry on at " + start;
                    }
                    lastIn = inWin;
                    quietUntil = now.AddSeconds(15);
                }
                else if (!inWin && now > quietUntil)
                {
                    // started by hand (Resume, Resume all) outside its time: it's no longer scheduled
                    foreach (var d in mine) if ((d.IsActive && !d.IsSeeding) || d.IsWaiting) { gids.Remove(d.Gid); changed = true; }
                }
                if (changed) Save();
            }
            if (say != null && log != null) log(say);
            if (toResume != null) foreach (var g in toResume) resume(g);
            if (toPause != null) foreach (var g in toPause) pause(g);
        }
    }
}

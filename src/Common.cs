// dl.exe - data folder, settings, log and formatting helpers.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Dl
{
    /// <summary>Where dl keeps its settings, logs, shelf and aria2's saved queue.</summary>
    public class DataPlace
    {
        public string Data, SettingsFile;
        public bool Portable;
    }

    public static class AppPaths
    {
        /// <summary>Portable mode: this file next to dl.exe holds the settings, and dl-data next to it the rest.</summary>
        public const string PortableIni = "dl.ini", PortableData = "dl-data";
        static DataPlace place;

        /// <summary>DL_DATA (the tests) wins; else portable when dl.ini is next to dl.exe; else %LOCALAPPDATA%\dl.</summary>
        public static DataPlace Resolve(string exeDir, string env, string localAppData)
        {
            if (!string.IsNullOrEmpty(env)) return new DataPlace { Data = env, SettingsFile = Path.Combine(env, "settings.ini") };
            if (!string.IsNullOrEmpty(exeDir) && File.Exists(Path.Combine(exeDir, PortableIni)))
                return new DataPlace { Portable = true, Data = Path.Combine(exeDir, PortableData), SettingsFile = Path.Combine(exeDir, PortableIni) };
            string d = Path.Combine(localAppData, "dl");
            return new DataPlace { Data = d, SettingsFile = Path.Combine(d, "settings.ini") };
        }

        /// <summary>Decided once per start: switching portable mode on or off takes effect when dl starts again.</summary>
        static DataPlace Current
        {
            get
            {
                if (place == null) place = Resolve(ExeDir, Environment.GetEnvironmentVariable("DL_DATA"), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
                return place;
            }
        }

        public static bool Portable { get { return Current.Portable; } }
        public static string SettingsFile { get { try { Directory.CreateDirectory(Path.GetDirectoryName(Current.SettingsFile)); } catch { } return Current.SettingsFile; } }

        public static string Data
        {
            get
            {
                string d = Current.Data;
                try { Directory.CreateDirectory(d); } catch { }
                return d;
            }
        }
        public static string DefaultData { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "dl"); } }
        public static string ExeDir { get { return Path.GetDirectoryName(typeof(AppPaths).Assembly.Location); } }

        /// <summary>null if dl can write into the folder, else why not.</summary>
        public static string CanWrite(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                string t = Path.Combine(dir, ".dl-write-test-" + Guid.NewGuid().ToString("N").Substring(0, 6));
                File.WriteAllText(t, "x");
                File.Delete(t);
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }
    }

    /// <summary>Portable mode on and off: the settings, the shelf and aria2's saved queue move between dl's own folder
    /// (dl.ini and dl-data next to dl.exe) and %LOCALAPPDATA%\dl.</summary>
    public static class PortableMode
    {
        static readonly string[] Carried = { "shelf.txt", "session.txt" };

        /// <summary>Makes the dl in <paramref name="exeDir"/> portable. With <paramref name="fromData"/> its settings and queue come along.</summary>
        public static void Enable(string exeDir, string fromData)
        {
            string ini = Path.Combine(exeDir, AppPaths.PortableIni), data = Path.Combine(exeDir, AppPaths.PortableData);
            Directory.CreateDirectory(data);
            if (!File.Exists(ini))
            {
                string s = fromData != null ? Path.Combine(fromData, "settings.ini") : null;
                if (s != null && File.Exists(s)) File.Copy(s, ini);
                else File.WriteAllText(ini, "", new UTF8Encoding(false));
            }
            if (fromData != null)
                foreach (var f in Carried)
                {
                    string src = Path.Combine(fromData, f), dst = Path.Combine(data, f);
                    if (File.Exists(src)) File.Copy(src, dst, true);
                }
        }

        /// <summary>Ends portable mode: settings and queue go to <paramref name="toData"/>; dl.ini and dl-data are removed.</summary>
        public static void Disable(string exeDir, string toData)
        {
            string ini = Path.Combine(exeDir, AppPaths.PortableIni), data = Path.Combine(exeDir, AppPaths.PortableData);
            Directory.CreateDirectory(toData);
            if (File.Exists(ini)) File.Copy(ini, Path.Combine(toData, "settings.ini"), true);
            foreach (var f in Carried)
            {
                string src = Path.Combine(data, f);
                if (File.Exists(src)) File.Copy(src, Path.Combine(toData, f), true);
            }
            File.Delete(ini);
            try { if (Directory.Exists(data)) Directory.Delete(data, true); } catch { }
        }
    }

    /// <summary>Tiny key=value settings file (%LOCALAPPDATA%\dl\settings.ini, or dl.ini next to dl.exe when portable).</summary>
    public static class Settings
    {
        static readonly object Gate = new object();
        static string FilePath { get { return AppPaths.SettingsFile; } }

        static Dictionary<string, string> Load()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(FilePath))
                    foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                    {
                        int eq = line.IndexOf('=');
                        if (eq > 0) d[line.Substring(0, eq).Trim()] = line.Substring(eq + 1);
                    }
            }
            catch { }
            return d;
        }

        public static string Get(string key, string def)
        {
            lock (Gate) { string v; return Load().TryGetValue(key, out v) ? v : def; }
        }

        public static bool GetBool(string key, bool def) { return Get(key, def ? "1" : "0") == "1"; }

        public static int GetInt(string key, int def) { int v; return int.TryParse(Get(key, def.ToString()), out v) ? v : def; }
        public static double GetDouble(string key, double def)
        {
            double v;
            return double.TryParse(Get(key, "").Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : def;
        }

        public static void Set(string key, string value)
        {
            lock (Gate)
            {
                var d = Load();
                d[key] = value ?? "";
                var sb = new StringBuilder();
                foreach (var kv in d) sb.Append(kv.Key).Append('=').Append(kv.Value.Replace("\r", "").Replace("\n", "")).Append("\r\n");
                try { File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false)); } catch { }
            }
        }

        public static void SetBool(string key, bool value) { Set(key, value ? "1" : "0"); }
    }

    public static class Log
    {
        static readonly object Gate = new object();
        public static string Today { get { return Path.Combine(AppPaths.Data, "logs", DateTime.Now.ToString("yyyy-MM-dd") + ".log"); } }

        public static void Write(string kind, string text)
        {
            lock (Gate)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Today));
                    File.AppendAllText(Today, string.Format("{0:yyyy-MM-dd HH:mm:ss} [{1,-4}] {2}\r\n", DateTime.Now, kind.ToUpperInvariant(), text), Encoding.UTF8);
                }
                catch { }
            }
        }

        public static void Header(string text)
        {
            lock (Gate)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Today));
                    File.AppendAllText(Today, string.Format("\r\n==== {0:yyyy-MM-dd HH:mm:ss}  {1}\r\n", DateTime.Now, text), Encoding.UTF8);
                }
                catch { }
            }
        }
    }

    public static class Util
    {
        public const string Dot = "   ·   ";

        /// <summary>Last part of a path - text only, never validated (file names from servers can hold odd characters).</summary>
        public static string Leaf(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            string t = path.TrimEnd('\\', '/');
            int i = Math.Max(t.LastIndexOf('\\'), t.LastIndexOf('/'));
            return i >= 0 ? t.Substring(i + 1) : t;
        }

        public static string Parent(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            string t = path.TrimEnd('\\', '/');
            int i = Math.Max(t.LastIndexOf('\\'), t.LastIndexOf('/'));
            return i > 0 ? t.Substring(0, i) : "";
        }

        public static string Size(double b)
        {
            if (b >= 1099511627776.0) return (b / 1099511627776.0).ToString("N2") + " TB";
            if (b >= 1073741824.0) return (b / 1073741824.0).ToString("N2") + " GB";
            if (b >= 1048576.0) return (b / 1048576.0).ToString("N1") + " MB";
            if (b >= 1024.0) return (b / 1024.0).ToString("N0") + " KB";
            return b.ToString("N0") + " B";
        }

        public static string Clock(double sec)
        {
            if (sec < 0 || double.IsNaN(sec) || double.IsInfinity(sec)) return "--:--:--";
            var ts = TimeSpan.FromSeconds(Math.Round(sec));
            return string.Format("{0:00}:{1:00}:{2:00}", Math.Floor(ts.TotalHours), ts.Minutes, ts.Seconds);
        }

        /// <summary>How long something took, for the stats lines: "43 s", "2 min 05 s", "1 h 03 min".</summary>
        public static string Took(double sec)
        {
            if (sec < 0 || double.IsNaN(sec) || double.IsInfinity(sec)) return "";
            long s = (long)Math.Round(sec);
            if (sec < 1) return "under a second";
            if (s < 60) return s + " s";
            if (s < 3600) return string.Format("{0} min {1:00} s", s / 60, s % 60);
            return string.Format("{0} h {1:00} min", s / 3600, (s % 3600) / 60);
        }

        /// <summary>The finished line, like rc's: "Downloaded 2.11 GB in 43 s at 49.0 MB/s average".
        /// fetched is what came in this time (less than total when it carried on from an earlier part).</summary>
        public static string Stats(long fetched, long total, double secs)
        {
            if (secs < 0 || fetched < 0) return "";
            string what = total > 0 && fetched > 0 && fetched < total - total / 100
                ? "the last " + Size(fetched) + " of " + Size(total)
                : Size(total > 0 ? total : fetched);
            string line = "Downloaded " + what + " in " + Took(secs);
            if (secs >= 0.5 && fetched > 0) line += " at " + Size(fetched / secs) + "/s average";
            return line;
        }

        /// <summary>A speed the user typed, in KB/s: "500" with KB/s, "2.5" or "2,5" with MB/s. -1 when it isn't a number above 0.</summary>
        public static long ParseSpeedKB(string text, bool megabytes)
        {
            double v;
            string t = (text ?? "").Trim().Replace(',', '.');
            if (!double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) || v <= 0 || double.IsInfinity(v)) return -1;
            double kb = megabytes ? v * 1024 : v;
            if (kb < 1 || kb > 100L * 1024 * 1024) return -1;
            return (long)Math.Round(kb);
        }

        /// <summary>"2.5 MB/s" for a limit in KB/s.</summary>
        public static string Speed(long kb) { return Size(kb * 1024.0) + "/s"; }

        public static string Eta(double sec)
        {
            if (sec < 0 || double.IsNaN(sec) || double.IsInfinity(sec)) return "";
            long s = (long)Math.Round(sec);
            if (s < 5) return "almost done";
            if (s < 60) return s + " s left";
            if (s < 3600) return string.Format("{0} min {1:00} s left", s / 60, s % 60);
            return string.Format("{0} h {1:00} min left", s / 3600, (s % 3600) / 60);
        }
    }

    public static class Fmt
    {
        /// <summary>"3 files", "1 file".</summary>
        public static string Count(int n, string one, string many) { return n + " " + (n == 1 ? one : many); }
    }

    /// <summary>Bytes per second over the last few seconds.</summary>
    public class RateMeter
    {
        readonly Queue<KeyValuePair<double, double>> samples = new Queue<KeyValuePair<double, double>>();
        readonly double window;
        public RateMeter(double windowSeconds) { window = windowSeconds; }
        public void Reset() { samples.Clear(); }

        public double Add(double now, double value)
        {
            samples.Enqueue(new KeyValuePair<double, double>(now, value));
            while (samples.Count > 2 && now - samples.Peek().Key > window) samples.Dequeue();
            var first = samples.Peek();
            double dt = now - first.Key;
            return dt > 0.5 ? Math.Max(0, (value - first.Value) / dt) : 0;
        }
    }

    public enum LogKind { Ok, Warn, Err, Info, Head }

    public class LogEntry
    {
        public LogKind Kind;
        public string Text;
        public LogEntry(LogKind kind, string text) { Kind = kind; Text = text; }
    }
}

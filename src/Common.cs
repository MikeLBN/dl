// dl.exe - data folder, settings, log and formatting helpers.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Dl
{
    public static class AppPaths
    {
        public static string Data
        {
            get
            {
                // DL_DATA lets the tests use a folder of their own
                string d = Environment.GetEnvironmentVariable("DL_DATA");
                if (string.IsNullOrEmpty(d)) d = DefaultData;
                try { Directory.CreateDirectory(d); } catch { }
                return d;
            }
        }
        public static string DefaultData { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "dl"); } }
        public static string ExeDir { get { return Path.GetDirectoryName(typeof(AppPaths).Assembly.Location); } }
    }

    /// <summary>Tiny key=value settings file (%LOCALAPPDATA%\dl\settings.ini).</summary>
    public static class Settings
    {
        static readonly object Gate = new object();
        static string FilePath { get { return Path.Combine(AppPaths.Data, "settings.ini"); } }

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

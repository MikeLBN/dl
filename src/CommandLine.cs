// dl.exe - the command line, a request (what one start of dl.exe asks for), and the inbox that passes a
// request on to the dl.exe that's already running (it owns aria2 and the windows).
// C# 5 only (built with the csc.exe that ships with Windows).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Dl
{
    /// <summary>What one start of dl.exe asks for. Command: open | add | shelf | show | settings | quit | pause-all | resume-all.</summary>
    public class Request
    {
        public string Command = "open";
        public List<LinkItem> Links = new List<LinkItem>();
        public string Dir = "";               // "" = the downloads folder from Settings
        public bool Pick;                     // choose the folder in the folder picker first
        public bool Paused;                   // add them paused
        public bool First;                    // put them at the front of the queue
        public string Out = "";               // file name (one link only)
        public int Connections;               // 0 = Settings
        public List<KeyValuePair<string, string>> Options = new List<KeyValuePair<string, string>>();   // aria2 options for these downloads

        public string Serialize()
        {
            var sb = new StringBuilder();
            sb.Append("command=").Append(Command).Append('\n');
            sb.Append("dir=").Append(Dir).Append('\n');
            sb.Append("paused=").Append(Paused ? "1" : "0").Append('\n');
            sb.Append("first=").Append(First ? "1" : "0").Append('\n');
            sb.Append("out=").Append(Out).Append('\n');
            sb.Append("connections=").Append(Connections).Append('\n');
            foreach (var o in Options) sb.Append("opt=").Append(o.Key).Append('=').Append(o.Value).Append('\n');
            foreach (var l in Links) sb.Append("link=").Append(l.Serialize()).Append('\n');
            return sb.ToString();
        }

        public static Request Deserialize(string text)
        {
            var r = new Request();
            foreach (var raw in (text ?? "").Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq), v = line.Substring(eq + 1);
                switch (k)
                {
                    case "command": r.Command = v; break;
                    case "dir": r.Dir = v; break;
                    case "paused": r.Paused = v == "1"; break;
                    case "first": r.First = v == "1"; break;
                    case "out": r.Out = v; break;
                    case "connections": int.TryParse(v, out r.Connections); break;
                    case "opt":
                        int e2 = v.IndexOf('=');
                        if (e2 > 0) r.Options.Add(new KeyValuePair<string, string>(v.Substring(0, e2), v.Substring(e2 + 1)));
                        break;
                    case "link": var l = LinkItem.Deserialize(v); if (l != null) r.Links.Add(l); break;
                }
            }
            return r;
        }
    }

    public class ParsedArgs
    {
        public Request Request = new Request();
        public string Command = "";           // dl.exe itself: help | setup | update | uninstall (else: Request)
        public string Error;
        public bool NoArgs, Wait;
        public readonly List<string> TempFiles = new List<string>();
    }

    public static class CommandLine
    {
        public const string Usage =
            "dl <links...>                     download them into your downloads folder\n" +
            "                                  (http, https, ftp, sftp and magnet links, .torrent and .metalink files)\n" +
            "dl -dir <folder> <links...>       download into that folder (? or -pick: choose it)\n" +
            "dl -out <name> <link>             save one download under that file name\n" +
            "dl -paused <links...>             add them to the queue paused\n" +
            "dl -first <links...>              put them at the front of the queue\n" +
            "dl -connections <1-16> <links...> connections per download\n" +
            "dl -opt <aria2 option>=<value>    any aria2 option for these downloads (can be repeated)\n" +
            "dl @<list.txt>                    the links in a text file\n" +
            "dl -shelf [links...]              open the shelf (with these links on it)\n" +
            "dl -show                          open the downloads window\n" +
            "dl -pause-all | -resume-all       pause or resume every download\n" +
            "dl -settings | -setup | -update | -uninstall | -help | -quit\n";

        static readonly string[] OwnCommands = { "help", "setup", "update", "uninstall" };

        public static List<string> Tokenize(string commandLine)
        {
            var tokens = new List<string>();
            if (commandLine == null) return tokens;
            var cur = new StringBuilder();
            bool inQuotes = false, have = false;
            foreach (char ch in commandLine)
            {
                if (ch == '"') { inQuotes = !inQuotes; have = true; continue; }
                if (!inQuotes && (ch == ' ' || ch == '\t'))
                {
                    if (have) { tokens.Add(cur.ToString()); cur.Clear(); have = false; }
                    continue;
                }
                cur.Append(ch); have = true;
            }
            if (have) tokens.Add(cur.ToString());
            return tokens;
        }

        /// <summary>Arguments of this process (program path removed).</summary>
        public static List<string> CurrentArgs()
        {
            var all = Tokenize(Environment.CommandLine);
            if (all.Count > 0) all.RemoveAt(0);
            return all;
        }

        /// <summary>"//server/share/" -> "\\server\share", "%USERPROFILE%\x" expanded, "C:" -> "C:\".</summary>
        public static string NormalizePath(string p)
        {
            if (p == null) return "";
            p = Environment.ExpandEnvironmentVariables(p.Trim().Trim('"')).Replace('/', '\\');
            if (p.Length == 2 && p[1] == ':') return p + "\\";
            if (p.Length == 3 && p[1] == ':' && p[2] == '\\') return p;
            while (p.Length > 3 && p.EndsWith("\\")) p = p.Substring(0, p.Length - 1);
            return p;
        }

        static bool IsPickToken(string t) { return t == "?" || t.Equals("-pick", StringComparison.OrdinalIgnoreCase); }

        public static ParsedArgs Parse(IList<string> args)
        {
            var p = new ParsedArgs();
            var r = p.Request;
            p.NoArgs = args.Count(a => a.Length > 0) == 0;
            string command = null;
            for (int i = 0; i < args.Count; i++)
            {
                string a = args[i];
                if (a.Length == 0) continue;
                string low = a.ToLowerInvariant();
                if (low.StartsWith("/") && !low.StartsWith("//") && low.Length > 1 && low.IndexOf('\\') < 0 && low.IndexOf(':') < 0) low = "-" + low.Substring(1);
                if (low.StartsWith("--") && !Links.IsLink(a)) low = low.Substring(1);
                Func<string> next = () =>
                {
                    if (i + 1 >= args.Count) { p.Error = a + " needs a value after it."; return null; }
                    return args[++i];
                };
                switch (low)
                {
                    case "-h": case "-?": case "-help": command = "help"; continue;
                    case "-setup": command = "setup"; continue;
                    case "-update": command = "update"; continue;
                    case "-uninstall": command = "uninstall"; continue;
                    case "-show": case "-settings": case "-shelf": case "-quit": case "-pause-all": case "-resume-all":
                        command = low.Substring(1); continue;
                    case "-wait": p.Wait = true; continue;
                    case "-paused": case "-pause": r.Paused = true; continue;
                    case "-first": case "-top": r.First = true; continue;
                    case "-pick": r.Pick = true; continue;
                    case "-dir": case "-d":
                    {
                        string v = next(); if (v == null) return p;
                        if (IsPickToken(v)) r.Pick = true; else r.Dir = NormalizePath(v);
                        continue;
                    }
                    case "-out": case "-o":
                    {
                        string v = next(); if (v == null) return p;
                        v = v.Trim().Trim('"');
                        if (v.Length == 0 || v.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || v.IndexOfAny("\\/:*?\"<>|".ToCharArray()) >= 0) { p.Error = "-out needs a plain file name (no folder, no \\ / : * ? \" < > |): " + v; return p; }
                        r.Out = v;
                        continue;
                    }
                    case "-connections": case "-c":
                    {
                        string v = next(); if (v == null) return p;
                        int n;
                        if (!int.TryParse(v, out n) || n < 1 || n > 16) { p.Error = "-connections must be a number from 1 to 16: " + v; return p; }
                        r.Connections = n;
                        continue;
                    }
                    case "-opt":
                    {
                        string v = next(); if (v == null) return p;
                        v = v.Trim();
                        if (v.StartsWith("--")) v = v.Substring(2);
                        int eq = v.IndexOf('=');
                        if (eq <= 0) { p.Error = "-opt needs an aria2 option and its value, like  -opt max-download-limit=2M  (got: " + v + ")"; return p; }
                        r.Options.Add(new KeyValuePair<string, string>(v.Substring(0, eq).Trim(), v.Substring(eq + 1)));
                        continue;
                    }
                }
                if (low.StartsWith("-") && !Links.IsLink(a)) { p.Error = "Unknown option: " + a; return p; }

                if (a.StartsWith("@"))
                {
                    string file = a.Substring(1).Trim('"');
                    try
                    {
                        string text = ReadList(file);
                        int before = r.Links.Count;
                        foreach (var line in text.Replace("\r", "").Split('\n'))
                        {
                            string t = line.Trim();
                            if (t.Length == 0 || t.StartsWith("#")) continue;
                            var item = Links.Classify(t);
                            if (item != null) { if (!r.Links.Contains(item)) r.Links.Add(item); }
                            else foreach (var u in Links.FindLinks(t)) { var li = new LinkItem(LinkKind.Uri, u); if (!r.Links.Contains(li)) r.Links.Add(li); }
                        }
                        if (r.Links.Count == before) { p.Error = "No links were found in " + file; return p; }
                        if (Path.GetFileName(file).StartsWith("dl-list-", StringComparison.OrdinalIgnoreCase)) p.TempFiles.Add(file);
                    }
                    catch (Exception ex) { p.Error = "Could not read the list " + file + ": " + ex.Message; return p; }
                    continue;
                }

                var link = Links.Classify(a);
                if (link == null)
                {
                    p.Error = File.Exists(a) ? "dl downloads links and .torrent / .metalink files. This is another kind of file: " + a
                                             : "This isn't a link (http, https, ftp, sftp, magnet) or a .torrent / .metalink file: " + a;
                    return p;
                }
                if (!r.Links.Contains(link)) r.Links.Add(link);
            }

            if (command != null && OwnCommands.Contains(command)) { p.Command = command; return p; }
            if (command != null) r.Command = command;
            else r.Command = r.Links.Count > 0 ? "add" : "open";
            if (r.Command == "add" && r.Out.Length > 0 && r.Links.Count > 1) { p.Error = "-out names one download; there are " + r.Links.Count + " links."; return p; }
            if ((r.Command == "add") && r.Links.Count == 0) r.Command = "open";
            return p;
        }

        static string ReadList(string file)
        {
            byte[] b = File.ReadAllBytes(file);
            if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
            if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return Encoding.UTF8.GetString(b, 3, b.Length - 3);
            return Encoding.UTF8.GetString(b);
        }
    }

    /// <summary>Requests from other dl.exe starts, as files in %LOCALAPPDATA%\dl\inbox, picked up by the running dl.exe.</summary>
    public static class Inbox
    {
        /// <summary>One running dl per data folder: a portable copy runs next to the installed one without mixing them up.</summary>
        public static string MutexName { get { return @"Local\dl-" + Hash(AppPaths.Data.TrimEnd('\\').ToLowerInvariant()); } }

        /// <summary>Set after a request is written, so the running dl reads it at once.</summary>
        public static string WakeName { get { return MutexName + "-wake"; } }

        public static string Hash(string s)
        {
            uint h = 2166136261;
            foreach (char c in s) { h ^= c; h *= 16777619; }
            return h.ToString("x8");
        }
        public static string Folder { get { string d = Path.Combine(AppPaths.Data, "inbox"); try { Directory.CreateDirectory(d); } catch { } return d; } }

        /// <summary>Writes the request and returns its file (deleted by the running dl.exe once it has read it).</summary>
        public static string Post(Request r)
        {
            string tmp = Path.Combine(Folder, DateTime.UtcNow.Ticks.ToString("D20") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6));
            File.WriteAllText(tmp + ".tmp", r.Serialize(), new UTF8Encoding(false));
            File.Move(tmp + ".tmp", tmp + ".req");      // complete files only: the reader never sees half a request
            try
            {
                System.Threading.EventWaitHandle h;
                if (System.Threading.EventWaitHandle.TryOpenExisting(WakeName, out h)) using (h) h.Set();
            }
            catch { }                                   // it looks a few times a second anyway
            return tmp + ".req";
        }

        /// <summary>Waiting requests, oldest first; each is read and deleted.</summary>
        public static List<Request> Take()
        {
            var list = new List<Request>();
            string[] files;
            try { files = Directory.GetFiles(Folder, "*.req"); } catch { return list; }
            Array.Sort(files, StringComparer.Ordinal);
            foreach (var f in files)
            {
                try
                {
                    string text = File.ReadAllText(f, Encoding.UTF8);
                    File.Delete(f);
                    list.Add(Request.Deserialize(text));
                }
                catch { }
            }
            return list;
        }
    }
}

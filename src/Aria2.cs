// dl.exe - aria2 underneath: starts aria2c.exe hidden (JSON-RPC on 127.0.0.1 only, with a random secret, saving its
// queue in a session file) and talks to it. Also the download model the windows show.
// C# 5 only (built with the csc.exe that ships with Windows).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Dl
{
    public class Aria2Exception : Exception
    {
        public readonly int Code;
        public Aria2Exception(int code, string message) : base(message) { Code = code; }
    }

    /// <summary>JSON-RPC client for one aria2c.</summary>
    public class Rpc
    {
        public readonly string Url, Secret;
        public int TimeoutMs = 5000;
        public static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 64 };

        public Rpc(int port, string secret) { Url = "http://127.0.0.1:" + port + "/jsonrpc"; Secret = secret; }

        object Post(string method, object parameters)
        {
            string body = Json.Serialize(new Dictionary<string, object> { { "jsonrpc", "2.0" }, { "id", "dl" }, { "method", method }, { "params", parameters } });
            var req = (HttpWebRequest)WebRequest.Create(Url);
            req.Method = "POST";
            req.ContentType = "application/json";
            req.Proxy = null;                       // localhost: never through a proxy
            req.Timeout = TimeoutMs;
            req.ReadWriteTimeout = TimeoutMs;
            // both only cost time on this PC's own network: waiting for a "100 Continue", and holding back small packets
            req.ServicePoint.Expect100Continue = false;
            req.ServicePoint.UseNagleAlgorithm = false;
            byte[] data = Encoding.UTF8.GetBytes(body);
            req.ContentLength = data.Length;
            using (var s = req.GetRequestStream()) s.Write(data, 0, data.Length);
            string text;
            try
            {
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var rd = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) text = rd.ReadToEnd();
            }
            catch (WebException ex)
            {
                // aria2 answers errors with HTTP 400 and a JSON error object
                if (ex.Response == null) throw;
                using (var rd = new StreamReader(ex.Response.GetResponseStream(), Encoding.UTF8)) text = rd.ReadToEnd();
            }
            var d = Json.DeserializeObject(text) as Dictionary<string, object>;
            if (d == null) throw new Aria2Exception(-1, "aria2 sent an answer dl doesn't understand.");
            object err;
            if (d.TryGetValue("error", out err))
            {
                var e = err as Dictionary<string, object>;
                throw new Aria2Exception(e != null && e.ContainsKey("code") ? Convert.ToInt32(e["code"]) : -1, e != null && e.ContainsKey("message") ? Convert.ToString(e["message"]) : "aria2 error");
            }
            object result;
            return d.TryGetValue("result", out result) ? result : null;
        }

        public object Call(string method, params object[] args)
        {
            var list = new List<object> { "token:" + Secret };
            list.AddRange(args);
            return Post(method, list);
        }

        /// <summary>Several calls in one request (system.multicall). Each result is the value, or an Aria2Exception.</summary>
        public object[] Multi(params object[][] calls)
        {
            var list = new List<object>();
            foreach (var c in calls)
            {
                var ps = new List<object> { "token:" + Secret };
                ps.AddRange(c.Skip(1));
                list.Add(new Dictionary<string, object> { { "methodName", c[0] }, { "params", ps } });
            }
            var res = Post("system.multicall", new object[] { list }) as object[];
            var outp = new object[calls.Length];
            for (int i = 0; i < calls.Length; i++)
            {
                object r = res != null && i < res.Length ? res[i] : null;
                var arr = r as object[];
                var fault = r as Dictionary<string, object>;
                if (arr != null && arr.Length > 0) outp[i] = arr[0];
                else if (fault != null) outp[i] = new Aria2Exception(fault.ContainsKey("code") ? Convert.ToInt32(fault["code"]) : -1, Convert.ToString(fault.ContainsKey("message") ? fault["message"] : "aria2 error"));
                else outp[i] = null;
            }
            return outp;
        }

        // ------------------------------------------------------------------ the calls dl uses
        public string AddUri(IList<string> uris, Dictionary<string, string> options, int position)
        {
            return position >= 0 ? (string)Call("aria2.addUri", uris.ToArray(), options, position) : (string)Call("aria2.addUri", uris.ToArray(), options);
        }
        public string AddTorrent(byte[] torrent, Dictionary<string, string> options, int position)
        {
            string b64 = Convert.ToBase64String(torrent);
            return position >= 0 ? (string)Call("aria2.addTorrent", b64, new string[0], options, position) : (string)Call("aria2.addTorrent", b64, new string[0], options);
        }
        public List<string> AddMetalink(byte[] metalink, Dictionary<string, string> options, int position)
        {
            string b64 = Convert.ToBase64String(metalink);
            var r = position >= 0 ? Call("aria2.addMetalink", b64, options, position) : Call("aria2.addMetalink", b64, options);
            var arr = r as object[];
            return arr == null ? new List<string>() : arr.Select(x => Convert.ToString(x)).ToList();
        }
        public void Pause(string gid) { Call("aria2.forcePause", gid); }
        public void Unpause(string gid) { Call("aria2.unpause", gid); }
        public void PauseAll() { Call("aria2.forcePauseAll"); }
        public void UnpauseAll() { Call("aria2.unpauseAll"); }
        public void Remove(string gid) { Call("aria2.forceRemove", gid); }
        public void RemoveResult(string gid) { Call("aria2.removeDownloadResult", gid); }
        public void PurgeResults() { Call("aria2.purgeDownloadResult"); }
        public int ChangePosition(string gid, int pos, string how) { return Convert.ToInt32(Call("aria2.changePosition", gid, pos, how)); }
        public void ChangeGlobalOption(Dictionary<string, string> options) { Call("aria2.changeGlobalOption", options); }
        public void SaveSession() { Call("aria2.saveSession"); }
        public void Shutdown() { Call("aria2.shutdown"); }
        public void ForceShutdown() { Call("aria2.forceShutdown"); }
        public string Version()
        {
            var d = Call("aria2.getVersion") as Dictionary<string, object>;
            return d != null && d.ContainsKey("version") ? Convert.ToString(d["version"]) : "";
        }
        public Download Status(string gid) { return Download.From(Call("aria2.tellStatus", gid, Download.Keys) as Dictionary<string, object>); }

        /// <summary>Everything in one request: running, waiting (and paused), finished, and the totals.</summary>
        public Snapshot Snapshot()
        {
            var r = Multi(
                new object[] { "aria2.tellActive", Download.Keys },
                new object[] { "aria2.tellWaiting", 0, 1000, Download.Keys },
                new object[] { "aria2.tellStopped", 0, 1000, Download.Keys },
                new object[] { "aria2.getGlobalStat" });
            foreach (var x in r) if (x is Aria2Exception) throw (Aria2Exception)x;
            var s = new Snapshot { Ok = true };
            s.Active = List(r[0]);
            s.Waiting = List(r[1]);
            for (int i = 0; i < s.Waiting.Count; i++) s.Waiting[i].Position = i;
            s.Stopped = List(r[2]);
            var g = r[3] as Dictionary<string, object>;
            if (g != null) { s.Speed = Download.Long(g, "downloadSpeed"); s.UpSpeed = Download.Long(g, "uploadSpeed"); }
            return s;
        }

        static List<Download> List(object o)
        {
            var arr = o as object[];
            var list = new List<Download>();
            if (arr != null) foreach (var x in arr) { var d = Download.From(x as Dictionary<string, object>); if (d != null) list.Add(d); }
            return list;
        }
    }

    /// <summary>One download as aria2 reports it.</summary>
    public class Download
    {
        public static readonly string[] Keys = { "gid", "status", "totalLength", "completedLength", "uploadLength", "downloadSpeed", "uploadSpeed", "connections",
                                                 "numSeeders", "seeder", "errorCode", "errorMessage", "followedBy", "following", "belongsTo", "dir", "files", "bittorrent", "infoHash" };

        public string Gid = "", Status = "", Dir = "", ErrorCode = "", ErrorMessage = "", InfoHash = "", Following = "", BelongsTo = "", TorrentName = "";
        public long Total, Done, Uploaded, Speed, UpSpeed;
        public int Connections, Seeders, Position = -1;
        public bool Seeder, IsTorrent, IsMetadata;
        public List<string> FollowedBy = new List<string>();
        public List<string> Paths = new List<string>();      // the files (selected ones)
        public List<string> Uris = new List<string>();       // the links of the first file

        public static long Long(Dictionary<string, object> d, string k)
        {
            object v; long n;
            return d != null && d.TryGetValue(k, out v) && v != null && long.TryParse(Convert.ToString(v), out n) ? n : 0;
        }
        static string Str(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v) : ""; }

        public static Download From(Dictionary<string, object> d)
        {
            if (d == null) return null;
            var x = new Download
            {
                Gid = Str(d, "gid"), Status = Str(d, "status"), Dir = Str(d, "dir"),
                Total = Long(d, "totalLength"), Done = Long(d, "completedLength"), Uploaded = Long(d, "uploadLength"),
                Speed = Long(d, "downloadSpeed"), UpSpeed = Long(d, "uploadSpeed"),
                Connections = (int)Long(d, "connections"), Seeders = (int)Long(d, "numSeeders"), Seeder = Str(d, "seeder") == "true",
                ErrorCode = Str(d, "errorCode"), ErrorMessage = TidyMessage(Str(d, "errorMessage")), InfoHash = Str(d, "infoHash"),
                Following = Str(d, "following"), BelongsTo = Str(d, "belongsTo")
            };
            object fb;
            if (d.TryGetValue("followedBy", out fb) && fb is object[]) x.FollowedBy = ((object[])fb).Select(o => Convert.ToString(o)).ToList();
            object files;
            if (d.TryGetValue("files", out files) && files is object[])
            {
                bool first = true;
                foreach (var fo in (object[])files)
                {
                    var f = fo as Dictionary<string, object>;
                    if (f == null) continue;
                    string path = Str(f, "path");
                    if (path.StartsWith("[METADATA]")) x.IsMetadata = true;
                    else if (Str(f, "selected") != "false" && path.Length > 0) x.Paths.Add(path.Replace('/', '\\'));
                    if (first)
                    {
                        object uris;
                        if (f.TryGetValue("uris", out uris) && uris is object[])
                            foreach (var uo in (object[])uris) { string u = Str(uo as Dictionary<string, object>, "uri"); if (u.Length > 0 && !x.Uris.Contains(u)) x.Uris.Add(u); }
                        first = false;
                    }
                }
            }
            object bt;
            if (d.TryGetValue("bittorrent", out bt) && bt is Dictionary<string, object>)
            {
                x.IsTorrent = true;
                object info;
                if (((Dictionary<string, object>)bt).TryGetValue("info", out info)) x.TorrentName = Str(info as Dictionary<string, object>, "name");
            }
            if (x.InfoHash.Length > 0) x.IsTorrent = true;
            return x;
        }

        public double Pct { get { return Total > 0 ? Math.Min(100.0, Done * 100.0 / Total) : (Status == "complete" ? 100 : 0); } }
        public bool IsActive { get { return Status == "active"; } }
        public bool IsWaiting { get { return Status == "waiting"; } }
        public bool IsPaused { get { return Status == "paused"; } }
        public bool IsComplete { get { return Status == "complete"; } }
        public bool IsError { get { return Status == "error"; } }
        /// <summary>Not downloaded because a file with its name was already there (Settings: skip, or ask and the answer was skip).</summary>
        public bool IsSkipped { get { return IsError && ErrorCode == "13"; } }
        /// <summary>Failed for a real reason (a skipped file isn't a failure).</summary>
        public bool IsFailed { get { return IsError && !IsSkipped; } }
        public bool IsRemoved { get { return Status == "removed"; } }
        /// <summary>A finished torrent that is still sharing (uploading) its pieces.</summary>
        public bool IsSeeding { get { return IsActive && IsTorrent && Seeder && !IsMetadata; } }
        /// <summary>Not finished yet: running, waiting or paused (a seeding torrent is finished).</summary>
        public bool Unfinished { get { return !(IsMetadata && FollowedBy.Count > 0) && ((IsActive && !IsSeeding) || IsWaiting || IsPaused); } }

        /// <summary>The name the lists show.</summary>
        public string Name
        {
            get
            {
                if (TorrentName.Length > 0) return TorrentName;
                if (IsMetadata) return Uris.Count > 0 ? Links.NameOf(Uris[0]) : "Magnet link";
                if (Paths.Count > 0)
                {
                    string leaf = Util.Leaf(Paths[0]);
                    return Paths.Count == 1 ? leaf : leaf + " and " + (Paths.Count - 1) + " more";
                }
                if (Uris.Count > 0) return Links.NameOf(Uris[0]);
                return "Download " + Gid;
            }
        }

        /// <summary>The file (one file) or folder (a torrent with several files) the download writes.</summary>
        public string Target
        {
            get
            {
                if (Paths.Count == 1) return Paths[0];
                if (IsTorrent && TorrentName.Length > 0 && Dir.Length > 0) return Path.Combine(Dir.Replace('/', '\\'), TorrentName).Replace('/', '\\');
                return Paths.Count > 0 ? Paths[0] : "";
            }
        }

        public string Link { get { return Uris.Count > 0 ? Uris[0] : (InfoHash.Length > 0 ? "magnet:?xt=urn:btih:" + InfoHash : ""); } }

        /// <summary>aria2's message on one line: no line breaks or trailing spaces, "cause:x" as "cause: x".</summary>
        public static string TidyMessage(string m)
        {
            if (string.IsNullOrEmpty(m)) return "";
            m = System.Text.RegularExpressions.Regex.Replace(m, @"\s+", " ").Trim();
            m = System.Text.RegularExpressions.Regex.Replace(m, @"\b([Cc]ause):(?=\S)", "$1: ");
            m = m.Replace(". cause: ", ". Cause: ");
            return m;
        }

        /// <summary>The network the server is on can't be reached from this PC - typically an IPv6 address on a PC without IPv6.</summary>
        public static bool Unreachable(string message)
        {
            return !string.IsNullOrEmpty(message) && message.IndexOf("unreachable", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>What the list and the log say about a failure: plain words, then aria2's own message when it adds something.</summary>
        public static string FailureLine(string code, string message)
        {
            string plain = ErrorText(code, message);
            string tidy = TidyMessage(message);
            return tidy.Length > 0 && tidy != plain ? plain + " (aria2: " + tidy + ")" : plain;
        }

        /// <summary>Plain words for aria2's exit codes (the full message from aria2 is in the log).</summary>
        public static string ErrorText(string code, string message)
        {
            message = TidyMessage(message);
            // aria2 often reports network failures as error 1 ("unknown"); its message says what happened
            if (Unreachable(message)) return "The server's network can't be reached from this PC";
            if (message.StartsWith("Network problem has occurred", StringComparison.OrdinalIgnoreCase) && code != "6") code = "6";
            if (message.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0 && (code == "1" || code == "")) code = "2";
            switch (code)
            {
                case "2": return "The server stopped answering (time-out)";
                case "3": return "The file wasn't found on the server";
                case "4": return "The file wasn't found on the server (several tries)";
                case "5": return "The download was slower than the lowest speed allowed";
                case "6": return "Network problem - the connection broke or couldn't be made";
                case "7": return "dl was closed before this finished";
                case "8": return "The server can't resume this download, and part of it is already here";
                case "9": return "There isn't enough free disk space";
                case "11": return "The same file is already being downloaded";
                case "12": return "The same torrent is already being downloaded";
                case "13": return "A file with this name already exists";
                case "14": case "15": case "16": case "17": return "The file couldn't be written - check the folder and its permissions";
                case "18": return "The folder couldn't be created";
                case "19": return "The server's name couldn't be found (DNS)";
                case "20": return "The metalink file couldn't be read";
                case "21": return "The FTP server refused a command";
                case "22": return "The server sent an answer that isn't valid";
                case "23": return "The server redirected too many times";
                case "24": return "The server asked for a user name and password";
                case "25": case "26": return "The torrent file is damaged";
                case "27": return "The magnet link isn't valid";
                case "28": return "An aria2 option is wrong";
                case "29": return "The server is busy or out of service";
                case "32": return "The file's checksum doesn't match - it may be damaged";
            }
            if (!string.IsNullOrEmpty(message)) return message;
            return string.IsNullOrEmpty(code) ? "It failed" : "It failed (aria2 error " + code + ")";
        }
    }

    public class Snapshot
    {
        public bool Ok;
        public string Error = "";
        public List<Download> Active = new List<Download>(), Waiting = new List<Download>(), Stopped = new List<Download>();
        public long Speed, UpSpeed;

        public IEnumerable<Download> All { get { return Active.Concat(Waiting).Concat(Stopped); } }

        /// <summary>What the list shows, in order: running, then the queue (in its order), then finished ones, newest first.
        /// A magnet link's metadata step disappears once the real download it turned into has started.</summary>
        public List<Download> Rows()
        {
            var rows = new List<Download>();
            rows.AddRange(Active.Where(d => !(d.IsMetadata && d.FollowedBy.Count > 0)));
            rows.AddRange(Waiting);
            rows.AddRange(Enumerable.Reverse(Stopped).Where(d => !(d.IsMetadata && d.FollowedBy.Count > 0 && d.IsComplete)));
            return rows;
        }

        public int Unfinished { get { return All.Count(d => d.Unfinished); } }
        public int Running { get { return Active.Count(d => d.Unfinished); } }
        public int Queued { get { return Waiting.Count(d => d.IsWaiting); } }
        public int PausedCount { get { return Waiting.Count(d => d.IsPaused); } }
        public int Seeding { get { return Active.Count(d => d.IsSeeding); } }
    }

    /// <summary>What dl tells aria2 when it starts it (from Settings).</summary>
    public class DaemonOptions
    {
        public string Dir = "";
        public int MaxDownloads = 3, Connections = 8;
        public long LimitKB;                 // overall download limit, KB/s, 0 = none
        public string Existing = "rename";   // an existing file: rename (keep both, the new one is file.1.ext) | replace | skip | ask
        public bool Replace { get { return Existing == "replace"; } set { Existing = value ? "replace" : "rename"; } }
        public bool Seed;                    // keep seeding torrents after they finish
        public double SeedRatio;             // stop seeding at this share ratio (0 = no ratio limit)
        public int SeedMinutes;              // stop seeding after this many minutes (0 = no time limit)
        public long UpLimitKB;               // overall upload limit, KB/s, 0 = none
        public bool ResumeOnStart = true;    // unfinished downloads from last time start again by themselves
        public string Extra = "";            // more aria2 options, as typed in Settings
        public bool NoIPv6;                  // connect over IPv4 only

        public static DaemonOptions FromSettings()
        {
            return new DaemonOptions
            {
                Dir = DownloadDir,
                MaxDownloads = Math.Max(1, Math.Min(20, Settings.GetInt("MaxDownloads", 3))),
                Connections = Math.Max(1, Math.Min(16, Settings.GetInt("Connections", 8))),
                LimitKB = Math.Max(0, Settings.GetInt("LimitKB", 0)),
                Existing = Settings.Get("Existing", "rename"),
                Seed = Settings.GetBool("Seed", false),
                SeedRatio = Math.Max(0, Settings.GetDouble("SeedRatio", 0)),
                SeedMinutes = Math.Max(0, Settings.GetInt("SeedMinutes", 0)),
                UpLimitKB = Math.Max(0, Settings.GetInt("UpLimitKB", 0)),
                ResumeOnStart = Settings.GetBool("ResumeOnStart", true),
                Extra = Settings.Get("Aria2Extra", ""),
                NoIPv6 = Network.UseIPv4Only(Settings.Get("IPv6", "auto"))
            };
        }

        public static string DownloadDir
        {
            get
            {
                string d = Settings.Get("DownloadDir", "");
                return d.Length > 0 ? Environment.ExpandEnvironmentVariables(d) : Native.DownloadsFolder;
            }
        }

        /// <summary>The options that Settings can change while aria2 runs (they apply to downloads added from then on,
        /// and the speed limit and number of downloads at once straight away).</summary>
        public Dictionary<string, string> Global()
        {
            return new Dictionary<string, string>
            {
                { "dir", Dir },
                { "max-concurrent-downloads", MaxDownloads.ToString() },
                { "split", Connections.ToString() },
                { "max-connection-per-server", Connections.ToString() },
                { "max-overall-download-limit", LimitKB > 0 ? LimitKB + "K" : "0" },
                { "max-overall-upload-limit", UpLimitKB > 0 ? UpLimitKB + "K" : "0" },
                { "auto-file-renaming", Existing == "rename" ? "true" : "false" },
                { "allow-overwrite", Existing == "replace" ? "true" : "false" },
                { "seed-time", SeedTime },
                { "seed-ratio", SeedRatioText },
            };
        }

        /// <summary>aria2's seed-time: 0 = don't seed; no time limit = a very long time (aria2 has no "forever" value for it).</summary>
        public string SeedTime { get { return !Seed ? "0" : SeedMinutes > 0 ? SeedMinutes.ToString() : "5256000"; } }
        /// <summary>aria2's seed-ratio: 0.0 = seed whatever the ratio.</summary>
        public string SeedRatioText { get { return (Seed && SeedRatio > 0 ? SeedRatio : 0.0).ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture); } }
    }

    /// <summary>Whether this PC can reach IPv6 addresses. aria2 tries a server's IPv6 address when it has one; without an IPv6
    /// route that fails with "A socket operation was attempted to an unreachable network".</summary>
    public static class Network
    {
        /// <summary>Set when a download failed that way in this run: aria2 then runs IPv4-only until dl restarts.</summary>
        public static volatile bool IPv6Failed;

        /// <summary>Settings "IPv6": auto (use it when this PC has a working IPv6 route) | on | off.</summary>
        public static bool UseIPv4Only(string setting)
        {
            if (setting == "on") return false;
            if (setting == "off") return true;
            return IPv6Failed || !HasIPv6Route();
        }

        /// <summary>A network adapter that's up has a global IPv6 address (not link-local, not a private fc00::/7 one, not a
        /// tunnel) and an IPv6 gateway.</summary>
        public static bool HasIPv6Route()
        {
            try
            {
                foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Tunnel) continue;
                    var p = ni.GetIPProperties();
                    bool global = p.UnicastAddresses.Any(u => IsGlobal(u.Address));
                    bool gateway = p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetworkV6);
                    if (global && gateway) return true;
                }
            }
            catch { }
            return false;
        }

        public static bool IsGlobal(IPAddress a)
        {
            if (a.AddressFamily != AddressFamily.InterNetworkV6) return false;
            if (a.IsIPv6LinkLocal || a.IsIPv6SiteLocal || a.IsIPv6Multicast || IPAddress.IsLoopback(a)) return false;
            byte b0 = a.GetAddressBytes()[0];
            if ((b0 & 0xFE) == 0xFC) return false;                        // unique local fc00::/7
            var bytes = a.GetAddressBytes();
            if (bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0 && bytes[3] == 0) return false;   // Teredo 2001::/32
            return (b0 & 0xE0) == 0x20;                                     // global unicast 2000::/3
        }
    }

    /// <summary>The aria2c.exe dl runs (found by Aria2Locator). It ends by itself if dl.exe ends (--stop-with-process).</summary>
    public class Aria2Daemon
    {
        public Process Proc;
        public Rpc Rpc;
        public int Port;
        public string Secret, Version = "";

        /// <summary>The aria2c.exe dl would use now, or null (see Aria2Locator).</summary>
        public static Aria2Found Found { get { return Aria2Locator.Find(); } }
        public static string ExePath { get { var f = Found; return f != null ? f.Path : ""; } }
        public string UsedExe = "";
        public bool NoIPv6;

        public static string SessionFile { get { return Path.Combine(AppPaths.Data, "session.txt"); } }
        public static string LogFile { get { return Path.Combine(AppPaths.Data, "aria2.log"); } }
        public static string DhtFile { get { return Path.Combine(AppPaths.Data, "dht.dat"); } }
        public static string DhtFile6 { get { return Path.Combine(AppPaths.Data, "dht6.dat"); } }

        public static string Q(string s)
        {
            if (s.EndsWith("\\")) s += ".";        // a trailing \ would escape the closing quote
            return "\"" + s + "\"";
        }

        /// <summary>The command line for aria2c.exe.</summary>
        public static string Arguments(DaemonOptions o, int port, string secret, int ownerPid, bool hasSession)
        {
            var a = new List<string>
            {
                "--enable-rpc=true", "--rpc-listen-all=false", "--rpc-listen-port=" + port, "--rpc-secret=" + secret, "--rpc-allow-origin-all=false",
                "--rpc-max-request-size=64M",
                "--stop-with-process=" + ownerPid,
                Q("--dir=" + o.Dir),
                // no --continue: it would treat an existing file of the same name as a partial download of this one.
                // Unfinished downloads still resume from their .aria2 control file.
                "--max-concurrent-downloads=" + o.MaxDownloads,
                "--split=" + o.Connections, "--max-connection-per-server=" + o.Connections, "--min-split-size=1M",
                "--max-overall-download-limit=" + (o.LimitKB > 0 ? o.LimitKB + "K" : "0"),
                "--auto-file-renaming=" + (o.Existing == "rename" ? "true" : "false"), "--allow-overwrite=" + (o.Existing == "replace" ? "true" : "false"),
                "--seed-time=" + o.SeedTime, "--seed-ratio=" + o.SeedRatioText,
                "--max-overall-upload-limit=" + (o.UpLimitKB > 0 ? o.UpLimitKB + "K" : "0"),
                "--content-disposition-default-utf8=true",
                // a dropped or slow connection gets more tries before the download counts as failed
                "--max-tries=8", "--retry-wait=5", "--connect-timeout=30", "--timeout=60",
                "--max-download-result=1000",
                // reserve a big file's space at once (NTFS) instead of writing zeros first, which kept large downloads at 0 % for a long time
                "--file-allocation=falloc",
                // torrents start faster: DHT remembers the peers it knew between runs and has a known starting point,
                // peers on the local network and peer exchange help, and a tracker that doesn't answer is given up on sooner
                "--enable-dht=true", Q("--dht-file-path=" + DhtFile), Q("--dht-file-path6=" + DhtFile6),
                "--dht-entry-point=dht.transmissionbt.com:6881",
                "--bt-enable-lpd=true", "--enable-peer-exchange=true",
                "--bt-tracker-connect-timeout=10", "--bt-tracker-timeout=20", "--bt-max-peers=80",
                Q("--save-session=" + SessionFile), "--save-session-interval=20",
                Q("--log=" + LogFile), "--log-level=warn",
                "--console-log-level=error", "--summary-interval=0", "--show-console-readout=false", "--enable-color=false",
            };
            if (hasSession) a.Add(Q("--input-file=" + SessionFile));
            if (!o.ResumeOnStart) a.Add("--pause=true");
            if (o.NoIPv6) a.Add("--disable-ipv6=true");
            else { a.Add("--enable-dht6=true"); a.Add("--dht-entry-point6=dht.transmissionbt.com:6881"); }
            string s = string.Join(" ", a);
            if (!string.IsNullOrWhiteSpace(o.Extra)) s += " " + o.Extra.Trim();
            return s;
        }

        static int FreePort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int p = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return p;
        }

        /// <summary>Whether something listens on this local port. Asking Windows is instant; connecting too early costs half a second or more.</summary>
        static bool Listening(int port)
        {
            try
            {
                foreach (var e in System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()) if (e.Port == port) return true;
                return false;
            }
            catch { return true; }       // can't tell: just try
        }

        /// <summary>Starts aria2c.exe and waits until it answers. Throws with a plain reason if it can't.</summary>
        public void Start(DaemonOptions o)
        {
            var found = Found;
            if (found == null) throw new Aria2MissingException();
            string exe = found.Path;
            UsedExe = found.ToString();
            NoIPv6 = o.NoIPv6;
            try { var fi = new FileInfo(LogFile); if (fi.Exists && fi.Length > 4 * 1024 * 1024) fi.Delete(); } catch { }
            try { Directory.CreateDirectory(o.Dir); } catch { }
            bool hasSession = false;
            try { hasSession = File.Exists(SessionFile) && new FileInfo(SessionFile).Length > 0; } catch { }
            Port = FreePort();
            Secret = Guid.NewGuid().ToString("N");
            var psi = new ProcessStartInfo(exe, Arguments(o, Port, Secret, Process.GetCurrentProcess().Id, hasSession))
            {
                UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = AppPaths.Data
            };
            var tail = new StringBuilder();
            Proc = new Process { StartInfo = psi };
            Proc.OutputDataReceived += (s, e) => { if (e.Data != null) lock (tail) { if (tail.Length < 4000) tail.AppendLine(e.Data); } };
            Proc.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (tail) { if (tail.Length < 4000) tail.AppendLine(e.Data); } };
            Proc.Start();
            Proc.BeginOutputReadLine();
            Proc.BeginErrorReadLine();
            Rpc = new Rpc(Port, Secret);
            var sw = Stopwatch.StartNew();
            Exception last = null;
            double nextTry = 2;                     // tries anyway now and then, should Windows not list the port
            while (sw.Elapsed.TotalSeconds < 15)
            {
                if (Proc.HasExited)
                {
                    Thread.Sleep(200);
                    string why; lock (tail) why = tail.ToString().Trim();
                    throw new Exception("aria2c.exe stopped right after it started (exit code " + Proc.ExitCode + ")." + (why.Length > 0 ? "\r\n\r\n" + why : "") +
                                        (o.Extra.Trim().Length > 0 ? "\r\n\r\nCheck the extra aria2 options in Settings: " + o.Extra : ""));
                }
                if (!Listening(Port) && sw.Elapsed.TotalSeconds < nextTry) { Thread.Sleep(10); continue; }
                nextTry = sw.Elapsed.TotalSeconds + 2;
                try { Rpc.TimeoutMs = 1000; Version = Rpc.Version(); Rpc.TimeoutMs = 5000; return; }
                catch (Exception ex) { last = ex; Thread.Sleep(150); }
            }
            try { Proc.Kill(); } catch { }
            throw new Exception("aria2c.exe didn't answer within 15 seconds." + (last != null ? "\r\n\r\n" + last.Message : ""));
        }

        /// <summary>Saves the queue (unfinished downloads come back next time) and stops aria2.</summary>
        public void Stop()
        {
            if (Proc == null) return;
            try
            {
                if (!Proc.HasExited)
                {
                    try { Rpc.TimeoutMs = 3000; Rpc.SaveSession(); } catch { }
                    // Ctrl+C ends aria2 the same clean way (partial downloads and the queue are saved), but at once:
                    // asked over RPC it first waits 3 seconds
                    if (!Native.SendCtrlC(Proc.Id)) { try { Rpc.Shutdown(); } catch { } }
                    if (!Proc.WaitForExit(4000)) { try { Rpc.ForceShutdown(); } catch { } }
                    if (!Proc.WaitForExit(3000)) Proc.Kill();
                }
            }
            catch { }
            finally { Native.AllowCtrlC(); }
            Proc = null;
        }

        public bool Running { get { try { return Proc != null && !Proc.HasExited; } catch { return false; } } }
    }
}

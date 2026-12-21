// dl.exe - what can be downloaded: web and FTP links, magnet links, .torrent and .metalink files.
// Finds them in dropped or pasted text (Firefox's link drags included) and names them for the lists.
// C# 5 only (built with the csc.exe that ships with Windows).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Dl
{
    public enum LinkKind { Uri, Torrent, Metalink }

    /// <summary>One thing to download: a link (http, https, ftp, sftp, magnet) or a .torrent / .metalink file.</summary>
    public class LinkItem
    {
        public LinkKind Kind;
        public string Value;          // the link, or the full path of the file

        public LinkItem(LinkKind kind, string value) { Kind = kind; Value = value; }

        public bool IsMagnet { get { return Kind == LinkKind.Uri && Value.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase); } }

        /// <summary>What the lists show: the file name from the link, the torrent's name, or the file's name.</summary>
        public string Name { get { return Kind == LinkKind.Uri ? Links.NameOf(Value) : Util.Leaf(Value); } }

        /// <summary>Second, muted part of a list row: the server, "magnet link", or the folder of the file.</summary>
        public string Where
        {
            get
            {
                if (IsMagnet) return "magnet link";
                if (Kind != LinkKind.Uri) return (Kind == LinkKind.Torrent ? "torrent file" : "metalink file") + " in " + Util.Parent(Value);
                Uri u;
                return Uri.TryCreate(Value, UriKind.Absolute, out u) ? u.Host : "";
            }
        }

        public string Serialize() { return (Kind == LinkKind.Uri ? "uri" : Kind == LinkKind.Torrent ? "torrent" : "metalink") + "\t" + Value; }

        public static LinkItem Deserialize(string line)
        {
            if (string.IsNullOrEmpty(line)) return null;
            int tab = line.IndexOf('\t');
            if (tab <= 0) return Links.Classify(line.Trim());
            string k = line.Substring(0, tab), v = line.Substring(tab + 1).Trim();
            if (v.Length == 0) return null;
            return new LinkItem(k == "torrent" ? LinkKind.Torrent : k == "metalink" ? LinkKind.Metalink : LinkKind.Uri, v);
        }

        public override bool Equals(object obj) { var o = obj as LinkItem; return o != null && o.Kind == Kind && string.Equals(o.Value, Value, StringComparison.Ordinal); }
        public override int GetHashCode() { return (Value ?? "").GetHashCode() ^ (int)Kind; }
        public override string ToString() { return Value; }
    }

    public static class Links
    {
        static readonly Regex RxLink = new Regex(@"(?:(?:https?|ftps?|sftp)://[^\s""'<>\[\]{}|\\^`]+|magnet:\?[^\s""'<>]+)", RegexOptions.IgnoreCase);
        static readonly Regex RxStart = new Regex(@"^(?:https?|ftps?|sftp)://|^magnet:\?", RegexOptions.IgnoreCase);

        public static bool IsLink(string s) { return !string.IsNullOrEmpty(s) && RxStart.IsMatch(s.Trim()); }

        /// <summary>A link, or an existing .torrent / .metalink / .meta4 file; null for anything else.</summary>
        public static LinkItem Classify(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            s = s.Trim().Trim('"');
            if (IsLink(s)) return new LinkItem(LinkKind.Uri, s);
            try
            {
                if (!File.Exists(s)) return null;
                string ext = Path.GetExtension(s).ToLowerInvariant();
                string full = Path.GetFullPath(s);
                if (ext == ".torrent") return new LinkItem(LinkKind.Torrent, full);
                if (ext == ".metalink" || ext == ".meta4") return new LinkItem(LinkKind.Metalink, full);
            }
            catch { }
            return null;
        }

        /// <summary>Every link in a piece of text, in order, each once. A link that ends in punctuation
        /// (end of a sentence, a closing bracket around it) loses that punctuation.</summary>
        public static List<string> FindLinks(string text)
        {
            var found = new List<string>();
            if (string.IsNullOrEmpty(text)) return found;
            foreach (Match m in RxLink.Matches(text))
            {
                string s = Tidy(m.Value);
                if (s.Length > 10 && !found.Contains(s)) found.Add(s);
            }
            return found;
        }

        static string Tidy(string s)
        {
            while (s.Length > 0)
            {
                char c = s[s.Length - 1];
                if (".,;:!?'\"".IndexOf(c) >= 0) { s = s.Substring(0, s.Length - 1); continue; }
                if (c == ')' && s.Count(ch => ch == '(') < s.Count(ch => ch == ')')) { s = s.Substring(0, s.Length - 1); continue; }
                break;
            }
            return s;
        }

        /// <summary>Firefox's "text/x-moz-url": link and title on alternate lines.</summary>
        public static List<string> FromMozUrl(string data)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(data)) return list;
            var lines = data.Replace("\r", "").Split('\n');
            for (int i = 0; i < lines.Length; i += 2)
            {
                string u = lines[i].Trim('\0', ' ');
                if (IsLink(u) && !list.Contains(u)) list.Add(u);
            }
            return list;
        }

        /// <summary>An internet shortcut (.url file) holds its link on a "URL=" line.</summary>
        public static string FromUrlFile(string path)
        {
            try
            {
                foreach (var line in File.ReadAllLines(path))
                    if (line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase) && IsLink(line.Substring(4))) return line.Substring(4).Trim();
            }
            catch { }
            return null;
        }

        /// <summary>Dropped files: .torrent and .metalink files themselves, the link in a .url shortcut, the links in a .txt file.</summary>
        public static List<LinkItem> FromFiles(IEnumerable<string> paths)
        {
            var list = new List<LinkItem>();
            foreach (var p in paths)
            {
                var item = Classify(p);
                if (item != null) { list.Add(item); continue; }
                string ext = "";
                try { ext = Path.GetExtension(p).ToLowerInvariant(); } catch { }
                if (ext == ".url") { var u = FromUrlFile(p); if (u != null) list.Add(new LinkItem(LinkKind.Uri, u)); }
                else if (ext == ".txt")
                {
                    try
                    {
                        var fi = new FileInfo(p);
                        if (fi.Length < 4 * 1024 * 1024)
                            foreach (var u in FindLinks(File.ReadAllText(p))) list.Add(new LinkItem(LinkKind.Uri, u));
                    }
                    catch { }
                }
            }
            return list;
        }

        /// <summary>A file name for a link: the last part of its path (decoded), else the server's name.
        /// A magnet link is named by its dn= part, else by the start of its hash.</summary>
        public static string NameOf(string link)
        {
            if (string.IsNullOrEmpty(link)) return "";
            if (link.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase))
            {
                string dn = MagnetPart(link, "dn");
                if (!string.IsNullOrEmpty(dn)) return dn;
                string xt = MagnetPart(link, "xt");
                if (!string.IsNullOrEmpty(xt))
                {
                    string hash = xt.Substring(xt.LastIndexOf(':') + 1);
                    return "Magnet link " + (hash.Length > 8 ? hash.Substring(0, 8).ToLowerInvariant() + "\u2026" : hash);
                }
                return "Magnet link";
            }
            Uri u;
            if (!Uri.TryCreate(link, UriKind.Absolute, out u)) return link;
            string path = u.AbsolutePath.TrimEnd('/');
            string leaf = path.Substring(path.LastIndexOf('/') + 1);
            try { leaf = Uri.UnescapeDataString(leaf); } catch { }
            return leaf.Length > 0 ? leaf : u.Host;
        }

        /// <summary>One part of a magnet link (dn, xt, tr...), decoded; "+" means a space there.</summary>
        public static string MagnetPart(string link, string key)
        {
            int q = link.IndexOf('?');
            if (q < 0) return null;
            foreach (var part in link.Substring(q + 1).Split('&'))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                if (!part.Substring(0, eq).Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
                string v = part.Substring(eq + 1).Replace('+', ' ');
                try { return Uri.UnescapeDataString(v); } catch { return v; }
            }
            return null;
        }

        /// <summary>Adds the items that aren't in the list yet; returns how many were new.</summary>
        public static int AddNew(List<LinkItem> list, IEnumerable<LinkItem> items)
        {
            int n = 0;
            foreach (var i in items) if (i != null && !list.Contains(i)) { list.Add(i); n++; }
            return n;
        }

        /// <summary>"3 links", "1 torrent file and 2 links".</summary>
        public static string Describe(ICollection<LinkItem> items)
        {
            int uris = items.Count(i => i.Kind == LinkKind.Uri && !i.IsMagnet), magnets = items.Count(i => i.IsMagnet);
            int torrents = items.Count(i => i.Kind == LinkKind.Torrent), metas = items.Count(i => i.Kind == LinkKind.Metalink);
            var parts = new List<string>();
            if (uris > 0) parts.Add(Fmt.Count(uris, "link", "links"));
            if (magnets > 0) parts.Add(Fmt.Count(magnets, "magnet link", "magnet links"));
            if (torrents > 0) parts.Add(Fmt.Count(torrents, "torrent file", "torrent files"));
            if (metas > 0) parts.Add(Fmt.Count(metas, "metalink file", "metalink files"));
            if (parts.Count == 0) return "nothing";
            if (parts.Count == 1) return parts[0];
            return string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[parts.Count - 1];
        }
    }
}

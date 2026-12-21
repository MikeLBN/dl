// dl.exe - update from the newest GitHub release.
// C# 5 only (built with the csc.exe that ships with Windows).
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Dl
{
    public static class Updater
    {
        public const string Repo = "MikeLBN/dl";
        static string[] Files { get { return Installer.Files; } }

        public static string CurrentVersion { get { return BuildInfo.Version == "0.0.0" ? "development build" : "v" + BuildInfo.Version; } }

        /// <summary>"v1.2.3" -> 1.2.3. Old "build-N" releases count as older than any v-version.</summary>
        public static Version ParseTag(string tag)
        {
            var m = Regex.Match(tag ?? "", @"^v?(\d+)\.(\d+)(?:\.(\d+))?$");
            if (!m.Success) return new Version(0, 0, 0);
            return new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0);
        }

        /// <summary>Files replaced by an update are renamed *.old-N (a running dl.exe or aria2c.exe can't be overwritten,
        /// but can be renamed). They are removed on the next start, once nothing uses them any more.</summary>
        public static void CleanupOldFiles()
        {
            try { foreach (var f in Directory.GetFiles(AppPaths.ExeDir, "*.old-*")) { try { File.Delete(f); } catch { } } } catch { }
        }

        /// <summary>Checks GitHub for a newer build and installs it. With <paramref name="reopen"/> (the running dl) aria2 is
        /// stopped - its queue is saved - and the new dl.exe starts and shows the downloads; this process exits.</summary>
        public static void CheckAndUpdate(IWin32Window owner, bool reopen)
        {
            string tag, url;
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                string json;
                using (var wc = new WebClient())
                {
                    wc.Headers[HttpRequestHeader.UserAgent] = "dl.exe";
                    wc.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
                    Cursor.Current = Cursors.WaitCursor;
                    json = wc.DownloadString("https://api.github.com/repos/" + Repo + "/releases/latest");
                }
                tag = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"").Groups[1].Value;
                url = Regex.Match(json, "\"browser_download_url\"\\s*:\\s*\"([^\"]*/dl\\.zip)\"").Groups[1].Value;
                if (tag.Length == 0 || url.Length == 0) throw new Exception("The latest release has no dl.zip.");
            }
            catch (WebException ex)
            {
                var resp = ex.Response as HttpWebResponse;
                string why = resp != null && resp.StatusCode == HttpStatusCode.NotFound
                    ? "No published release was found at github.com/" + Repo + " (the repository has to be public)."
                    : ex.Message;
                MessageBox.Show(owner, "Could not check for updates:\r\n\r\n" + why, "dl - update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            catch (Exception ex)
            {
                MessageBox.Show(owner, "Could not check for updates:\r\n\r\n" + ex.Message, "dl - update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            finally { Cursor.Current = Cursors.Default; }

            var current = ParseTag(BuildInfo.Version);
            if (current > new Version(0, 0, 0) && ParseTag(tag) <= current)
            {
                MessageBox.Show(owner, "You have the latest version (" + CurrentVersion + ").", "dl - update", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (MessageBox.Show(owner, tag + " is available (you have " + CurrentVersion + ").\r\n\r\nDownload and install it now?",
                                "dl - update", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            bool updated = false;
            string tmp = Path.Combine(Path.GetTempPath(), "dl-update-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                Directory.CreateDirectory(tmp);
                string zip = Path.Combine(tmp, "dl.zip");
                Cursor.Current = Cursors.WaitCursor;
                using (var wc = new WebClient())
                {
                    wc.Headers[HttpRequestHeader.UserAgent] = "dl.exe";
                    wc.DownloadFile(url, zip);
                }
                string unpacked = Path.Combine(tmp, "x");
                ZipFile.ExtractToDirectory(zip, unpacked);
                if (!File.Exists(Path.Combine(unpacked, "dl.exe"))) throw new Exception("The download does not contain dl.exe.");

                // swap in place: rename what's there (works even while in use), then copy the new file
                string dir = AppPaths.ExeDir;
                foreach (var name in Files)
                {
                    string src = Path.Combine(unpacked, name);
                    if (!File.Exists(src)) continue;
                    string dst = Path.Combine(dir, name);
                    if (File.Exists(dst)) File.Move(dst, dst + ".old-" + DateTime.Now.Ticks);
                    File.Copy(src, dst);
                }
                Cursor.Current = Cursors.Default;

                Installer.RefreshAppsEntry();
                if (!reopen) MessageBox.Show(owner, "dl was updated to " + tag + ".", "dl - update", MessageBoxButtons.OK, MessageBoxIcon.Information);
                updated = true;
            }
            catch (Exception ex)
            {
                Cursor.Current = Cursors.Default;
                MessageBox.Show(owner, "The update failed:\r\n\r\n" + ex.Message, "dl - update", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
            if (updated && reopen) Reopen(Path.Combine(AppPaths.ExeDir, "dl.exe"), "-show -wait");
        }

        /// <summary>Starts the freshly installed dl.exe and ends this (old) one.</summary>
        static void Reopen(string exe, string args)
        {
            Core.Stop();
            try
            {
                Process.Start(new ProcessStartInfo(exe, args ?? "") { UseShellExecute = false, WorkingDirectory = AppPaths.ExeDir });
            }
            catch (Exception ex)
            {
                MessageBox.Show("dl was updated, but the new version could not be started:\r\n\r\n" + ex.Message, "dl - update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            Environment.Exit(0);
        }
    }
}

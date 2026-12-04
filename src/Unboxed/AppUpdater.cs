using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace Unboxed
{
    /// <summary>A newer Unboxed.exe on GitHub Releases.</summary>
    public class AppRelease
    {
        public Version Version;
        public string Tag;
        public string DownloadUrl;
        public long Size;
        public string Page;
    }

    /// <summary>
    /// Updates Unboxed itself: finds the newest release on GitHub, downloads its Unboxed.exe, swaps it with the
    /// running exe (a running exe can be renamed, not overwritten) and starts the new one.
    /// </summary>
    public static class AppUpdater
    {
        private const string ReleasesApi = "https://api.github.com/repos/cutthroat361/Unboxed/releases?per_page=20";
        private const string AssetName = "Unboxed.exe";

        [DataContract]
        private class GhAsset
        {
            [DataMember(Name = "name")] public string Name;
            [DataMember(Name = "browser_download_url")] public string Url;
            [DataMember(Name = "size")] public long Size;
        }

        [DataContract]
        private class GhRelease
        {
            [DataMember(Name = "tag_name")] public string Tag;
            [DataMember(Name = "draft")] public bool Draft;
            [DataMember(Name = "html_url")] public string Page;
            [DataMember(Name = "assets")] public List<GhAsset> Assets;
        }

        public static Version Current
        {
            get
            {
                var v = typeof(AppUpdater).Assembly.GetName().Version;
                return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
            }
        }

        private static string ExePath
        {
            get { return Process.GetCurrentProcess().MainModule.FileName; }
        }

        /// <summary>The newest release with an Unboxed.exe, if it is newer than this one; otherwise null. Throws on network errors.</summary>
        public static AppRelease FindNewer()
        {
            var req = (HttpWebRequest)WebRequest.Create(ReleasesApi);
            req.UserAgent = "Unboxed/" + Program.Version;
            req.Accept = "application/vnd.github+json";
            req.Timeout = 15000;
            req.ReadWriteTimeout = 15000;

            List<GhRelease> releases;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var stream = resp.GetResponseStream())
            {
                releases = (List<GhRelease>)new DataContractJsonSerializer(typeof(List<GhRelease>)).ReadObject(stream);
            }

            AppRelease best = null;
            foreach (var r in releases ?? new List<GhRelease>())
            {
                if (r.Draft || r.Assets == null) continue;
                var v = ParseTag(r.Tag);
                var asset = r.Assets.FirstOrDefault(a => string.Equals(a.Name, AssetName, StringComparison.OrdinalIgnoreCase));
                if (v == null || asset == null || string.IsNullOrEmpty(asset.Url)) continue;
                if (best == null || v > best.Version)
                    best = new AppRelease { Version = v, Tag = r.Tag, DownloadUrl = asset.Url, Size = asset.Size, Page = r.Page };
            }

            if (best == null || best.Version <= Current)
            {
                Log.Info("Unboxed is up to date (" + Current + ").");
                return null;
            }
            Log.Info("Unboxed " + best.Version + " is available (" + best.Page + ").");
            return best;
        }

        private static Version ParseTag(string tag)
        {
            var t = (tag ?? "").Trim().TrimStart('v', 'V');
            var cut = t.IndexOfAny(new[] { '-', '+', ' ' });
            if (cut > 0) t = t.Substring(0, cut);
            Version v;
            if (!Version.TryParse(t, out v)) return null;
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }

        /// <summary>
        /// Downloads the new exe and puts it in place of the running one. Returns the path to start.
        /// The old exe stays as "Unboxed.exe.old" until the new one deletes it. Throws if anything is wrong.
        /// </summary>
        public static string Install(AppRelease release, Action<int> progress)
        {
            var exe = ExePath;
            var dir = Path.GetDirectoryName(exe);
            var fresh = exe + ".new";
            var old = exe + ".old";

            var uri = new Uri(release.DownloadUrl);
            if (uri.Scheme != Uri.UriSchemeHttps || !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Refused - the download is not on github.com: " + release.DownloadUrl);

            Log.Info("Downloading Unboxed " + release.Version + " to " + dir + "...");
            TryDelete(fresh);
            var req = (HttpWebRequest)WebRequest.Create(uri);
            req.UserAgent = "Unboxed/" + Program.Version;
            req.Timeout = 30000;
            req.ReadWriteTimeout = 60000;
            using (var resp = (HttpWebResponse)req.GetResponse())
            {
                var host = resp.ResponseUri.Host;
                if (resp.ResponseUri.Scheme != Uri.UriSchemeHttps ||
                    !(host.Equals("github.com", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("Refused - the download was sent to " + host);

                using (var input = resp.GetResponseStream())
                using (var output = File.Create(fresh))
                {
                    var total = resp.ContentLength > 0 ? resp.ContentLength : release.Size;
                    var buffer = new byte[81920];
                    long done = 0;
                    int read;
                    while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        output.Write(buffer, 0, read);
                        done += read;
                        if (total > 0 && progress != null) progress((int)Math.Min(100, done * 100 / total));
                    }
                }
            }

            // checks: the size GitHub lists, and that it really is Unboxed of the expected version
            var size = new FileInfo(fresh).Length;
            if (release.Size > 0 && size != release.Size)
            {
                TryDelete(fresh);
                throw new InvalidOperationException("The download is incomplete (" + size + " of " + release.Size + " bytes).");
            }
            AssemblyName name;
            try
            {
                name = AssemblyName.GetAssemblyName(fresh);
            }
            catch (Exception)
            {
                TryDelete(fresh);
                throw new InvalidOperationException("The downloaded file is not an Unboxed program.");
            }
            if (!string.Equals(name.Name, "Unboxed", StringComparison.OrdinalIgnoreCase) ||
                name.Version.Major != release.Version.Major || name.Version.Minor != release.Version.Minor ||
                name.Version.Build != release.Version.Build)
            {
                TryDelete(fresh);
                throw new InvalidOperationException("The downloaded file is " + name.Name + " " + name.Version + ", expected Unboxed " + release.Version + ".");
            }

            // swap: running exe -> .old, new -> exe (rolls back if the second step fails)
            TryDelete(old);
            File.Move(exe, old);
            try
            {
                File.Move(fresh, exe);
            }
            catch
            {
                File.Move(old, exe);
                throw;
            }
            Log.Info("Unboxed " + release.Version + " is in place; restarting.");
            return exe;
        }

        /// <summary>Starts the new exe. The caller then closes this window.</summary>
        public static void Restart(string exe)
        {
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) });
        }

        /// <summary>After an update: removes the previous exe once the old process has exited.</summary>
        public static void CleanupAfterUpdate()
        {
            string old;
            try { old = ExePath + ".old"; }
            catch { return; }
            if (!File.Exists(old)) return;
            var t = new System.Threading.Thread(() =>
            {
                for (var i = 0; i < 20 && File.Exists(old); i++)
                {
                    TryDelete(old);
                    System.Threading.Thread.Sleep(500);
                }
                if (!File.Exists(old)) Log.Info("Removed the previous version (" + Path.GetFileName(old) + ").");
            }) { IsBackground = true };
            t.Start();
        }

        private static void TryDelete(string file)
        {
            try { if (File.Exists(file)) File.Delete(file); } catch { }
        }
    }
}

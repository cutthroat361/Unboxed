using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace Unboxed
{
    public class InstallResult
    {
        public bool Ok;
        public bool RebootNeeded;
        public string Status;
        /// <summary>Programs that kept the app's files in use (the window offers to close them and retry).</summary>
        public List<string> Blockers;

        public static InstallResult Success(string status) { return new InstallResult { Ok = true, Status = status }; }
        public static InstallResult Fail(string status) { return new InstallResult { Ok = false, Status = status }; }
    }

    /// <summary>Installs one catalog package: winget first, then direct download, then the vendor web page.</summary>
    public static class PackageInstaller
    {
        // winget result codes we handle (see winget-cli doc/windows/package-manager/winget/returnCodes.md)
        private const int WingetNoApplicationsFound = unchecked((int)0x8A150014);
        private const int WingetUpdateNotApplicable = unchecked((int)0x8A15002B);
        private const int WingetAlreadyInstalled = unchecked((int)0x8A150061);
        private const int WingetRebootToFinish = unchecked((int)0x8A150109);

        public static InstallResult Install(PlanItem item, bool unattended)
        {
            var pkg = item.Package;

            if (!string.IsNullOrEmpty(pkg.Winget))
            {
                var winget = WingetLocator.Get();
                if (winget != null) return ViaWinget(winget, pkg, item.IsInstalled);
                Log.Warn(pkg.Name + ": winget is not available, trying other ways.");
            }

            if (!string.IsNullOrEmpty(pkg.Url))
            {
                if (unattended && string.IsNullOrEmpty(pkg.SilentArgs))
                    return InstallResult.Fail("Skipped - installer needs someone to click through it");
                return ViaDownload(pkg);
            }

            if (!string.IsNullOrEmpty(pkg.Page))
            {
                if (unattended)
                    return InstallResult.Fail("Skipped - manual download: " + pkg.Page);
                return OpenPage(pkg);
            }

            return InstallResult.Fail("No install method available");
        }

        // ---------------- winget ----------------

        private static InstallResult ViaWinget(string winget, CatalogPackage pkg, bool installed)
        {
            var source = string.IsNullOrEmpty(pkg.WingetSource) ? "winget" : pkg.WingetSource;
            var common = "--id \"" + pkg.Winget + "\" --exact --source " + source +
                         " --silent --accept-package-agreements --accept-source-agreements";

            if (installed)
            {
                Log.Info(pkg.Name + ": already installed, checking for an update (winget upgrade " + pkg.Winget + ")");
                var code = RunWinget(winget, "upgrade " + common + " --include-unknown");
                if (code == 0) return InstallResult.Success("Updated");
                if (code == WingetUpdateNotApplicable) return InstallResult.Success("Up to date");
                if (code == WingetRebootToFinish) return new InstallResult { Ok = true, RebootNeeded = true, Status = "Updated - restart needed" };
                if (code != WingetNoApplicationsFound)
                {
                    List<string> blockers;
                    var fail = InstallResult.Fail(Explain("Update failed", code, pkg, out blockers));
                    fail.Blockers = blockers;
                    return fail;
                }
                // winget does not see it as installed - do a normal install instead.
            }

            Log.Info(pkg.Name + ": installing (winget install " + pkg.Winget + ")");
            var rc = RunWinget(winget, "install " + common);
            if (rc == 0) return InstallResult.Success("Installed");
            if (rc == WingetAlreadyInstalled || rc == WingetUpdateNotApplicable) return InstallResult.Success("Already installed");
            if (rc == WingetRebootToFinish) return new InstallResult { Ok = true, RebootNeeded = true, Status = "Installed - restart needed" };
            if (rc == WingetNoApplicationsFound) return InstallResult.Fail("Not found in winget (" + pkg.Winget + ")");
            List<string> blocked;
            var failed = InstallResult.Fail(Explain("Install failed", rc, pkg, out blocked));
            failed.Blockers = blocked;
            return failed;
        }

        /// <summary>winget return codes that have a clear fix, in words.</summary>
        private static string Explain(string what, int code, CatalogPackage pkg, out List<string> blockers)
        {
            blockers = null;
            var app = Describe.ShortAppName(pkg.Name);
            switch ((uint)code)
            {
                case 0x8A150006: // the installer itself returned an error (often: its files are in use)
                case 0x8A150101: // package in use
                {
                    var folders = FileLocks.FoldersOf(pkg);
                    Log.Info("    Looking for programs that use " + app + " files in " + string.Join(", ", folders) + "...");
                    var holders = FileLocks.Find(folders);
                    var users = FileLocks.Names(holders);
                    if (users.Count == 0)
                    {
                        Log.Info("    No program found holding them.");
                        return what + " - close " + app + " if it is open, then try again (" + Hex(code) + ")";
                    }
                    if (holders.Any(h => !h.IsService)) blockers = users;
                    return what + " - " + FileLocks.Join(users) + " " + (users.Count == 1 ? "is" : "are") +
                           " using " + app + " files (" + Hex(code) + ")";
                }
                case 0x8A150102:
                    return what + " - another install was running, try again when it finishes (" + Hex(code) + ")";
                case 0x8A150104:
                    return what + " - not enough free disk space (" + Hex(code) + ")";
                case 0x8A150011:
                    return what + " - the download did not match its checksum, try again later (" + Hex(code) + ")";
                default:
                    return what + " (" + Hex(code) + ")";
            }
        }

        private static int RunWinget(string winget, string args)
        {
            return ProcessRunner.Run(winget, args, 45 * 60 * 1000, line =>
            {
                var t = line.Trim();
                if (t.Length < 4) return;                               // spinner characters
                if (t.IndexOf('█') >= 0 || t.IndexOf('▒') >= 0) return; // progress bars
                if (t.StartsWith("This application is licensed", StringComparison.OrdinalIgnoreCase) ||
                    t.StartsWith("Microsoft is not responsible", StringComparison.OrdinalIgnoreCase)) return; // winget boilerplate
                Log.Info("    " + t);
            });
        }

        private static string Hex(int code)
        {
            return code == -1 ? "timed out" : "code 0x" + ((uint)code).ToString("X8");
        }

        // ---------------- direct download ----------------

        private static InstallResult ViaDownload(CatalogPackage pkg)
        {
            Uri uri;
            if (!Uri.TryCreate(pkg.Url, UriKind.Absolute, out uri) || uri.Scheme != Uri.UriSchemeHttps)
                return InstallResult.Fail("Refused - download link is not https");

            var dir = Path.Combine(Path.GetTempPath(), "Unboxed");
            Directory.CreateDirectory(dir);
            var fileName = Path.GetFileName(uri.LocalPath);
            if (string.IsNullOrEmpty(fileName)) fileName = pkg.Id + ".exe";
            var file = Path.Combine(dir, fileName);

            try
            {
                Log.Info(pkg.Name + ": downloading " + pkg.Url);
                Download(pkg.Url, file);
            }
            catch (Exception ex)
            {
                return InstallResult.Fail("Download failed: " + ex.Message);
            }

            string signer;
            if (!SignatureCheck.IsTrusted(file, pkg.Publisher, out signer))
            {
                TryDelete(file);
                return InstallResult.Fail("Refused - installer signature check failed (" + signer + ")");
            }
            Log.Info(pkg.Name + ": signature OK (" + signer + ")");

            var isMsi = file.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
            var interactive = string.IsNullOrEmpty(pkg.SilentArgs);
            var exe = isMsi ? Path.Combine(Environment.SystemDirectory, "msiexec.exe") : file;
            var args = isMsi ? "/i \"" + file + "\" " + (pkg.SilentArgs ?? "") : (pkg.SilentArgs ?? "");

            Log.Info(pkg.Name + (interactive ? ": starting the installer - finish it in its own window" : ": installing silently"));
            int code;
            try
            {
                var psi = new ProcessStartInfo(exe, args) { UseShellExecute = interactive };
                using (var p = Process.Start(psi))
                {
                    if (p == null) return InstallResult.Fail("Installer did not start");
                    if (!p.WaitForExit(60 * 60 * 1000)) return InstallResult.Fail("Installer timed out");
                    code = p.ExitCode;
                }
            }
            catch (Exception ex)
            {
                return InstallResult.Fail("Installer did not start: " + ex.Message);
            }

            if (code == 0) return InstallResult.Success("Installed");
            if (code == 3010 || code == 1641) return new InstallResult { Ok = true, RebootNeeded = true, Status = "Installed - restart needed" };
            return InstallResult.Fail("Installer exit code " + code);
        }

        private static void Download(string url, string file)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Unboxed/" + Program.Version;
            req.Timeout = 30000;
            req.ReadWriteTimeout = 60000;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var input = resp.GetResponseStream())
            using (var output = File.Create(file))
            {
                var total = resp.ContentLength;
                var buffer = new byte[81920];
                long done = 0;
                int read, lastPct = -1;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    output.Write(buffer, 0, read);
                    done += read;
                    if (total > 0)
                    {
                        var pct = (int)(done * 100 / total);
                        if (pct / 20 != lastPct / 20)
                        {
                            lastPct = pct;
                            Log.Info("    " + pct + "% of " + (total / 1048576) + " MB");
                        }
                    }
                }
            }
        }

        private static void TryDelete(string file)
        {
            try { File.Delete(file); } catch { }
        }

        // ---------------- vendor page ----------------

        private static InstallResult OpenPage(CatalogPackage pkg)
        {
            Uri uri;
            if (!Uri.TryCreate(pkg.Page, UriKind.Absolute, out uri) || uri.Scheme != Uri.UriSchemeHttps)
                return InstallResult.Fail("Refused - page link is not https");
            try
            {
                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
                Log.Info(pkg.Name + ": opened " + uri.AbsoluteUri + " - download and run it from there.");
                return InstallResult.Success("Opened download page");
            }
            catch (Exception ex)
            {
                return InstallResult.Fail("Could not open " + pkg.Page + ": " + ex.Message);
            }
        }
    }

    /// <summary>Finds winget.exe - also when the per-user winget alias is missing (fresh installs, SYSTEM account).</summary>
    public static class WingetLocator
    {
        private static readonly object Sync = new object();
        private static bool _searched;
        private static string _path;

        public static string Get()
        {
            lock (Sync)
            {
                if (_searched) return _path;
                _searched = true;
                _path = Find();
                if (_path == null)
                {
                    Log.Info("winget not found - trying to register App Installer (common on fresh installs)...");
                    var ps = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
                    ProcessRunner.Run(ps,
                        "-NoProfile -ExecutionPolicy Bypass -Command \"Add-AppxPackage -RegisterByFamilyName -MainPackage Microsoft.DesktopAppInstaller_8wekyb3d8bbwe\"",
                        3 * 60 * 1000, line => { if (line.Trim().Length > 0) Log.Info("    " + line.Trim()); });
                    _path = Find();
                }
                if (_path == null)
                    Log.Warn("winget is not available. Update 'App Installer' from the Microsoft Store and run this again.");
                else
                    Log.Info("Using winget: " + _path);
                return _path;
            }
        }

        private static string Find()
        {
            var local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (!string.IsNullOrEmpty(local))
            {
                var alias = Path.Combine(local, @"Microsoft\WindowsApps\winget.exe");
                if (File.Exists(alias)) return alias;
            }

            try
            {
                var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
                var dirs = Directory.GetDirectories(root, "Microsoft.DesktopAppInstaller_*_8wekyb3d8bbwe");
                foreach (var d in dirs.OrderByDescending(VersionOf))
                {
                    var exe = Path.Combine(d, "winget.exe");
                    if (File.Exists(exe)) return exe;
                }
            }
            catch
            {
                // WindowsApps is locked down on some machines.
            }
            return null;
        }

        private static Version VersionOf(string dir)
        {
            var parts = Path.GetFileName(dir).Split('_');
            Version v;
            return parts.Length > 1 && Version.TryParse(parts[1], out v) ? v : new Version(0, 0);
        }
    }

    /// <summary>Checks the Authenticode signature with Windows' own check (Get-AuthenticodeSignature).</summary>
    public static class SignatureCheck
    {
        public static bool IsTrusted(string file, string expectedPublisher, out string signer)
        {
            signer = "unknown";
            var ps = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            var path = file.Replace("'", "''");
            var lines = new List<string>();
            var code = ProcessRunner.Run(ps,
                "-NoProfile -ExecutionPolicy Bypass -Command \"$s = Get-AuthenticodeSignature -LiteralPath '" + path + "'; " +
                "Write-Output $s.Status; if ($s.SignerCertificate) { Write-Output $s.SignerCertificate.Subject }\"",
                2 * 60 * 1000, line => { if (line.Trim().Length > 0) lines.Add(line.Trim()); });

            if (code != 0 || lines.Count == 0) { signer = "could not check"; return false; }
            var status = lines[0];
            signer = lines.Count > 1 ? lines[1] : "no certificate";
            if (!string.Equals(status, "Valid", StringComparison.OrdinalIgnoreCase))
            {
                signer = status + ", " + signer;
                return false;
            }
            if (!string.IsNullOrEmpty(expectedPublisher) &&
                signer.IndexOf(expectedPublisher, StringComparison.OrdinalIgnoreCase) < 0)
            {
                signer = "signed by '" + signer + "', expected '" + expectedPublisher + "'";
                return false;
            }
            return true;
        }
    }

    public static class ProcessRunner
    {
        /// <summary>Runs a console program hidden, streams its output, returns the exit code (-1 on timeout).</summary>
        public static int Run(string file, string args, int timeoutMs, Action<string> onLine)
        {
            var psi = new ProcessStartInfo(file, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            try
            {
                using (var p = new Process { StartInfo = psi })
                {
                    p.OutputDataReceived += (s, e) => { if (e.Data != null) onLine(e.Data); };
                    p.ErrorDataReceived += (s, e) => { if (e.Data != null) onLine(e.Data); };
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        return -1;
                    }
                    p.WaitForExit(); // let the async readers finish
                    return p.ExitCode;
                }
            }
            catch (Exception ex)
            {
                Log.Error("Could not run " + Path.GetFileName(file) + ": " + ex.Message);
                return -2;
            }
        }
    }
}

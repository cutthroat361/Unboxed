using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Unboxed
{
    /// <summary>A running program that keeps an app's files in use.</summary>
    public class LockHolder
    {
        public string Name;
        public int Pid;
        public long StartTime;   // FILETIME (UTC) from Restart Manager, 0 when unknown
        public string Exe;       // full path, used to open it again afterwards
        public bool IsService;
    }

    /// <summary>
    /// Which running programs keep an app's files in use, so an installer cannot replace them, and closing them.
    /// Uses the Windows Restart Manager (what installers use for "close these apps first"): it sees 64- and
    /// 32-bit programs and services, and can ask programs to close properly. Falls back to reading loaded modules.
    /// </summary>
    public static class FileLocks
    {
        private const int MaxFiles = 4000;

        /// <summary>The install folder of a package plus its catalog lockFolders.</summary>
        public static List<string> FoldersOf(CatalogPackage pkg)
        {
            var folders = new List<string> { InstalledApps.InstallFolder(pkg.DetectName) };
            if (pkg.LockFolders != null)
                folders.AddRange(pkg.LockFolders.Select(f => Environment.ExpandEnvironmentVariables(f ?? "")));
            return folders.Where(f => !string.IsNullOrEmpty(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Friendly names of the programs using files in these folders.</summary>
        public static List<string> ProgramsUsing(IEnumerable<string> folders)
        {
            return Names(Find(folders));
        }

        public static List<string> Names(IEnumerable<LockHolder> holders)
        {
            var names = new List<string>();
            foreach (var h in holders)
                if (!names.Contains(h.Name, StringComparer.OrdinalIgnoreCase)) names.Add(h.Name);
            return names;
        }

        /// <summary>"Google Chrome", "Google Chrome and NZXT CAM", "A, B and C".</summary>
        public static string Join(List<string> names)
        {
            if (names == null || names.Count == 0) return "";
            if (names.Count == 1) return names[0];
            return string.Join(", ", names.Take(names.Count - 1)) + " and " + names[names.Count - 1];
        }

        public static List<LockHolder> Find(IEnumerable<string> folders)
        {
            var dirs = folders.Where(f => !string.IsNullOrEmpty(f) && Directory.Exists(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (dirs.Count == 0) return new List<LockHolder>();

            var files = new List<string>();
            foreach (var d in dirs)
            {
                try
                {
                    files.AddRange(Directory.EnumerateFiles(d, "*.*", SearchOption.AllDirectories)
                        .Where(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                                    f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                                    f.EndsWith(".ax", StringComparison.OrdinalIgnoreCase) ||
                                    f.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                        .Take(MaxFiles - files.Count));
                }
                catch (Exception ex)
                {
                    Log.Warn("    Could not list " + d + ": " + ex.Message);
                }
                if (files.Count >= MaxFiles) break;
            }

            List<LockHolder> holders;
            try
            {
                holders = ViaRestartManager(files);
            }
            catch (Exception ex)
            {
                Log.Warn("    Restart Manager check failed (" + ex.Message + "), reading loaded modules instead.");
                holders = ViaModules(dirs);
            }
            foreach (var h in holders)
                Log.Info("    In use by: " + h.Name + (h.Exe != null ? " (" + Path.GetFileName(h.Exe) + ", pid " + h.Pid + ")" : " (pid " + h.Pid + ")") +
                         (h.IsService ? " [service]" : ""));
            return holders;
        }

        /// <summary>
        /// Asks the programs to close (like Windows does at sign-out), then ends the ones still running.
        /// Services are left alone. Returns the program files to open again afterwards.
        /// </summary>
        public static List<string> Close(List<LockHolder> holders)
        {
            var apps = holders.Where(h => !h.IsService && h.Pid > 0).ToList();
            var reopen = apps.Select(h => h.Exe).Where(e => !string.IsNullOrEmpty(e))
                             .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (apps.Count == 0) return reopen;
            Log.Info("Closing " + Join(Names(apps)) + "...");

            // 1. the proper way: Restart Manager sends them the same "please close" as a Windows sign-out
            var ids = apps.Where(h => h.StartTime != 0).Select(h => new RmUniqueProcess
            {
                ProcessId = h.Pid,
                ProcessStartTime = new System.Runtime.InteropServices.ComTypes.FILETIME
                {
                    dwLowDateTime = (int)(h.StartTime & 0xFFFFFFFF),
                    dwHighDateTime = (int)(h.StartTime >> 32)
                }
            }).ToArray();
            if (ids.Length > 0)
            {
                try
                {
                    uint session;
                    if (RmStartSession(out session, 0, new StringBuilder(64)) == 0)
                    {
                        try
                        {
                            if (RmRegisterResources(session, 0, null, (uint)ids.Length, ids, 0, null) == 0)
                            {
                                var rc = RmShutdown(session, 0, IntPtr.Zero);
                                if (rc != 0) Log.Info("    Not every program closed on request (Restart Manager " + rc + ").");
                            }
                        }
                        finally
                        {
                            RmEndSession(session);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log.Warn("    Restart Manager could not close them: " + ex.Message);
                }
            }

            // 2. whatever is still running: close its window, then end it
            foreach (var h in apps)
            {
                try
                {
                    using (var p = Process.GetProcessById(h.Pid))
                    {
                        if (p.HasExited) continue;
                        if (h.StartTime != 0 && Math.Abs(p.StartTime.ToFileTime() - h.StartTime) > 10000) continue; // pid reused
                        p.CloseMainWindow();
                        if (!p.WaitForExit(5000))
                        {
                            Log.Info("    " + h.Name + " (pid " + h.Pid + ") did not close - ending it.");
                            p.Kill();
                            p.WaitForExit(5000);
                        }
                    }
                }
                catch (ArgumentException)
                {
                    // already gone
                }
                catch (Exception ex)
                {
                    Log.Warn("    Could not close " + h.Name + ": " + ex.Message);
                }
            }
            Thread.Sleep(1500); // let Windows release the files
            return reopen;
        }

        /// <summary>
        /// Opens programs again as the signed-in user, not as administrator: explorer.exe (which runs without admin
        /// rights) starts them.
        /// </summary>
        public static void Reopen(List<string> exes)
        {
            if (exes == null) return;
            var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            foreach (var exe in exes)
            {
                try
                {
                    if (!File.Exists(exe)) continue;
                    Process.Start(new ProcessStartInfo(explorer, "\"" + exe + "\"") { UseShellExecute = false });
                    Log.Info("Opened again: " + exe);
                }
                catch (Exception ex)
                {
                    Log.Warn("Could not open " + exe + " again: " + ex.Message);
                }
            }
        }

        // ---------------- Restart Manager ----------------

        [StructLayout(LayoutKind.Sequential)]
        internal struct RmUniqueProcess
        {
            public int ProcessId;
            public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct RmProcessInfo
        {
            public RmUniqueProcess Process;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string AppName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string ServiceShortName;
            public int ApplicationType; // 3 = service
            public uint AppStatus;
            public uint TSSessionId;
            [MarshalAs(UnmanagedType.Bool)] public bool Restartable;
        }

        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        private static extern int RmStartSession(out uint sessionHandle, int flags, StringBuilder sessionKey);

        [DllImport("rstrtmgr.dll")]
        private static extern int RmEndSession(uint sessionHandle);

        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        private static extern int RmRegisterResources(uint sessionHandle, uint nFiles, string[] fileNames,
            uint nApplications, RmUniqueProcess[] applications, uint nServices, string[] serviceNames);

        [DllImport("rstrtmgr.dll")]
        private static extern int RmGetList(uint sessionHandle, out uint procInfoNeeded, ref uint procInfo,
            [In, Out] RmProcessInfo[] affectedApps, ref uint rebootReasons);

        [DllImport("rstrtmgr.dll")]
        private static extern int RmShutdown(uint sessionHandle, uint actionFlags, IntPtr statusCallback);

        private const int ErrorMoreData = 234;

        private static List<LockHolder> ViaRestartManager(List<string> files)
        {
            var holders = new List<LockHolder>();
            if (files.Count == 0) return holders;

            uint session;
            var rc = RmStartSession(out session, 0, new StringBuilder(64));
            if (rc != 0) throw new InvalidOperationException("RmStartSession " + rc);
            try
            {
                rc = RmRegisterResources(session, (uint)files.Count, files.ToArray(), 0, null, 0, null);
                if (rc != 0) throw new InvalidOperationException("RmRegisterResources " + rc);

                RmProcessInfo[] info = null;
                uint needed, count = 0, reasons = 0;
                for (var attempt = 0; attempt < 5; attempt++)
                {
                    rc = RmGetList(session, out needed, ref count, info, ref reasons);
                    if (rc == 0) break;
                    if (rc != ErrorMoreData) throw new InvalidOperationException("RmGetList " + rc);
                    info = new RmProcessInfo[needed];
                    count = needed;
                }
                if (rc != 0) throw new InvalidOperationException("RmGetList " + rc);

                var self = Process.GetCurrentProcess().Id;
                for (var i = 0; i < count && info != null; i++)
                {
                    var p = info[i];
                    if (p.Process.ProcessId == self) continue;
                    var name = (p.AppName ?? "").Trim();
                    if (name.Length == 0) name = (p.ServiceShortName ?? "").Trim();
                    if (name.Length == 0) name = "process " + p.Process.ProcessId;
                    holders.Add(new LockHolder
                    {
                        Name = name,
                        Pid = p.Process.ProcessId,
                        StartTime = ((long)(uint)p.Process.ProcessStartTime.dwHighDateTime << 32) | (uint)p.Process.ProcessStartTime.dwLowDateTime,
                        Exe = ExePath(p.Process.ProcessId),
                        IsService = p.ApplicationType == 3
                    });
                }
            }
            finally
            {
                RmEndSession(session);
            }
            return holders;
        }

        private static string ExePath(int pid)
        {
            try
            {
                using (var p = Process.GetProcessById(pid)) return p.MainModule.FileName;
            }
            catch
            {
                return null;
            }
        }

        // ---------------- fallback: loaded modules (64-bit programs only) ----------------

        private static List<LockHolder> ViaModules(List<string> dirs)
        {
            var holders = new List<LockHolder>();
            var prefixes = dirs.Select(d => d.TrimEnd('\\') + "\\").ToList();
            var self = Process.GetCurrentProcess().Id;
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == self || p.Id == 0 || p.Id == 4) continue;
                    var uses = false;
                    foreach (ProcessModule m in p.Modules)
                    {
                        var file = m.FileName;
                        if (file != null && prefixes.Any(x => file.StartsWith(x, StringComparison.OrdinalIgnoreCase))) { uses = true; break; }
                    }
                    if (!uses) continue;
                    string friendly = null, exe = null;
                    try
                    {
                        exe = p.MainModule.FileName;
                        friendly = p.MainModule.FileVersionInfo.FileDescription;
                    }
                    catch { }
                    if (string.IsNullOrWhiteSpace(friendly)) friendly = p.ProcessName;
                    holders.Add(new LockHolder { Name = friendly.Trim(), Pid = p.Id, Exe = exe });
                }
                catch
                {
                    // protected or 32-bit process, or it just exited
                }
                finally
                {
                    p.Dispose();
                }
            }
            return holders;
        }
    }
}

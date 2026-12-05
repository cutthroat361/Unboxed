using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Unboxed
{
    /// <summary>
    /// Which running programs keep an app's files in use, so an installer cannot replace them.
    /// Uses the Windows Restart Manager (the same thing installers use for "close these apps first"):
    /// it sees 64- and 32-bit programs and services. Falls back to reading loaded modules.
    /// </summary>
    public static class FileLocks
    {
        private const int MaxFiles = 4000;

        /// <summary>Friendly names of programs using .dll / .exe / .ax / .json files in these folders.</summary>
        public static List<string> ProgramsUsing(IEnumerable<string> folders)
        {
            var dirs = folders.Where(f => !string.IsNullOrEmpty(f) && Directory.Exists(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (dirs.Count == 0) return new List<string>();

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

            try
            {
                return ViaRestartManager(files);
            }
            catch (Exception ex)
            {
                Log.Warn("    Restart Manager check failed (" + ex.Message + "), reading loaded modules instead.");
                return ViaModules(dirs);
            }
        }

        // ---------------- Restart Manager ----------------

        [StructLayout(LayoutKind.Sequential)]
        private struct RmUniqueProcess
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

        private const int ErrorMoreData = 234;

        private static List<string> ViaRestartManager(List<string> files)
        {
            var names = new List<string>();
            if (files.Count == 0) return names;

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
                    var exe = ExeName(p.Process.ProcessId);
                    Log.Info("    In use by: " + name + (exe != null ? " (" + exe + ", pid " + p.Process.ProcessId + ")" : "") +
                             (p.ApplicationType == 3 ? " [service]" : ""));
                    if (!names.Contains(name, StringComparer.OrdinalIgnoreCase)) names.Add(name);
                }
            }
            finally
            {
                RmEndSession(session);
            }
            return names;
        }

        private static string ExeName(int pid)
        {
            try
            {
                using (var p = Process.GetProcessById(pid)) return p.ProcessName + ".exe";
            }
            catch
            {
                return null;
            }
        }

        // ---------------- fallback: loaded modules (64-bit programs only) ----------------

        private static List<string> ViaModules(List<string> dirs)
        {
            var names = new List<string>();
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
                    string friendly = null;
                    try { friendly = p.MainModule.FileVersionInfo.FileDescription; } catch { }
                    if (string.IsNullOrWhiteSpace(friendly)) friendly = p.ProcessName;
                    friendly = friendly.Trim();
                    Log.Info("    In use by: " + friendly + " (" + p.ProcessName + ".exe, pid " + p.Id + ")");
                    if (!names.Contains(friendly, StringComparer.OrdinalIgnoreCase)) names.Add(friendly);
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
            return names;
        }
    }
}

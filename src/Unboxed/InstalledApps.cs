using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace Unboxed
{
    /// <summary>Reads Programs and Features (64-bit, 32-bit and per-user) to see what is already installed.</summary>
    public static class InstalledApps
    {
        private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

        public static List<string> Load()
        {
            var names = new List<string>();
            Read(RegistryHive.LocalMachine, RegistryView.Registry64, names);
            Read(RegistryHive.LocalMachine, RegistryView.Registry32, names);
            Read(RegistryHive.CurrentUser, RegistryView.Default, names);
            ReadStoreApps(names);
            return names;
        }

        public static bool IsInstalled(List<string> displayNames, string detectName)
        {
            if (string.IsNullOrEmpty(detectName)) return false;
            foreach (var n in displayNames)
                if (n.IndexOf(detectName, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        /// <summary>
        /// The folder an installed app lives in (InstallLocation, else the folder of its uninstaller or icon), or null.
        /// </summary>
        public static string InstallFolder(string detectName)
        {
            if (string.IsNullOrEmpty(detectName)) return null;
            var views = new[]
            {
                new KeyValuePair<RegistryHive, RegistryView>(RegistryHive.LocalMachine, RegistryView.Registry64),
                new KeyValuePair<RegistryHive, RegistryView>(RegistryHive.LocalMachine, RegistryView.Registry32),
                new KeyValuePair<RegistryHive, RegistryView>(RegistryHive.CurrentUser, RegistryView.Default)
            };
            foreach (var v in views)
            {
                try
                {
                    using (var baseKey = RegistryKey.OpenBaseKey(v.Key, v.Value))
                    using (var key = baseKey.OpenSubKey(UninstallKey))
                    {
                        if (key == null) continue;
                        foreach (var sub in key.GetSubKeyNames())
                        {
                            using (var app = key.OpenSubKey(sub))
                            {
                                var name = app == null ? null : app.GetValue("DisplayName") as string;
                                if (string.IsNullOrEmpty(name) || name.IndexOf(detectName, StringComparison.OrdinalIgnoreCase) < 0) continue;
                                var folder = UsableFolder(app.GetValue("InstallLocation") as string)
                                             ?? UsableFolder(FolderOfExe(app.GetValue("UninstallString") as string))
                                             ?? UsableFolder(FolderOfExe(app.GetValue("DisplayIcon") as string));
                                if (folder != null) return folder;
                            }
                        }
                    }
                }
                catch { }
            }
            return null;
        }

        private static string FolderOfExe(string command)
        {
            if (string.IsNullOrWhiteSpace(command)) return null;
            var c = command.Trim();
            string path;
            if (c.StartsWith("\""))
            {
                var end = c.IndexOf('"', 1);
                path = end > 1 ? c.Substring(1, end - 1) : c.Trim('"');
            }
            else
            {
                var exe = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                path = exe > 0 ? c.Substring(0, exe + 4) : c.Split(',')[0];
            }
            try { return Path.GetDirectoryName(path); } catch { return null; }
        }

        /// <summary>Only real app folders: not Windows itself, not a drive root.</summary>
        private static string UsableFolder(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder)) return null;
            try
            {
                var f = Path.GetFullPath(folder.Trim().Trim('"')).TrimEnd('\\');
                var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');
                if (f.Length <= 3 || f.StartsWith(windows, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(f)) return null;
                return f;
            }
            catch { return null; }
        }

        /// <summary>
        /// Running programs that have files from this folder loaded - they keep an installer from replacing them.
        /// Example: browsers, Discord and Teams load OBS's virtual camera from the OBS folder.
        /// </summary>
        public static List<string> ProcessesUsing(string folder)
        {
            var names = new List<string>();
            if (string.IsNullOrEmpty(folder)) return names;
            var prefix = folder.TrimEnd('\\') + "\\";
            var self = Process.GetCurrentProcess().Id;
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == self || p.Id == 0 || p.Id == 4) continue;
                    var uses = false;
                    foreach (ProcessModule m in p.Modules)
                    {
                        if (m.FileName != null && m.FileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { uses = true; break; }
                    }
                    if (!uses) continue;
                    string friendly = null;
                    try { friendly = p.MainModule.FileVersionInfo.FileDescription; } catch { }
                    if (string.IsNullOrWhiteSpace(friendly)) friendly = p.ProcessName;
                    if (!names.Contains(friendly.Trim(), StringComparer.OrdinalIgnoreCase)) names.Add(friendly.Trim());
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

        // Store / MSIX apps (FURY CTRL, Claude, ...) - the key names are package full names,
        // e.g. "Publisher.AppName_1.2.3.0_x64__abcdef".
        private const string StorePackagesKey =
            @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";

        private static void ReadStoreApps(List<string> names)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(StorePackagesKey))
                {
                    if (key == null) return;
                    names.AddRange(key.GetSubKeyNames());
                }
            }
            catch (Exception ex)
            {
                Log.Warn("Could not read installed Store apps: " + ex.Message);
            }
        }

        private static void Read(RegistryHive hive, RegistryView view, List<string> names)
        {
            try
            {
                using (var baseKey = RegistryKey.OpenBaseKey(hive, view))
                using (var key = baseKey.OpenSubKey(UninstallKey))
                {
                    if (key == null) return;
                    foreach (var sub in key.GetSubKeyNames())
                    {
                        try
                        {
                            using (var app = key.OpenSubKey(sub))
                            {
                                var name = app == null ? null : app.GetValue("DisplayName") as string;
                                if (!string.IsNullOrEmpty(name)) names.Add(name);
                            }
                        }
                        catch { }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("Could not read installed programs (" + hive + "/" + view + "): " + ex.Message);
            }
        }
    }
}

using System;
using System.Collections.Generic;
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

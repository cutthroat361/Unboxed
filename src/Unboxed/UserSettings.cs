using Microsoft.Win32;

namespace Unboxed
{
    /// <summary>Choices the user makes in Settings, kept in HKCU\Software\Unboxed (next to the theme).</summary>
    internal static class UserSettings
    {
        private const string Key = @"Software\Unboxed";

        /// <summary>Ask GitHub for a newer Unboxed when the app starts. On unless the user turned it off.</summary>
        public static bool CheckForUpdatesOnStart
        {
            get { return GetBool("CheckForUpdates", true); }
            set { SetBool("CheckForUpdates", value); }
        }

        private static bool GetBool(string name, bool fallback)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(Key))
                {
                    var v = k == null ? null : k.GetValue(name);
                    if (v is int) return (int)v != 0;
                }
            }
            catch
            {
                // no access to the registry: use the default
            }
            return fallback;
        }

        private static void SetBool(string name, bool value)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(Key))
                {
                    if (k != null) k.SetValue(name, value ? 1 : 0, RegistryValueKind.DWord);
                }
            }
            catch
            {
                Log.Warn("Could not save the setting " + name + ".");
            }
        }
    }
}

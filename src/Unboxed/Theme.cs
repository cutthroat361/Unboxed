using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Unboxed
{
    /// <summary>Light and dark colour sets, the saved choice, and the Windows calls for a dark title bar and scrollbars.</summary>
    public sealed class Theme
    {
        public bool IsDark;
        public Color Back;        // window background
        public Color Surface;     // list and log background
        public Color Header;      // column headers
        public Color Text;
        public Color Dim;         // rows with nothing to do (contrast >= 4.5:1 on Surface)
        public Color Accent;      // category rows
        public Color Border;
        public Color Selection;
        public Color ButtonBack;
        public Color ButtonHover;
        public Color Primary;     // "Install selected" in dark mode
        public Color PrimaryHover;

        public static readonly Theme Light = new Theme
        {
            IsDark = false,
            Back = Color.FromArgb(243, 243, 243),
            Surface = Color.White,
            Header = Color.FromArgb(236, 236, 236),
            Text = Color.FromArgb(26, 26, 26),
            Dim = Color.FromArgb(110, 110, 110),
            Accent = Color.FromArgb(0, 95, 184),
            Border = Color.FromArgb(214, 214, 214),
            Selection = Color.FromArgb(204, 228, 247),
            ButtonBack = Color.FromArgb(251, 251, 251),
            ButtonHover = Color.FromArgb(229, 241, 251),
            Primary = Color.FromArgb(0, 103, 192),
            PrimaryHover = Color.FromArgb(0, 90, 168)
        };

        public static readonly Theme Dark = new Theme
        {
            IsDark = true,
            Back = Color.FromArgb(32, 32, 32),
            Surface = Color.FromArgb(43, 43, 43),
            Header = Color.FromArgb(52, 52, 52),
            Text = Color.FromArgb(240, 240, 240),
            Dim = Color.FromArgb(155, 155, 155),
            Accent = Color.FromArgb(96, 205, 255),
            Border = Color.FromArgb(70, 70, 70),
            Selection = Color.FromArgb(56, 74, 94),
            ButtonBack = Color.FromArgb(55, 55, 55),
            ButtonHover = Color.FromArgb(72, 72, 72),
            Primary = Color.FromArgb(0, 120, 212),
            PrimaryHover = Color.FromArgb(24, 136, 224)
        };

        // ---------- saved choice ----------

        private const string SettingsKey = @"Software\Unboxed";

        /// <summary>The user's saved choice; if there is none, follow the Windows app setting (Settings > Personalization > Colors).</summary>
        public static bool LoadDarkPreference()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(SettingsKey))
                {
                    var saved = k == null ? null : k.GetValue("Theme") as string;
                    if (saved == "dark") return true;
                    if (saved == "light") return false;
                }
                using (var p = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    var v = p == null ? null : p.GetValue("AppsUseLightTheme");
                    if (v is int) return (int)v == 0;
                }
            }
            catch
            {
                // no access to the registry - light it is
            }
            return false;
        }

        public static void SaveDarkPreference(bool dark)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(SettingsKey))
                {
                    if (k != null) k.SetValue("Theme", dark ? "dark" : "light");
                }
            }
            catch { }
        }

        // ---------- Windows bits: title bar and scrollbars ----------

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string appName, string idList);

        /// <summary>Dark title bar on Windows 10 20H1+ / Windows 11 (attribute 20), older Windows 10 builds (19).</summary>
        public static void ApplyTitleBar(IntPtr hwnd, bool dark)
        {
            int value = dark ? 1 : 0;
            try
            {
                if (DwmSetWindowAttribute(hwnd, 20, ref value, 4) != 0)
                    DwmSetWindowAttribute(hwnd, 19, ref value, 4);
            }
            catch { }
        }

        /// <summary>Dark or light scrollbars for a control that draws native ones (text box, grid scrollbars).</summary>
        public static void ApplyScrollbars(Control c, bool dark)
        {
            try
            {
                if (c != null && c.IsHandleCreated)
                    SetWindowTheme(c.Handle, dark ? "DarkMode_Explorer" : "Explorer", null);
            }
            catch { }
        }
    }
}

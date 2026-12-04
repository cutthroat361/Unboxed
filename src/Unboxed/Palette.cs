using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace Unboxed
{
    /// <summary>
    /// The light and dark colour sets. Every colour in the XAML is a DynamicResource with one of these keys,
    /// so switching theme is just replacing the brushes.
    /// </summary>
    public static class Palette
    {
        public static bool IsDark { get; private set; }

        /// <summary>Raised after the brushes were replaced (device tiles recolour themselves).</summary>
        public static event Action Changed;

        public static void Apply(bool dark)
        {
            IsDark = dark;
            var r = Application.Current.Resources;
            // key, dark, light
            Set(r, "Brush.Window", dark, "#0B0E14", "#F4F6FA");
            Set(r, "Brush.Sidebar", dark, "#0F131B", "#FFFFFF");
            Set(r, "Brush.SidebarBorder", dark, "#1E2531", "#E3E8EF");
            Set(r, "Brush.Card", dark, "#151A23", "#FFFFFF");
            Set(r, "Brush.CardBorder", dark, "#232A36", "#E3E8EF");
            Set(r, "Brush.CardHover", dark, "#1A2130", "#F7F9FC");
            Set(r, "Brush.Text", dark, "#E8ECF2", "#1E2533");
            Set(r, "Brush.TextStrong", dark, "#FFFFFF", "#0B1220");
            Set(r, "Brush.Text2", dark, "#9AA4B2", "#5B6576");
            Set(r, "Brush.Text3", dark, "#6B7585", "#8A94A6");
            Set(r, "Brush.Accent", dark, "#3B82F6", "#2563EB");
            Set(r, "Brush.AccentHover", dark, "#5591F8", "#1D4ED8");
            Set(r, "Brush.AccentPressed", dark, "#2563EB", "#1E40AF");
            Set(r, "Brush.AccentText", dark, "#60A5FA", "#1D4ED8");
            Set(r, "Brush.AccentSoft", dark, "#1A2740", "#EAF1FE");
            Set(r, "Brush.OnAccent", dark, "#FFFFFF", "#FFFFFF");
            Set(r, "Brush.IconTile", dark, "#1A2233", "#EDF2FB");
            Set(r, "Brush.NavActive", dark, "#1A2233", "#E8EFFD");
            Set(r, "Brush.NavHover", dark, "#141A26", "#F2F5FA");
            Set(r, "Brush.NavActiveText", dark, "#FFFFFF", "#1D4ED8");
            Set(r, "Brush.Banner", dark, "#121A2B", "#EEF4FF");
            Set(r, "Brush.BannerBorder", dark, "#23345A", "#C9D9FB");
            Set(r, "Brush.BannerText", dark, "#A9B8D0", "#3B4A66");
            Set(r, "Brush.Track", dark, "#1E2531", "#E3E8EF");
            Set(r, "Brush.SwitchOff", dark, "#2A3140", "#CBD3DF");
            Set(r, "Brush.SwitchThumbOff", dark, "#9AA4B2", "#FFFFFF");
            Set(r, "Brush.ButtonBorder", dark, "#2A3140", "#D5DCE6");
            Set(r, "Brush.ButtonHover", dark, "#1C2330", "#F2F5FA");
            Set(r, "Brush.ButtonPressed", dark, "#232B3A", "#E6EBF2");
            Set(r, "Brush.ScrollThumb", dark, "#2A3140", "#C5CDD8");
            Set(r, "Brush.ScrollThumbHover", dark, "#3A4354", "#A9B3C1");
            Set(r, "Brush.Input", dark, "#0F131B", "#F8FAFC");
            Set(r, "Brush.Warn.Bg", dark, "#1C1A12", "#FFFBEB");
            Set(r, "Brush.Warn.Border", dark, "#4A3B14", "#FDE68A");
            Set(r, "Brush.Warn.Text", dark, "#FCD34D", "#92400E");

            // status pills: background, text
            Set(r, "Pill.New.Bg", dark, "#293B82F6", "#DBEAFE");
            Set(r, "Pill.New.Fg", dark, "#93C5FD", "#1D4ED8");
            Set(r, "Pill.Update.Bg", dark, "#24F59E0B", "#FEF3C7");
            Set(r, "Pill.Update.Fg", dark, "#FBBF24", "#B45309");
            Set(r, "Pill.Ok.Bg", dark, "#2122C55E", "#DCFCE7");
            Set(r, "Pill.Ok.Fg", dark, "#4ADE80", "#15803D");
            Set(r, "Pill.Neutral.Bg", dark, "#2194A3B8", "#EEF2F6");
            Set(r, "Pill.Neutral.Fg", dark, "#CBD5E1", "#475569");
            Set(r, "Pill.Muted.Bg", dark, "#1494A3B8", "#F1F4F8");
            Set(r, "Pill.Muted.Fg", dark, "#9AA4B2", "#64748B");
            Set(r, "Pill.Fail.Bg", dark, "#24EF4444", "#FEE2E2");
            Set(r, "Pill.Fail.Fg", dark, "#F87171", "#B91C1C");

            var handler = Changed;
            if (handler != null) handler();
        }

        private static void Set(ResourceDictionary r, string key, bool dark, string darkHex, string lightHex)
        {
            var brush = new SolidColorBrush(Hex(dark ? darkHex : lightHex));
            brush.Freeze();
            r[key] = brush;
        }

        public static Color Hex(string hex)
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }

        /// <summary>A brand colour adjusted so a device icon reads well on the current background.</summary>
        public static SolidColorBrush TileForeground(Color brand)
        {
            var c = IsDark ? Mix(brand, Colors.White, 0.15) : Mix(brand, Colors.Black, 0.40);
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        public static SolidColorBrush TileBackground(Color brand)
        {
            var b = new SolidColorBrush(Color.FromArgb((byte)(IsDark ? 40 : 34), brand.R, brand.G, brand.B));
            b.Freeze();
            return b;
        }

        private static Color Mix(Color a, Color b, double t)
        {
            return Color.FromRgb(
                (byte)Math.Round(a.R + (b.R - a.R) * t),
                (byte)Math.Round(a.G + (b.G - a.G) * t),
                (byte)Math.Round(a.B + (b.B - a.B) * t));
        }

        // ---------- saved choice ----------

        private const string SettingsKey = @"Software\Unboxed";

        /// <summary>The saved choice; if there is none, follow the Windows app setting (Settings > Personalization > Colors).</summary>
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
                // no access to the registry
            }
            return true; // the new design is made dark-first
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

        // ---------- title bar ----------

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        private const int DwmaUseImmersiveDarkModeOld = 19; // Windows 10 before 20H1
        private const int DwmaUseImmersiveDarkMode = 20;
        private const int DwmaBorderColor = 34;             // Windows 11
        private const int DwmaCaptionColor = 35;
        private const int DwmaTextColor = 36;

        /// <summary>Dark or light title bar; on Windows 11 it also takes the sidebar colour so it blends in.</summary>
        public static void ApplyWindowChrome(Window window)
        {
            try
            {
                var hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd == IntPtr.Zero) return;
                int dark = IsDark ? 1 : 0;
                if (DwmSetWindowAttribute(hwnd, DwmaUseImmersiveDarkMode, ref dark, 4) != 0)
                    DwmSetWindowAttribute(hwnd, DwmaUseImmersiveDarkModeOld, ref dark, 4);

                int caption = ColorRef(Hex(IsDark ? "#0F131B" : "#FFFFFF"));
                int text = ColorRef(Hex(IsDark ? "#E8ECF2" : "#1E2533"));
                int border = ColorRef(Hex(IsDark ? "#1E2531" : "#E3E8EF"));
                DwmSetWindowAttribute(hwnd, DwmaCaptionColor, ref caption, 4); // ignored before Windows 11
                DwmSetWindowAttribute(hwnd, DwmaTextColor, ref text, 4);
                DwmSetWindowAttribute(hwnd, DwmaBorderColor, ref border, 4);
            }
            catch
            {
                // older Windows: plain title bar
            }
        }

        private static int ColorRef(Color c)
        {
            return c.R | (c.G << 8) | (c.B << 16);
        }
    }
}

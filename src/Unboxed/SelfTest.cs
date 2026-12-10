using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Unboxed
{
    /// <summary>
    /// "Unboxed.exe /selftest folder": builds the window with sample data, renders every screen to PNG files and exits.
    /// The GitHub build runs it, so a broken layout or a XAML error shows up before a release. Nothing is scanned or installed.
    /// </summary>
    public static class SelfTest
    {
        /// <summary>Set while the self-test runs: errors end the process instead of showing a message box.</summary>
        public static string Folder { get; private set; }
        private static string _current = "";

        /// <summary>Writes the error next to the screenshots and ends the process (nobody is there to click a dialog).</summary>
        public static void Fail(string message)
        {
            try { File.WriteAllText(Path.Combine(Folder ?? ".", "selftest-error.txt"), "While rendering '" + _current + "':\n" + message); } catch { }
            Environment.Exit(3);
        }

        public static int Run(string folder)
        {
            Folder = Path.GetFullPath(folder);
            // a stuck render must not hang the build
            var watchdog = new System.Threading.Thread(() =>
            {
                System.Threading.Thread.Sleep(120000);
                Fail("Timed out after 2 minutes.");
            }) { IsBackground = true };
            watchdog.Start();
            try
            {
                Directory.CreateDirectory(folder);
                // windows are created and closed one after another: closing the first must not end the app
                Program.CreateApplication().ShutdownMode = ShutdownMode.OnExplicitShutdown;

                Shot(folder, "overview-dark", true, 1280, 1640, w => { });
                Shot(folder, "overview-light", false, 1280, 1640, w => { });
                Shot(folder, "overview-narrow", true, 920, 2300, w => { });
                Shot(folder, "updating-dark", true, 1280, 860, DemoRun);
                Shot(folder, "updating-light", false, 1280, 860, DemoRun);
                Shot(folder, "done-dark", true, 1280, 860, w => DemoDone(w, false));
                Shot(folder, "confirm-close-light", false, 1280, 860, w => DemoDone(w, true));
                Shot(folder, "apps-dark", true, 1280, 1400, w => w.ShowPageForTest("apps"));
                Shot(folder, "settings-dark", true, 1280, 1080, w => { AppUpdateDemo(w); w.ShowPageForTest("settings"); });
                Shot(folder, "app-update-light", false, 1280, 860, AppUpdateDemo);
                Shot(folder, "activity-light", false, 1280, 760, w => w.ShowPageForTest("activity"));
                Shot(folder, "scanning-dark", true, 1280, 600, w => { w.Model.HasResults = false; w.Model.IsScanning = true; });

                // the README picture: the whole window with title bar and shadow, in both themes
                Framed(folder, "readme-dark", true, 1280, 1290);
                Framed(folder, "readme-light", false, 1280, 1290);

                File.WriteAllText(Path.Combine(folder, "selftest.txt"), "OK " + Program.Version + Environment.NewLine);
                return 0;
            }
            catch (Exception ex)
            {
                Log.Error("Self-test failed: " + ex);
                try { File.WriteAllText(Path.Combine(folder, "selftest-error.txt"), "While rendering '" + _current + "':\n" + ex); } catch { }
                return 3;
            }
        }

        private static void Layout(FrameworkElement root, int width, int height)
        {
            for (var pass = 0; pass < 2; pass++)
            {
                root.Measure(new Size(width, height));
                root.Arrange(new Rect(0, 0, width, height));
                root.UpdateLayout();
                Dispatcher.CurrentDispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background);
            }
        }

        private static void Save(Visual visual, int width, int height, string file)
        {
            var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(visual);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(rtb));
            using (var f = File.Create(file)) png.Save(f);
        }

        /// <summary>The Overview as a Windows 11 window: title bar, rounded corners, shadow, transparent around it.</summary>
        private static void Framed(string folder, string name, bool dark, int width, int height)
        {
            _current = name;
            File.AppendAllText(Path.Combine(folder, "selftest-progress.txt"), name + Environment.NewLine);
            Palette.Apply(dark);
            var w = new MainWindow(true);
            var sys = Profile();
            w.Present(sys, Plan(sys));
            w.Model.CanRescan = true;
            w.Model.CatalogText = "Device list up to date";
            var root = (FrameworkElement)w.Content;
            w.SetLayoutWidth(width - 232);
            Layout(root, width, height);
            var content = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            content.Render(root);
            content.Freeze();
            w.Close();

            var res = Application.Current.Resources;
            var text = (Brush)res["Brush.Text"];
            var bar = (Brush)res["Brush.Sidebar"];

            var caption = new Grid { Height = 32, Background = bar };
            caption.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            caption.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            caption.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = new Image { Width = 16, Height = 16, Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            using (var st = typeof(SelfTest).Assembly.GetManifestResourceStream("Unboxed.logo.png"))
            {
                if (st != null)
                {
                    var img = new BitmapImage();
                    img.BeginInit();
                    img.StreamSource = st;
                    img.CacheOption = BitmapCacheOption.OnLoad;
                    img.EndInit();
                    icon.Source = img;
                }
            }
            caption.Children.Add(icon);
            var title = new TextBlock
            {
                Text = "Unboxed " + Program.Version,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 12,
                Foreground = text,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(title, 1);
            caption.Children.Add(title);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var data in new[] { "M 0,5.5 H 10", "M 0.5,0.5 H 9.5 V 9.5 H 0.5 Z", "M 0,0 L 10,10 M 10,0 L 0,10" })
            {
                var cell = new Grid { Width = 46, Height = 32 };
                cell.Children.Add(new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse(data),
                    Stroke = text,
                    StrokeThickness = 1,
                    Width = 10,
                    Height = 10,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                });
                buttons.Children.Add(cell);
            }
            Grid.SetColumn(buttons, 2);
            caption.Children.Add(buttons);

            var body = new Grid { Width = width, Height = height + 32 };
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(height) });
            body.Children.Add(caption);
            var page = new Image { Source = content, Width = width, Height = height, Stretch = Stretch.None };
            Grid.SetRow(page, 1);
            body.Children.Add(page);
            body.Clip = new RectangleGeometry(new Rect(0, 0, width, height + 32), 7, 7);

            var frame = new Border
            {
                Child = body,
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Palette.Hex(dark ? "#2A3140" : "#C9D1DC")),
                Background = (Brush)res["Brush.Window"],
                Margin = new Thickness(48, 32, 48, 64),
                Effect = new DropShadowEffect { BlurRadius = 48, ShadowDepth = 14, Direction = 270, Opacity = dark ? 0.6 : 0.22, Color = Colors.Black }
            };
            var outer = new Grid { Background = Brushes.Transparent };
            outer.Children.Add(frame);
            var totalW = width + 2 + 96;
            var totalH = height + 32 + 2 + 96;
            Layout(outer, totalW, totalH);
            Save(outer, totalW, totalH, Path.Combine(folder, name + ".png"));
        }

        private static void Shot(string folder, string name, bool dark, int width, int height, Action<MainWindow> setup)
        {
            _current = name;
            File.AppendAllText(Path.Combine(folder, "selftest-progress.txt"), name + Environment.NewLine);
            Palette.Apply(dark);
            var w = new MainWindow(true);
            var sys = Profile();
            w.Present(sys, Plan(sys));
            w.Model.CanRescan = true;
            w.Model.CatalogText = "Device list up to date";
            setup(w);

            var root = (FrameworkElement)w.Content;
            w.SetLayoutWidth(width - 232);
            for (var pass = 0; pass < 2; pass++)
            {
                root.Measure(new Size(width, height));
                root.Arrange(new Rect(0, 0, width, height));
                root.UpdateLayout();
                Dispatcher.CurrentDispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background);
            }

            var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(rtb));
            using (var f = File.Create(Path.Combine(folder, name + ".png"))) png.Save(f);
            w.Close();
        }

        // ---------------- sample data (a gaming PC with a few updates) ----------------

        private static SystemProfile Profile()
        {
            var p = new SystemProfile
            {
                Manufacturer = "Gigabyte Technology Co., Ltd.",
                Model = "B650 AORUS ELITE AX ICE",
                BoardManufacturer = "Gigabyte Technology Co., Ltd.",
                BoardProduct = "B650 AORUS ELITE AX ICE",
                CpuName = "AMD Ryzen 7 7800X3D 8-Core Processor",
                CpuVendor = "AuthenticAMD",
                CpuCores = 8,
                CpuThreads = 16,
                OsCaption = "Microsoft Windows 11 Home",
                OsBuild = "26200"
            };
            p.Gpus.Add(new GpuInfo { Name = "NVIDIA GeForce RTX 4070 Ti SUPER", PciVendor = "10DE", DriverVersion = "32.0.15.8129" });
            p.Gpus.Add(new GpuInfo { Name = "AMD Radeon(TM) Graphics", PciVendor = "1002", DriverVersion = "32.0.21025.10" });
            for (var i = 0; i < 2; i++)
                p.Memory.Add(new MemoryModule { Manufacturer = "Kingston", PartNumber = "KF560C36-16", Capacity = 17179869184L, Speed = 6000 });
            p.Peripherals.Add(Dev("046D", "0AF7", "PRO X 2 LIGHTSPEED", "USB", "MEDIA", "AudioEndpoint", "HIDClass"));
            p.Peripherals.Add(Dev("1532", "00C0", "Razer Viper V3 Pro", "USB", "Mouse", "Keyboard", "HIDClass"));
            p.Peripherals.Add(Dev("1E71", "300E", "NZXT Kraken Base", "USB", "HIDClass"));
            p.Peripherals.Add(Dev("1E71", "2019", "NZXT RGB & Fan Controller", "USB", "HIDClass"));
            p.Peripherals.Add(Dev("3151", "4002", "Varmilo Keyboard", "USB", "Keyboard", "HIDClass"));
            p.Peripherals.Add(Dev("0A12", "1004", "HK Onyx Studio 7", "Bluetooth", "AudioEndpoint", "Bluetooth"));
            p.Peripherals.Add(Dev("054C", "0CE6", KnownDevices.Name("054C", "0CE6"), "Bluetooth", "HIDClass", "Bluetooth"));
            return p;
        }

        private static PeripheralDevice Dev(string vid, string pid, string name, string connection, params string[] classes)
        {
            var d = new PeripheralDevice { Vid = vid, Pid = pid, Name = name, Connection = connection, Present = true };
            foreach (var c in classes) d.Classes.Add(c);
            return d;
        }

        private static List<PlanItem> Plan(SystemProfile sys)
        {
            var plan = PlanBuilder.Build(CatalogLoader.Load(false), sys);
            // installed version, newest version (null = up to date); missing = not installed
            var state = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                { "vcredist-x64", new[] { "14.40.33816.0", "14.44.35211.0" } },
                { "logitech-ghub", new[] { "2025.3.69112", "2025.6.734455" } },
                { "nzxt-cam", new[] { "4.70.0", "4.71.1" } },
                { "razer-synapse", new[] { "self", null } },
                { "kingston-fury-ctrl", new[] { "self:2.0.66.0", null } },
                { "nvidia-app", new[] { "self", null } },
                { "amd-auto-detect", new[] { "", null } },
                { "gigabyte-control-center", new[] { "", null } },
                { "claude", new[] { "1.0.1", null } },
                { "discord", new[] { "1.0.9205", null } },
                { "google-chrome", new[] { "143.0.7499.40", null } },
                { "notepadpp", new[] { "8.8.8", null } },
                { "steam", new[] { "2.10.91.91", null } },
                { "telegram", new[] { "6.3.4", null } }
            };
            foreach (var item in plan)
            {
                string[] s;
                if (!state.TryGetValue(item.Package.Id, out s))
                {
                    item.IsInstalled = false;
                    item.Update = UpdateState.Unknown;
                    continue;
                }
                item.IsInstalled = true;
                if (s[0].StartsWith("self")) // installed outside winget, keeps itself up to date
                {
                    item.Update = UpdateState.SelfUpdating;
                    if (s[0].Length > 5) item.InstalledVersion = s[0].Substring(5);
                    continue;
                }
                if (!item.HasWinget || s[0] == "") { item.Update = UpdateState.NotTracked; continue; }
                item.InstalledVersion = s[0];
                item.AvailableVersion = s[1];
                item.Update = s[1] == null ? UpdateState.UpToDate : UpdateState.Available;
            }
            return plan;
        }

        private static void AppUpdateDemo(MainWindow w)
        {
            w.Model.AppUpdateTitle = "Unboxed 0.3.0 is available";
            w.Model.AppUpdateButton = "Update to 0.3.0";
            w.Model.HasAppUpdate = true;
        }

        private static void DemoRun(MainWindow w)
        {
            var chosen = w.Model.Devices.SelectMany(d => d.Apps).Concat(w.Model.Apps)
                .Where(v => v.WillRun).Select(v => v.Item).Distinct().ToList();
            w.PrepareRun(chosen, new RunOptions { RestorePoint = true, WindowsUpdateDrivers = true });
            w.OnStep("restore", StepState.Done, "Created, so these changes can be undone");
            w.OnStep("wu", StepState.Done, "No driver updates");
            var ordered = Runner.Order(chosen);
            if (ordered.Count > 0) w.OnStep(Runner.Key(ordered[0]), StepState.Done, "Updated");
            if (ordered.Count > 1) w.OnStep(Runner.Key(ordered[1]), StepState.Running, "Downloading Logitech G HUB 2025.6.734455 (412 MB)");
            w.AppendLogForTest("17:42:08 INFO  Restore point created.");
            w.AppendLogForTest("17:42:15 INFO  Windows Update: no driver updates offered.");
            w.Model.ShowDetails = true;
        }

        private static void DemoDone(MainWindow w, bool confirming)
        {
            var chosen = w.Model.Devices.SelectMany(d => d.Apps).Concat(w.Model.Apps)
                .Where(v => v.WillRun).Select(v => v.Item).Distinct().ToList();
            w.PrepareRun(chosen, new RunOptions { RestorePoint = true, WindowsUpdateDrivers = true });
            w.OnStep("restore", StepState.Done, "Created, so these changes can be undone");
            w.OnStep("wu", StepState.Done, "No driver updates");
            var ordered = Runner.Order(chosen);
            for (var i = 0; i < ordered.Count; i++)
                w.OnStep(Runner.Key(ordered[i]), i == 1 ? StepState.Failed : StepState.Done, i == 1 ? "Update failed - Google Chrome and NZXT CAM are using Logitech G HUB files (code 0x8A150006)" : "Updated");
            w.FinishRun(new RunSummary { Ok = ordered.Count + 1, Failed = 1, RebootNeeded = true });
            if (ordered.Count > 1)
                w.SetBlockersForTest(Runner.Key(ordered[1]), new List<string> { "Google Chrome", "NZXT CAM" }, confirming);
        }
    }
}

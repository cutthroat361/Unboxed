using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;

namespace Unboxed
{
    internal static class Program
    {
        public static string Version
        {
            get
            {
                var v = typeof(Program).Assembly.GetName().Version;
                return v.Major + "." + v.Minor + "." + v.Build;
            }
        }

        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int processId);

        [STAThread]
        private static int Main(string[] args)
        {
            Log.Init();
            Log.Info("Unboxed " + Version + " started" + (args.Length > 0 ? " with: " + string.Join(" ", args) : ""));

            var flags = new HashSet<string>(args.Select(a => a.TrimStart('/', '-').ToLowerInvariant()));

            // Renders every screen with sample data to PNG files and exits. Used by the GitHub build to check the UI.
            if (flags.Contains("selftest"))
            {
                var at = Array.FindIndex(args, a => a.TrimStart('/', '-').Equals("selftest", StringComparison.OrdinalIgnoreCase));
                var dir = at >= 0 && at + 1 < args.Length ? args[at + 1] : "screens";
                return SelfTest.Run(dir);
            }

            if (flags.Contains("auto") || flags.Contains("scan") || flags.Contains("help") || flags.Contains("?"))
            {
                AttachConsole(-1); // show output when started from cmd / PowerShell
                Log.LineWritten += line => { try { Console.WriteLine(line); } catch { } };
                if (flags.Contains("help") || flags.Contains("?"))
                {
                    Console.WriteLine();
                    Console.WriteLine("Unboxed.exe              open the window");
                    Console.WriteLine("Unboxed.exe /scan        list hardware and what would be installed, change nothing");
                    Console.WriteLine("Unboxed.exe /auto        install everything recommended without asking");
                    Console.WriteLine("  extra switches for /auto:  /apps (also popular apps)  /nowu (skip Windows Update drivers)");
                    Console.WriteLine("                             /norestore (no restore point)  /backup (export current drivers first)");
                    Console.WriteLine("Exit code: 0 = all done, 1 = something was not done, 2 = error. Log: %ProgramData%\\Unboxed\\logs");
                    return 0;
                }
                return RunCommandLine(flags);
            }

            var app = CreateApplication();
            Palette.Apply(Palette.LoadDarkPreference());
            app.Run(new MainWindow());
            return 0;
        }

        /// <summary>The WPF application with the shared styles (Styles.xaml) loaded.</summary>
        public static Application CreateApplication()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            var styles = (ResourceDictionary)Application.LoadComponent(new Uri("/Unboxed;component/Styles.xaml", UriKind.Relative));
            app.Resources.MergedDictionaries.Add(styles);
            app.DispatcherUnhandledException += (s, e) =>
            {
                Log.Error("Unexpected error: " + e.Exception);
                if (SelfTest.Folder != null)
                {
                    SelfTest.Fail("Unhandled error in the window: " + e.Exception);
                    return;
                }
                MessageBox.Show("Something went wrong: " + e.Exception.Message + "\n\nDetails are in the log:\n" + Log.FilePath,
                    "Unboxed", MessageBoxButton.OK, MessageBoxImage.Warning);
                e.Handled = true;
            };
            return app;
        }

        private static int RunCommandLine(HashSet<string> flags)
        {
            try
            {
                var sys = HardwareScanner.Scan();
                LogProfile(sys);
                if (sys.IsWine && !flags.Contains("scan"))
                {
                    Log.Warn("Nothing to install under Wine / CrossOver. Run Unboxed on real Windows.");
                    return 0;
                }
                var catalog = CatalogLoader.Load(true);
                var plan = PlanBuilder.Build(catalog, sys);

                Log.Info("Plan:");
                foreach (var item in plan)
                {
                    Log.Info("  " + (item.PreSelect ? "[x] " : "[ ] ") + item.Package.Name +
                             (item.IsInstalled ? " (installed)" : "") + " - " + item.ReasonText);
                }

                if (flags.Contains("scan"))
                {
                    Log.Info("Scan only - nothing was changed. Log: " + Log.FilePath);
                    return 0;
                }

                var chosen = plan.Where(i => i.PreSelect || (flags.Contains("apps") && i.Package.Category == "apps" && !i.IsInstalled))
                                 .ToList();
                foreach (var skipped in chosen.Where(i => !i.Package.CanRunUnattended))
                    Log.Info("Needs a person, skipped in /auto: " + skipped.Package.Name + " (" + (skipped.Package.Page ?? skipped.Package.Url) + ")");
                chosen = chosen.Where(i => i.Package.CanRunUnattended).ToList();

                var options = new RunOptions
                {
                    RestorePoint = !flags.Contains("norestore"),
                    BackupDrivers = flags.Contains("backup"),
                    WindowsUpdateDrivers = !flags.Contains("nowu"),
                    Unattended = true
                };
                var summary = Runner.Run(chosen, options, () => false, null);
                if (summary.RebootNeeded) Log.Warn("RESTART NEEDED to finish some installs.");
                Log.Info("Log file: " + Log.FilePath);
                return summary.Failed > 0 ? 1 : 0;
            }
            catch (Exception ex)
            {
                Log.Error("Stopped with an error: " + ex);
                return 2;
            }
        }

        public static void LogProfile(SystemProfile sys)
        {
            if (sys.IsWine) Log.Warn("Running under Wine / CrossOver - this is not real Windows.");
            if (sys.IsVirtualMachine) Log.Info("Virtual machine detected - GPU, chipset and PC maker suggestions are skipped (use the VM's guest tools).");
            Log.Info("System: " + sys.Manufacturer + " " + sys.Model + (sys.IsLaptop ? " (laptop/tablet)" : " (desktop)"));
            Log.Info("OS: " + sys.OsCaption + " build " + sys.OsBuild);
            Log.Info("Board: " + sys.BoardManufacturer + " " + sys.BoardProduct);
            Log.Info("CPU: " + sys.CpuName + " (" + sys.CpuVendor + ")");
            foreach (var g in sys.Gpus)
                Log.Info("GPU: " + g.Name + " [PCI " + g.PciVendor + "] driver " + g.DriverVersion);
            foreach (var m in sys.Memory)
                Log.Info("RAM: " + m.PartNumber + " (" + m.Manufacturer + ", " + (m.Capacity / 1073741824) + " GB" +
                         (m.Speed > 0 ? ", " + m.Speed + " MT/s" : "") + ")");
            Log.Info("USB / Bluetooth devices: " + sys.Peripherals.Count);
            foreach (var d in sys.Peripherals)
                Log.Info("  " + d + (d.Classes.Count > 0 ? " {" + string.Join(",", d.Classes) + "}" : ""));
            if (sys.Problems.Count == 0)
            {
                Log.Info("No devices with driver problems.");
            }
            else
            {
                Log.Warn("Devices with driver problems: " + sys.Problems.Count);
                foreach (var p in sys.Problems)
                    Log.Warn("  " + p.Name + " - " + HardwareScanner.ErrorCodeText(p.ErrorCode) + " [" + p.InstanceId + "]");
            }
            if (sys.VirtualProblems.Count > 0)
            {
                Log.Info("Virtual devices with a problem (from installed apps, not counted): " + sys.VirtualProblems.Count);
                foreach (var p in sys.VirtualProblems)
                    Log.Info("  " + p.Name + " - " + HardwareScanner.ErrorCodeText(p.ErrorCode) + " [" + p.InstanceId + "]");
            }
        }
    }
}

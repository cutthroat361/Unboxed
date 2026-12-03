using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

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

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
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
                Log.Info("RAM: " + m.PartNumber + " (" + m.Manufacturer + ")");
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
        }

        public static string Summary(SystemProfile sys)
        {
            var sb = new StringBuilder();
            if (sys.IsWine)
                sb.AppendLine("Running under Wine / CrossOver (macOS or Linux). Unboxed can only install drivers and apps on real Windows, so there is nothing to do here.");
            else if (sys.IsVirtualMachine)
                sb.AppendLine("Virtual machine: graphics, chipset and PC maker tools are skipped - install your VM's guest tools for those.");
            sb.AppendLine("PC: " + (sys.Manufacturer + " " + sys.Model).Trim() + (sys.IsLaptop ? "  (laptop / tablet)" : "  (desktop)") +
                          "     " + sys.OsCaption + " build " + sys.OsBuild);
            sb.AppendLine("CPU: " + sys.CpuName + "     Board: " + (sys.BoardManufacturer + " " + sys.BoardProduct).Trim());
            sb.AppendLine("GPU: " + (sys.Gpus.Count == 0 ? "none found" : string.Join(";  ", sys.Gpus.Select(g => g.Name))) +
                          (sys.Memory.Count == 0 ? "" : "     RAM: " + sys.Memory.Count + "x " +
                              string.Join(", ", sys.Memory.Select(m => m.PartNumber).Distinct())));

            var named = sys.Peripherals.Where(d => !d.Name.StartsWith("Device ", StringComparison.Ordinal))
                                       .Select(d => d.Name).Distinct().ToList();
            sb.Append("Devices: " + sys.Peripherals.Count + " USB / Bluetooth");
            if (named.Count > 0)
                sb.Append(" (" + string.Join(", ", named.Take(6)) + (named.Count > 6 ? ", ..." : "") + ")");
            sb.AppendLine();
            sb.Append(sys.Problems.Count == 0
                ? "Driver problems: none"
                : "Driver problems: " + sys.Problems.Count + " device(s) - Windows Update drivers will try to fix them (details in the log)");
            return sb.ToString();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace Unboxed
{
    public class RunOptions
    {
        public bool RestorePoint = true;
        public bool BackupDrivers;
        public bool WindowsUpdateDrivers = true;
        public bool Unattended;
    }

    public class RunSummary
    {
        public int Ok;
        public int Failed;
        public bool RebootNeeded;
        public List<string> Lines = new List<string>();
    }

    /// <summary>The install sequence shared by the window and the /auto command line mode.</summary>
    public static class Runner
    {
        public static RunSummary Run(List<PlanItem> items, RunOptions options, Func<bool> cancelRequested,
            Action<PlanItem, string> onStatus)
        {
            var summary = new RunSummary();
            if (onStatus == null) onStatus = (i, s) => { };

            if (options.RestorePoint)
                summary.Lines.Add(SafetyNet.CreateRestorePoint()
                    ? "[ok]   Restore point: created"
                    : "[--]   Restore point: not created (see log)");
            if (options.BackupDrivers && !cancelRequested())
            {
                var folder = SafetyNet.BackupDrivers();
                summary.Lines.Add(folder != null
                    ? "[ok]   Driver backup: " + folder
                    : "[--]   Driver backup: failed (see log)");
            }

            if (options.WindowsUpdateDrivers && !cancelRequested())
            {
                var wu = WindowsUpdateDrivers.Run(cancelRequested);
                Count(summary, "Windows Update drivers", wu);
            }

            var ordered = items
                .OrderBy(i => PlanBuilder.CategoryRank(i.Package.Category))
                .ThenBy(i => i.Package.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var item in ordered)
            {
                if (cancelRequested())
                {
                    onStatus(item, "Cancelled");
                    continue;
                }
                onStatus(item, "Working...");
                InstallResult r;
                try
                {
                    r = PackageInstaller.Install(item, options.Unattended);
                }
                catch (Exception ex)
                {
                    r = InstallResult.Fail("Error: " + ex.Message);
                }
                item.Status = r.Status;
                onStatus(item, r.Status);
                Count(summary, item.Package.Name, r);
            }

            Log.Info("---- Done: " + summary.Ok + " OK, " + summary.Failed + " not done" +
                     (summary.RebootNeeded ? ", restart needed" : "") + " ----");
            foreach (var line in summary.Lines) Log.Info("  " + line);
            return summary;
        }

        private static void Count(RunSummary summary, string name, InstallResult r)
        {
            if (r.Ok) summary.Ok++; else summary.Failed++;
            if (r.RebootNeeded) summary.RebootNeeded = true;
            summary.Lines.Add((r.Ok ? "[ok]   " : "[--]   ") + name + ": " + r.Status);
            if (r.Ok) Log.Info(name + ": " + r.Status);
            else Log.Warn(name + ": " + r.Status);
        }
    }
}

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

    public enum StepState { Waiting, Running, Done, Failed, Skipped }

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
        /// <summary>Step keys reported to onStep: "restore", "backup", "wu" and "pkg:" + package id.</summary>
        public static string Key(PlanItem item) { return "pkg:" + item.Package.Id; }

        /// <summary>The order packages are installed in: runtimes first, popular apps last.</summary>
        public static List<PlanItem> Order(IEnumerable<PlanItem> items)
        {
            return items
                .OrderBy(i => PlanBuilder.CategoryRank(i.Package.Category))
                .ThenBy(i => i.Package.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static RunSummary Run(List<PlanItem> items, RunOptions options, Func<bool> cancelRequested,
            Action<string, StepState, string> onStep)
        {
            var summary = new RunSummary();
            if (onStep == null) onStep = (k, st, d) => { };

            if (options.RestorePoint)
            {
                onStep("restore", StepState.Running, "Creating a restore point");
                var ok = SafetyNet.CreateRestorePoint();
                summary.Lines.Add(ok ? "[ok]   Restore point: created" : "[--]   Restore point: not created (see log)");
                onStep("restore", ok ? StepState.Done : StepState.Failed,
                    ok ? "Created, so these changes can be undone" : "Could not create one - details in the log");
            }

            if (options.BackupDrivers)
            {
                if (cancelRequested())
                {
                    onStep("backup", StepState.Skipped, "Stopped before this step");
                }
                else
                {
                    onStep("backup", StepState.Running, "Copying the current drivers");
                    var folder = SafetyNet.BackupDrivers();
                    summary.Lines.Add(folder != null ? "[ok]   Driver backup: " + folder : "[--]   Driver backup: failed (see log)");
                    onStep("backup", folder != null ? StepState.Done : StepState.Failed,
                        folder != null ? "Saved to " + folder : "Backup failed - details in the log");
                }
            }

            if (options.WindowsUpdateDrivers)
            {
                if (cancelRequested())
                {
                    onStep("wu", StepState.Skipped, "Stopped before this step");
                }
                else
                {
                    onStep("wu", StepState.Running, "Asking Windows Update for newer drivers");
                    var wu = WindowsUpdateDrivers.Run(cancelRequested);
                    Count(summary, "Windows Update drivers", wu);
                    onStep("wu", wu.Ok ? StepState.Done : StepState.Failed, wu.Status);
                }
            }

            foreach (var item in Order(items))
            {
                var key = Key(item);
                if (cancelRequested())
                {
                    item.Status = "Not started";
                    onStep(key, StepState.Skipped, "Stopped before this step");
                    continue;
                }
                onStep(key, StepState.Running, item.IsInstalled ? "Updating" : "Installing");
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
                item.Blockers = r.Blockers;
                Count(summary, item.Package.Name, r);
                onStep(key, r.Ok ? StepState.Done : StepState.Failed, r.Status);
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

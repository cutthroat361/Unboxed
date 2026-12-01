using System;
using System.IO;
using System.Management;

namespace Unboxed
{
    /// <summary>Restore point and driver backup before anything is changed.</summary>
    public static class SafetyNet
    {
        private const int DeviceDriverInstall = 10;  // RestorePointType
        private const int BeginSystemChange = 100;   // EventType

        public static bool CreateRestorePoint()
        {
            try
            {
                var drive = (Environment.GetEnvironmentVariable("SystemDrive") ?? "C:") + "\\";
                using (var sr = new ManagementClass(new ManagementScope(@"\\.\root\default"), new ManagementPath("SystemRestore"), null))
                {
                    // Turns System Restore on for the system drive if it is off (same as Enable-ComputerRestore).
                    try
                    {
                        var enableIn = sr.GetMethodParameters("Enable");
                        enableIn["Drive"] = drive;
                        sr.InvokeMethod("Enable", enableIn, null);
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("Could not make sure System Restore is on: " + ex.Message);
                    }

                    var inParams = sr.GetMethodParameters("CreateRestorePoint");
                    inParams["Description"] = "Unboxed " + DateTime.Now.ToString("yyyy-MM-dd HH:mm");
                    inParams["RestorePointType"] = DeviceDriverInstall;
                    inParams["EventType"] = BeginSystemChange;
                    var outParams = sr.InvokeMethod("CreateRestorePoint", inParams, null);
                    var rv = outParams == null ? null : outParams["ReturnValue"];
                    var code = rv == null ? -1 : Convert.ToInt64(rv);
                    if (code == 0)
                    {
                        Log.Info("Restore point created. (Windows skips it silently if one was made in the last 24 hours.)");
                        return true;
                    }
                    Log.Warn("Restore point was not created (code " + code + ").");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("Restore point failed: " + ex.Message);
                return false;
            }
        }

        /// <summary>Exports all third-party drivers with pnputil so they can be put back by hand.</summary>
        public static string BackupDrivers()
        {
            var folder = Path.Combine(Log.DataFolder, "DriverBackup", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            try
            {
                Directory.CreateDirectory(folder);
                Log.Info("Backing up current drivers to " + folder + " ...");
                var pnputil = Path.Combine(Environment.SystemDirectory, "pnputil.exe");
                var code = ProcessRunner.Run(pnputil, "/export-driver * \"" + folder + "\"", 30 * 60 * 1000, line => { });
                if (code == 0)
                {
                    Log.Info("Driver backup done. To restore one: pnputil /add-driver \"" + folder + "\\*.inf\" /subdirs /install");
                    return folder;
                }
                Log.Warn("Driver backup finished with code " + code + ".");
            }
            catch (Exception ex)
            {
                Log.Warn("Driver backup failed: " + ex.Message);
            }
            return null;
        }
    }
}

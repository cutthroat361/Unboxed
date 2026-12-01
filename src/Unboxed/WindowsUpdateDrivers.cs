using System;
using System.Collections.Generic;

namespace Unboxed
{
    /// <summary>
    /// Finds and installs driver updates from Windows Update through the Windows Update Agent COM API.
    /// This is the same driver channel Windows uses, so it covers chipset, network, audio, touchpad,
    /// card reader and other devices that have no vendor app.
    /// </summary>
    public static class WindowsUpdateDrivers
    {
        private const int ServerSelectionWindowsUpdate = 2; // ssWindowsUpdate - go online even on WSUS-managed PCs

        public static InstallResult Run(Func<bool> cancelRequested)
        {
            try
            {
                Type sessionType = Type.GetTypeFromProgID("Microsoft.Update.Session");
                Type collType = Type.GetTypeFromProgID("Microsoft.Update.UpdateColl");
                if (sessionType == null || collType == null)
                    return InstallResult.Fail("Windows Update API not available");

                dynamic session = Activator.CreateInstance(sessionType);
                session.ClientApplicationID = "Unboxed";

                dynamic searcher = session.CreateUpdateSearcher();
                searcher.ServerSelection = ServerSelectionWindowsUpdate;
                searcher.Online = true;

                Log.Info("Windows Update: searching for drivers (this can take a few minutes)...");
                dynamic result = searcher.Search("IsInstalled=0 and Type='Driver' and IsHidden=0");
                dynamic updates = result.Updates;
                int count = updates.Count;
                if (count == 0)
                {
                    Log.Info("Windows Update: no driver updates offered.");
                    return InstallResult.Success("No driver updates");
                }

                dynamic toDownload = Activator.CreateInstance(collType);
                var titles = new List<string>();
                for (int i = 0; i < count; i++)
                {
                    dynamic u = updates[i];
                    string title = u.Title;
                    titles.Add(title);
                    Log.Info("  found: " + title);
                    try { if (!(bool)u.EulaAccepted) u.AcceptEula(); } catch { }
                    toDownload.Add(u);
                }

                if (cancelRequested()) return InstallResult.Fail("Cancelled");

                Log.Info("Windows Update: downloading " + count + " driver(s)...");
                dynamic downloader = session.CreateUpdateDownloader();
                downloader.Updates = toDownload;
                downloader.Download();

                dynamic toInstall = Activator.CreateInstance(collType);
                for (int i = 0; i < count; i++)
                {
                    dynamic u = updates[i];
                    if ((bool)u.IsDownloaded) toInstall.Add(u);
                }
                int ready = toInstall.Count;
                if (ready == 0) return InstallResult.Fail("Driver downloads failed");

                if (cancelRequested()) return InstallResult.Fail("Cancelled");

                Log.Info("Windows Update: installing " + ready + " driver(s)...");
                dynamic installer = session.CreateUpdateInstaller();
                installer.Updates = toInstall;
                dynamic res = installer.Install();

                int ok = 0, failed = 0;
                for (int i = 0; i < ready; i++)
                {
                    dynamic r = res.GetUpdateResult(i);
                    int code = r.ResultCode; // 2 = succeeded, 3 = succeeded with errors, 4 = failed, 5 = aborted
                    dynamic u = toInstall[i];
                    string title = u.Title;
                    if (code == 2 || code == 3) { ok++; Log.Info("  installed: " + title); }
                    else { failed++; Log.Warn("  failed (" + code + "): " + title); }
                }

                bool reboot = false;
                try { reboot = (bool)res.RebootRequired; } catch { }

                var status = ok + " driver(s) installed" + (failed > 0 ? ", " + failed + " failed" : "");
                return new InstallResult { Ok = failed == 0, RebootNeeded = reboot, Status = status };
            }
            catch (Exception ex)
            {
                // Typical: 0x8024402C (no internet), 0x80240440 / policy blocks Windows Update.
                Log.Error("Windows Update driver step failed: " + ex.Message);
                return InstallResult.Fail("Windows Update error: " + ex.Message);
            }
        }
    }
}

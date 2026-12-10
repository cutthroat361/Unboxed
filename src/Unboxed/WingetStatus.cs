using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Unboxed
{
    /// <summary>One row of "winget list": the installed version and, when there is one, the newer version.</summary>
    public class WingetEntry
    {
        public string Id;
        public string Version;
        public string Available;
    }

    /// <summary>
    /// Asks winget which of the suggested apps are installed and which have an update, so the window can say
    /// "Up to date" or "Update available" instead of guessing.
    /// </summary>
    public static class WingetStatus
    {
        private static readonly Regex Ansi = new Regex(@"\x1B\[[0-9;?]*[A-Za-z]");
        private static readonly HashSet<string> Sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "winget", "msstore" };
        private const char Ellipsis = '…';

        /// <summary>Runs "winget list" once and returns the table rows. Null when winget is missing or fails.</summary>
        public static List<string> ListInstalled()
        {
            var winget = WingetLocator.Get();
            if (winget == null) return null;

            Log.Info("Checking for updates (winget list)...");
            var lines = new List<string>();
            var code = ProcessRunner.Run(winget, "list --accept-source-agreements", 2 * 60 * 1000, lines.Add);
            var rows = TableRows(lines);
            if (rows.Count == 0)
            {
                Log.Warn("Update check: winget list returned nothing usable (exit code " + code + ").");
                return null;
            }
            Log.Info("Update check: winget lists " + rows.Count + " installed apps.");
            return rows;
        }

        /// <summary>
        /// The table has Name, Id, Version, Available, Source columns. Names have spaces, so rows are read from the
        /// Id onwards; Match() finds our ids. Column titles are translated, so they are never used.
        /// </summary>
        public static List<string> TableRows(List<string> rawLines)
        {
            var result = new List<string>();
            var started = false;
            foreach (var raw in rawLines)
            {
                // the progress spinner writes "\r" without a new line - keep what comes after the last one
                var line = raw;
                var cr = line.LastIndexOf('\r');
                if (cr >= 0) line = line.Substring(cr + 1);
                line = Ansi.Replace(line, "").TrimEnd();

                if (!started)
                {
                    var t = line.Trim();
                    if (t.Length >= 10 && t.All(ch => ch == '-')) started = true;
                    continue;
                }
                if (line.Trim().Length == 0) continue;

                if (line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).Length < 2) continue;
                result.Add(line);
            }
            return result;
        }

        /// <summary>Sets IsInstalled / Update / versions on the plan items that have a winget id.</summary>
        public static void Apply(List<PlanItem> plan, List<string> rows)
        {
            foreach (var item in plan)
            {
                if (!item.HasWinget)
                {
                    // vendor download (e.g. NVIDIA App): winget cannot check it, but some keep themselves up to date
                    if (item.IsInstalled && item.Package.UpdatesItself) item.Update = UpdateState.SelfUpdating;
                    continue;
                }
                if (rows == null)
                {
                    item.Update = UpdateState.Unknown;
                    continue;
                }

                WingetEntry found = null;
                foreach (var row in rows)
                {
                    var e = Match(row, item.Package.Winget);
                    if (e != null) { found = e; break; }
                }

                if (found == null)
                {
                    if (!item.IsInstalled) { item.Update = UpdateState.Unknown; continue; }
                    // winget may still list the copy as a local entry (ARP\..., MSIX\...) with no source to update from
                    var local = LocalVersion(item, rows);
                    if (local != null) item.InstalledVersion = local;
                    if (item.Package.UpdatesItself)
                    {
                        item.Update = UpdateState.SelfUpdating;
                        Log.Info("  " + item.Package.Name + ": " + (local ?? "installed") +
                                 " (winget does not track this copy; the app updates itself)");
                    }
                    else
                    {
                        item.Update = UpdateState.NotTracked;
                        LogNearMatches(item, rows);
                    }
                    continue;
                }

                item.IsInstalled = true; // winget knows better than the registry name match
                item.InstalledVersion = found.Version;
                item.AvailableVersion = found.Available;
                item.Update = found.Available != null ? UpdateState.Available : UpdateState.UpToDate;
                Log.Info("  " + item.Package.Name + ": " + found.Version +
                         (found.Available != null ? " -> " + found.Available + " available" : " (up to date)"));
            }
        }

        /// <summary>
        /// Installed but not found under our id: log the rows that look related, so the catalog id can be fixed
        /// (winget sometimes lists an app under another id, e.g. "Google.Chrome.EXE").
        /// </summary>
        private static void LogNearMatches(PlanItem item, List<string> rows)
        {
            var id = item.Package.Winget;
            var dot = id.IndexOf('.');
            var hint = dot > 0 ? id.Substring(0, dot) : (item.Package.DetectName ?? id);
            var near = rows.Where(r => r.IndexOf(hint, StringComparison.OrdinalIgnoreCase) >= 0).Take(3).ToList();
            if (near.Count == 0 && !string.IsNullOrEmpty(item.Package.DetectName))
            {
                hint = item.Package.DetectName;
                near = rows.Where(r => r.IndexOf(hint, StringComparison.OrdinalIgnoreCase) >= 0).Take(3).ToList();
            }
            Log.Info("  " + item.Package.Name + ": installed, but winget does not list it as " + id +
                     (near.Count == 0 ? "" : " - rows with '" + hint + "': " + string.Join(" | ", near.Select(r => Regex.Replace(r.Trim(), @"\s{2,}", " ")))));
        }

        /// <summary>
        /// The version of a local winget row for this app: Id "ARP\Machine\X86\Google Chrome" or
        /// "MSIX\KingstonTechnologyCompany.FURYCTRL_2.0.66.0_neutral__..." - no source, so the last column is the version.
        /// Matched by the name column (starts with the app's detect name) or by the detect name inside the id.
        /// </summary>
        public static string LocalVersion(PlanItem item, List<string> rows)
        {
            var detect = item.Package.DetectName;
            if (string.IsNullOrEmpty(detect)) return null;
            var squashed = detect.Replace(" ", "");
            foreach (var row in rows)
            {
                var at = row.IndexOf(" ARP\\", StringComparison.OrdinalIgnoreCase);
                if (at < 0) at = row.IndexOf(" MSIX\\", StringComparison.OrdinalIgnoreCase);
                if (at < 0) continue;
                var name = row.Substring(0, at).Trim();
                var rest = row.Substring(at + 1);
                var byName = name.StartsWith(detect, StringComparison.OrdinalIgnoreCase);
                var byId = rest.Split(' ')[0].IndexOf(squashed, StringComparison.OrdinalIgnoreCase) >= 0;
                if (!byName && !byId) continue;
                var tokens = rest.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                var last = tokens[tokens.Length - 1];
                if (tokens.Length >= 2 && Regex.IsMatch(last, @"^\d[\w.+\-]*$")) return last;
            }
            return null;
        }

        /// <summary>Reads one table row if it is the row of the given id; otherwise null.</summary>
        public static WingetEntry Match(string line, string id)
        {
            var tokens = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            var at = -1;
            for (var i = 0; i < tokens.Count; i++)
            {
                var t = tokens[i];
                if (string.Equals(t, id, StringComparison.OrdinalIgnoreCase)) { at = i; break; }
                // newer variants of the same package: "Google.Chrome" -> "Google.Chrome.EXE"
                if (t.StartsWith(id + ".", StringComparison.OrdinalIgnoreCase)) { at = i; break; }
                // narrow tables cut long ids: "RazerInc.RazerInstaller.Syn…"
                if (t.Length > 6 && t[t.Length - 1] == Ellipsis &&
                    id.StartsWith(t.Substring(0, t.Length - 1), StringComparison.OrdinalIgnoreCase)) { at = i; break; }
            }
            if (at < 0) return null;

            // what follows the id: version, [available], [source]; "< 1.2" and "> 1.2" are one value
            var rest = new List<string>();
            for (var i = at + 1; i < tokens.Count; i++)
            {
                var t = tokens[i];
                if ((t == "<" || t == ">") && i + 1 < tokens.Count) { rest.Add(t + " " + tokens[i + 1]); i++; continue; }
                rest.Add(t);
            }
            if (rest.Count == 0) return null;

            if (rest.Count > 1 && Sources.Contains(rest[rest.Count - 1])) rest.RemoveAt(rest.Count - 1);
            return new WingetEntry
            {
                Id = id,
                Version = rest[0],
                Available = rest.Count > 1 ? rest[1] : null
            };
        }
    }
}

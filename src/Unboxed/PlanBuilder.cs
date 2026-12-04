using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Unboxed
{
    /// <summary>Turns "what is in this PC" + catalog rules into the list of things to install.</summary>
    public static class PlanBuilder
    {
        public static readonly string[] CategoryOrder = { "runtimes", "oem", "graphics", "chipset", "peripherals", "apps" };

        public static string CategoryTitle(string category)
        {
            switch ((category ?? "").ToLowerInvariant())
            {
                case "runtimes": return "Runtimes";
                case "oem": return "PC / laptop / motherboard maker";
                case "graphics": return "Graphics and drivers";
                case "chipset": return "CPU, chipset and memory";
                case "peripherals": return "Mice, keyboards, headsets and other devices";
                case "apps": return "Popular apps (optional)";
                default: return "Other";
            }
        }

        public static int CategoryRank(string category)
        {
            var i = Array.IndexOf(CategoryOrder, (category ?? "").ToLowerInvariant());
            return i < 0 ? CategoryOrder.Length : i;
        }

        public static List<PlanItem> Build(Catalog catalog, SystemProfile sys)
        {
            if (sys.IsWine)
            {
                Log.Warn("Running under Wine / CrossOver: drivers and vendor apps can only be installed on real Windows, so nothing is suggested.");
                return new List<PlanItem>();
            }

            var packages = (catalog.Packages ?? new List<CatalogPackage>())
                .Where(p => !string.IsNullOrEmpty(p.Id))
                .GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var items = new Dictionary<string, PlanItem>(StringComparer.OrdinalIgnoreCase);
            var rules = catalog.Rules ?? new List<CatalogRule>();

            // Devices (and brands) claimed by a specific rule. Fallback rules only apply to brands with no specific match,
            // so e.g. the G HUB virtual keyboard does not also suggest Logi Options+.
            var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var rule in rules.Where(r => !r.Fallback))
                Apply(rule, sys, packages, items, claimed, false);
            foreach (var rule in rules.Where(r => r.Fallback))
                Apply(rule, sys, packages, items, claimed, true);

            var installed = InstalledApps.Load();
            foreach (var item in items.Values)
                item.IsInstalled = InstalledApps.IsInstalled(installed, item.Package.DetectName);

            return items.Values
                .OrderBy(i => CategoryRank(i.Package.Category))
                .ThenBy(i => i.Recommended ? 0 : 1)
                .ThenBy(i => i.Package.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static void Apply(CatalogRule rule, SystemProfile sys, Dictionary<string, CatalogPackage> packages,
            Dictionary<string, PlanItem> items, HashSet<string> claimed, bool isFallbackPass)
        {
            CatalogPackage pkg;
            if (rule.Package == null || !packages.TryGetValue(rule.Package, out pkg))
            {
                Log.Warn("Catalog rule points to unknown package '" + rule.Package + "'");
                return;
            }

            if (!FormFactorOk(rule, sys)) return;

            // In a virtual machine the GPU, CPU, board, RAM and maker are virtual: their drivers come from the
            // VM's own guest tools. USB devices passed through to the VM and plain apps still count.
            var match = (rule.Match ?? "").ToLowerInvariant();
            if (sys.IsVirtualMachine && match != "usb" && match != "always") return;

            // (device key, name that goes into the reason text)
            var hits = new List<KeyValuePair<string, string>>();
            switch (match)
            {
                case "always":
                    hits.Add(Hit("always", ""));
                    break;

                case "system":
                    if (Rx(rule.VendorRegex, sys.Manufacturer) && Rx(rule.NameRegex, sys.Model))
                        hits.Add(Hit("system", (sys.Manufacturer + " " + sys.Model).Trim()));
                    break;

                case "board":
                    if (Rx(rule.VendorRegex, sys.BoardManufacturer) && Rx(rule.NameRegex, sys.BoardProduct))
                        hits.Add(Hit("board", (sys.BoardManufacturer + " " + sys.BoardProduct).Trim()));
                    break;

                case "cpu":
                    if (Rx(rule.VendorRegex, sys.CpuVendor) && Rx(rule.NameRegex, sys.CpuName))
                        hits.Add(Hit("cpu", sys.CpuName));
                    break;

                case "memory":
                    foreach (var m in sys.Memory)
                    {
                        if (string.IsNullOrEmpty(m.PartNumber)) continue;
                        if (!Rx(rule.VendorRegex, m.Manufacturer) || !Rx(rule.NameRegex, m.PartNumber)) continue;
                        hits.Add(Hit("memory", m.PartNumber));
                    }
                    break;

                case "gpu":
                    for (var g = 0; g < sys.Gpus.Count; g++)
                    {
                        var gpu = sys.Gpus[g];
                        if (!string.IsNullOrEmpty(rule.PciVendor) &&
                            !string.Equals(rule.PciVendor, gpu.PciVendor, StringComparison.OrdinalIgnoreCase)) continue;
                        if (!Rx(rule.NameRegex, gpu.Name)) continue;
                        hits.Add(Hit("gpu:" + g, gpu.Name));
                    }
                    break;

                case "usb":
                    foreach (var dev in sys.Peripherals)
                    {
                        if (!string.Equals(rule.Vid, dev.Vid, StringComparison.OrdinalIgnoreCase)) continue;
                        if (rule.Pids != null && rule.Pids.Count > 0 &&
                            !rule.Pids.Any(x => string.Equals(x, dev.Pid, StringComparison.OrdinalIgnoreCase))) continue;
                        if (!Rx(rule.NameRegex, dev.Name)) continue;
                        if (rule.Classes != null && rule.Classes.Count > 0 &&
                            !rule.Classes.Any(c => dev.Classes.Contains(c))) continue;
                        if (isFallbackPass && (claimed.Contains(dev.Key) || claimed.Contains("vid:" + dev.Vid))) continue;

                        if (!isFallbackPass) { claimed.Add(dev.Key); claimed.Add("vid:" + dev.Vid); }
                        hits.Add(Hit("usb:" + dev.Key, dev.Name));
                    }
                    break;

                default:
                    Log.Warn("Catalog rule for '" + rule.Package + "' has unknown match type '" + rule.Match + "'");
                    return;
            }

            if (hits.Count == 0) return;

            PlanItem item;
            if (!items.TryGetValue(pkg.Id, out item))
            {
                item = new PlanItem { Package = pkg };
                items[pkg.Id] = item;
            }
            if (!rule.Optional) item.Recommended = true;

            foreach (var hit in hits)
            {
                item.DeviceKeys.Add(hit.Key);
                var reason = string.IsNullOrEmpty(rule.Reason) ? hit.Value : rule.Reason.Replace("{name}", hit.Value);
                if (!item.Reasons.Contains(reason, StringComparer.OrdinalIgnoreCase))
                    item.Reasons.Add(reason);
            }
        }

        private static KeyValuePair<string, string> Hit(string key, string name)
        {
            return new KeyValuePair<string, string>(key, name);
        }

        private static bool FormFactorOk(CatalogRule rule, SystemProfile sys)
        {
            var ff = (rule.FormFactor ?? "").ToLowerInvariant();
            if (ff == "laptop") return sys.IsLaptop;
            if (ff == "desktop") return !sys.IsLaptop;
            return true;
        }

        /// <summary>Empty pattern always matches. A broken pattern never matches (and is logged).</summary>
        private static bool Rx(string pattern, string value)
        {
            if (string.IsNullOrEmpty(pattern)) return true;
            try
            {
                return Regex.IsMatch(value ?? "", pattern, RegexOptions.IgnoreCase);
            }
            catch (ArgumentException ex)
            {
                Log.Warn("Bad regex in catalog '" + pattern + "': " + ex.Message);
                return false;
            }
        }
    }
}

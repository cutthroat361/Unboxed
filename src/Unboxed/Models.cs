using System.Collections.Generic;
using System.Runtime.Serialization;

namespace Unboxed
{
    // ---------- Catalog (catalog/catalog.json) ----------

    [DataContract]
    public class Catalog
    {
        [DataMember(Name = "version")] public int Version { get; set; }
        [DataMember(Name = "updated")] public string Updated { get; set; }
        [DataMember(Name = "packages")] public List<CatalogPackage> Packages { get; set; }
        [DataMember(Name = "rules")] public List<CatalogRule> Rules { get; set; }
    }

    [DataContract]
    public class CatalogPackage
    {
        [DataMember(Name = "id")] public string Id { get; set; }
        [DataMember(Name = "name")] public string Name { get; set; }
        [DataMember(Name = "category")] public string Category { get; set; }
        [DataMember(Name = "description")] public string Description { get; set; }

        /// <summary>winget package id (preferred install method).</summary>
        [DataMember(Name = "winget")] public string Winget { get; set; }
        /// <summary>winget source, "winget" (default) or "msstore".</summary>
        [DataMember(Name = "wingetSource")] public string WingetSource { get; set; }

        /// <summary>Direct https download of an installer (second choice).</summary>
        [DataMember(Name = "url")] public string Url { get; set; }
        /// <summary>Silent switches for the direct download. Empty = run the installer with its own window.</summary>
        [DataMember(Name = "silentArgs")] public string SilentArgs { get; set; }
        /// <summary>Text that must appear in the installer's code-signing certificate subject.</summary>
        [DataMember(Name = "publisher")] public string Publisher { get; set; }

        /// <summary>Vendor web page, opened in the browser when nothing else works (last choice).</summary>
        [DataMember(Name = "page")] public string Page { get; set; }

        /// <summary>Substring of the DisplayName in Programs and Features, used to tell if it is installed.</summary>
        [DataMember(Name = "detectName")] public string DetectName { get; set; }

        /// <summary>
        /// Extra folders whose files the installer needs (besides the install folder), e.g. OBS's game capture hook in
        /// %ProgramData%\obs-studio-hook. Environment variables are expanded. Used to name the programs to close.
        /// </summary>
        [DataMember(Name = "lockFolders")] public List<string> LockFolders { get; set; }

        /// <summary>
        /// The app keeps itself up to date (own updater or the Microsoft Store). When winget cannot track the installed
        /// copy, Unboxed shows "Updates itself" instead of a plain "Installed" and does not offer a winget update.
        /// </summary>
        [DataMember(Name = "updatesItself")] public bool UpdatesItself { get; set; }

        public string SourceLabel
        {
            get
            {
                if (!string.IsNullOrEmpty(Winget)) return "winget";
                if (!string.IsNullOrEmpty(Url)) return string.IsNullOrEmpty(SilentArgs) ? "Download (opens installer)" : "Download";
                if (!string.IsNullOrEmpty(Page)) return "Vendor web page";
                return "?";
            }
        }

        /// <summary>True when the install can run with nobody at the keyboard.</summary>
        public bool CanRunUnattended
        {
            get
            {
                // Microsoft Store installs need a signed-in user, so they are skipped when nobody is there to see them.
                if (!string.IsNullOrEmpty(Winget))
                    return !string.Equals(WingetSource, "msstore", System.StringComparison.OrdinalIgnoreCase);
                if (!string.IsNullOrEmpty(Url) && !string.IsNullOrEmpty(SilentArgs)) return true;
                return false;
            }
        }
    }

    [DataContract]
    public class CatalogRule
    {
        [DataMember(Name = "package")] public string Package { get; set; }
        /// <summary>usb, gpu, cpu, board, system, memory, always</summary>
        [DataMember(Name = "match")] public string Match { get; set; }
        [DataMember(Name = "vid")] public string Vid { get; set; }
        [DataMember(Name = "pids")] public List<string> Pids { get; set; }
        [DataMember(Name = "nameRegex")] public string NameRegex { get; set; }
        [DataMember(Name = "classes")] public List<string> Classes { get; set; }
        [DataMember(Name = "pciVendor")] public string PciVendor { get; set; }
        [DataMember(Name = "vendorRegex")] public string VendorRegex { get; set; }
        /// <summary>"laptop" or "desktop" - empty means both.</summary>
        [DataMember(Name = "formFactor")] public string FormFactor { get; set; }
        [DataMember(Name = "fallback")] public bool Fallback { get; set; }
        [DataMember(Name = "optional")] public bool Optional { get; set; }
        [DataMember(Name = "reason")] public string Reason { get; set; }
    }

    // ---------- What the scanner found ----------

    public class PeripheralDevice
    {
        public string Vid;
        public string Pid;
        public string Name;
        public string Connection; // USB or Bluetooth
        /// <summary>False for paired / remembered devices that are not connected right now.</summary>
        public bool Present;
        public HashSet<string> Classes = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        public string Key { get { return Vid + ":" + Pid; } }
        public override string ToString() { return Name + " [" + Connection + " " + Key + "]"; }
    }

    public class GpuInfo
    {
        public string Name;
        public string PciVendor;
        public string DriverVersion;
    }

    public class MemoryModule
    {
        public string Manufacturer;
        public string PartNumber;
        public long Capacity;  // bytes
        public int Speed;      // MT/s, 0 when unknown
    }

    public class ProblemDevice
    {
        public string Name;
        public string InstanceId;
        public string Class;
        public int ErrorCode;
    }

    public class SystemProfile
    {
        public string Manufacturer = "";
        public string Model = "";
        public string BoardManufacturer = "";
        public string BoardProduct = "";
        public string CpuName = "";
        public string CpuVendor = "";
        public int CpuCores;
        public int CpuThreads;
        public string OsCaption = "";
        public string OsBuild = "";
        public bool IsLaptop;
        /// <summary>Running under Wine / CrossOver (macOS, Linux): the hardware Windows sees is not real.</summary>
        public bool IsWine;
        /// <summary>VMware, VirtualBox, Hyper-V, Parallels, QEMU...: GPU, chipset and maker are virtual.</summary>
        public bool IsVirtualMachine;
        public List<GpuInfo> Gpus = new List<GpuInfo>();
        public List<MemoryModule> Memory = new List<MemoryModule>();
        public List<PeripheralDevice> Peripherals = new List<PeripheralDevice>();
        public List<ProblemDevice> Problems = new List<ProblemDevice>();
        /// <summary>
        /// Software devices (SWD\..., ROOT\...) with a problem. They come from installed apps (virtual gamepads, audio,
        /// VPN adapters), Windows Update has no driver for them, so they are logged but not counted as driver problems.
        /// </summary>
        public List<ProblemDevice> VirtualProblems = new List<ProblemDevice>();
    }

    // ---------- The install plan shown to the user ----------

    /// <summary>What winget says about an installed app.</summary>
    public enum UpdateState
    {
        Unknown,     // not checked (no winget, or the check failed)
        Checking,
        UpToDate,
        Available,
        NotTracked,  // installed, but winget does not know it (vendor installer, own updater)
        SelfUpdating // installed, winget does not track it, and the app updates itself
    }

    public class PlanItem
    {
        public CatalogPackage Package;
        public List<string> Reasons = new List<string>();
        public bool Recommended;
        public bool IsInstalled;
        public string Status = "";

        /// <summary>
        /// Which hardware the item was suggested for: "gpu:0", "cpu", "board", "system", "memory",
        /// "usb:046D:0AF7", "always". The window uses it to put the app on the right device card.
        /// </summary>
        public HashSet<string> DeviceKeys = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);

        public UpdateState Update = UpdateState.Unknown;
        /// <summary>After a failed install: programs that kept its files in use.</summary>
        public List<string> Blockers;
        public string InstalledVersion;
        public string AvailableVersion;

        public bool HasWinget { get { return !string.IsNullOrEmpty(Package.Winget); } }

        /// <summary>Ticked in the window once the update check has run (or failed).</summary>
        public bool DefaultSelected
        {
            get
            {
                if (Update == UpdateState.Available) return true;
                if (Update == UpdateState.Checking) return !IsInstalled && Recommended;
                if (IsInstalled && (Update == UpdateState.UpToDate || Update == UpdateState.NotTracked || Update == UpdateState.SelfUpdating)) return false;
                return PreSelect;
            }
        }

        public string ReasonText { get { return string.Join("; ", Reasons); } }

        /// <summary>
        /// Ticked by default:
        /// - recommended items, unless already installed with no winget id (vendor page / own installer -
        ///   nothing to update from here, those apps update themselves);
        /// - optional hardware items the person already uses and winget can update (e.g. FURY CTRL).
        /// Popular apps are never ticked automatically.
        /// </summary>
        public bool PreSelect
        {
            get
            {
                var updatable = !string.IsNullOrEmpty(Package.Winget);
                if (IsInstalled && !updatable) return false;
                if (Recommended) return true;
                return IsInstalled && updatable &&
                       !string.Equals(Package.Category, "apps", System.StringComparison.OrdinalIgnoreCase);
            }
        }
    }
}

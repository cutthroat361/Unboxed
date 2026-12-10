using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;

namespace Unboxed
{
    public abstract class Observable : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        protected void Raise(string name)
        {
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(name));
        }

        protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            Raise(name);
            return true;
        }
    }

    public static class Icons
    {
        /// <summary>A device or UI icon from Styles.xaml ("Icon.Mouse" etc.), 24 x 24 units, drawn as a stroke.</summary>
        public static Geometry Get(string name)
        {
            var app = Application.Current;
            var g = app == null ? null : app.TryFindResource("Icon." + name) as Geometry;
            if (g == null && app != null) g = app.TryFindResource("Icon.Device") as Geometry;
            return g;
        }
    }

    /// <summary>One suggested driver tool or app: on device cards, as a popular-app chip and in the Apps list.</summary>
    public class ItemVM : Observable
    {
        public readonly PlanItem Item;
        private bool _selected;
        private bool _touched;
        private bool _locked;
        private StepState? _runState;
        private string _runText;

        public event Action SelectionChanged;

        public ItemVM(PlanItem item)
        {
            Item = item;
            _selected = item.DefaultSelected;
        }

        public string Name { get { return Item.Package.Name; } }
        public string ShortName { get { return Describe.ShortAppName(Item.Package.Name); } }

        public string Initial
        {
            get
            {
                var n = ShortName.Trim();
                return n.Length > 0 ? n.Substring(0, 1).ToUpperInvariant() : "?";
            }
        }

        public string Reason { get { return Item.ReasonText; } }

        public string Method
        {
            get
            {
                var p = Item.Package;
                if (!string.IsNullOrEmpty(p.Winget))
                    return string.Equals(p.WingetSource, "msstore", StringComparison.OrdinalIgnoreCase) ? "Microsoft Store" : "winget";
                if (!string.IsNullOrEmpty(p.Url)) return string.IsNullOrEmpty(p.SilentArgs) ? "Installer window" : "Download";
                if (!string.IsNullOrEmpty(p.Page)) return "Download page";
                return "";
            }
        }

        public string Tip
        {
            get
            {
                var lines = new List<string>();
                if (!string.IsNullOrEmpty(Item.Package.Description)) lines.Add(Item.Package.Description);
                if (!string.IsNullOrEmpty(Item.InstalledVersion))
                    lines.Add("Installed: " + Item.InstalledVersion +
                              (string.IsNullOrEmpty(Item.AvailableVersion) ? "" : ", newest: " + Item.AvailableVersion));
                if (_runState.HasValue && !string.IsNullOrEmpty(Item.Status)) lines.Add("Result: " + Item.Status);
                return lines.Count == 0 ? null : string.Join("\n", lines);
            }
        }

        public bool IsSelected
        {
            get { return _selected; }
            set
            {
                if (!Set(ref _selected, value)) return;
                _touched = true;
                Raise("WillRun");
                var h = SelectionChanged;
                if (h != null) h();
            }
        }

        /// <summary>After the update check: pick the default again, unless the person already changed it.</summary>
        public void ResetSelection()
        {
            if (!_touched) _selected = Item.DefaultSelected;
            Refresh();
        }

        /// <summary>new, update, ok, installed, checking, queued, working, done, failed, muted - the pill colour.</summary>
        public string StatusKind
        {
            get
            {
                if (_runState.HasValue)
                {
                    switch (_runState.Value)
                    {
                        case StepState.Waiting: return "queued";
                        case StepState.Running: return "working";
                        case StepState.Done: return "done";
                        case StepState.Failed: return "failed";
                        default: return "muted";
                    }
                }
                switch (Item.Update)
                {
                    case UpdateState.Checking: return Item.IsInstalled ? "checking" : "new";
                    case UpdateState.Available: return "update";
                    case UpdateState.UpToDate: return "ok";
                    case UpdateState.SelfUpdating: return "self";
                }
                return Item.IsInstalled ? "installed" : "new";
            }
        }

        public string StatusText
        {
            get
            {
                if (_runState.HasValue) return _runText;
                switch (StatusKind)
                {
                    case "checking": return "Checking";
                    case "update": return "Update available";
                    case "ok": return "Up to date";
                    case "self": return "Updates itself";
                    case "installed": return "Installed";
                    default: return "Not installed";
                }
            }
        }

        public bool IsActionable
        {
            get
            {
                if (_locked || _runState.HasValue) return false;
                var k = StatusKind;
                if (k == "new" || k == "update") return true;
                // the update check could not run: offer the update like before (winget says if there is none)
                return k == "installed" && Item.Update == UpdateState.Unknown && Item.HasWinget;
            }
        }

        public bool NotActionable { get { return !IsActionable; } }
        public bool WillRun { get { return IsSelected && IsActionable; } }

        public void Lock(bool locked)
        {
            _locked = locked;
            Refresh();
        }

        public void SetRun(StepState state, string status)
        {
            _runState = state;
            switch (state)
            {
                case StepState.Waiting: _runText = "Waiting"; break;
                case StepState.Running: _runText = Item.IsInstalled ? "Updating" : "Installing"; break;
                case StepState.Failed: _runText = "Not done"; break;
                case StepState.Skipped: _runText = "Not started"; break;
                default: _runText = Describe.ShortStatus(status); break;
            }
            Refresh();
        }

        public void Refresh()
        {
            Raise("IsSelected");
            Raise("StatusKind");
            Raise("StatusText");
            Raise("IsActionable");
            Raise("NotActionable");
            Raise("WillRun");
            Raise("Tip");
        }
    }

    public class DeviceVM : Observable
    {
        private Brush _tileBg, _tileFg;

        public string Name { get; set; }
        public string Kind { get; set; }
        public Geometry Icon { get; set; }
        public Color Brand { get; set; }
        public int Order { get; set; }
        public List<ItemVM> Apps { get; set; }

        public bool HasApps { get { return Apps != null && Apps.Count > 0; } }
        public bool NoApps { get { return !HasApps; } }

        public Brush TileBg { get { return _tileBg; } }
        public Brush TileFg { get { return _tileFg; } }

        public void Recolor()
        {
            _tileBg = Palette.TileBackground(Brand);
            _tileFg = Palette.TileForeground(Brand);
            Raise("TileBg");
            Raise("TileFg");
        }
    }

    public class TileVM
    {
        public string Label { get; set; }
        public string Value { get; set; }
        public string Sub { get; set; }
        public Geometry Icon { get; set; }
    }

    public class GroupVM
    {
        public string Title { get; set; }
        public List<ItemVM> Items { get; set; }
    }

    public class StepVM : Observable
    {
        private StepState _state = StepState.Waiting;
        private string _detail;

        public StepVM(string key, string title, string detail)
        {
            Key = key;
            Title = title;
            _detail = detail;
        }

        public string Key { get; private set; }
        public string Title { get; private set; }
        public ItemVM Item { get; set; }

        public string Detail
        {
            get { return _detail; }
            set { Set(ref _detail, value); }
        }

        public StepState State
        {
            get { return _state; }
            set
            {
                if (!Set(ref _state, value)) return;
                Raise("StateKind");
                Raise("StateText");
                Raise("IsFinished");
                RaiseFix();
            }
        }

        public bool IsFinished { get { return _state == StepState.Done || _state == StepState.Failed || _state == StepState.Skipped; } }

        // ---- "these programs are using the files": offer to close them and retry ----
        private List<string> _blockers;
        private bool _confirming, _canFix = true;

        public List<string> Blockers
        {
            get { return _blockers; }
            set { _blockers = value; Confirming = false; RaiseFix(); }
        }

        /// <summary>False while another install or retry is running.</summary>
        public bool CanFix { get { return _canFix; } set { _canFix = value; RaiseFix(); } }

        public bool Confirming { get { return _confirming; } set { _confirming = value; RaiseFix(); } }

        public bool ShowFix { get { return _state == StepState.Failed && _blockers != null && _blockers.Count > 0; } }
        public bool ShowOffer { get { return ShowFix && !_confirming; } }
        public bool ShowConfirm { get { return ShowFix && _confirming; } }

        private string BlockerList { get { return FileLocks.Join(_blockers); } }
        private string AppName { get { return Item != null ? Item.ShortName : Title; } }

        public string FixText
        {
            get { return ShowFix ? "Unboxed can close " + (_blockers.Count == 1 ? "it" : "them") + " for you and try again." : ""; }
        }

        public string FixButton
        {
            get { return ShowFix ? (_blockers.Count == 1 ? "Close " + _blockers[0] + " and retry" : "Close them and retry") : ""; }
        }

        public string ConfirmText
        {
            get
            {
                return ShowFix
                    ? "Save your work first. Unboxed closes " + BlockerList + ", " + (Item != null && Item.Item.IsInstalled ? "updates " : "installs ") +
                      AppName + ", then opens " + (_blockers.Count == 1 ? "it" : "them") + " again."
                    : "";
            }
        }

        private void RaiseFix()
        {
            Raise("Blockers");
            Raise("CanFix");
            Raise("Confirming");
            Raise("ShowFix");
            Raise("ShowOffer");
            Raise("ShowConfirm");
            Raise("FixText");
            Raise("FixButton");
            Raise("ConfirmText");
        }

        /// <summary>waiting, running, done, failed, skipped</summary>
        public string StateKind { get { return _state.ToString().ToLowerInvariant(); } }

        public string StateText
        {
            get
            {
                switch (_state)
                {
                    case StepState.Running: return "Working";
                    case StepState.Done: return "Done";
                    case StepState.Failed: return "Not done";
                    case StepState.Skipped: return "Skipped";
                    default: return "Waiting";
                }
            }
        }
    }

    /// <summary>Everything the window shows. The window's code fills it; the XAML binds to it.</summary>
    public class MainModel : Observable
    {
        private string _title = "Your PC", _subtitle = "", _version = "", _catalogText = "";
        private bool _isScanning, _hasResults, _scanFailed, _isChecking, _canRescan;
        private ObservableCollection<TileVM> _tiles = new ObservableCollection<TileVM>();
        private ObservableCollection<DeviceVM> _devices = new ObservableCollection<DeviceVM>();
        private ObservableCollection<ItemVM> _apps = new ObservableCollection<ItemVM>();
        private ObservableCollection<GroupVM> _groups = new ObservableCollection<GroupVM>();
        private string _devicesSummary = "";
        private string _bannerTitle = "", _bannerText = "", _actionText = "";
        private bool _canAct, _showAction;
        private string _noticeText = "", _problemsText = "";
        private bool _restorePoint = true, _windowsUpdateDrivers = true, _backupDrivers;
        private double _deviceItemWidth = 300, _tileItemWidth = 260;
        private ObservableCollection<StepVM> _steps = new ObservableCollection<StepVM>();
        private string _runTitle = "", _runSubtitle = "", _runCount = "";
        private double _runProgress;
        private bool _isRunning, _isRunDone, _restartNeeded, _canStop = true, _showDetails;
        private bool _isDark = true;
        private bool _checkForUpdatesOnStart = true;
        private bool _hasAppUpdate, _appUpdateBusy;
        private string _appUpdateTitle = "", _appUpdateText = "", _appUpdateButton = "Update Unboxed";

        public string Title { get { return _title; } set { Set(ref _title, value); } }
        public string Subtitle { get { return _subtitle; } set { Set(ref _subtitle, value); } }
        public string Version { get { return _version; } set { Set(ref _version, value); } }
        public string CatalogText { get { return _catalogText; } set { Set(ref _catalogText, value); } }

        public bool IsScanning { get { return _isScanning; } set { Set(ref _isScanning, value); } }
        public bool HasResults { get { return _hasResults; } set { Set(ref _hasResults, value); } }
        public bool ScanFailed { get { return _scanFailed; } set { Set(ref _scanFailed, value); } }
        public bool IsChecking { get { return _isChecking; } set { Set(ref _isChecking, value); } }
        public bool CanRescan { get { return _canRescan; } set { Set(ref _canRescan, value); } }

        public ObservableCollection<TileVM> Tiles { get { return _tiles; } set { Set(ref _tiles, value); } }
        public ObservableCollection<DeviceVM> Devices { get { return _devices; } set { Set(ref _devices, value); } }
        public ObservableCollection<ItemVM> Apps { get { return _apps; } set { Set(ref _apps, value); Raise("HasApps"); } }
        public bool HasApps { get { return _apps != null && _apps.Count > 0; } }
        public ObservableCollection<GroupVM> Groups { get { return _groups; } set { Set(ref _groups, value); Raise("HasGroups"); Raise("NoGroups"); } }
        public bool HasGroups { get { return _groups != null && _groups.Count > 0; } }
        public bool NoGroups { get { return !HasGroups; } }
        public string DevicesSummary { get { return _devicesSummary; } set { Set(ref _devicesSummary, value); } }

        public string BannerTitle { get { return _bannerTitle; } set { Set(ref _bannerTitle, value); } }
        public string BannerText { get { return _bannerText; } set { Set(ref _bannerText, value); } }
        public string ActionText { get { return _actionText; } set { Set(ref _actionText, value); } }
        public bool CanAct { get { return _canAct; } set { Set(ref _canAct, value); } }
        public bool ShowAction { get { return _showAction; } set { Set(ref _showAction, value); } }

        public string NoticeText { get { return _noticeText; } set { Set(ref _noticeText, value); Raise("HasNotice"); } }
        public bool HasNotice { get { return !string.IsNullOrEmpty(_noticeText); } }
        public string ProblemsText { get { return _problemsText; } set { Set(ref _problemsText, value); Raise("HasProblems"); } }
        public bool HasProblems { get { return !string.IsNullOrEmpty(_problemsText); } }

        public bool RestorePoint { get { return _restorePoint; } set { Set(ref _restorePoint, value); } }
        public bool WindowsUpdateDrivers { get { return _windowsUpdateDrivers; } set { Set(ref _windowsUpdateDrivers, value); } }
        public bool BackupDrivers { get { return _backupDrivers; } set { Set(ref _backupDrivers, value); } }
        public bool CheckForUpdatesOnStart { get { return _checkForUpdatesOnStart; } set { Set(ref _checkForUpdatesOnStart, value); } }

        public double DeviceItemWidth { get { return _deviceItemWidth; } set { Set(ref _deviceItemWidth, value); } }
        public double TileItemWidth { get { return _tileItemWidth; } set { Set(ref _tileItemWidth, value); } }

        public ObservableCollection<StepVM> Steps { get { return _steps; } set { Set(ref _steps, value); } }
        public string RunTitle { get { return _runTitle; } set { Set(ref _runTitle, value); } }
        public string RunSubtitle { get { return _runSubtitle; } set { Set(ref _runSubtitle, value); } }
        public string RunCount { get { return _runCount; } set { Set(ref _runCount, value); } }
        public double RunProgress { get { return _runProgress; } set { Set(ref _runProgress, value); } }
        public bool IsRunning { get { return _isRunning; } set { Set(ref _isRunning, value); Raise("CanUpdateApp"); } }
        public bool IsRunDone { get { return _isRunDone; } set { Set(ref _isRunDone, value); Raise("ShowRestart"); } }
        public bool RestartNeeded { get { return _restartNeeded; } set { Set(ref _restartNeeded, value); Raise("ShowRestart"); } }
        public bool ShowRestart { get { return _isRunDone && _restartNeeded; } }
        public bool CanStop { get { return _canStop; } set { Set(ref _canStop, value); } }
        public bool ShowDetails { get { return _showDetails; } set { Set(ref _showDetails, value); Raise("DetailsLabel"); } }
        public string DetailsLabel { get { return _showDetails ? "Hide details" : "Show details"; } }

        public bool IsDark
        {
            get { return _isDark; }
            set
            {
                if (!Set(ref _isDark, value)) return;
                Raise("IsLight");
                Raise("ThemeTip");
            }
        }

        public bool IsLight { get { return !_isDark; } }

        // ---- updating Unboxed itself ----
        public bool HasAppUpdate { get { return _hasAppUpdate; } set { Set(ref _hasAppUpdate, value); Raise("CanUpdateApp"); } }
        public bool AppUpdateBusy { get { return _appUpdateBusy; } set { Set(ref _appUpdateBusy, value); Raise("CanUpdateApp"); Raise("CanCheckApp"); } }
        public bool CanUpdateApp { get { return _hasAppUpdate && !_appUpdateBusy && !_isRunning; } }
        public bool CanCheckApp { get { return !_appUpdateBusy; } }
        public string AppUpdateTitle { get { return _appUpdateTitle; } set { Set(ref _appUpdateTitle, value); } }
        public string AppUpdateButton { get { return _appUpdateButton; } set { Set(ref _appUpdateButton, value); } }
        public string AppUpdateText { get { return _appUpdateText; } set { Set(ref _appUpdateText, value); Raise("HasAppUpdateText"); } }
        public bool HasAppUpdateText { get { return !string.IsNullOrEmpty(_appUpdateText); } }
        public string ThemeTip { get { return _isDark ? "Switch to light mode" : "Switch to dark mode"; } }
    }
}

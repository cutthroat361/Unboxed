using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Unboxed
{
    public partial class MainWindow : Window
    {
        private readonly MainModel _m = new MainModel();
        private readonly Dictionary<PlanItem, ItemVM> _vms = new Dictionary<PlanItem, ItemVM>();
        private Dictionary<string, StepVM> _stepsByKey = new Dictionary<string, StepVM>();
        private List<PlanItem> _plan = new List<PlanItem>();
        private SystemProfile _sys;
        private StepVM _currentStep;
        private readonly bool _demo;
        private bool _busy;          // scanning or installing
        private bool _runPageActive; // Overview shows the install progress / summary until "Back to overview"
        private int _scanId;
        private volatile bool _stop;
        private AppRelease _newRelease;

        public MainWindow() : this(false) { }

        /// <param name="demo">Sample data for the screenshot self-test; nothing is scanned or installed.</param>
        public MainWindow(bool demo)
        {
            _demo = demo;
            InitializeComponent();
            DataContext = _m;
            Title = "Unboxed " + Program.Version;
            _m.Version = "Version " + Program.Version;
            _m.IsDark = Palette.IsDark;
            _m.CheckForUpdatesOnStart = demo || UserSettings.CheckForUpdatesOnStart;
            LogPathText.Text = "Everything Unboxed does is written to " + (Log.FilePath ?? "the log");
            BackupHint.Text = "Copies every installed driver to " + Path.Combine(Log.DataFolder, "DriverBackup") + " (pnputil).";
            LoadImages();

            NavOverview.IsChecked = true;
            _m.PropertyChanged += OnModelChanged;
            if (!demo)
            {
                Palette.Changed += OnPaletteChanged;
                Log.LineWritten += OnLogLine;
            }

            SourceInitialized += (s, e) => Palette.ApplyWindowChrome(this);
            if (!demo) AppUpdater.CleanupAfterUpdate();
            Loaded += (s, e) =>
            {
                if (_demo) return;
                StartScan();
                if (_m.CheckForUpdatesOnStart) CheckAppUpdate(false);
                else Log.Info("Not checking for a newer Unboxed on start (turned off in Settings).");
            };
            Closing += OnClosing;
            Closed += (s, e) =>
            {
                Log.LineWritten -= OnLogLine;
                Palette.Changed -= OnPaletteChanged;
            };
        }

        private void LoadImages()
        {
            try
            {
                var asm = typeof(MainWindow).Assembly;
                using (var s = asm.GetManifestResourceStream("Unboxed.logo.png"))
                {
                    if (s != null)
                    {
                        var img = new BitmapImage();
                        img.BeginInit();
                        img.StreamSource = s;
                        img.CacheOption = BitmapCacheOption.OnLoad;
                        img.EndInit();
                        img.Freeze();
                        LogoImage.Source = img;
                    }
                }
                using (var s = asm.GetManifestResourceStream("Unboxed.app.ico"))
                {
                    // an .ico frame keeps all its sizes, so Windows picks the sharp 16 / 24 / 32 px ones
                    if (s != null) Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("Could not load the logo: " + ex.Message);
            }
        }

        // ---------------- pages ----------------

        private void OnNav(object sender, RoutedEventArgs e)
        {
            var tag = (sender as FrameworkElement) == null ? "overview" : (string)((FrameworkElement)sender).Tag;
            ShowPage(tag == "overview" && _runPageActive ? "run" : tag);
        }

        private void ShowPage(string page)
        {
            if (PageOverview == null) return;
            PageOverview.Visibility = page == "overview" ? Visibility.Visible : Visibility.Collapsed;
            PageRun.Visibility = page == "run" ? Visibility.Visible : Visibility.Collapsed;
            PageApps.Visibility = page == "apps" ? Visibility.Visible : Visibility.Collapsed;
            PageActivity.Visibility = page == "activity" ? Visibility.Visible : Visibility.Collapsed;
            PageSettings.Visibility = page == "settings" ? Visibility.Visible : Visibility.Collapsed;
            if (page == "activity") LogBox.ScrollToEnd();
        }

        private void GoToOverview()
        {
            if (NavOverview.IsChecked == true) ShowPage(_runPageActive ? "run" : "overview");
            else NavOverview.IsChecked = true;
        }

        private void OnMainSizeChanged(object sender, SizeChangedEventArgs e)
        {
            SetLayoutWidth(e.NewSize.Width);
        }

        /// <summary>Card widths for the wrap panels: as many 280 px device cards per row as fit, tiles in 4 or 2 columns.</summary>
        public void SetLayoutWidth(double mainWidth)
        {
            const double gap = 14;
            var width = Math.Max(300, mainWidth - 64 - 12); // page margins and the scrollbar
            var cols = Math.Max(1, (int)((width + gap) / (280 + gap)));
            _m.DeviceItemWidth = Math.Floor((width + gap) / cols);
            var tileCols = width >= 900 ? 4 : 2;
            _m.TileItemWidth = Math.Floor((width + gap) / tileCols);
        }

        // ---------------- theme ----------------

        private void OnToggleTheme(object sender, RoutedEventArgs e)
        {
            _m.IsDark = !_m.IsDark;
        }

        private void OnModelChanged(object sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case "IsDark":
                    if (_m.IsDark != Palette.IsDark)
                    {
                        if (!_demo) Palette.SaveDarkPreference(_m.IsDark);
                        Palette.Apply(_m.IsDark);
                        Palette.ApplyWindowChrome(this);
                    }
                    break;
                case "RestorePoint":
                case "WindowsUpdateDrivers":
                    UpdateBanner();
                    break;
                case "CheckForUpdatesOnStart":
                    if (_demo) break;
                    UserSettings.CheckForUpdatesOnStart = _m.CheckForUpdatesOnStart;
                    Log.Info("Check for a newer Unboxed on start: " + (_m.CheckForUpdatesOnStart ? "on" : "off") + ".");
                    if (_m.CheckForUpdatesOnStart && !_m.HasAppUpdate) CheckAppUpdate(false);
                    break;
            }
        }

        private void OnPaletteChanged()
        {
            foreach (var d in _m.Devices) d.Recolor();
        }

        // ---------------- scan ----------------

        private void OnRescan(object sender, RoutedEventArgs e)
        {
            StartScan();
        }

        private async void StartScan()
        {
            if (_busy) return;
            _busy = true;
            var id = ++_scanId;
            _runPageActive = false;
            GoToOverview();
            _m.IsScanning = true;
            _m.Subtitle = "Scanning...";
            _m.HasResults = false;
            _m.ScanFailed = false;
            _m.CanRescan = false;
            try
            {
                var result = await Task.Run(() =>
                {
                    var sys = HardwareScanner.Scan();
                    Program.LogProfile(sys);
                    var catalog = CatalogLoader.Load(true);
                    var plan = PlanBuilder.Build(catalog, sys);
                    return Tuple.Create(sys, plan);
                });
                Present(result.Item1, result.Item2);
            }
            catch (Exception ex)
            {
                Log.Error("Scan failed: " + ex);
                _m.ScanFailed = true;
            }
            _m.IsScanning = false;
            _m.CanRescan = true;
            _busy = false;
            if (_sys != null && !_m.ScanFailed) await CheckUpdatesAsync(id);
        }

        /// <summary>Fills the Overview, Apps list and banner from a scan (or from the demo data).</summary>
        public void Present(SystemProfile sys, List<PlanItem> plan)
        {
            _sys = sys;
            _plan = plan;
            _vms.Clear();
            foreach (var p in plan)
            {
                var vm = new ItemVM(p);
                vm.SelectionChanged += UpdateBanner;
                _vms[p] = vm;
            }

            _m.Title = sys.IsLaptop ? "Your laptop" : "Your PC";
            _m.Subtitle = Describe.Subtitle(sys);
            _m.CatalogText = CatalogLoader.LastSource == "GitHub" ? "Device list up to date"
                : CatalogLoader.LastSource == null ? "" : "Device list: " + CatalogLoader.LastSource;
            _m.Tiles = new ObservableCollection<TileVM>(Describe.Tiles(sys));

            var cards = sys.IsWine ? new List<DeviceVM>() : Describe.Cards(sys, plan, p => _vms[p]);
            _m.Devices = new ObservableCollection<DeviceVM>(cards);
            _m.DevicesSummary = cards.Count == 0 ? "" :
                cards.Count + " found · " + cards.Count(c => c.HasApps) + " with an app";
            _m.Apps = new ObservableCollection<ItemVM>(plan.Where(Describe.IsPopularApp).Select(p => _vms[p]));
            _m.Groups = new ObservableCollection<GroupVM>(plan
                .GroupBy(p => (p.Package.Category ?? "").ToLowerInvariant())
                .OrderBy(g => PlanBuilder.CategoryRank(g.Key))
                .Select(g => new GroupVM { Title = PlanBuilder.CategoryTitle(g.Key).ToUpperInvariant(), Items = g.Select(p => _vms[p]).ToList() }));

            if (sys.IsWine)
                _m.NoticeText = "Unboxed is running under Wine / CrossOver (macOS or Linux). Drivers and apps can only be installed on real Windows, so there is nothing to do here.";
            else if (sys.IsVirtualMachine)
                _m.NoticeText = "This is a virtual machine: graphics, chipset and PC maker tools are skipped. Install your VM's guest tools for those.";
            else
                _m.NoticeText = "";

            if (sys.Problems.Count == 0)
            {
                _m.ProblemsText = "";
            }
            else
            {
                var names = sys.Problems.Select(p => p.Name + " (" + HardwareScanner.ErrorCodeText(p.ErrorCode) + ")").Distinct().ToList();
                _m.ProblemsText = Describe.Plural(names.Count, "device needs", "devices need") + " a driver: " +
                                  string.Join(", ", names.Take(4)) + (names.Count > 4 ? " and " + (names.Count - 4) + " more" : "") +
                                  ". Windows Update drivers will try to fix " + (names.Count == 1 ? "it." : "them.");
            }

            _m.HasResults = true;
            UpdateBanner();
        }

        private async Task CheckUpdatesAsync(int scanId)
        {
            if (_sys == null || _sys.IsWine) return;
            var targets = _plan.Where(i => i.HasWinget).ToList();
            if (targets.Count == 0) return;

            foreach (var i in targets) i.Update = UpdateState.Checking;
            foreach (var vm in _vms.Values) vm.ResetSelection();
            _m.IsChecking = true;
            UpdateBanner();

            List<string> rows = null;
            try
            {
                rows = await Task.Run(() => WingetStatus.ListInstalled());
            }
            catch (Exception ex)
            {
                Log.Warn("Update check failed: " + ex.Message);
            }
            if (scanId != _scanId) return; // a newer scan replaced this one

            WingetStatus.Apply(_plan, rows);
            foreach (var vm in _vms.Values) vm.ResetSelection();
            _m.IsChecking = false;
            UpdateBanner();
        }

        // ---------------- banner ----------------

        private void UpdateBanner()
        {
            if (_sys == null) return;
            if (_sys.IsWine)
            {
                _m.BannerTitle = "Nothing to do here";
                _m.BannerText = "Run Unboxed on a Windows PC to install its drivers and apps.";
                _m.ShowAction = false;
                return;
            }

            _m.ShowAction = true;
            var chosen = _vms.Values.Where(v => v.WillRun).Select(v => v.Item).ToList();
            var updates = chosen.Count(i => i.IsInstalled);
            var installs = chosen.Count - updates;

            if (chosen.Count == 0)
            {
                if (_m.IsChecking)
                {
                    _m.BannerTitle = "Checking for updates";
                    _m.BannerText = "Asking winget which of your apps have a newer version...";
                }
                else
                {
                    _m.BannerTitle = "Everything is up to date";
                    _m.BannerText = _m.WindowsUpdateDrivers
                        ? "Your device apps are current. Windows Update can still look for newer drivers."
                        : "Your device apps are current.";
                }
                _m.ActionText = "Check for driver updates";
                _m.CanAct = !_m.IsChecking && _m.WindowsUpdateDrivers && !_busy;
                return;
            }

            if (installs == 0) _m.BannerTitle = Describe.Plural(updates, "update", "updates") + " ready";
            else if (updates == 0) _m.BannerTitle = Describe.Plural(installs, "app", "apps") + " to install";
            else _m.BannerTitle = Describe.Plural(chosen.Count, "thing", "things") + " to install or update";
            if (_m.IsChecking) _m.BannerTitle += " - checking for updates";

            var names = Runner.Order(chosen).Select(i => Describe.ShortAppName(i.Package.Name)).ToList();
            var text = string.Join(", ", names.Take(4)) + (names.Count > 4 ? " and " + (names.Count - 4) + " more" : "") + ".";
            if (chosen.Any(i => !i.HasWinget && string.IsNullOrEmpty(i.Package.Url)))
                text += " Some open their download page for you to finish.";
            if (_m.WindowsUpdateDrivers) text += " Windows Update will also check for newer drivers.";
            _m.BannerText = text;

            _m.ActionText = installs == 0 ? "Update all (" + chosen.Count + ")"
                : updates == 0 ? "Install (" + chosen.Count + ")"
                : "Install and update (" + chosen.Count + ")";
            _m.CanAct = !_m.IsChecking && !_busy;
        }

        private void OnSelectRecommended(object sender, RoutedEventArgs e)
        {
            foreach (var vm in _vms.Values) vm.IsSelected = vm.Item.DefaultSelected;
        }

        private void OnSelectNone(object sender, RoutedEventArgs e)
        {
            foreach (var vm in _vms.Values) vm.IsSelected = false;
        }

        // ---------------- install ----------------

        private async void OnUpdate(object sender, RoutedEventArgs e)
        {
            if (_busy || _sys == null || _demo) return;
            var chosen = _vms.Values.Where(v => v.WillRun).Select(v => v.Item).ToList();
            var options = new RunOptions
            {
                RestorePoint = _m.RestorePoint,
                BackupDrivers = _m.BackupDrivers,
                WindowsUpdateDrivers = _m.WindowsUpdateDrivers,
                Unattended = false
            };
            if (chosen.Count == 0 && !options.WindowsUpdateDrivers) return;

            PrepareRun(chosen, options);
            _busy = true;
            _stop = false;
            _m.CanRescan = false;
            UpdateBanner();

            RunSummary summary = null;
            try
            {
                summary = await Task.Run(() => Runner.Run(chosen, options, () => _stop, OnStepFromWorker));
            }
            catch (Exception ex)
            {
                Log.Error("Install run failed: " + ex);
            }
            FinishRun(summary);
        }

        /// <summary>Builds the step list and switches to the Updating page.</summary>
        public void PrepareRun(List<PlanItem> chosen, RunOptions options)
        {
            var steps = new List<StepVM>();
            if (options.RestorePoint) steps.Add(new StepVM("restore", "Restore point", "So these changes can be undone"));
            if (options.BackupDrivers) steps.Add(new StepVM("backup", "Back up current drivers", "Copies them to " + Path.Combine(Log.DataFolder, "DriverBackup")));
            if (options.WindowsUpdateDrivers) steps.Add(new StepVM("wu", "Windows Update drivers", "Newer drivers from Microsoft"));
            foreach (var item in Runner.Order(chosen))
            {
                ItemVM vm;
                _vms.TryGetValue(item, out vm);
                var what = item.IsInstalled ? "Update" : "Install";
                var how = !item.HasWinget && string.IsNullOrEmpty(item.Package.Url) ? " - opens the download page" : "";
                steps.Add(new StepVM(Runner.Key(item), item.Package.Name, what + how) { Item = vm });
                if (vm != null) vm.SetRun(StepState.Waiting, null);
            }
            foreach (var vm in _vms.Values) vm.Lock(true);

            _m.Steps = new ObservableCollection<StepVM>(steps);
            _stepsByKey = steps.ToDictionary(s => s.Key, StringComparer.OrdinalIgnoreCase);
            _currentStep = null;
            _m.IsRunning = true;
            _m.IsRunDone = false;
            _m.RestartNeeded = false;
            _m.CanStop = true;
            _m.RunTitle = "Updating your PC";
            DetailsBox.Clear();
            UpdateRunProgress();

            _runPageActive = true;
            GoToOverview();
        }

        private void OnStepFromWorker(string key, StepState state, string detail)
        {
            Dispatcher.BeginInvoke(new Action(() => OnStep(key, state, detail)));
        }

        public void OnStep(string key, StepState state, string detail)
        {
            StepVM step;
            if (!_stepsByKey.TryGetValue(key, out step)) return;
            step.State = state;
            if (!string.IsNullOrEmpty(detail)) step.Detail = detail;
            if (step.Item != null) step.Item.SetRun(state, detail);
            if (state == StepState.Failed && step.Item != null)
            {
                step.CanFix = !_m.IsRunning;
                step.Blockers = step.Item.Item.Blockers;
            }
            _currentStep = state == StepState.Running ? step : null;
            UpdateRunProgress();
        }

        private void UpdateRunProgress()
        {
            var steps = _m.Steps;
            var total = steps.Count;
            var done = steps.Count(s => s.IsFinished);
            var running = steps.Any(s => s.State == StepState.Running) ? 0.5 : 0;
            _m.RunProgress = total == 0 ? 100 : (done + running) * 100.0 / total;
            _m.RunCount = done + " of " + total + " done";
            if (_m.IsRunning)
            {
                var index = Math.Min(total, done + 1);
                _m.RunSubtitle = "Step " + index + " of " + total + " · keep Unboxed open until it finishes";
            }
        }

        public void FinishRun(RunSummary summary)
        {
            foreach (var s in _m.Steps.Where(x => !x.IsFinished).ToList())
            {
                s.State = StepState.Skipped;
                s.Detail = "Not started";
                if (s.Item != null) s.Item.SetRun(StepState.Skipped, null);
            }
            foreach (var vm in _vms.Values) vm.Lock(false);
            foreach (var s in _m.Steps) s.CanFix = true;
            _currentStep = null;
            _m.IsRunning = false;
            _busy = false;
            _m.CanRescan = true;

            if (summary == null)
            {
                _m.RunTitle = "Stopped with an error";
                _m.RunSubtitle = "Details are below and on the Activity page.";
                _m.ShowDetails = true;
            }
            else
            {
                _m.RestartNeeded = summary.RebootNeeded;
                _m.RunTitle = summary.Failed == 0 ? (_stop ? "Stopped" : "All done")
                    : Describe.Plural(summary.Failed, "thing was", "things were") + " not done";
                _m.RunSubtitle = summary.Ok + " done" +
                                 (summary.Failed > 0 ? ", " + summary.Failed + " not done - the details say why" : "") +
                                 (summary.RebootNeeded ? ". Restart the PC to finish." : ".");
                if (summary.Failed > 0) _m.ShowDetails = true;
            }
            _m.IsRunDone = true;
            UpdateRunProgress();
            _m.RunProgress = 100;
            UpdateBanner();
        }

        // ---------------- close the programs that hold an app's files, then retry ----------------

        private static StepVM StepOf(object sender)
        {
            var fe = sender as FrameworkElement;
            return fe == null ? null : fe.DataContext as StepVM;
        }

        private void OnOfferClose(object sender, RoutedEventArgs e)
        {
            var step = StepOf(sender);
            if (step != null) step.Confirming = true;
        }

        private void OnCancelClose(object sender, RoutedEventArgs e)
        {
            var step = StepOf(sender);
            if (step != null) step.Confirming = false;
        }

        private async void OnConfirmClose(object sender, RoutedEventArgs e)
        {
            var step = StepOf(sender);
            if (step == null || step.Item == null || _busy || _demo) return;
            var item = step.Item.Item;
            var names = FileLocks.Join(step.Blockers);

            _busy = true;
            _m.CanRescan = false;
            foreach (var s in _m.Steps) s.CanFix = false;
            step.Confirming = false;
            step.Blockers = null;
            step.State = StepState.Running;
            step.Detail = "Closing " + names + "...";
            step.Item.SetRun(StepState.Running, null);
            _currentStep = step;
            _m.IsRunning = true;
            UpdateRunProgress();

            InstallResult result = null;
            try
            {
                result = await Task.Run(() =>
                {
                    var holders = FileLocks.Find(FileLocks.FoldersOf(item.Package));
                    var reopen = FileLocks.Close(holders);
                    Log.Info(item.Package.Name + ": trying again...");
                    InstallResult r;
                    try
                    {
                        r = PackageInstaller.Install(item, false);
                    }
                    catch (Exception ex)
                    {
                        r = InstallResult.Fail("Error: " + ex.Message);
                    }
                    FileLocks.Reopen(reopen);
                    return r;
                });
            }
            catch (Exception ex)
            {
                Log.Error("Retry failed: " + ex);
                result = InstallResult.Fail("Error: " + ex.Message);
            }

            item.Status = result.Status;
            item.Blockers = result.Blockers;
            if (result.RebootNeeded) _m.RestartNeeded = true;
            Log.Info(item.Package.Name + ": " + result.Status);
            _m.IsRunning = false;
            OnStep(step.Key, result.Ok ? StepState.Done : StepState.Failed,
                result.Ok ? result.Status + " - " + names + (names.Contains(" and ") ? " were" : " was") + " opened again" : result.Status);
            foreach (var s in _m.Steps) s.CanFix = true;
            _currentStep = null;
            _busy = false;
            _m.CanRescan = true;
            RefreshRunResult();
        }

        /// <summary>Title and summary of the Updating page from the step states (after a retry).</summary>
        private void RefreshRunResult()
        {
            var steps = _m.Steps;
            var failed = steps.Count(x => x.State == StepState.Failed);
            var ok = steps.Count(x => x.State == StepState.Done);
            _m.RunTitle = failed == 0 ? "All done" : Describe.Plural(failed, "thing was", "things were") + " not done";
            _m.RunSubtitle = ok + " done" +
                             (failed > 0 ? ", " + failed + " not done - the details say why" : "") +
                             (_m.RestartNeeded ? ". Restart the PC to finish." : ".");
            UpdateRunProgress();
            _m.RunProgress = 100;
            UpdateBanner();
        }

        public void SetBlockersForTest(string key, List<string> names, bool confirming)
        {
            StepVM step;
            if (!_stepsByKey.TryGetValue(key, out step)) return;
            step.Blockers = names;
            step.Confirming = confirming;
        }

        private void OnStop(object sender, RoutedEventArgs e)
        {
            _stop = true;
            _m.CanStop = false;
            _m.RunSubtitle = "Stopping after the current step...";
        }

        private void OnBackToOverview(object sender, RoutedEventArgs e)
        {
            _runPageActive = false;
            StartScan(); // statuses changed: scan and check again
        }

        private void OnRestart(object sender, RoutedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 10 /c \"Unboxed: finishing driver installs\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
            }
            catch (Exception ex)
            {
                Log.Error("Could not restart: " + ex.Message);
            }
        }

        private void OnClosing(object sender, CancelEventArgs e)
        {
            if (!_m.IsRunning || _demo) return;
            var answer = MessageBox.Show(this,
                "Installs are still running. Closing now can leave a driver or app half installed.\n\nClose anyway?",
                "Unboxed", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }
            _stop = true;
        }

        // ---------------- updating Unboxed itself ----------------

        private void OnCheckAppUpdate(object sender, RoutedEventArgs e)
        {
            CheckAppUpdate(true);
        }

        private async void CheckAppUpdate(bool manual)
        {
            if (_demo || _m.AppUpdateBusy) return;
            _m.AppUpdateBusy = true;
            if (manual) _m.AppUpdateText = "Checking GitHub...";
            try
            {
                var release = await Task.Run(() => AppUpdater.FindNewer());
                _newRelease = release;
                if (release != null)
                {
                    _m.AppUpdateTitle = "Unboxed " + release.Version + " is available";
                    _m.AppUpdateButton = "Update to " + release.Version;
                    _m.AppUpdateText = "";
                    _m.HasAppUpdate = true;
                }
                else
                {
                    _m.HasAppUpdate = false;
                    _m.AppUpdateText = manual ? "You have the newest version." : "";
                }
            }
            catch (Exception ex)
            {
                Log.Warn("Could not check for a newer Unboxed: " + ex.Message);
                if (manual) _m.AppUpdateText = "Could not reach GitHub: " + ex.Message;
            }
            _m.AppUpdateBusy = false;
        }

        private async void OnUpdateApp(object sender, RoutedEventArgs e)
        {
            var release = _newRelease;
            if (release == null || _demo || !_m.CanUpdateApp) return;
            _m.AppUpdateBusy = true;
            _m.AppUpdateButton = "Updating...";
            _m.AppUpdateText = "Downloading 0%";
            try
            {
                var exe = await Task.Run(() => AppUpdater.Install(release, pct =>
                    Dispatcher.BeginInvoke(new Action(() => _m.AppUpdateText = "Downloading " + pct + "%"))));
                _m.AppUpdateText = "Restarting...";
                AppUpdater.Restart(exe);
                Close();
            }
            catch (Exception ex)
            {
                Log.Error("Updating Unboxed failed: " + ex.Message);
                _m.AppUpdateText = "Update failed: " + ex.Message;
                _m.AppUpdateButton = "Try again";
                _m.AppUpdateBusy = false;
            }
        }

        private void OnAppReleaseNotes(object sender, RoutedEventArgs e)
        {
            Open(_newRelease != null && !string.IsNullOrEmpty(_newRelease.Page)
                ? _newRelease.Page
                : "https://github.com/cutthroat361/Unboxed/releases", null);
        }

        // ---------------- log ----------------

        private void OnLogLine(string line)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action<string>(OnLogLine), line);
                return;
            }
            LogBox.AppendText(line + Environment.NewLine);
            if (PageActivity.Visibility == Visibility.Visible) LogBox.ScrollToEnd();
            if (_m.IsRunning)
            {
                DetailsBox.AppendText(line + Environment.NewLine);
                DetailsBox.ScrollToEnd();
                // show what is going on under the step that is running
                if (_currentStep != null && line.Length > 15 && line.IndexOf(" INFO ", StringComparison.Ordinal) == 8)
                {
                    var message = line.Substring(15).Trim();
                    if (message.Length > 3) _currentStep.Detail = message.Length > 140 ? message.Substring(0, 139) + "…" : message;
                }
            }
        }

        private void OnOpenLog(object sender, RoutedEventArgs e)
        {
            Open("notepad.exe", "\"" + Log.FilePath + "\"");
        }

        private void OnOpenLogFolder(object sender, RoutedEventArgs e)
        {
            Open("explorer.exe", "\"" + Path.GetDirectoryName(Log.FilePath ?? "") + "\"");
        }

        private void OnOpenGitHub(object sender, RoutedEventArgs e)
        {
            Open("https://github.com/cutthroat361/Unboxed", null);
        }

        private void OnOpenPrivacy(object sender, RoutedEventArgs e)
        {
            Open("https://github.com/cutthroat361/Unboxed/blob/main/CODE_SIGNING.md#privacy-policy", null);
        }

        private void Open(string file, string args)
        {
            try
            {
                Process.Start(args == null ? new ProcessStartInfo(file) { UseShellExecute = true }
                                           : new ProcessStartInfo(file, args) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Log.Warn("Could not open " + file + ": " + ex.Message);
            }
        }

        // ---------------- self-test hooks ----------------

        public MainModel Model { get { return _m; } }

        public void ShowPageForTest(string page)
        {
            if (page == "apps") NavApps.IsChecked = true;
            else if (page == "activity") NavActivity.IsChecked = true;
            else if (page == "settings") NavSettings.IsChecked = true;
            else GoToOverview();
        }

        public void AppendLogForTest(string line)
        {
            LogBox.AppendText(line + Environment.NewLine);
            DetailsBox.AppendText(line + Environment.NewLine);
        }

        public ItemVM VmFor(PlanItem item)
        {
            ItemVM vm;
            return _vms.TryGetValue(item, out vm) ? vm : null;
        }
    }
}

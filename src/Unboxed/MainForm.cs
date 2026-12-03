using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Unboxed
{
    public class MainForm : Form
    {
        private const int ColCheck = 0, ColItem = 1, ColWhy = 2, ColMethod = 3, ColStatus = 4;

        private readonly Label _summary;
        private readonly DataGridView _grid;
        private readonly DataGridViewCheckBoxColumn _colCheck;
        private readonly CheckBox _chkRestore;
        private readonly CheckBox _chkWu;
        private readonly CheckBox _chkBackup;
        private readonly Button _btnTheme;
        private readonly Button _btnScan;
        private readonly Button _btnRecommended;
        private readonly Button _btnNone;
        private readonly Button _btnLog;
        private readonly Button _btnInstall;
        private readonly ProgressBar _progress;
        private readonly Label _status;
        private readonly TextBox _log;

        private readonly Font _bold;
        private List<PlanItem> _plan = new List<PlanItem>();
        private Theme _theme;
        private bool _busy;
        private bool _wine;
        private bool _installing;
        private volatile bool _cancel;

        public MainForm()
        {
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Unboxed " + Program.Version;
            Font = new Font("Segoe UI", 9F);
            Size = new Size(1120, 780);
            MinimumSize = new Size(820, 560);
            StartPosition = FormStartPosition.CenterScreen;
            try
            {
                using (var s = typeof(MainForm).Assembly.GetManifestResourceStream("Unboxed.app.ico"))
                {
                    if (s != null) Icon = new Icon(s);
                }
            }
            catch { }
            _bold = new Font(Font, FontStyle.Bold);
            var scale = DeviceDpi / 96f; // grid sizes are in pixels and are not scaled automatically

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(10) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // title + theme button
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // summary
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 62F));   // list
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // options + buttons
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // progress
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 38F));   // log
            Controls.Add(root);

            // --- title row: name on the left, light/dark switch on the right
            var titleRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, AutoSize = true, Margin = new Padding(0) };
            titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var title = new Label
            {
                Text = "Unboxed",
                Font = new Font("Segoe UI", 15F, FontStyle.Bold),
                AutoSize = true,
                Margin = new Padding(3, 0, 3, 2)
            };
            _btnTheme = MakeButton("Dark mode");
            _btnTheme.Anchor = AnchorStyles.Right;
            _btnTheme.MinimumSize = _btnTheme.PreferredSize;
            titleRow.Controls.Add(title, 0, 0);
            titleRow.Controls.Add(_btnTheme, 1, 0);
            root.Controls.Add(titleRow, 0, 0);

            _summary = new Label
            {
                Text = "Scanning hardware...",
                AutoSize = true,
                MaximumSize = new Size(1800, 0),
                Margin = new Padding(3, 0, 3, 8)
            };
            root.Controls.Add(_summary, 0, 1);

            // --- the list: a grid, because every colour of it can be set (dark mode)
            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                AllowUserToOrderColumns = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                AutoGenerateColumns = false,
                BorderStyle = BorderStyle.FixedSingle,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single,
                EnableHeadersVisualStyles = false,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                ColumnHeadersHeight = Font.Height + 14,
                ShowCellToolTips = true
            };
            _grid.RowTemplate.Height = Font.Height + 10;
            _colCheck = new DataGridViewCheckBoxColumn { HeaderText = "", Width = (int)(34 * scale), Resizable = DataGridViewTriState.False, SortMode = DataGridViewColumnSortMode.NotSortable };
            _grid.Columns.Add(_colCheck);
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Item", Width = (int)(250 * scale), ReadOnly = true, SortMode = DataGridViewColumnSortMode.NotSortable });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Why", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = (int)(200 * scale), ReadOnly = true, SortMode = DataGridViewColumnSortMode.NotSortable });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Method", Width = (int)(160 * scale), ReadOnly = true, SortMode = DataGridViewColumnSortMode.NotSortable });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Status", Width = (int)(220 * scale), ReadOnly = true, SortMode = DataGridViewColumnSortMode.NotSortable });
            // tick boxes take effect at once, not when the cell loses focus
            _grid.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (_grid.IsCurrentCellDirty) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            _grid.KeyDown += OnGridKeyDown;
            _grid.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0 && e.ColumnIndex != ColCheck) Toggle(_grid.Rows[e.RowIndex]); };
            root.Controls.Add(_grid, 0, 2);

            var bar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = new Padding(0, 6, 0, 0) };
            _chkRestore = MakeCheck("Create restore point", true);
            _chkWu = MakeCheck("Drivers from Windows Update", true);
            _chkBackup = MakeCheck("Back up current drivers first", false);
            _btnScan = MakeButton("Rescan");
            _btnRecommended = MakeButton("Select recommended");
            _btnNone = MakeButton("Clear");
            _btnLog = MakeButton("Open log");
            _btnInstall = MakeButton("Install selected");
            _btnInstall.Font = new Font(Font, FontStyle.Bold);
            _btnInstall.MinimumSize = _btnInstall.PreferredSize; // keep the button row from jumping when the text changes
            bar.Controls.AddRange(new Control[] { _chkRestore, _chkWu, _chkBackup, _btnScan, _btnRecommended, _btnNone, _btnLog, _btnInstall });
            root.Controls.Add(bar, 0, 3);

            var progressRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, AutoSize = true, Margin = new Padding(0, 4, 0, 4) };
            progressRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 240F));
            progressRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            _progress = new ProgressBar { Dock = DockStyle.Fill, Height = 18, Style = ProgressBarStyle.Continuous, MarqueeAnimationSpeed = 30 };
            _status = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Text = "" };
            progressRow.Controls.Add(_progress, 0, 0);
            progressRow.Controls.Add(_status, 1, 0);
            root.Controls.Add(progressRow, 0, 4);

            _log = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                Font = new Font("Consolas", 8.5F)
            };
            root.Controls.Add(_log, 0, 5);

            _btnTheme.Click += (s, e) =>
            {
                var dark = !_theme.IsDark;
                Theme.SaveDarkPreference(dark);
                ApplyTheme(dark ? Theme.Dark : Theme.Light);
            };
            _btnScan.Click += async (s, e) => await ScanAsync();
            _btnInstall.Click += async (s, e) => await InstallAsync();
            _btnRecommended.Click += (s, e) => SetChecks(item => item.PreSelect);
            _btnNone.Click += (s, e) => SetChecks(item => false);
            _btnLog.Click += (s, e) => OpenLog();

            ApplyTheme(Theme.LoadDarkPreference() ? Theme.Dark : Theme.Light);

            Log.LineWritten += OnLogLine;
            Shown += async (s, e) =>
            {
                ApplyNativeTheme();
                await ScanAsync();
            };
            FormClosing += OnFormClosing;
        }

        private CheckBox MakeCheck(string text, bool on)
        {
            return new CheckBox { Text = text, Checked = on, AutoSize = true, Margin = new Padding(3, 8, 14, 3) };
        }

        private Button MakeButton(string text)
        {
            return new Button { Text = text, AutoSize = true, Padding = new Padding(8, 2, 8, 2), Margin = new Padding(3) };
        }

        // ---------------- theme ----------------

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (_theme != null) Theme.ApplyTitleBar(Handle, _theme.IsDark);
        }

        private void ApplyTheme(Theme t)
        {
            _theme = t;
            SuspendLayout();

            // Panels, labels and check boxes inherit these.
            BackColor = t.Back;
            ForeColor = t.Text;
            _btnTheme.Text = t.IsDark ? "Light mode" : "Dark mode";

            foreach (var b in new[] { _btnTheme, _btnScan, _btnRecommended, _btnNone, _btnLog })
                StyleButton(b, t, false);
            StyleButton(_btnInstall, t, true);

            _grid.BackgroundColor = t.Surface;
            _grid.GridColor = t.Border;
            _grid.DefaultCellStyle.BackColor = t.Surface;
            _grid.DefaultCellStyle.ForeColor = t.Text;
            _grid.DefaultCellStyle.SelectionBackColor = t.Selection;
            _grid.DefaultCellStyle.SelectionForeColor = t.Text;
            _grid.ColumnHeadersDefaultCellStyle.BackColor = t.Header;
            _grid.ColumnHeadersDefaultCellStyle.ForeColor = t.Text;
            _grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = t.Header;
            _grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = t.Text;
            _colCheck.FlatStyle = t.IsDark ? FlatStyle.Flat : FlatStyle.Standard;
            StyleRows();

            _log.BackColor = t.Surface;
            _log.ForeColor = t.Text;
            _log.BorderStyle = t.IsDark ? BorderStyle.FixedSingle : BorderStyle.Fixed3D;

            ResumeLayout(true);
            if (IsHandleCreated) ApplyNativeTheme();
        }

        private static void StyleButton(Button b, Theme t, bool primary)
        {
            if (!t.IsDark)
            {
                b.FlatStyle = FlatStyle.Standard;
                b.UseVisualStyleBackColor = true;
                b.ForeColor = SystemColors.ControlText;
                return;
            }
            b.FlatStyle = FlatStyle.Flat;
            b.UseVisualStyleBackColor = false;
            b.BackColor = primary ? t.Primary : t.ButtonBack;
            b.ForeColor = primary ? Color.White : t.Text;
            b.FlatAppearance.BorderColor = primary ? t.Primary : t.Border;
            b.FlatAppearance.MouseOverBackColor = primary ? t.PrimaryHover : t.ButtonHover;
            b.FlatAppearance.MouseDownBackColor = primary ? t.Primary : t.Border;
        }

        /// <summary>Title bar and scrollbars are drawn by Windows; they need window handles.</summary>
        private void ApplyNativeTheme()
        {
            Theme.ApplyTitleBar(Handle, _theme.IsDark);
            Theme.ApplyScrollbars(_log, _theme.IsDark);
            foreach (Control c in _grid.Controls)
                if (c is ScrollBar) Theme.ApplyScrollbars(c, _theme.IsDark);

            // Make Windows repaint the title bar now rather than on the next focus change.
            if (WindowState == FormWindowState.Normal)
            {
                var size = Size;
                Size = new Size(size.Width + 1, size.Height);
                Size = size;
            }
            Invalidate(true);
        }

        private void StyleRows()
        {
            var t = _theme;
            if (t == null) return;
            foreach (DataGridViewRow row in _grid.Rows)
            {
                var item = row.Tag as PlanItem;
                if (item == null)
                {
                    // category row
                    row.DefaultCellStyle.BackColor = t.Back;
                    row.DefaultCellStyle.SelectionBackColor = t.Back;
                    row.DefaultCellStyle.ForeColor = t.Accent;
                    row.DefaultCellStyle.SelectionForeColor = t.Accent;
                    row.DefaultCellStyle.Font = _bold;
                    continue;
                }
                var color = item.PreSelect ? t.Text : t.Dim; // grey = nothing to do unless you tick it
                row.DefaultCellStyle.ForeColor = color;
                row.DefaultCellStyle.SelectionForeColor = color;
            }
        }

        // ---------------- list ----------------

        private void FillList()
        {
            _grid.SuspendLayout();
            _grid.Rows.Clear();
            string lastCategory = null;
            foreach (var item in _plan)
            {
                var category = (item.Package.Category ?? "").ToLowerInvariant();
                if (category != lastCategory)
                {
                    AddCategoryRow(PlanBuilder.CategoryTitle(category));
                    lastCategory = category;
                }

                var index = _grid.Rows.Add(item.PreSelect, item.Package.Name, item.ReasonText, item.Package.SourceLabel, InitialStatus(item));
                var row = _grid.Rows[index];
                row.Tag = item;
                var tip = item.Package.Description ?? "";
                foreach (DataGridViewCell cell in row.Cells) cell.ToolTipText = tip;
            }
            StyleRows();
            _grid.ResumeLayout();
            _grid.ClearSelection();
        }

        private void AddCategoryRow(string title)
        {
            var index = _grid.Rows.Add();
            var row = _grid.Rows[index];
            row.Cells[ColCheck] = new DataGridViewTextBoxCell { Value = "" }; // no tick box on a category row
            row.Cells[ColItem].Value = title;
            row.ReadOnly = true;
            row.Height = Font.Height + 14;
            row.Tag = null;
        }

        private IEnumerable<DataGridViewRow> ItemRows()
        {
            return _grid.Rows.Cast<DataGridViewRow>().Where(r => r.Tag is PlanItem);
        }

        private static bool IsChecked(DataGridViewRow row)
        {
            var v = row.Cells[ColCheck].Value;
            return v is bool && (bool)v;
        }

        private void SetChecks(Func<PlanItem, bool> on)
        {
            _grid.EndEdit();
            foreach (var row in ItemRows())
                row.Cells[ColCheck].Value = on((PlanItem)row.Tag);
        }

        private void Toggle(DataGridViewRow row)
        {
            if (_busy || !(row.Tag is PlanItem)) return;
            _grid.EndEdit();
            row.Cells[ColCheck].Value = !IsChecked(row);
        }

        private void OnGridKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Space || _grid.CurrentRow == null) return;
            if (_grid.CurrentCell != null && _grid.CurrentCell.ColumnIndex == ColCheck) return; // the tick box handles it
            Toggle(_grid.CurrentRow);
            e.Handled = true;
        }

        private static string InitialStatus(PlanItem item)
        {
            if (!item.IsInstalled) return "Not installed";
            return string.IsNullOrEmpty(item.Package.Winget) ? "Installed (updates itself)" : "Installed - will check for update";
        }

        // ---------------- scan ----------------

        private async Task ScanAsync()
        {
            if (_busy) return;
            SetBusy(true, "Scanning hardware and loading catalog...");
            _grid.Rows.Clear();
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

                _plan = result.Item2;
                _wine = result.Item1.IsWine;
                _summary.Text = Program.Summary(result.Item1);
                FillList();
                SetBusy(false, _wine
                    ? "Running under Wine / CrossOver - run Unboxed on real Windows to install drivers and apps."
                    : _plan.Count(i => i.PreSelect) + " to install or update, " + _plan.Count + " found. Tick what you want and press Install.");
            }
            catch (Exception ex)
            {
                Log.Error("Scan failed: " + ex);
                _summary.Text = "Scan failed - see the log below.";
                SetBusy(false, "Scan failed");
            }
        }

        // ---------------- install ----------------

        private async Task InstallAsync()
        {
            if (_installing)
            {
                _cancel = true;
                _btnInstall.Enabled = false;
                _btnInstall.Text = "Stopping...";
                return;
            }
            if (_busy) return;

            _grid.EndEdit();
            var chosen = ItemRows().Where(IsChecked).Select(r => (PlanItem)r.Tag).ToList();
            if (chosen.Count == 0 && !_chkWu.Checked)
            {
                MessageBox.Show(this, "Nothing is selected.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var pages = chosen.Count(i => !i.Package.CanRunUnattended);
            var question = "Install or update " + chosen.Count + " item(s)" +
                           (_chkWu.Checked ? " and install drivers from Windows Update" : "") + "?\n\n" +
                           "The screen or USB devices may flicker while drivers install." +
                           (pages > 0 ? "\n\n" + pages + " item(s) open a vendor page or installer window that you finish yourself." : "");
            if (MessageBox.Show(this, question, Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
                return;

            var options = new RunOptions
            {
                RestorePoint = _chkRestore.Checked,
                BackupDrivers = _chkBackup.Checked,
                WindowsUpdateDrivers = _chkWu.Checked,
                Unattended = false
            };

            _cancel = false;
            _installing = true;
            SetBusy(true, "Installing - this can take a while...");
            _btnInstall.Enabled = true;
            _btnInstall.Text = "Stop";

            RunSummary summary = null;
            try
            {
                summary = await Task.Run(() => Runner.Run(chosen, options, () => _cancel, OnItemStatus));
            }
            catch (Exception ex)
            {
                Log.Error("Install run failed: " + ex);
            }

            _installing = false;
            _btnInstall.Text = "Install selected";
            SetBusy(false, summary == null ? "Stopped with an error - see log" :
                summary.Ok + " done, " + summary.Failed + " not done" + (summary.RebootNeeded ? " - restart needed" : ""));

            if (summary == null) return;

            var text = string.Join(Environment.NewLine, summary.Lines);
            if (summary.RebootNeeded)
            {
                var answer = MessageBox.Show(this, text + "\n\nA restart is needed to finish. Restart now?", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (answer == DialogResult.Yes)
                {
                    try { Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 10 /c \"Unboxed: finishing driver installs\"") { UseShellExecute = false, CreateNoWindow = true }); }
                    catch (Exception ex) { Log.Error("Could not restart: " + ex.Message); }
                }
            }
            else
            {
                MessageBox.Show(this, text, Text, MessageBoxButtons.OK,
                    summary.Failed > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
            }
        }

        private void OnItemStatus(PlanItem item, string status)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<PlanItem, string>(OnItemStatus), item, status); } catch { }
                return;
            }
            foreach (var row in ItemRows())
            {
                if (!ReferenceEquals(row.Tag, item)) continue;
                row.Cells[ColStatus].Value = status;
                try
                {
                    if (!row.Displayed) _grid.FirstDisplayedScrollingRowIndex = row.Index;
                }
                catch { }
                break;
            }
        }

        // ---------------- helpers ----------------

        private void SetBusy(bool busy, string status)
        {
            _busy = busy;
            _btnScan.Enabled = !busy;
            _btnRecommended.Enabled = !busy;
            _btnNone.Enabled = !busy;
            _btnInstall.Enabled = !busy && !_wine;
            _chkRestore.Enabled = !busy;
            _chkWu.Enabled = !busy;
            _chkBackup.Enabled = !busy;
            _colCheck.ReadOnly = busy;
            _progress.Style = busy ? ProgressBarStyle.Marquee : ProgressBarStyle.Continuous;
            _progress.Value = busy ? 0 : 100;
            _status.Text = status;
        }

        private void OnLogLine(string line)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<string>(OnLogLine), line); } catch { }
                return;
            }
            if (!IsHandleCreated) return;
            _log.AppendText(line + Environment.NewLine);
        }

        private void OpenLog()
        {
            try
            {
                if (!string.IsNullOrEmpty(Log.FilePath))
                    Process.Start(new ProcessStartInfo("notepad.exe", "\"" + Log.FilePath + "\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not open the log: " + ex.Message, Text);
            }
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (_installing)
            {
                var answer = MessageBox.Show(this,
                    "Installs are still running. Closing now can leave a driver or app half installed.\n\nClose anyway?",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (answer != DialogResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }
                _cancel = true;
            }
            Log.LineWritten -= OnLogLine;
        }
    }
}

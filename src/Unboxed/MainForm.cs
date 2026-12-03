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
        private readonly Label _summary;
        private readonly ListView _list;
        private readonly CheckBox _chkRestore;
        private readonly CheckBox _chkWu;
        private readonly CheckBox _chkBackup;
        private readonly Button _btnScan;
        private readonly Button _btnRecommended;
        private readonly Button _btnNone;
        private readonly Button _btnLog;
        private readonly Button _btnInstall;
        private readonly ProgressBar _progress;
        private readonly Label _status;
        private readonly TextBox _log;

        private List<PlanItem> _plan = new List<PlanItem>();
        private bool _busy;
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
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(10) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // title
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // summary
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 62F));   // list
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // options + buttons
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // progress
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 38F));   // log
            Controls.Add(root);

            var title = new Label
            {
                Text = "Unboxed",
                Font = new Font("Segoe UI", 15F, FontStyle.Bold),
                AutoSize = true,
                Margin = new Padding(3, 0, 3, 2)
            };
            _summary = new Label
            {
                Text = "Scanning hardware...",
                AutoSize = true,
                MaximumSize = new Size(1800, 0),
                Margin = new Padding(3, 0, 3, 8)
            };
            root.Controls.Add(title, 0, 0);
            root.Controls.Add(_summary, 0, 1);

            _list = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                CheckBoxes = true,
                FullRowSelect = true,
                HideSelection = false,
                ShowItemToolTips = true
            };
            _list.Columns.Add("Item", 270);
            _list.Columns.Add("Why", 430);
            _list.Columns.Add("Method", 160);
            _list.Columns.Add("Status", 200);
            root.Controls.Add(_list, 0, 2);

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
                Font = new Font("Consolas", 8.5F),
                BackColor = SystemColors.Window
            };
            root.Controls.Add(_log, 0, 5);

            _btnScan.Click += async (s, e) => await ScanAsync();
            _btnInstall.Click += async (s, e) => await InstallAsync();
            _btnRecommended.Click += (s, e) => { foreach (ListViewItem l in _list.Items) l.Checked = ((PlanItem)l.Tag).PreSelect; };
            _btnNone.Click += (s, e) => { foreach (ListViewItem l in _list.Items) l.Checked = false; };
            _btnLog.Click += (s, e) => OpenLog();

            Log.LineWritten += OnLogLine;
            Shown += async (s, e) => await ScanAsync();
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

        // ---------------- scan ----------------

        private async Task ScanAsync()
        {
            if (_busy) return;
            SetBusy(true, "Scanning hardware and loading catalog...");
            _list.Items.Clear();
            _list.Groups.Clear();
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
                _summary.Text = Program.Summary(result.Item1);
                FillList();
                SetBusy(false, _plan.Count(i => i.PreSelect) + " to install or update, " + _plan.Count + " found. Tick what you want and press Install.");
            }
            catch (Exception ex)
            {
                Log.Error("Scan failed: " + ex);
                _summary.Text = "Scan failed - see the log below.";
                SetBusy(false, "Scan failed");
            }
        }

        private void FillList()
        {
            _list.BeginUpdate();
            _list.Items.Clear();
            _list.Groups.Clear();
            var groups = new Dictionary<string, ListViewGroup>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in _plan)
            {
                var cat = (item.Package.Category ?? "").ToLowerInvariant();
                ListViewGroup group;
                if (!groups.TryGetValue(cat, out group))
                {
                    group = new ListViewGroup(cat, PlanBuilder.CategoryTitle(cat));
                    groups[cat] = group;
                    _list.Groups.Add(group);
                }

                var lvi = new ListViewItem(item.Package.Name, group) { Tag = item, Checked = item.PreSelect };
                lvi.SubItems.Add(item.ReasonText);
                lvi.SubItems.Add(item.Package.SourceLabel);
                lvi.SubItems.Add(InitialStatus(item));
                lvi.ToolTipText = item.Package.Description ?? "";
                if (!item.PreSelect) lvi.ForeColor = SystemColors.GrayText; // grey = nothing to do unless you tick it
                _list.Items.Add(lvi);
            }
            _list.EndUpdate();
        }

        private static string InitialStatus(PlanItem item)
        {
            if (!item.IsInstalled) return "Not installed";
            return string.IsNullOrEmpty(item.Package.Winget) ? "Installed (updates itself)" : "Installed - will check for update";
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

            var chosen = _list.Items.Cast<ListViewItem>().Where(l => l.Checked).Select(l => (PlanItem)l.Tag).ToList();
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
            foreach (ListViewItem l in _list.Items)
            {
                if (!ReferenceEquals(l.Tag, item)) continue;
                l.SubItems[3].Text = status;
                l.EnsureVisible();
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
            _btnInstall.Enabled = !busy;
            _chkRestore.Enabled = !busy;
            _chkWu.Enabled = !busy;
            _chkBackup.Enabled = !busy;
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

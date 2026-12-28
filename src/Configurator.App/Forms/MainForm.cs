using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Configurator.App.Controls;
using Configurator.App.Localization;
using Configurator.Core.Archives;
using Configurator.Core.Workspaces;

namespace Configurator.App.Forms
{
    internal sealed class MainForm : LocalizedForm
    {
        private const string Separator = " · ";

        private readonly Workspace _workspace = new Workspace { Language = AppText.Language };
        private readonly ProgramSettings _settings;
        private readonly IDialogs _dialogs;
        private readonly string _startFile;

        private readonly MenuStrip _menu = new MenuStrip { ShowItemToolTips = true };
        private readonly List<ToolStripMenuItem> _items = new List<ToolStripMenuItem>();
        private readonly ToolStripMenuItem _showHidden;
        private readonly ToolStripMenuItem _languages;

        private readonly FlowLayoutPanel _bar = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top };
        private readonly Button _open = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Anchor = AnchorStyles.Left };
        private readonly Label _versionLabel = new Label { AutoSize = true, Anchor = AnchorStyles.Left };
        private readonly ComboBox _version = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left };
        private readonly Label _searchLabel = new Label { AutoSize = true, Anchor = AnchorStyles.Left };
        private readonly TextBox _search = new TextBox { Anchor = AnchorStyles.Left };
        private readonly ToolTip _toolTip = new ToolTip();

        private readonly SplitContainer _split = new SplitContainer { Orientation = Orientation.Horizontal, Dock = DockStyle.Fill, TabStop = false };
        private readonly ParameterGrid _grid = new ParameterGrid { Dock = DockStyle.Fill };
        private readonly TextBox _details = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BackColor = SystemColors.Window };
        private readonly Label _hint = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, BackColor = SystemColors.Window };

        private readonly TableLayoutPanel _status = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Bottom, ColumnCount = 3, RowCount = 1 };
        private readonly Label _source = new Label { AutoSize = true, Dock = DockStyle.Fill, UseMnemonic = false };
        private readonly Label _operation = new Label { AutoSize = true, Anchor = AnchorStyles.Right };
        private readonly ProgressBar _progress = new ProgressBar { Style = ProgressBarStyle.Marquee, Anchor = AnchorStyles.Right };

        private bool _isFillingVersions;

        /// <param name="startFile">A file to open at the start, or null.</param>
        public MainForm(ProgramSettings settings, IDialogs dialogs, string startFile = null)
        {
            _settings = settings;
            _dialogs = dialogs;
            _startFile = startFile;

            AddMenu("Menu_File", AddItem("Menu_Open", Keys.Control | Keys.O, async () => await ChooseAndOpen(), WorkspaceCommand.Open),
                AddItem("Menu_Exit", Keys.None, Close));
            _showHidden = AddItem("Menu_ShowHidden", Keys.None, ShowHidden, WorkspaceCommand.ChangeRows);
            _languages = AddItem("Menu_Language", Keys.None, null);
            AddMenu("Menu_View", AddItem("Menu_OpenAll", Keys.Control | Keys.Add, () => _workspace.Rows.OpenAll(), WorkspaceCommand.ChangeRows),
                AddItem("Menu_CloseAll", Keys.Control | Keys.Subtract, () => _workspace.Rows.CloseAll(), WorkspaceCommand.ChangeRows),
                _showHidden, AddItem("Menu_Search", Keys.Control | Keys.F, StartSearch, WorkspaceCommand.Search), _languages);
            AddMenu("Menu_Help", AddItem("Menu_About", Keys.None, () => _dialogs.ShowAbout(this)));
            foreach (var language in AppText.Languages)
            {
                var item = new ToolStripMenuItem(language.Value) { Tag = language.Key };
                item.Click += (sender, e) => SelectLanguage(language.Key);
                _languages.DropDownItems.Add(item);
            }

            _bar.Controls.AddRange(new Control[] { _open, _versionLabel, _version, _searchLabel, _search });
            _split.Panel1.Controls.AddRange(new Control[] { _grid, _hint });
            _split.Panel2.Controls.Add(_details);
            _status.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            _status.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _status.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _status.Controls.Add(_source, 0, 0);
            _status.Controls.Add(_operation, 1, 0);
            _status.Controls.Add(_progress, 2, 0);
            // The first one takes what the others leave.
            Controls.AddRange(new Control[] { _split, _bar, _status, _menu });
            MainMenuStrip = _menu;
            AllowDrop = true;

            _open.Click += async (sender, e) => await ChooseAndOpen();
            _version.SelectedIndexChanged += (sender, e) => SelectVersion();
            _search.TextChanged += (sender, e) => _workspace.Rows?.Search(_search.Text);
            _search.KeyDown += OnSearchKeyDown;
            _grid.CurrentTreeRowChanged += (sender, e) => ShowDetails();
            _workspace.Changed += OnWorkspaceChanged;

            PlaceWindow();
            ApplyLanguage();
            _grid.ColumnWidths = _settings.Columns;
            UpdateCommands();
        }

        internal Workspace Workspace => _workspace;
        internal ParameterGrid Grid => _grid;
        internal ComboBox VersionList => _version;
        internal TextBox SearchBox => _search;
        internal string SourceText => _source.Text;
        internal string DetailsText => _details.Text;
        internal bool IsHintShown => _hint.Visible;

        /// <summary>Opens a file and tells about its problems.</summary>
        internal async Task OpenFile(string path)
        {
            if (!Check(WorkspaceCommand.Open))
                return;
            var kept = _workspace.File == null ? null : Path.GetFileName(_workspace.File.Path);
            var result = await _workspace.Open(path);
            if (IsDisposed)
                return;
            if (result.Succeeded)
            {
                _settings.Folder = Path.GetDirectoryName(result.Path);
                _grid.Focus();
            }

            if (!result.Succeeded || result.Problems.Count > 0)
                _dialogs.ShowProblems(this, result, kept);
        }

        /// <summary>Files dropped on the window.</summary>
        internal async Task OpenDropped(string[] paths)
        {
            if (paths.Length == 1)
                await OpenFile(paths[0]);
            else if (paths.Length > 1)
                _dialogs.ShowMessage(this, AppText.Get("Open_OneFile"));
        }

        internal async Task ChooseAndOpen()
        {
            if (!Check(WorkspaceCommand.Open))
                return;
            var path = _dialogs.ChooseFile(this, _settings.Folder);
            if (path != null)
                await OpenFile(path);
        }

        internal void SelectLanguage(string language)
        {
            _settings.Language = language;
            AppText.SetLanguage(language);
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (_startFile != null)
                await OpenFile(_startFile);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            _settings.Window = new WindowPlacement(bounds.Left, bounds.Top, bounds.Width, bounds.Height, WindowState == FormWindowState.Maximized);
            _settings.Columns = _grid.ColumnWidths;
            _settings.Save();
        }

        protected override void OnDragEnter(DragEventArgs e)
        {
            base.OnDragEnter(e);
            e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) && _workspace.CanDo(WorkspaceCommand.Open) == MissingStep.None
                ? DragDropEffects.Copy
                : DragDropEffects.None;
        }

        protected override void OnDragDrop(DragEventArgs e)
        {
            base.OnDragDrop(e);
            // Afterwards, because the program the files come from waits until this method ends.
            if (e.Data.GetData(DataFormats.FileDrop) is string[] paths)
                BeginInvoke(new Action(async () => await OpenDropped(paths)));
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // The same signs on the main part of the keyboard.
            if (keyData == (Keys.Control | Keys.Oemplus) || keyData == (Keys.Control | Keys.OemMinus))
            {
                if (_workspace.CanDo(WorkspaceCommand.ChangeRows) == MissingStep.None)
                {
                    if (keyData == (Keys.Control | Keys.Oemplus))
                        _workspace.Rows.OpenAll();
                    else
                        _workspace.Rows.CloseAll();
                }

                return true;
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void ApplyTexts()
        {
            _workspace.Language = AppText.Language;
            _menu.Font = Font;
            foreach (var item in _items)
            {
                item.Text = AppText.Get(item.Name);
                item.ShortcutKeyDisplayString = GetKeyText(item.ShortcutKeys);
            }

            foreach (ToolStripMenuItem item in _languages.DropDownItems)
                item.Checked = (string)item.Tag == AppText.Language;
            _open.Text = AppText.Get("Bar_Open");
            _versionLabel.Text = AppText.Get("Bar_Version");
            _searchLabel.Text = AppText.Get("Bar_Search");
            _hint.Text = AppText.Format("Hint_NoFile", GetKeyText(Keys.Control | Keys.O));
            _operation.Text = AppText.Get("Status_Opening");

            _version.Width = Em(24);
            _search.Width = Em(12);
            _progress.Size = new Size(Em(6), Em(0.8));
            _source.Padding = _operation.Padding = new Padding(Em(0.25));
            _bar.Padding = new Padding(Em(0.15));
            MinimumSize = new Size(Em(30), Em(30));
            _split.Panel1MinSize = Em(8);
            _split.Panel2MinSize = Em(4);
            _grid.ApplyLanguage();
            ShowFile();
            UpdateCommands();
        }

        private static string GetKeyText(Keys keys)
        {
            if (keys == Keys.None)
                return null;
            var key = keys & Keys.KeyCode;
            var name = key == Keys.Add ? "+" : key == Keys.Subtract ? "-" : key.ToString();
            return keys.HasFlag(Keys.Control) ? AppText.Get("Keys_Control") + "+" + name : name;
        }

        private void AddMenu(string key, params ToolStripItem[] items)
        {
            var menu = new ToolStripMenuItem { Name = key };
            menu.DropDownItems.AddRange(items);
            _items.Add(menu);
            _menu.Items.Add(menu);
        }

        /// <param name="command">Decides whether the item is enabled; null if it always is.</param>
        private ToolStripMenuItem AddItem(string key, Keys keys, Action action, WorkspaceCommand? command = null)
        {
            var item = new ToolStripMenuItem { Name = key, ShortcutKeys = keys, Tag = command };
            if (action != null)
                item.Click += (sender, e) => action();
            _items.Add(item);
            return item;
        }

        private void PlaceWindow()
        {
            var saved = _settings.Window;
            var bounds = saved == null ? Rectangle.Empty : new Rectangle(saved.Left, saved.Top, saved.Width, saved.Height);
            // The monitor of the last time may be gone.
            if (saved != null && Screen.AllScreens.Any(s => Rectangle.Intersect(s.WorkingArea, bounds).Width > Em(5) &&
                                                          s.WorkingArea.Contains(bounds.Left + bounds.Width / 2, bounds.Top + Em(0.5))))
            {
                StartPosition = FormStartPosition.Manual;
                Bounds = bounds;
                if (saved.IsMaximized)
                    WindowState = FormWindowState.Maximized;
            }
            else
            {
                var area = Screen.PrimaryScreen.WorkingArea;
                StartPosition = FormStartPosition.WindowsDefaultLocation;
                Size = new Size(Math.Min(Em(65), area.Width), Math.Min(Em(42), area.Height));
            }

            _split.Size = ClientSize;
            _split.SplitterDistance = Math.Max(_split.Panel1MinSize, _split.Height - Em(11));
        }

        private void OnWorkspaceChanged(object sender, WorkspaceChangedEventArgs e)
        {
            if (e.Change.HasFlag(WorkspaceChange.File))
            {
                // A search in the file before would hide most of the new one.
                _search.Text = "";
                _grid.SetSource(_workspace.Rows, _workspace.Values);
            }

            if (e.Change != WorkspaceChange.State)
                ShowFile();
            UpdateCommands();
        }

        /// <summary>The list of versions and the source of the values.</summary>
        private void ShowFile()
        {
            var file = _workspace.File;
            _hint.Visible = file == null;
            _grid.Visible = file != null;
            Text = file == null ? AppText.Get("AppName") : Path.GetFileName(file.Path) + " – " + AppText.Get("AppName");
            _source.Text = file == null ? "" : string.Join(Separator, Path.GetFileName(file.Path),
                AppText.Format("Source_Version", Describe(_workspace.Version)), file.Description.Device.Manufacturer + " " + file.Description.Device.Name.Get(AppText.Language),
                AppText.Get(file.Description.Device.IsVerified ? "Source_Verified" : "Source_NotVerified"));
            _toolTip.SetToolTip(_source, file?.Path ?? "");

            _isFillingVersions = true;
            _version.BeginUpdate();
            _version.Items.Clear();
            if (file != null)
            {
                // The newest one is the most interesting.
                var versions = file.Versions.Reverse().ToList();
                var texts = versions.Select(Describe).ToArray<object>();
                _version.Items.AddRange(texts);
                _version.SelectedIndex = versions.IndexOf(_workspace.Version);
                _version.DropDownWidth = Math.Max(_version.Width, Math.Min(Screen.FromControl(this).WorkingArea.Width / 2,
                    texts.Max(t => TextRenderer.MeasureText((string)t, Font).Width) + SystemInformation.VerticalScrollBarWidth + Em(0.5)));
            }

            _version.EndUpdate();
            _isFillingVersions = false;
            ShowDetails();
        }

        /// <summary>Number, time, origin, completeness, device and comment of a version.</summary>
        private static string Describe(ValueVersion version)
        {
            var device = version.Device == null ? "" : string.Join(" ", new[] { version.Device.Model, version.Device.Firmware, version.Device.Serial }.Where(t => !string.IsNullOrWhiteSpace(t)));
            return string.Join(Separator, new[]
            {
                version.Number.ToString(), version.Created.LocalDateTime.ToString("g"), AppText.Get(version.Origin),
                AppText.Get(version.IsComplete ? "Version_Complete" : "Version_Incomplete"), device,
                string.IsNullOrWhiteSpace(version.Comment) ? "" : "“" + RowText.ToOneLine(version.Comment) + "”"
            }.Where(t => t.Length > 0));
        }

        private void ShowDetails()
        {
            var row = _workspace.Rows == null ? null : _grid.CurrentTreeRow;
            _details.Text = row == null ? "" : RowText.GetDetails(row, _workspace.Values);
        }

        private void UpdateCommands()
        {
            foreach (var item in _items.Where(i => i.Tag is WorkspaceCommand))
            {
                var missing = _workspace.CanDo((WorkspaceCommand)item.Tag);
                item.Enabled = missing == MissingStep.None;
                item.ToolTipText = GetText(missing);
            }

            _open.Enabled = _workspace.CanDo(WorkspaceCommand.Open) == MissingStep.None;
            Update(_version, _versionLabel, WorkspaceCommand.SelectVersion);
            Update(_search, _searchLabel, WorkspaceCommand.Search);
            _showHidden.Checked = _workspace.Rows?.ShowHidden == true;
            _operation.Visible = _progress.Visible = _workspace.IsBusy;

            void Update(Control control, Label label, WorkspaceCommand command)
            {
                var missing = _workspace.CanDo(command);
                control.Enabled = missing == MissingStep.None;
                // A disabled control shows no tooltip.
                _toolTip.SetToolTip(label, GetText(missing));
            }
        }

        private static string GetText(MissingStep missing) => missing == MissingStep.None ? "" : AppText.Get(missing);

        /// <summary>Keys and dropped files can ask for a command that is not available at the moment.</summary>
        private bool Check(WorkspaceCommand command)
        {
            var missing = _workspace.CanDo(command);
            if (missing != MissingStep.None)
                _dialogs.ShowMessage(this, AppText.Get(missing));
            return missing == MissingStep.None;
        }

        private void SelectVersion()
        {
            if (_isFillingVersions || _version.SelectedIndex < 0)
                return;
            _workspace.SelectVersion(_workspace.File.Versions[_workspace.File.Versions.Count - 1 - _version.SelectedIndex].Number);
        }

        private void ShowHidden()
        {
            _workspace.Rows.ShowHidden = !_workspace.Rows.ShowHidden;
            UpdateCommands();
        }

        private void StartSearch()
        {
            _search.Focus();
            _search.SelectAll();
        }

        private void OnSearchKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
                _search.Text = "";
            else if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Down)
                _grid.Focus();
            else
                return;
            e.Handled = e.SuppressKeyPress = true;
        }
    }
}

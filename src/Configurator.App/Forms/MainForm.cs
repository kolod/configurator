using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using Configurator.App.Controls;
using Configurator.App.Localization;
using Configurator.Core.Agents;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;
using Configurator.Core.Values;
using Configurator.Core.Routing;
using Configurator.Core.Workspaces;

namespace Configurator.App.Forms
{
    internal sealed class MainForm : LocalizedForm
    {
        private static readonly WorkspaceDisplay[] Displays = { WorkspaceDisplay.Values, WorkspaceDisplay.FileAndDevice, WorkspaceDisplay.Comparison };
        private static readonly ComparisonMode[] Modes = { ComparisonMode.Settings, ComparisonMode.Everything };

        private readonly Workspace _workspace;
        private readonly ProgramSettings _settings;
        private readonly IDialogs _dialogs;
        private readonly string _startFile;

        private readonly MenuStrip _menu = new MenuStrip { ShowItemToolTips = true };
        private readonly List<ToolStripMenuItem> _items = new List<ToolStripMenuItem>();
        private readonly ToolStripMenuItem _showHidden;
        private readonly ToolStripMenuItem _languages;
        private readonly ToolStripMenuItem _connectItem;
        private readonly ToolStripMenuItem _disconnectItem;
        private readonly ToolStripMenuItem _fileAndDevice;
        private readonly ToolStripMenuItem _onlyDifferences;
        private readonly ToolStripMenuItem _compareEverything;
        private readonly ToolStripMenuItem _editItem;
        private readonly ToolStripMenuItem _stopAgentsItem;
        private readonly ToolStripMenuItem _logItem;
        private readonly ToolStripMenuItem _proposalItem;

        private readonly FlowLayoutPanel _bar = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top };
        private readonly Button _open = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Anchor = AnchorStyles.Left };
        private readonly Button _save = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Anchor = AnchorStyles.Left };
        private readonly Button _load = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Anchor = AnchorStyles.Left };
        private readonly Button _loadInto = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Anchor = AnchorStyles.Left };
        private readonly Label _versionLabel = new Label { AutoSize = true, Anchor = AnchorStyles.Left };
        private readonly ComboBox _version = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left };
        private readonly Button _connection = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Anchor = AnchorStyles.Left };
        private readonly Label _showLabel = new Label { AutoSize = true, Anchor = AnchorStyles.Left };
        private readonly ComboBox _show = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left };
        private readonly Label _searchLabel = new Label { AutoSize = true, Anchor = AnchorStyles.Left };
        private readonly TextBox _search = new TextBox { Anchor = AnchorStyles.Left };
        private readonly ToolTip _toolTip = new ToolTip();

        private readonly SplitContainer _split = new SplitContainer { Orientation = Orientation.Horizontal, Dock = DockStyle.Fill, TabStop = false };
        private readonly ParameterGrid _grid = new ParameterGrid { Dock = DockStyle.Fill };
        private readonly TextBox _details = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BackColor = SystemColors.Window };
        private readonly Label _hint = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, BackColor = SystemColors.Window };

        private readonly TableLayoutPanel _status = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Bottom, ColumnCount = 4, RowCount = 1 };
        private readonly Label _source = new Label { AutoSize = true, Dock = DockStyle.Fill, UseMnemonic = false };
        private readonly Label _operation = new Label { AutoSize = true, Anchor = AnchorStyles.Right, UseMnemonic = false };
        private readonly ProgressBar _progress = new ProgressBar { Style = ProgressBarStyle.Marquee, Anchor = AnchorStyles.Right };
        private readonly Button _cancel = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Anchor = AnchorStyles.Right };

        private readonly AgentServer _agents;
        private readonly AgentBar _agentBar = new AgentBar();

        /// <summary>Commands and dialogs of the person that are running, one within the other. Agents wait for them.</summary>
        private int _reservations;

        /// <summary>A command waits until the work of an agent has ended.</summary>
        private bool _isYielding;

        /// <summary>The dialog tells failures itself.</summary>
        private bool _isAgentAccessShown;

        private AccessFailure _agentFailure;

        /// <summary>The number of the proposal that was announced last.</summary>
        private int _lastProposal;

        private bool _isAgentBarShown;
        private FramesWindow _frames;

        /// <summary>Those that can be chosen now, in the order of the list.</summary>
        private List<WorkspaceDisplay> _displays = new List<WorkspaceDisplay>();
        private bool _isFillingLists;
        private bool _isAsking;
        private bool _isAskingToClose;
        private bool _isClosing;
        private bool _closesAfterSaving;

        /// <summary>Writing into the device, until the user has seen the report; null otherwise.</summary>
        private Task _writing;

        /// <summary>Only one value is being changed.</summary>
        private bool _isChanging;

        /// <summary>The user has still to be told which values only the lost device has.</summary>
        private bool _mustTellLoss;
        private bool _isLost;

        /// <summary>Shown instead of the source, until another row is chosen; or null.</summary>
        private string _notice;
        private Row _noticeRow;

        /// <param name="startFile">A file to open at the start, or null.</param>
        /// <param name="workspace">Another one than usual, for tests.</param>
        public MainForm(ProgramSettings settings, IDialogs dialogs, string startFile = null, Workspace workspace = null)
        {
            _workspace = workspace ?? new Workspace();
            _workspace.Program = Application.ProductVersion;
            _settings = settings;
            _dialogs = dialogs;
            _startFile = startFile;
            _agents = new AgentServer(_workspace, settings.Agents, GetDescriptions, Application.ProductVersion);

            AddMenu("Menu_File", AddItem("Menu_Open", Keys.Control | Keys.O, async () => await ChooseAndOpen(), WorkspaceCommand.Open),
                AddItem("Menu_Save", Keys.Control | Keys.S, async () => await Save(), WorkspaceCommand.Save),
                AddItem("Menu_SaveAs", Keys.Control | Keys.Shift | Keys.S, async () => await SaveAs(), WorkspaceCommand.SaveAs),
                AddItem("Menu_Exit", Keys.None, Close));
            _editItem = AddItem("Menu_EditValue", Keys.None, () => StartEdit());
            AddMenu("Menu_Edit", _editItem, AddItem("Menu_Undo", Keys.Control | Keys.Z, Undo, WorkspaceCommand.Undo),
                AddItem("Menu_UndoAll", Keys.None, UndoAll, WorkspaceCommand.UndoAll));
            _connectItem = AddItem("Menu_Connect", Keys.None, async () => await Connect(), WorkspaceCommand.Connect);
            _disconnectItem = AddItem("Menu_Disconnect", Keys.None, async () => await Disconnect(), WorkspaceCommand.Disconnect);
            AddMenu("Menu_Device", _connectItem, _disconnectItem,
                AddItem("Menu_ReadAgain", Keys.F5, () => _workspace.ReadAgain(), WorkspaceCommand.ReadAgain),
                AddItem("Menu_Load", Keys.Control | Keys.D, async () => await Load(), WorkspaceCommand.Load),
                AddItem("Menu_LoadInto", Keys.Control | Keys.U, async () => await LoadInto(), WorkspaceCommand.LoadInto),
                AddItem("Menu_Frames", Keys.F12, ShowFrames, WorkspaceCommand.ShowFrames));
            _fileAndDevice = AddItem("Menu_FileAndDevice", Keys.Control | Keys.B, ToggleDisplay, WorkspaceCommand.ShowFileAndDevice);
            _onlyDifferences = AddItem("Menu_OnlyDifferences", Keys.None, ShowOnlyDifferences, WorkspaceCommand.OnlyDifferences);
            _compareEverything = AddItem("Menu_CompareEverything", Keys.None, ToggleComparisonMode, WorkspaceCommand.SetComparisonMode);
            _showHidden = AddItem("Menu_ShowHidden", Keys.None, ShowHidden, WorkspaceCommand.ChangeRows);
            _languages = AddItem("Menu_Language", Keys.None, null);
            AddMenu("Menu_View", AddItem("Menu_OpenAll", Keys.Control | Keys.Add, () => _workspace.Rows.OpenAll(), WorkspaceCommand.ChangeRows),
                AddItem("Menu_CloseAll", Keys.Control | Keys.Subtract, () => _workspace.Rows.CloseAll(), WorkspaceCommand.ChangeRows),
                _showHidden, _fileAndDevice, AddItem("Menu_Compare", Keys.Control | Keys.K, () => Compare(), WorkspaceCommand.Compare), _compareEverything, _onlyDifferences,
                AddItem("Menu_NextDifference", Keys.F8, () => GoToDifference(true), WorkspaceCommand.GoToDifference),
                AddItem("Menu_PreviousDifference", Keys.Shift | Keys.F8, () => GoToDifference(false), WorkspaceCommand.GoToDifference),
                AddItem("Menu_Search", Keys.Control | Keys.F, StartSearch, WorkspaceCommand.Search), _languages);
            _stopAgentsItem = AddItem("Menu_StopAgents", Keys.None, () => _agents.Stop());
            _logItem = AddItem("Menu_AgentLog", Keys.None, ShowAgentLog);
            _proposalItem = AddItem("Menu_ShowProposal", Keys.None, async () => await ShowProposal());
            AddMenu("Menu_Agents", AddItem("Menu_AgentAccess", Keys.None, ShowAgentAccess), _proposalItem, _stopAgentsItem, _logItem).DropDownOpening += (sender, e) => UpdateAgentItems();
            AddMenu("Menu_Help", AddItem("Menu_About", Keys.None, () => _dialogs.ShowAbout(this)));
            foreach (var language in AppText.Languages)
            {
                var item = new ToolStripMenuItem(language.Value) { Tag = language.Key };
                item.Click += (sender, e) => SelectLanguage(language.Key);
                _languages.DropDownItems.Add(item);
            }

            var version = Group(_versionLabel, _version);
            _bar.Controls.AddRange(new Control[] { _open, _save, version, _connection, _load, _loadInto, Group(_showLabel, _show), Group(_searchLabel, _search) });
            _bar.SetFlowBreak(version, true);
            _split.Panel1.Controls.AddRange(new Control[] { _grid, _hint });
            _split.Panel2.Controls.Add(_details);
            _status.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (var i = 1; i < _status.ColumnCount; i++)
                _status.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _status.Controls.Add(_source, 0, 0);
            _status.Controls.Add(_operation, 1, 0);
            _status.Controls.Add(_progress, 2, 0);
            _status.Controls.Add(_cancel, 3, 0);
            // The first one takes what the others leave.
            Controls.AddRange(new Control[] { _split, _agentBar, _bar, _status, _menu });
            MainMenuStrip = _menu;
            AllowDrop = true;

            _bar.MouseMove += (sender, e) =>
            {
                var text = GetBarToolTip(e.Location);
                if (text != _toolTip.GetToolTip(_bar))
                    _toolTip.SetToolTip(_bar, text);
            };
            _open.Click += async (sender, e) => await ChooseAndOpen();
            _version.SelectedIndexChanged += async (sender, e) => await SelectVersion();
            _save.Click += async (sender, e) => await Save();
            _load.Click += async (sender, e) => await Load();
            _loadInto.Click += async (sender, e) => await LoadInto();
            _connection.Click += async (sender, e) => await ToggleConnection();
            _cancel.Click += (sender, e) => _workspace.Cancel();
            _show.SelectedIndexChanged += (sender, e) => SelectDisplay();
            _search.TextChanged += (sender, e) => _workspace.Rows?.Search(_search.Text);
            _search.KeyDown += OnSearchKeyDown;
            _grid.CurrentTreeRowChanged += (sender, e) => OnCurrentRowChanged();
            _grid.GetOffer = GetOffer;
            _grid.CheckEntry = CheckEntry;
            _grid.OnEntered = EnterValue;
            _grid.EditingChanged += (sender, e) =>
            {
                ShowReservation();
                UpdateCommands();
            };
            // So that the menu offers what belongs to the entry. Online it would ask in the middle of opening the menu.
            _menu.MenuActivate += (sender, e) =>
            {
                if (_workspace.Connection == ConnectionState.Offline)
                    _grid.FinishEntry();
            };
            _grid.DisplayedRowsChanged += (sender, e) => _workspace.SetVisible(_grid.DisplayedRows);
            _workspace.Changed += OnWorkspaceChanged;
            DevicesChanged += (sender, e) => CheckAdapter();
            _agentBar.StopClicked += (sender, e) => _agents.Stop();
            _agentBar.ShowClicked += async (sender, e) => await ShowProposal();
            _agentBar.RefuseClicked += (sender, e) => _agents.Refuse(_agents.Proposal);
            _agents.Changed += (sender, e) => OnAgentsChanged();

            PlaceWindow();
            ApplyLanguage();
            _grid.ColumnWidths = _settings.Columns;
            UpdateCommands();
        }

        internal Workspace Workspace => _workspace;
        internal ParameterGrid Grid => _grid;
        internal AgentServer Agents => _agents;
        internal ProgramSettings Settings => _settings;
        internal AgentBar AgentBar => _agentBar;
        internal ComboBox VersionList => _version;
        internal TextBox SearchBox => _search;
        internal ComboBox DisplayList => _show;
        internal Button SaveButton => _save;
        internal Button ConnectionButton => _connection;
        internal Button CancelOperation => _cancel;
        internal string OperationText => _operation.Visible ? _operation.Text : "";
        internal string SourceText => _source.Text;
        internal string DetailsText => _details.Text;
        internal bool IsAsking => _isAsking;
        internal bool IsHintShown => _hint.Visible;

        /// <summary>Opens a file and tells about its problems.</summary>
        internal async Task OpenFile(string path)
        {
            using (Reserve())
            {
                if (await Begin(WorkspaceCommand.Open))
                    await OpenReserved(path);
            }
        }

        private async Task OpenReserved(string path)
        {
            // Without a file the values of the device stay as they are.
            var isAsked = _workspace.File != null;
            if (isAsked && !await MayLeaveDevice() || !await MayLoseValues())
                return;
            var kept = _workspace.File == null ? null : Path.GetFileName(_workspace.File.Path);
            var result = await _workspace.Open(path, discard: true);
            if (IsDisposed || _isClosing)
                return;
            if (result.MustDisconnect)
            {
                if (!_dialogs.AskOtherDescription(this, Path.GetFileName(result.Path)) || !isAsked && !await MayLeaveDevice())
                    return;
                result = await _workspace.Open(path, true, true);
                if (IsDisposed || _isClosing)
                    return;
            }

            if (result.Succeeded)
            {
                _settings.Folder = Path.GetDirectoryName(result.Path);
                _grid.Focus();
            }

            if (!result.Succeeded || result.Problems.Count > 0)
                _dialogs.ShowProblems(this, result, kept);
            if (result.Succeeded && SourceNames.IsDoubtful(_workspace.Description))
                await TellMissingProtections();
        }

        /// <summary>The description in the open file comes from an agent: what the known ones of the same device protect, and it does not (FR-036d).</summary>
        private async Task TellMissingProtections()
        {
            var (file, description) = (_workspace.File, _workspace.Description);
            var losses = await Task.Run(() => GetDescriptions().Select(e => e.Description).Where(d => d?.Device.Id == description.Device.Id && !d.Device.IsFromAgent)
                .SelectMany(d => ProtectionComparer.Compare(d, description)).GroupBy(l => (l.Key, l.Part, l.Before, l.After)).Select(g => g.First()).ToList());
            if (losses.Count > 0 && !IsDisposed && !_isClosing && _workspace.File == file)
                _dialogs.ShowMissingProtections(this, Path.GetFileName(file.Path), losses);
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
            using (Reserve())
            {
                if (!await Begin(WorkspaceCommand.Open))
                    return;
                var path = _dialogs.ChooseFile(this, _settings.Folder);
                if (path != null)
                    await OpenFile(path);
            }
        }

        /// <summary>Asks how to connect, again after a failure, until there is a connection or the user gives up.</summary>
        internal async Task Connect()
        {
            using (Reserve())
            {
                if (!_isAsking && await Begin(WorkspaceCommand.Connect))
                    await ConnectReserved();
            }
        }

        private async Task ConnectReserved()
        {
            // Looking for descriptions takes a moment.
            _isAsking = true;
            ConnectionEntry entry;
            try
            {
                DescriptionEntry chosen = null;
                entry = null;
                if (_workspace.Description == null)
                {
                    var entries = await Task.Run(() => GetDescriptions());
                    if (IsDisposed || _isClosing || _workspace.CanDo(WorkspaceCommand.Connect) != MissingStep.None)
                        return;
                    // A file may have been opened meanwhile.
                    if (_workspace.Description == null)
                    {
                        chosen = _dialogs.ChooseDescription(this, entries);
                        if (chosen == null)
                            return;
                    }
                }

                var request = _workspace.LostRequest;
                // Which ports a router has is known only after connecting to it.
                if (request != null && request.Attempt.Adapter.Route == null && _workspace.GetAdapters().All(a => a.Port != request.Attempt.Adapter.Port))
                    request = null;
                // A router that calls has to do it again; meanwhile the user sees the addresses and can stop.
                ConnectionRequest lost = null;
                if (request?.Attempt.Adapter.Route?.Direction == RouteDirection.Waits && _workspace.RouteState != RouteState.Open)
                    (lost, request) = (request, null);
                while (true)
                {
                    if (request == null)
                    {
                        var proposal = _workspace.GetProposal(_settings, chosen);
                        if (proposal.Interfaces.Count == 0)
                        {
                            _dialogs.ShowMessage(this, AppText.Get("Connect_NoInterface"));
                            return;
                        }

                        request = _dialogs.AskConnection(this, _workspace, proposal, ref entry, lost);
                        lost = null;
                        if (request == null)
                            return;
                    }

                    var result = await _workspace.Connect(request);
                    if (IsDisposed || _isClosing || result.IsCancelled)
                        return;
                    if (result.Succeeded)
                        break;
                    _dialogs.ShowMessage(this, result.GetText(AppText.Language));
                    request = null;
                }
            }
            finally
            {
                EndAsking();
            }

            var route = _workspace.Attempt.Adapter.Route;
            _settings.Route = route;
            // Without the dialog the user has decided nothing new.
            if (route != null && entry != null)
                _settings.Key = entry.KeepsKey ? _workspace.FindKey(route) : null;
            _settings.Port = route?.IsConverter == true ? null : _workspace.Attempt.Adapter.Port;
            _settings.Connection = (SerialConnection)_workspace.Attempt.Settings;
            _settings.Device = new LastDevice(_workspace.Description.Device.Id, _workspace.Device.Model, _workspace.Device.Serial);
            _grid.Focus();
            var device = _workspace.CompareDevice();
            if (device.State != IdentityState.Match)
                _dialogs.ShowDevice(this, _workspace.Description, device);
        }

        /// <summary>Those beside the program and those within it.</summary>
        private static IReadOnlyList<DescriptionEntry> GetDescriptions() =>
            DescriptionCatalog.GetAll(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, DescriptionCatalog.FolderName), Assembly.GetExecutingAssembly());

        internal async Task Disconnect()
        {
            using (Reserve())
            {
                if (await Begin(WorkspaceCommand.Disconnect))
                    await DisconnectReserved();
            }
        }

        private async Task DisconnectReserved()
        {
            // Only the end of writing tells what the device has now.
            if (_writing != null && (_isChanging || _workspace.PendingLoss.HasFlag(PendingLoss.ChangedInDevice)))
                await StopWriting(_writing);
            if (!IsDisposed && await MayLeaveDevice() && _workspace.CanDo(WorkspaceCommand.Disconnect) == MissingStep.None)
                await _workspace.Disconnect(true);
        }

        /// <summary>Ends after the present request, and after the report.</summary>
        private async Task StopWriting(Task writing)
        {
            if (_workspace.CanDo(WorkspaceCommand.Cancel) == MissingStep.None)
                _workspace.Cancel();
            // An error is told by the command itself.
            await Task.WhenAny(writing);
        }

        /// <summary>Reads everything from the device and saves it. Without an open file it is chosen first (FR-023).</summary>
        /// <returns>Whether the values were saved.</returns>
        internal new async Task<bool> Load()
        {
            using (Reserve())
                return !_isAsking && await Begin(WorkspaceCommand.Load) && await LoadReserved();
        }

        private async Task<bool> LoadReserved()
        {
            _isAsking = true;
            try
            {
                if (!await MayLoseValues())
                    return false;
                string newFile = null;
                if (_workspace.File == null)
                {
                    var path = _dialogs.ChooseSaveFile(this, _settings.Folder, SuggestFileName(), true);
                    if (path == null)
                        return false;
                    if (!File.Exists(path))
                        newFile = path;
                    else if (!await OpenTarget(path))
                        return false;
                }

                // The connection may have been lost during the questions.
                if (!Check(WorkspaceCommand.Load))
                    return false;
                var outcome = await _workspace.Load(Application.ProductVersion, true);
                if (_workspace.Operation == WorkspaceOperation.Disconnecting)
                    await _workspace.Disconnect(true);
                if (IsDisposed || _isClosing)
                    return false;
                if (outcome == null || outcome.Version.Values.Count == 0)
                {
                    if (outcome?.End != ReadEnd.Cancelled)
                        _dialogs.ShowMessage(this, DescribeEnd(outcome?.End, outcome?.PortFailure));
                    return false;
                }

                // Without measured values a version is complete, but the user should know that the reading did not finish.
                if ((!_workspace.Loaded.IsComplete || outcome.End != ReadEnd.Finished) && !_dialogs.AskIncomplete(this, _workspace.GetSaveOffer(), outcome.End))
                    return false;
                return await Save(newFile);
            }
            finally
            {
                EndAsking();
            }
        }

        /// <summary>Why reading ended early; a silent device, a port and the connection to a router are told apart.</summary>
        /// <param name="end">Null if the connection ended before.</param>
        private string DescribeEnd(ReadEnd? end, PortFailure failure)
        {
            failure = failure ?? (end == null ? _workspace.LossReason?.PortFailure : null);
            var text = DeviceText.Get(end ?? (failure == null ? ReadEnd.DeviceLost : ReadEnd.PortError), AppText.Language);
            return failure == null ? text : text + " " + DeviceText.Get(failure, AppText.Language);
        }

        /// <summary>
        /// Shows what would be written to lead the device to the chosen version, and writes it if the user confirms.
        /// </summary>
        internal async Task LoadInto()
        {
            using (Reserve())
            {
                if (!_isAsking && await Begin(WorkspaceCommand.LoadInto))
                    await LoadIntoReserved();
            }
        }

        private async Task LoadIntoReserved()
        {
            _isAsking = true;
            try
            {
                var plan = await _workspace.PlanRestore(Application.ProductVersion);
                if (_workspace.Operation == WorkspaceOperation.Disconnecting)
                    await _workspace.Disconnect(true);
                if (IsDisposed || _isClosing)
                    return;
                if (plan == null || plan.ReadEnd != ReadEnd.Finished)
                {
                    if (plan?.ReadEnd != ReadEnd.Cancelled)
                        _dialogs.ShowMessage(this, DescribeEnd(plan?.ReadEnd, plan?.PortFailure));
                    return;
                }

                var confirmation = _dialogs.AskWrite(this, plan);
                // The connection may have been lost during the question.
                if (confirmation == null || IsDisposed || _isClosing || !Check(WorkspaceCommand.LoadInto))
                    return;
                _writing = Write(confirmation);
                await _writing;
            }
            finally
            {
                _writing = null;
                EndAsking();
            }
        }

        /// <summary>
        /// Writes one value that the user has entered online, after a confirmation (FR-037). The row shows the result;
        /// only a failure needs a dialog.
        /// </summary>
        private async Task Change(Row row, RawValue value)
        {
            if (_isAsking || _isYielding)
                return;
            _isAsking = _isChanging = true;
            var reservation = Reserve();
            try
            {
                if (_workspace.IsYielding)
                {
                    await _workspace.YieldToPerson();
                    // The device may have been lost meanwhile.
                    if (IsDisposed || _isClosing || _workspace.CanDo(WorkspaceCommand.ReadAgain) != MissingStep.None)
                        return;
                }

                var plan = await _workspace.PlanChange(row, value);
                if (_workspace.Operation == WorkspaceOperation.Disconnecting)
                    await _workspace.Disconnect(true);
                if (IsDisposed || _isClosing)
                    return;
                if (plan == null || plan.ReadEnd != ReadEnd.Finished)
                {
                    if (plan?.ReadEnd != ReadEnd.Cancelled)
                        _dialogs.ShowMessage(this, DescribeEnd(plan?.ReadEnd, plan?.PortFailure));
                    return;
                }

                if (plan.Exclusions.Count > 0)
                {
                    _dialogs.ShowMessage(this, string.Join(Environment.NewLine, plan.Exclusions.Select(e => AppText.Format("Detail_Line", e.Key, DeviceText.Get(e, AppText.Language)))));
                    return;
                }

                if (plan.Writes.Count == 0)
                {
                    Tell(AppText.Format("Edit_Equal", row.Key));
                    return;
                }

                if (plan.Blocks.Count > 0)
                {
                    _dialogs.ShowMessage(this, string.Join(Environment.NewLine, plan.Blocks.Select(b => DeviceText.Get(b, AppText.Language))));
                    return;
                }

                var confirmation = _dialogs.AskChange(this, plan);
                // The connection may have been lost during the question.
                if (confirmation == null || IsDisposed || _isClosing || !Check(WorkspaceCommand.ReadAgain))
                    return;
                _writing = WriteChange(confirmation);
                await _writing;
            }
            finally
            {
                _writing = null;
                _isChanging = false;
                reservation.Dispose();
                EndAsking();
            }
        }

        private async Task WriteChange(Confirmation confirmation)
        {
            var report = await _workspace.Execute(confirmation);
            if (IsDisposed)
                return;
            if (report == null)
                _dialogs.ShowMessage(this, AppText.Get("Write_NotStarted"));
            else if (report.End == ChangeEnd.Finished && report.Reconnection == Reconnection.NotNeeded &&
                     report.Results.All(r => r.State == WriteState.Written || r.State == WriteState.NotVerified))
                Tell(AppText.Format("Detail_Line", report.Results[0].Write.Item.Key, DeviceText.Get(report.Results[0], report.Plan.Attempt.Interface, AppText.Language)));
            else
                _dialogs.ShowReport(this, report);
        }

        /// <summary>Shows what an agent wants to change, and carries out what the person decides.</summary>
        internal async Task ShowProposal()
        {
            if (_agents.Proposal?.IsOpen != true || _isAskingToClose || _isClosing)
                return;
            if (_isAsking || _isYielding)
            {
                // The question is modal, so this is a command that is running.
                Check(WorkspaceCommand.ReadAgain);
                return;
            }

            using (Reserve())
            {
                // A change of the open file needs no device.
                var isFile = _agents.Proposal.Kind != ProposalKind.DeviceChanges;
                if (!await Begin(isFile ? WorkspaceCommand.Open : WorkspaceCommand.ReadAgain) || _isAsking)
                    return;
                _isAsking = true;
                try
                {
                    // It may have ended while an agent gave way.
                    var proposal = _agents.Proposal;
                    if (proposal?.IsOpen == true)
                        await (proposal.Kind == ProposalKind.DeviceChanges ? Decide(proposal) : DecideFile(proposal));
                }
                finally
                {
                    _writing = null;
                    EndAsking();
                }
            }
        }

        private async Task Decide(Proposal proposal)
        {
            var plan = await _agents.Show(proposal);
            if (_workspace.Operation == WorkspaceOperation.Disconnecting)
                await _workspace.Disconnect(true);
            if (plan == null && !IsDisposed && !_isClosing)
                _dialogs.ShowMessage(this, AgentText.Describe(proposal));
            // Again as long as the device has other values than those that the person saw.
            while (plan != null && !IsDisposed)
            {
                if (_isClosing || _isAskingToClose || plan.ReadEnd != ReadEnd.Finished)
                {
                    _agents.Close(proposal);
                    if (!_isClosing && !_isAskingToClose && plan.ReadEnd != ReadEnd.Cancelled)
                        _dialogs.ShowMessage(this, DescribeEnd(plan.ReadEnd, plan.PortFailure));
                    return;
                }

                var answer = _dialogs.AskProposal(this, _agents, proposal, plan, out var confirmation);
                if (IsDisposed)
                    return;
                if (answer == DialogResult.No)
                    _agents.Refuse(proposal);
                else if (confirmation == null || _isClosing)
                    _agents.Close(proposal);
                if (confirmation == null || _isClosing)
                    return;
                var writing = WriteProposal(proposal, confirmation);
                _writing = writing;
                plan = await writing;
                _writing = null;
            }
        }

        /// <summary>The same for a change of the open file. It always ends with a message: where the file from before is, or why nothing was changed.</summary>
        private async Task DecideFile(Proposal proposal)
        {
            var plan = await _agents.ShowFile(proposal);
            if (IsDisposed || _isClosing)
                return;
            if (_isAskingToClose)
            {
                _agents.Close(proposal);
                return;
            }

            if (plan == null)
            {
                _dialogs.ShowMessage(this, AgentText.Describe(proposal));
                return;
            }

            var answer = _dialogs.AskFileProposal(this, _agents, proposal, plan, _agents.BackupFolder, out var confirmation);
            if (IsDisposed)
                return;
            if (answer == DialogResult.No)
                _agents.Refuse(proposal);
            else if (confirmation == null || _isClosing)
                _agents.Close(proposal);
            if (confirmation == null || _isClosing)
                return;
            var result = await _agents.Confirm(proposal, confirmation);
            if (!IsDisposed)
                _dialogs.ShowMessage(this, result == null ? AgentText.Describe(proposal) : AgentText.Describe(result));
        }

        /// <summary>Always ends with the report, or with the reason for writing nothing.</summary>
        /// <returns>The list that has to be shown again, or null.</returns>
        private async Task<ChangePlan> WriteProposal(Proposal proposal, Confirmation confirmation)
        {
            var outcome = await _agents.Confirm(proposal, confirmation);
            if (IsDisposed || outcome.Again != null)
                return outcome.Again;
            if (outcome.Report != null)
                _dialogs.ShowReport(this, outcome.Report);
            else
                _dialogs.ShowMessage(this, AgentText.Describe(proposal));
            return null;
        }

        private void EndAsking()
        {
            _isAsking = false;
            if (_mustTellLoss && IsHandleCreated)
                BeginInvoke(new Action(async () => await TellLoss()));
        }

        /// <summary>
        /// Asks before the program forgets which values only the device has (FR-038, FR-039). False if the user stays.
        /// </summary>
        private async Task<bool> MayLeaveDevice()
        {
            if (!_workspace.PendingLoss.HasFlag(PendingLoss.ChangedInDevice))
                return true;
            // The answer may follow the loss.
            _mustTellLoss = false;
            var isLost = _workspace.Connection == ConnectionState.Lost;
            var answer = _dialogs.AskGoingOffline(this, _workspace.GetChangedInDevice(), isLost ? GoingOfflineReason.LeavingLost : GoingOfflineReason.Leaving);
            if (answer != DialogResult.OK)
                return answer == DialogResult.No;
            return isLost ? await SaveKnown() : await Load();
        }

        /// <summary>After a loss: which values only the device has, and what to do about it.</summary>
        private async Task TellLoss()
        {
            if (!_mustTellLoss || _isAsking || _isAskingToClose || _isClosing || IsDisposed)
                return;
            _mustTellLoss = false;
            if (_workspace.Connection != ConnectionState.Lost || !_workspace.PendingLoss.HasFlag(PendingLoss.ChangedInDevice))
                return;
            using (Reserve())
            {
                var answer = _dialogs.AskGoingOffline(this, _workspace.GetChangedInDevice(), GoingOfflineReason.Lost);
                if (answer == DialogResult.OK)
                    await Connect();
                else if (answer == DialogResult.No)
                    await SaveKnown();
            }
        }

        /// <summary>Saves what is known about a device whose connection was lost, as an incomplete version.</summary>
        private async Task<bool> SaveKnown()
        {
            if (!await MayLoseValues() || _workspace.Connection != ConnectionState.Lost || _workspace.IsBusy)
                return false;
            _workspace.KeepKnown(true);
            return _dialogs.AskIncomplete(this, _workspace.GetSaveOffer(), ReadEnd.DeviceLost) && await Save();
        }

        /// <summary>Always ends with the report, also when the window is about to close (FR-034).</summary>
        private async Task Write(Confirmation confirmation)
        {
            var report = await _workspace.Execute(confirmation);
            if (IsDisposed)
                return;
            if (report == null)
                _dialogs.ShowMessage(this, AppText.Get("Write_NotStarted"));
            else
                _dialogs.ShowReport(this, report);
        }

        /// <summary>Asks where to save, again after a failure, until it succeeds or the user gives up. Then the values are kept.</summary>
        /// <param name="newFile">Chosen before, or null.</param>
        internal Task<bool> Save(string newFile = null) =>
            Save(WorkspaceCommand.Save, () => newFile == null ? null : new SaveChoice(SaveTarget.NewFile, newFile));

        /// <summary>A new file with the version that is shown, with its changes if there are any.</summary>
        internal Task<bool> SaveAs() => Save(WorkspaceCommand.SaveAs,
            () => new SaveChoice(SaveTarget.NewFile, null, _workspace.Loaded == null && _workspace.EditCount == 0 ? _workspace.Version.Comment : null));

        private async Task<bool> Save(WorkspaceCommand command, Func<SaveChoice> getStart)
        {
            using (Reserve())
                return await Begin(command) && await SaveReserved(command, getStart);
        }

        private async Task<bool> SaveReserved(WorkspaceCommand command, Func<SaveChoice> getStart)
        {
            var choice = getStart();
            while (true)
            {
                var offer = _workspace.GetSaveOffer(command == WorkspaceCommand.SaveAs);
                choice = _dialogs.AskSave(this, offer, choice);
                if (choice == null)
                    return false;
                if (choice.Target == SaveTarget.UpdateLast && !_dialogs.AskUpdateLast(this, offer, choice.IncludesSecrets))
                    continue;
                if (choice.Target == SaveTarget.NewFile && choice.Path == null)
                {
                    var path = _dialogs.ChooseSaveFile(this, _settings.Folder, SuggestFileName(), false);
                    if (path == null)
                        continue;
                    choice = new SaveChoice(choice.Target, path, choice.Comment, choice.IncludesSecrets);
                }

                // The connection may have changed the state during the questions.
                if (!Check(command))
                    return false;
                var result = await _workspace.Save(choice.Target, choice.Path, choice.Comment, choice.IncludesSecrets);
                if (IsDisposed)
                    return result.Succeeded;
                var closes = _closesAfterSaving;
                _closesAfterSaving = false;
                if (result.Succeeded)
                {
                    _settings.Folder = Path.GetDirectoryName(result.Path);
                    if (closes)
                        Close();
                    return true;
                }

                _dialogs.ShowMessage(this, result.GetText(AppText.Language));
                // Another path has to be chosen.
                choice = new SaveChoice(choice.Target, null, choice.Comment, choice.IncludesSecrets);
            }
        }

        /// <summary>Asks before values that are not saved are lost (FR-006). False if they must be kept.</summary>
        private async Task<bool> MayLoseValues()
        {
            var loss = _workspace.PendingLoss & (PendingLoss.LoadedValues | PendingLoss.OfflineEdits);
            if (loss == PendingLoss.None)
                return true;
            var answer = _dialogs.AskUnsaved(this, loss);
            return answer == DialogResult.No || answer == DialogResult.Yes && await Save();
        }

        /// <summary>Opens an existing file for the values of the connected device.</summary>
        private async Task<bool> OpenTarget(string path)
        {
            var result = await _workspace.Open(path, discard: true);
            if (IsDisposed || _isClosing)
                return false;
            if (result.MustDisconnect)
                _dialogs.ShowMessage(this, AppText.Format("Load_OtherDescription", Path.GetFileName(result.Path)));
            else if (!result.Succeeded)
                _dialogs.ShowProblems(this, result, null);
            return result.Succeeded;
        }

        /// <summary>The type and the serial number of the device.</summary>
        private string SuggestFileName()
        {
            var serial = (_workspace.Loaded?.Device ?? _workspace.Device ?? _workspace.Version?.Device)?.Serial;
            var name = _workspace.Description.Device.Id + (string.IsNullOrWhiteSpace(serial) ? "" : "-" + serial.Trim());
            return string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + ParameterArchive.FileExtension;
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

        /// <summary>
        /// First writing is stopped after the present request, and its report is shown (FR-034). Then follows the question
        /// about values that are not saved; at last a connection is ended, which releases the port.
        /// </summary>
        protected override async void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.Cancel || e.CloseReason == CloseReason.TaskManagerClosing)
                return;
            // An entry that was just finished counts as well; online it asks now, and the window stays.
            if (!_isClosing && !FinishEntry())
            {
                e.Cancel = true;
                return;
            }

            var isSaving = _workspace.Operation == WorkspaceOperation.Saving;
            var writing = _writing;
            var mustAsk = !_isClosing && _workspace.PendingLoss != PendingLoss.None;
            if (!isSaving && writing == null && !mustAsk && (!IsConnected || e.CloseReason == CloseReason.WindowsShutDown))
                return;
            e.Cancel = true;
            if (_isClosing || _isAskingToClose)
                return;
            if (isSaving)
            {
                _closesAfterSaving = true;
                return;
            }

            // The window must not be closed again within this message.
            _isAskingToClose = true;
            var reservation = Reserve();
            await Task.Yield();
            try
            {
                if (writing != null)
                {
                    await StopWriting(writing);
                    if (IsDisposed)
                        return;
                }

                // Writing may have changed what would be lost.
                if (!await MayLeaveDevice() || !await MayLoseValues())
                    return;
            }
            finally
            {
                _isAskingToClose = false;
                reservation.Dispose();
            }

            _isClosing = true;
            _agents.Stop();
            if (IsConnected)
                await _workspace.Disconnect(true);
            Close();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            _agents.Dispose();
            var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            _settings.Window = new WindowPlacement(bounds.Left, bounds.Top, bounds.Width, bounds.Height, WindowState == FormWindowState.Maximized);
            _settings.Columns = _grid.ColumnWidths;
            _settings.Save();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _workspace.Changed -= OnWorkspaceChanged;
                _agents.Dispose();
                _workspace.Dispose();
                _frames?.Dispose();
                _toolTip.Dispose();
            }

            base.Dispose(disposing);
        }

        protected override void OnDragEnter(DragEventArgs e)
        {
            base.OnDragEnter(e);
            e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) && _workspace.CanDoAfterYielding(WorkspaceCommand.Open) == MissingStep.None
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
            // One key for two commands.
            if (keyData == Keys.F9)
            {
                BeginInvoke(new Action(async () => await ToggleConnection()));
                return true;
            }

            if (keyData == Keys.F2)
            {
                StartEdit();
                return true;
            }

            // In a text box it belongs to the text.
            if (keyData == (Keys.Control | Keys.Z) && (_search.Focused || _grid.IsEditing))
                return false;

            // The entry decides whether there is something to save.
            if ((keyData & ~Keys.Shift) == (Keys.Control | Keys.S) && !FinishEntry())
                return true;

            if (keyData == Keys.Escape && _workspace.CanDo(WorkspaceCommand.Cancel) == MissingStep.None)
            {
                _workspace.Cancel();
                return true;
            }

            // The same signs on the main part of the keyboard.
            if (keyData == (Keys.Control | Keys.Oemplus) || keyData == (Keys.Control | Keys.OemMinus))
            {
                if (_workspace.CanDo(WorkspaceCommand.ChangeRows) == MissingStep.None && FinishEntry())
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
                item.ShortcutKeyDisplayString = GetKeyText(item == _connectItem || item == _disconnectItem ? Keys.F9 : item == _editItem ? Keys.F2 : item.ShortcutKeys);
            }

            foreach (ToolStripMenuItem item in _languages.DropDownItems)
                item.Checked = (string)item.Tag == AppText.Language;
            _open.Text = AppText.Get("Bar_Open");
            _save.Text = AppText.Get("Bar_Save");
            _load.Text = AppText.Get("Bar_Load");
            _loadInto.Text = AppText.Get("Bar_LoadInto");
            _versionLabel.Text = AppText.Get("Bar_Version");
            _searchLabel.Text = AppText.Get("Bar_Search");
            _showLabel.Text = AppText.Get("Bar_Show");
            _cancel.Text = AppText.Get("Button_Cancel");
            _hint.Text = AppText.Format("Hint_NoFile", GetKeyText(Keys.Control | Keys.O), GetKeyText(Keys.F9));

            // With its height, because otherwise the panel centres the list as if it had the height of the usual font.
            _version.Size = new Size(Em(24), _version.PreferredHeight);
            _search.Width = Em(12);
            _show.Size = new Size(Displays.Select(d => AppText.Get(d)).Concat(Modes.Select(m => AppText.Get(m))).Max(t => TextRenderer.MeasureText(t, Font).Width) + SystemInformation.VerticalScrollBarWidth + Em(0.5), _show.PreferredHeight);
            _operation.MaximumSize = new Size(Em(16), 0);
            _progress.Size = new Size(Em(6), Em(0.8));
            _source.Padding = _operation.Padding = new Padding(Em(0.25));
            _bar.Padding = new Padding(Em(0.15));
            MinimumSize = new Size(Em(36), Em(34));
            _split.Panel1MinSize = Em(8);
            _split.Panel2MinSize = Em(4);
            _grid.ApplyLanguage();
            ShowFile();
            ShowOperation();
            UpdateCommands();
            ShowAgents();
            UpdateAgentItems();
        }

        private static string GetKeyText(Keys keys)
        {
            if (keys == Keys.None)
                return null;
            var key = keys & Keys.KeyCode;
            var name = key == Keys.Add ? "+" : key == Keys.Subtract ? "-" : key.ToString();
            return (keys.HasFlag(Keys.Control) ? AppText.Get("Keys_Control") + "+" : "") + (keys.HasFlag(Keys.Shift) ? AppText.Get("Keys_Shift") + "+" : "") + name;
        }

        /// <summary>A label that stays with its control when the bar has several lines.</summary>
        private static Control Group(params Control[] controls)
        {
            var group = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Anchor = AnchorStyles.Left, Margin = Padding.Empty };
            group.Controls.AddRange(controls);
            return group;
        }

        private ToolStripMenuItem AddMenu(string key, params ToolStripItem[] items)
        {
            var menu = new ToolStripMenuItem { Name = key };
            menu.DropDownItems.AddRange(items);
            _items.Add(menu);
            _menu.Items.Add(menu);
            return menu;
        }

        /// <param name="command">Decides whether the item is enabled; null if it always is.</param>
        private ToolStripMenuItem AddItem(string key, Keys keys, Action action, WorkspaceCommand? command = null)
        {
            var item = new ToolStripMenuItem { Name = key, ShortcutKeys = keys, Tag = command };
            if (action != null)
            {
                item.Click += async (sender, e) =>
                {
                    if (command == null)
                    {
                        action();
                        return;
                    }

                    using (Reserve())
                    {
                        // The reason is in the status line, or the question about the entry comes first.
                        if (FinishEntry() && await Yield(command.Value))
                            action();
                    }
                };
            }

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
            // An entry is for the values that were shown when it began.
            if ((e.Change & (WorkspaceChange.Rows | WorkspaceChange.Version | WorkspaceChange.Connection)) != 0)
            {
                _grid.CancelEntry();
                _notice = null;
            }

            if (e.Change.HasFlag(WorkspaceChange.Rows))
            {
                // A search in the file before would hide most of the new one.
                _search.Text = "";
                _grid.SetSource(_workspace.Rows, _workspace.Values);
            }

            if ((e.Change & (WorkspaceChange.Rows | WorkspaceChange.Version | WorkspaceChange.Connection)) != 0)
            {
                ShowFile();
                _workspace.SetVisible(_grid.DisplayedRows);
            }

            if ((e.Change & (WorkspaceChange.Version | WorkspaceChange.Connection | WorkspaceChange.Values)) != 0)
                _grid.ShowValues();
            if (e.Change.HasFlag(WorkspaceChange.State) || e.Change.HasFlag(WorkspaceChange.Values) && _workspace.Display != WorkspaceDisplay.Values)
                ShowSource();
            ShowOperation();
            // Values and progress come often and change no command.
            if ((e.Change & ~(WorkspaceChange.Values | WorkspaceChange.Progress)) != 0)
                UpdateCommands();

            if (_workspace.Connection != ConnectionState.Lost)
                _mustTellLoss = false;
            else if (e.Change.HasFlag(WorkspaceChange.Connection) && !_isLost && _workspace.PendingLoss.HasFlag(PendingLoss.ChangedInDevice))
            {
                _mustTellLoss = true;
                // Afterwards, because the program is still taking over the loss. A command that is running comes first.
                if (!_isAsking && IsHandleCreated)
                    BeginInvoke(new Action(async () => await TellLoss()));
            }

            _isLost = _workspace.Connection == ConnectionState.Lost;
        }

        private void OnCurrentRowChanged()
        {
            if (_notice != null && _grid.CurrentTreeRow != _noticeRow)
            {
                _notice = null;
                ShowSource();
            }

            ShowDetails();
            UpdateEditItem();
        }

        /// <summary>Tells something about the chosen row in the status line.</summary>
        private void Tell(string text)
        {
            _notice = text;
            _noticeRow = _grid.CurrentTreeRow;
            ShowSource();
        }

        private void ShowSource() => _source.Text = _notice ?? GetSourceText();

        /// <summary>The list of versions and the source of the values.</summary>
        private void ShowFile()
        {
            var file = _workspace.File;
            var (first, second) = GetHeaders();
            _grid.SetHeaders(first, second);
            _hint.Visible = _workspace.Rows == null;
            _grid.Visible = _workspace.Rows != null;
            var name = file != null ? Path.GetFileName(file.Path) : _workspace.Description == null ? null : GetDeviceName();
            // The access of agents comes first, so that it can be seen when the window is minimized.
            Text = (_isAgentBarShown ? AppText.Get("AgentAccess_WindowTitle") + " – " : "") + (name == null ? "" : name + " – ") + AppText.Get("AppName");
            ShowSource();
            _toolTip.SetToolTip(_source, file?.Path ?? "");

            _isFillingLists = true;
            var isComparison = _workspace.Display == WorkspaceDisplay.Comparison;
            _displays = Displays.Where(d => d == WorkspaceDisplay.Values || d == _workspace.Display ||
                (d == WorkspaceDisplay.Comparison ? file != null : _workspace.CanDo(WorkspaceCommand.ShowFileAndDevice) == MissingStep.None)).ToList();
            _show.Items.Clear();
            // A comparison that is shown is in the list with its modes; other sources are chosen by the command.
            _show.Items.AddRange(_displays.Where(d => !isComparison || d != WorkspaceDisplay.Comparison).Select(d => (object)AppText.Get(d))
                .Concat(isComparison ? Modes.Select(m => (object)AppText.Get(m)) : new object[0]).ToArray());
            _show.SelectedIndex = _displays.IndexOf(_workspace.Display) + (isComparison ? Array.IndexOf(Modes, _workspace.ComparisonMode) : 0);
            _version.BeginUpdate();
            _version.Items.Clear();
            if (file != null)
            {
                // The newest one is the most interesting.
                var versions = file.Versions.Reverse().ToList();
                var texts = versions.Select(SourceNames.Describe).ToArray<object>();
                _version.Items.AddRange(texts);
                // Without a choice while other values are shown, so that every version can be chosen.
                _version.SelectedIndex = _workspace.Loaded != null && _workspace.Connection == ConnectionState.Offline ? -1 : versions.IndexOf(_workspace.Version);
                _version.DropDownWidth = Math.Max(_version.Width, Math.Min(Screen.FromControl(this).WorkingArea.Width / 2,
                    texts.Max(t => TextRenderer.MeasureText((string)t, Font).Width) + SystemInformation.VerticalScrollBarWidth + Em(0.5)));
            }

            _version.EndUpdate();
            _isFillingLists = false;
            ShowDetails();
        }

        /// <summary>The names of both sources; null for one column of values.</summary>
        private (string First, string Second) GetHeaders()
        {
            switch (_workspace.Display)
            {
                case WorkspaceDisplay.FileAndDevice:
                    return (AppText.Get("Source_File"), AppText.Get("Source_Device"));
                case WorkspaceDisplay.Comparison:
                    return (SourceNames.GetHeader(_workspace.FirstSource, _workspace.File), SourceNames.GetHeader(_workspace.SecondSource, _workspace.File));
                default:
                    return (null, null);
            }
        }

        private string GetDeviceName()
        {
            var device = _workspace.Description.Device;
            return device.Manufacturer + " " + device.Name.Get(AppText.Language);
        }

        /// <summary>Where the values come from: the connection with its device, and the file.</summary>
        private string GetSourceText()
        {
            var parts = new List<string>();
            var state = AppText.Get(_workspace.Connection);
            parts.Add(_workspace.LossReason == null ? state : AppText.Format("Detail_Line", state, DeviceText.Get(_workspace.LossReason, null, AppText.Language)));
            if (_workspace.Description != null)
                parts.Add(GetDeviceName());
            if (_workspace.Loaded != null)
                parts.Add(AppText.Get("Source_NotSaved"));
            if (_workspace.EditCount > 0)
                parts.Add(AppText.Format("Source_Edited", _workspace.EditCount));
            if (_workspace.Attempt != null)
            {
                var device = _workspace.Device;
                parts.AddRange(new[] { device?.Model, device?.Firmware, device?.Serial }.Where(t => !string.IsNullOrWhiteSpace(t)));
                parts.Add(SourceNames.Describe(_workspace.Attempt));
                parts.Add(_workspace.IsIdentified ? AppText.Format("Source_Identity", AppText.Get(_workspace.CompareDevice().State)) : AppText.Get("Source_NotIdentified"));
            }

            if (_workspace.Display == WorkspaceDisplay.Comparison)
                parts.Add(AppText.Format("Source_Comparison", SourceNames.GetName(_workspace.FirstSource), SourceNames.GetName(_workspace.SecondSource)));
            else if (_workspace.File != null)
            {
                parts.Add(Path.GetFileName(_workspace.File.Path));
                // Together with a device there is no room for the details; the list of versions has them.
                parts.Add(AppText.Format("Source_Version", _workspace.Connection == ConnectionState.Offline ? SourceNames.Describe(_workspace.Version) : _workspace.Version.Number.ToString()));
            }

            // Side by side only the visible rows are read, so numbers would mislead.
            if (_workspace.Display == WorkspaceDisplay.Comparison)
                parts.Add(AppText.Format(_workspace.ComparisonMode == ComparisonMode.Settings ? "Source_DifferentSettings" : "Source_DifferentEverything", _workspace.Rows.Differences, _workspace.Rows.NotComparable));
            if (_workspace.Description != null)
                parts.Add(AppText.Get(SourceNames.IsDoubtful(_workspace.Description) ? "Source_FromAgent" : _workspace.Description.Device.IsVerified ? "Source_Verified" : "Source_NotVerified"));
            return string.Join(SourceNames.Separator, parts);
        }

        /// <summary>What the program is doing, with the attempt of a search.</summary>
        private void ShowOperation()
        {
            var comparison = _workspace.IsBusy ? null : _workspace.ComparisonProgress;
            _operation.Visible = _progress.Visible = _workspace.IsBusy || comparison != null;
            var isWithDevice = _workspace.Operation == WorkspaceOperation.Loading || _workspace.Operation == WorkspaceOperation.Planning || _workspace.Operation == WorkspaceOperation.Writing ||
                               _workspace.Operation == WorkspaceOperation.Reading;
            // A search of the person has a dialog of its own.
            _cancel.Visible = _workspace.Operation == WorkspaceOperation.Connecting || isWithDevice || _workspace.IsYielding;
            if (!_workspace.IsBusy && comparison == null)
                return;
            var progress = comparison ?? _workspace.Progress;
            var isCounted = (comparison != null || isWithDevice) && progress?.Total > 0;
            _progress.Style = isCounted ? ProgressBarStyle.Continuous : ProgressBarStyle.Marquee;
            if (isCounted)
            {
                _progress.Maximum = progress.Total;
                _progress.Value = Math.Min(progress.Done, progress.Total);
            }

            var text = comparison != null ? AppText.Get("Status_Comparison") : AppText.Get(_workspace.Operation);
            if (progress?.Attempt != null)
                text = AppText.Format("Status_Attempt", Math.Min(progress.Done + 1, progress.Total), progress.Total) + Environment.NewLine +
                       SourceNames.Describe(progress.Attempt);
            if (isCounted)
                text += Environment.NewLine + AppText.Format("Status_Progress", progress.Done, progress.Total);
            _operation.Text = text;
        }

        private void ShowDetails()
        {
            var row = _workspace.Rows == null ? null : _grid.CurrentTreeRow;
            var text = row == null ? "" : RowText.GetDetails(row, _workspace.Values, GetHeaders().First, GetHeaders().Second);
            // Setting the same text would move the cursor and the scroll position.
            if (text != _details.Text)
                _details.Text = text;
        }

        private void UpdateCommands()
        {
            foreach (var item in _items.Where(i => i.Tag is WorkspaceCommand))
            {
                var missing = _workspace.CanDoAfterYielding((WorkspaceCommand)item.Tag);
                item.Enabled = missing == MissingStep.None;
                item.ToolTipText = GetText(missing);
            }

            _open.Enabled = _workspace.CanDoAfterYielding(WorkspaceCommand.Open) == MissingStep.None;
            // An entry is finished by the button, and then there is something to save.
            _save.Enabled = _workspace.CanDoAfterYielding(WorkspaceCommand.Save) == MissingStep.None || _grid.IsEditing && _workspace.Connection == ConnectionState.Offline;
            _grid.EditsSecond = _workspace.Connection == ConnectionState.Online;
            UpdateEditItem();
            _load.Enabled = _workspace.CanDoAfterYielding(WorkspaceCommand.Load) == MissingStep.None;
            _loadInto.Enabled = _workspace.CanDoAfterYielding(WorkspaceCommand.LoadInto) == MissingStep.None;
            Update(_version, _versionLabel, WorkspaceCommand.SelectVersion);
            Update(_search, _searchLabel, WorkspaceCommand.Search);
            _showHidden.Checked = _workspace.Rows?.ShowHidden == true;
            _onlyDifferences.Checked = _workspace.Rows?.OnlyDifferences == true;
            _compareEverything.Checked = _workspace.ComparisonMode == ComparisonMode.Everything;
            _show.Enabled = _displays.Count > 1;
            _toolTip.SetToolTip(_showLabel, GetText(_workspace.CanDoAfterYielding(WorkspaceCommand.ShowFileAndDevice)));
            _fileAndDevice.Checked = _workspace.Display == WorkspaceDisplay.FileAndDevice;
            _cancel.Enabled = _workspace.CanDo(WorkspaceCommand.Cancel) == MissingStep.None;
            _connection.Text = AppText.Get(IsConnected ? "Bar_Disconnect" : _workspace.Connection == ConnectionState.Lost ? "Bar_ConnectAgain" : "Bar_Connect");
            _connection.Enabled = _workspace.CanDoAfterYielding(IsConnected ? WorkspaceCommand.Disconnect : WorkspaceCommand.Connect) == MissingStep.None;

            void Update(Control control, Label label, WorkspaceCommand command)
            {
                var missing = _workspace.CanDoAfterYielding(command);
                control.Enabled = missing == MissingStep.None;
                // A disabled control shows no tooltip.
                _toolTip.SetToolTip(label, GetText(missing));
            }
        }

        /// <summary>
        /// What is missing for the button at this place of the bar. A disabled button gets no message of the mouse and
        /// shows no tooltip; the bar does it for the button.
        /// </summary>
        internal string GetBarToolTip(Point place)
        {
            var button = _bar.GetChildAtPoint(place) as Button;
            if (button == null || button.Enabled)
                return "";
            return GetText(_workspace.CanDoAfterYielding(button == _open ? WorkspaceCommand.Open : button == _save ? WorkspaceCommand.Save :
                button == _load ? WorkspaceCommand.Load : button == _loadInto ? WorkspaceCommand.LoadInto :
                IsConnected ? WorkspaceCommand.Disconnect : WorkspaceCommand.Connect));
        }

        private void UpdateEditItem()
        {
            var obstacle = _workspace.Rows == null ? EditObstacle.OpenFile : _workspace.FindObstacle(_grid.CurrentTreeRow);
            _editItem.Enabled = obstacle == EditObstacle.None;
            _editItem.ToolTipText = obstacle == EditObstacle.None ? "" : AppText.Get(obstacle);
        }

        private static string GetText(MissingStep missing) => missing == MissingStep.None ? "" : AppText.Get(missing);

        /// <summary>Agents wait until it is disposed.</summary>
        private IDisposable Reserve()
        {
            _reservations++;
            ShowReservation();
            return new Reservation(this);
        }

        private sealed class Reservation : IDisposable
        {
            private MainForm _form;

            public Reservation(MainForm form) => _form = form;

            public void Dispose()
            {
                if (_form == null)
                    return;
                _form._reservations--;
                _form.ShowReservation();
                _form = null;
            }
        }

        /// <summary>An entry counts too: a connection made by an agent would take it away.</summary>
        private void ShowReservation() => _workspace.IsReserved = _reservations > 0 || _grid.IsEditing;

        /// <summary>Ends the work of an agent if the command has to wait for it. To be called within a reservation, so that no other begins.</summary>
        /// <returns>False if the window closes, or if another command is waiting already.</returns>
        private async Task<bool> Yield(WorkspaceCommand command)
        {
            if (_isYielding)
                return false;
            if (command == WorkspaceCommand.Cancel || _workspace.CanDo(command) == MissingStep.None || _workspace.CanDoAfterYielding(command) != MissingStep.None)
                return true;
            _isYielding = true;
            try
            {
                await _workspace.YieldToPerson();
            }
            finally
            {
                _isYielding = false;
            }

            return !IsDisposed && !_isClosing;
        }

        /// <summary>At the start of a command: what has to be done before, and <see cref="Check"/>.</summary>
        private async Task<bool> Begin(WorkspaceCommand command) => FinishEntry() && await Yield(command) && Check(command);

        private void ShowAgentAccess()
        {
            if (_isAsking)
                return;
            // The loss of a device is told afterwards. Agents go on meanwhile.
            _isAsking = _isAgentAccessShown = true;
            try
            {
                _dialogs.ShowAgentAccess(this, _agents, _settings.Agents);
            }
            finally
            {
                _isAgentAccessShown = false;
                EndAsking();
            }
        }

        private void ShowAgentLog()
        {
            var path = AgentLog.GetNewest(_settings.Agents.LogFolder);
            if (path == null)
                _dialogs.ShowMessage(this, AppText.Get("AgentAccess_NoLog"));
            else
                _dialogs.ShowAgentLog(this, path);
        }

        private void OnAgentsChanged()
        {
            if (IsDisposed)
                return;
            ShowAgents();
            var failure = _agents.Status.Failure;
            var isNew = failure != null && failure != _agentFailure;
            _agentFailure = failure;
            // The dialog was closed before the port could be opened.
            if (isNew && !_isAgentAccessShown && !_isAsking && !_isClosing)
                _dialogs.ShowMessage(this, AgentText.Describe(_agents.Status));
        }

        private void ShowAgents()
        {
            var status = _agents.Status;
            _agentBar.Padding = new Padding(Em(0.25), Em(0.1), Em(0.25), Em(0.1));
            var proposal = _agents.Proposal;
            var isOpen = proposal?.IsOpen == true;
            _agentBar.ShowStatus(status, isOpen ? AgentText.DescribeOpen(_agents, proposal) : null);
            if (isOpen && proposal.Number != _lastProposal)
            {
                _lastProposal = proposal.Number;
                // No window opens by itself, because the person may be typing.
                if (ActiveForm == null)
                    NativeMethods.FlashWindow(Handle, true);
            }

            var isShown = status.State != AccessState.Off;
            if (isShown != _isAgentBarShown)
            {
                _isAgentBarShown = isShown;
                ShowFile();
                UpdateAgentItems();
            }
        }

        private void UpdateAgentItems()
        {
            _stopAgentsItem.Enabled = _agents.Status.State != AccessState.Off;
            _stopAgentsItem.ToolTipText = _stopAgentsItem.Enabled ? "" : AppText.Get(AccessState.Off);
            _proposalItem.Enabled = _agents.Proposal?.IsOpen == true;
            _proposalItem.ToolTipText = _proposalItem.Enabled ? "" : AppText.Get("Proposal_None");
            _logItem.Enabled = AgentLog.GetNewest(_settings.Agents.LogFolder) != null;
            _logItem.ToolTipText = _logItem.Enabled ? "" : AppText.Get("AgentAccess_NoLog");
        }

        /// <summary>Keys and dropped files can ask for a command that is not available at the moment.</summary>
        private bool Check(WorkspaceCommand command)
        {
            // The reason is in the status line, or the question about the entry comes first.
            if (!FinishEntry())
                return false;
            var missing = _workspace.CanDo(command);
            if (missing != MissingStep.None)
                _dialogs.ShowMessage(this, AppText.Get(missing));
            return missing == MissingStep.None;
        }

        private async Task SelectVersion()
        {
            if (_isFillingLists || _version.SelectedIndex < 0)
                return;
            if (!FinishEntry())
            {
                ShowFile();
                return;
            }

            var number = _workspace.File.Versions[_workspace.File.Versions.Count - 1 - _version.SelectedIndex].Number;
            using (Reserve())
            {
                if (!await Yield(WorkspaceCommand.SelectVersion) || !await MayLoseValues())
                    ShowFile();
                else if (_workspace.File.Versions.Any(v => v.Number == number)) // saving may have replaced it
                    _workspace.SelectVersion(number, true);
            }
        }

        private bool IsConnected => _workspace.Connection == ConnectionState.Online || _workspace.Connection == ConnectionState.Connecting;

        private Task ToggleConnection() => IsConnected ? Disconnect() : Connect();

        private async void SelectDisplay()
        {
            if (_isFillingLists || _show.SelectedIndex < 0)
                return;
            var first = _displays.IndexOf(WorkspaceDisplay.Comparison);
            if (first < 0 || _show.SelectedIndex < first)
                _workspace.Show(_displays[_show.SelectedIndex]);
            else if (_workspace.Display == WorkspaceDisplay.Comparison)
                _workspace.SetComparisonMode(Modes[_show.SelectedIndex - first]);
            else
            {
                using (Reserve())
                {
                    if (!await Yield(WorkspaceCommand.Compare) || !Compare())
                        ShowFile();
                }
            }
        }

        private void ToggleComparisonMode() =>
            _workspace.SetComparisonMode(_workspace.ComparisonMode == ComparisonMode.Everything ? ComparisonMode.Settings : ComparisonMode.Everything);

        private void ToggleDisplay() =>
            _workspace.Show(_workspace.Display == WorkspaceDisplay.FileAndDevice ? WorkspaceDisplay.Values : WorkspaceDisplay.FileAndDevice);

        /// <summary>Opens the editor in the chosen row, or tells why it cannot be changed.</summary>
        internal bool StartEdit()
        {
            if (_workspace.Rows == null)
                return false;
            _grid.Focus();
            return _grid.StartEdit();
        }

        /// <summary>For the table: what the editor starts with, or null after telling the reason.</summary>
        private EntryOffer GetOffer(Row row)
        {
            var obstacle = _isAsking || _isYielding ? EditObstacle.WaitForOperation : _workspace.FindObstacle(row);
            if (obstacle != EditObstacle.None)
            {
                Tell(AppText.Get(obstacle));
                return null;
            }

            if (_notice != null)
            {
                _notice = null;
                ShowSource();
            }

            return _workspace.GetEntryOffer(row);
        }

        /// <summary>For the table: whether the value may be entered; otherwise the status line has the reason.</summary>
        /// <param name="value">A text or a value from the list.</param>
        private bool CheckEntry(Row row, object value)
        {
            var obstacle = _workspace.FindObstacle(row);
            if (obstacle != EditObstacle.None)
            {
                Tell(AppText.Get(obstacle));
                return false;
            }

            var result = value is RawValue raw ? _workspace.CheckValue(row, raw) : _workspace.CheckValue(row, (string)value);
            if (!result.IsAccepted)
                Tell(string.Join(" ", new[]
                {
                    AppText.Format("Detail_Line", row.Key, result.Reason),
                    result.Nearest.Count == 0 ? "" : AppText.Format("Edit_Nearest", string.Join(", ", result.Nearest))
                }.Where(t => t.Length > 0)));
            return result.IsAccepted;
        }

        /// <summary>Offline the entry is kept until it is saved; online it is meant for the device.</summary>
        private async void EnterValue(Row row, object value)
        {
            // The state may have changed since the check.
            if (!CheckEntry(row, value))
                return;
            _notice = null;
            var result = value is RawValue raw ? _workspace.SetValue(row, raw) : _workspace.SetValue(row, (string)value);
            ShowSource();
            if (result.ToWrite != null)
                await Change(row, result.ToWrite);
        }

        /// <summary>False if the entry is refused, or if the question about writing it is now to be answered.</summary>
        private bool FinishEntry()
        {
            var wasAsking = _isAsking;
            return _grid.FinishEntry() && _isAsking == wasAsking;
        }

        private void Undo()
        {
            var key = _workspace.Undo(_grid.CurrentTreeRow);
            var row = _workspace.Rows.Reveal(key);
            if (row != null)
                _grid.Choose(row);
            Tell(AppText.Format("Edit_Undone", key));
        }

        private void UndoAll() => _workspace.UndoAll();

        /// <summary>Asks for the two sources. False if nothing was changed.</summary>
        internal bool Compare()
        {
            if (_isAsking || !Check(WorkspaceCommand.Compare))
                return false;
            _isAsking = true;
            var reservation = Reserve();
            try
            {
                var choice = _dialogs.AskComparison(this, _workspace.GetComparisonOffer(), OpenOther);
                if (choice == null || !Check(WorkspaceCommand.Compare))
                    return false;
                _workspace.Compare(choice.Value.First, choice.Value.Second);
                _grid.Focus();
                return true;
            }
            finally
            {
                reservation.Dispose();
                EndAsking();
            }
        }

        /// <summary>A second file, only for comparing; null if there is none that can be compared.</summary>
        private async Task<ParameterArchive> OpenOther(IWin32Window owner)
        {
            var path = _dialogs.ChooseFile(owner, _settings.Folder);
            if (path == null || !Check(WorkspaceCommand.Compare))
                return null;
            var other = await _workspace.OpenOther(path);
            if (IsDisposed)
                return null;
            if (other.IsOtherDevice)
                _dialogs.ShowMessage(owner, AppText.Format("Compare_OtherDevice", Path.GetFileName(other.Result.Path)));
            else if (!other.Result.Succeeded || other.Result.Problems.Count > 0)
                _dialogs.ShowProblems(owner, other.Result, Path.GetFileName(_workspace.File.Path));
            return other.File;
        }

        internal void ShowOnlyDifferences()
        {
            _workspace.Rows.OnlyDifferences = !_workspace.Rows.OnlyDifferences;
            UpdateCommands();
        }

        internal void GoToDifference(bool forward)
        {
            var row = _workspace.Rows.FindDifference(_grid.CurrentTreeRow, forward);
            if (row == null)
                _dialogs.ShowMessage(this, AppText.Get("Compare_NoDifference"));
            else
                _grid.Choose(row);
        }

        private void ShowFrames()
        {
            if (_frames == null || _frames.IsDisposed)
                _frames = new FramesWindow(() => _workspace.Frames, () => _workspace.Attempt?.Adapter);
            if (_frames.Visible)
                _frames.Activate();
            else
                _frames.Show(this);
        }

        private void CheckAdapter()
        {
            if (_workspace.Connection == ConnectionState.Online)
                _workspace.CheckAdapter(_workspace.GetAdapters());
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

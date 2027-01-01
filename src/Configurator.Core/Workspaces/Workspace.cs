using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Security;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Problems;
using Configurator.Core.Routing;
using Configurator.Core.Values;

namespace Configurator.Core.Workspaces
{
    public enum WorkspaceCommand
    {
        Open,
        SelectVersion,
        Search,

        /// <summary>Opening and closing rows, showing hidden ones.</summary>
        ChangeRows,
        Connect,
        Disconnect,

        /// <summary>
        /// Ends a search, which keeps the devices found, or connecting, so that the state is the one before, or an operation with the device, which keeps what was
        /// done so far.
        /// </summary>
        Cancel,
        ReadAgain,

        /// <summary>Reading everything from the device for a backup.</summary>
        Load,

        /// <summary>Writing the chosen version into the device.</summary>
        LoadInto,

        /// <summary>Changes, or values that were loaded from the device.</summary>
        Save,

        /// <summary>Into a new file; also a version without changes.</summary>
        SaveAs,

        /// <summary>Taking back one change that is not saved.</summary>
        Undo,
        UndoAll,

        /// <summary>The values of the file and of the device side by side.</summary>
        ShowFileAndDevice,

        /// <summary>Two sources of the user's choice, completely.</summary>
        Compare,

        /// <summary>Leaving out the rows that do not differ.</summary>
        OnlyDifferences,

        /// <summary>Whether the comparison is about the settings or about everything.</summary>
        SetComparisonMode,

        /// <summary>The next or the previous row that differs.</summary>
        GoToDifference,
        ShowFrames
    }

    /// <summary>What has to be done before a command is available.</summary>
    public enum MissingStep { None, WaitForOperation, OpenFile, Connect, Disconnect, NothingToSave, SaveEdits, NothingToUndo, Compare }

    /// <summary>See "States of the connection" in data-model.md.</summary>
    public enum ConnectionState { Offline, Connecting, Online, Lost }

    /// <summary>The connection to a router; see "State of a route connection" in specs/004-modbus-router/data-model.md.</summary>
    public enum RouteState
    {
        Closed,
        Opening,
        Open,

        /// <summary>It ended without the user; see <see cref="Workspace.RouteLoss"/>.</summary>
        Lost
    }

    /// <summary>What the program is doing. Reading the visible rows does not count; "Reading" is that of chosen values for an agent.</summary>
    public enum WorkspaceOperation { None, Opening, Connecting, Disconnecting, Loading, Planning, Writing, Saving, Searching, OpeningRoute, Reading }

    public enum WorkspaceDisplay
    {
        /// <summary>Offline those of the version, otherwise those of the device.</summary>
        Values,

        /// <summary>Only the visible rows of the device are read.</summary>
        FileAndDevice,

        /// <summary><see cref="Workspace.FirstSource"/> and <see cref="Workspace.SecondSource"/>.</summary>
        Comparison
    }

    [Flags]
    public enum WorkspaceChange
    {
        None = 0,

        /// <summary>Another file or description, with other rows.</summary>
        Rows = 1,

        /// <summary>Another version of the file is chosen.</summary>
        Version = 2,

        /// <summary>The operation or the availability of commands.</summary>
        State = 4,

        /// <summary>The connection, its device or the display.</summary>
        Connection = 8,

        /// <summary>The device has sent values.</summary>
        Values = 16,

        /// <summary>The progress of the operation.</summary>
        Progress = 32,

        /// <summary>The list of devices found.</summary>
        Devices = 64
    }

    public sealed class WorkspaceChangedEventArgs : EventArgs
    {
        internal WorkspaceChangedEventArgs(WorkspaceChange change) => Change = change;

        public WorkspaceChange Change { get; }
    }

    /// <summary>How opening a file ended. Problems can also be warnings of a file that was opened.</summary>
    public sealed class OpenResult
    {
        internal OpenResult(string path, bool succeeded, IReadOnlyList<Problem> problems, Exception error, bool mustDisconnect = false)
        {
            Path = path;
            Succeeded = succeeded;
            Problems = problems;
            Error = error;
            MustDisconnect = mustDisconnect;
        }

        public string Path { get; }
        public bool Succeeded { get; }
        public IReadOnlyList<Problem> Problems { get; }

        /// <summary>The file could not be accessed; null otherwise.</summary>
        public Exception Error { get; }

        /// <summary>
        /// The file is good, but was not opened: its description is not the one of the connected device (FR-021).
        /// </summary>
        public bool MustDisconnect { get; }
    }

    /// <summary>
    /// The state of the program without its window. It is used and changed only on one thread, that of the window;
    /// long work is done outside it, and the result comes back through the synchronization context.
    /// </summary>
    public sealed class Workspace : IDisposable
    {
        private readonly DeviceAccess _access;
        private readonly Events _events;

        private string _language = "en";
        private bool _isOpening;
        private bool _isSaving;
        private bool _isCancelling;

        // The connection. A worker exists while connecting and online, the values also after a loss.
        private DeviceWorker _worker;
        private DeviceSession _session;
        private OnlineValues _online;
        private DescriptionEntry _connected;
        private ConnectionRequest _request;
        private TaskCompletionSource<ConnectResult> _connecting;
        private TaskCompletionSource<bool> _disconnecting;

        /// <summary>What the device is doing for the user, one at a time.</summary>
        private DeviceOperation _running;

        /// <summary>The operation of an agent that ends when the person needs the program, or null.</summary>
        private Task _yielding;

        /// <summary>The changes of the chosen version; null without a file.</summary>
        private OfflineEdits _edits;

        private ValueInput _input;

        /// <summary>The communication settings were changed, so that the ones used last do not fit any more.</summary>
        private bool _needsNewSettings;

        // The search. Its worker exists only while it runs, and never beside the one of a connection.
        private DeviceWorker _searcher;
        private TaskCompletionSource<SearchResult> _searching;
        private readonly List<FoundDevice> _found = new List<FoundDevice>();

        /// <summary>The description that <see cref="_found"/> belongs to.</summary>
        private DescriptionEntry _searched;

        // The connection to a router. It stays between searching and connecting (research R-17 of specs/004-modbus-router).
        private IRouteConnection _route;

        /// <summary>Without what the connection knows better while it is open.</summary>
        private Route _way;
        private DeviceWorker _router;
        private TaskCompletionSource<RouteResult> _openingRoute;

        /// <summary>The keys that were right, only until the program ends.</summary>
        private readonly Dictionary<Route, RouterKey> _keys = new Dictionary<Route, RouterKey>();

        /// <summary>The key of the connection that is being made.</summary>
        private RouterKey _key;

        /// <summary>How the window asks about a converter; null if nobody can be asked.</summary>
        private Func<RouteIdentity, bool, bool> _consent;

        /// <summary>The converters to which the user has agreed: where they are, or for those that call their address.</summary>
        private readonly HashSet<string> _consents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Those that the user does not want, until the waiting has ended; many call again and again.</summary>
        private readonly HashSet<string> _declined = new HashSet<string>();

        // The last successful connection, and the description it was made with.
        private PreviousSession _last;
        private DescriptionEntry _lastDescription;

        // Timeout and repetitions of the last search or connection.
        private SessionOptions _options;
        private DescriptionEntry _optionsDescription;

        /// <summary>The description by which <see cref="Loaded"/> was read.</summary>
        private DescriptionEntry _loadedBy;

        /// <summary>The second file that was used last for a comparison.</summary>
        private ParameterArchive _other;

        /// <summary>What a comparison with the device reads.</summary>
        private IReadOnlyList<ItemKey> _needed = new ItemKey[0];

        public Workspace() : this(DeviceAccess.Default)
        {
        }

        internal Workspace(DeviceAccess access)
        {
            _access = access;
            _events = new Events(this);
        }

        public event EventHandler<WorkspaceChangedEventArgs> Changed;

        /// <summary>The open file, or null.</summary>
        public ParameterArchive File { get; private set; }

        /// <summary>The version that is chosen, or null.</summary>
        public ValueVersion Version { get; private set; }

        /// <summary>The rows of the table, or null while no description is known.</summary>
        public RowTree Rows { get; private set; }

        /// <summary>What the rows show; null while no description is known.</summary>
        public RowValues Values { get; private set; }

        /// <summary>That of the file, or without a file that of the connected device, or null.</summary>
        public DeviceDescription Description => File?.Description ?? (_online != null ? _connected : Loaded != null ? _loadedBy : null)?.Description;

        /// <summary>Values that were loaded from the device and are not saved, or null.</summary>
        public ValueVersion Loaded { get; private set; }

        /// <summary>How many values of the chosen version are changed and not saved.</summary>
        public int EditCount => _edits?.Count ?? 0;

        /// <summary>Saved with versions that are changed by hand.</summary>
        public string Program { get; set; } = typeof(Workspace).Assembly.GetName().Version.ToString();

        /// <summary>What closing the program would lose.</summary>
        public PendingLoss PendingLoss => (Loaded != null ? PendingLoss.LoadedValues : PendingLoss.None) |
                                          (EditCount > 0 ? PendingLoss.OfflineEdits : PendingLoss.None) |
                                          (_online?.Changed.Count > 0 ? PendingLoss.ChangedInDevice : PendingLoss.None);

        public WorkspaceOperation Operation => _disconnecting != null ? WorkspaceOperation.Disconnecting :
            _connecting != null ? WorkspaceOperation.Connecting :
            _searching != null ? WorkspaceOperation.Searching :
            _openingRoute != null ? WorkspaceOperation.OpeningRoute :
            _running != null ? _running.Kind :
            _isSaving ? WorkspaceOperation.Saving :
            _isOpening ? WorkspaceOperation.Opening : WorkspaceOperation.None;

        /// <summary>A long operation is running.</summary>
        public bool IsBusy => Operation != WorkspaceOperation.None;

        /// <summary>
        /// A command or dialog of the person is running, so that agents have to wait (research R-8 of specs/008-mcp-server). Set by the window; it
        /// does not limit the commands here.
        /// </summary>
        public bool IsReserved { get; set; }

        /// <summary>The operation that is running belongs to an agent and gives way to the person; see <see cref="YieldToPerson"/>.</summary>
        public bool IsYielding => _yielding != null && IsBusy;

        /// <summary>Of a search or of an operation with the device; null otherwise.</summary>
        public OperationProgress Progress { get; private set; }

        public ConnectionState Connection => _connecting != null ? ConnectionState.Connecting :
            _online == null ? ConnectionState.Offline :
            _worker != null ? ConnectionState.Online : ConnectionState.Lost;

        public RouteState RouteState { get; private set; }

        /// <summary>The way to the router that is connected or was lost, or that is being connected; null for a direct connection.</summary>
        public Route Route
        {
            get => _route?.Route ?? _way;
            private set => _way = value;
        }

        /// <summary>During a search or while connecting: the converter has to call again, because the other kind is tried.</summary>
        public bool IsConverterAwaited { get; private set; }

        /// <summary>What the router told about itself; null without a connection to it.</summary>
        public RouteIdentity RouteIdentity => _route?.Identity;

        /// <summary>Why the connection to the router ended, or null.</summary>
        public PortFailure RouteLoss { get; private set; }

        /// <summary>While waiting for a router: who called last and was not let in, or null.</summary>
        public RouteRefusal RouteRefusal { get; private set; }

        /// <summary>The settings of the connected device, also after a loss; null while offline.</summary>
        public ConnectionAttempt Attempt => _session?.Attempt;

        /// <summary>What the device told about itself, also after a loss; null while offline.</summary>
        public DeviceIdentity Device => _session?.Identity;

        /// <summary>
        /// False if the description cannot confirm the type of the connected device, so that its values may be shown
        /// wrongly, and it is not the one of the previous session either; also after a loss (FR-015c).
        /// </summary>
        public bool IsIdentified { get; private set; } = true;

        /// <summary>What the last search has found so far; empty after another description was chosen.</summary>
        public IReadOnlyList<FoundDevice> FoundDevices => _found;

        /// <summary>Why the connection was lost, or null.</summary>
        public ExchangeResult LossReason { get; private set; }

        /// <summary>The frames of the present or last connection, or null.</summary>
        public FrameRecord Frames { get; private set; }

        public WorkspaceDisplay Display { get; private set; }

        /// <summary>Null without a comparison.</summary>
        public ComparisonSource FirstSource { get; private set; }

        /// <summary>Null without a comparison.</summary>
        public ComparisonSource SecondSource { get; private set; }

        /// <summary>Every comparison begins with the settings, and so does everything that is no comparison (FR-027a).</summary>
        public ComparisonMode ComparisonMode { get; private set; }

        /// <summary>
        /// How much of the device a comparison has read; null when nothing more will come. This is no operation:
        /// everything else stays possible.
        /// </summary>
        public OperationProgress ComparisonProgress
        {
            get
            {
                var done = Connection == ConnectionState.Online ? _needed.Count(_online.IsRead) : _needed.Count;
                return done == _needed.Count ? null : new OperationProgress(done, _needed.Count, null);
            }
        }

        internal DeviceWorker Worker => _router ?? _searcher ?? _worker;

        /// <summary>That of the present or lost connection, or null. Every connection has another one.</summary>
        internal DeviceSession Session => _session;

        /// <summary>What is known about the values of the device, also after a loss; null while offline.</summary>
        internal IRowSource DeviceValues => _online;

        public string Language
        {
            get => _language;
            set
            {
                _language = value;
                ApplyLanguage(Rows, Values);
            }
        }

        /// <summary>Whether a command is available, or what is missing. The only place with these rules.</summary>
        public MissingStep CanDo(WorkspaceCommand command) => CanDo(command, false);

        /// <summary>The same for the person, for whom an operation of an agent gives way: <see cref="YieldToPerson"/> has to be called before the command.</summary>
        public MissingStep CanDoAfterYielding(WorkspaceCommand command) => CanDo(command, IsYielding);

        /// <param name="isYielded">As if the operation that is running had been cancelled.</param>
        private MissingStep CanDo(WorkspaceCommand command, bool isYielded)
        {
            var isBusy = IsBusy && !isYielded;
            var hasWorker = _worker != null && !(isYielded && _connecting != null);
            switch (command)
            {
                case WorkspaceCommand.Open:
                    return isBusy ? MissingStep.WaitForOperation : MissingStep.None;
                case WorkspaceCommand.SelectVersion:
                    return isBusy ? MissingStep.WaitForOperation : File == null ? MissingStep.OpenFile : MissingStep.None;
                case WorkspaceCommand.Connect:
                    return isBusy ? MissingStep.WaitForOperation : hasWorker ? MissingStep.Disconnect : MissingStep.None;
                case WorkspaceCommand.Disconnect:
                    return (_disconnecting != null || _searching != null || _openingRoute != null) && !isYielded ? MissingStep.WaitForOperation :
                        Connection == ConnectionState.Offline || isYielded && _online == null ? MissingStep.Connect : MissingStep.None;
                case WorkspaceCommand.Cancel:
                    return (Operation == WorkspaceOperation.Connecting || Operation == WorkspaceOperation.Searching || Operation == WorkspaceOperation.OpeningRoute || Operation == _running?.Kind) && !_isCancelling ? MissingStep.None : MissingStep.WaitForOperation;
                case WorkspaceCommand.ReadAgain:
                case WorkspaceCommand.Load:
                    return isBusy ? MissingStep.WaitForOperation : !hasWorker ? MissingStep.Connect : MissingStep.None;
                case WorkspaceCommand.LoadInto:
                    return isBusy ? MissingStep.WaitForOperation : File == null ? MissingStep.OpenFile : !hasWorker ? MissingStep.Connect :
                        EditCount > 0 ? MissingStep.SaveEdits : MissingStep.None;
                case WorkspaceCommand.Save:
                    return isBusy ? MissingStep.WaitForOperation : Loaded == null && EditCount == 0 ? MissingStep.NothingToSave : MissingStep.None;
                case WorkspaceCommand.SaveAs:
                    return isBusy ? MissingStep.WaitForOperation : Loaded == null && File == null ? MissingStep.OpenFile : MissingStep.None;
                case WorkspaceCommand.Undo:
                case WorkspaceCommand.UndoAll:
                    return isBusy ? MissingStep.WaitForOperation : EditCount == 0 ? MissingStep.NothingToUndo : MissingStep.None;
                case WorkspaceCommand.ShowFileAndDevice:
                    return File == null ? MissingStep.OpenFile : _online == null ? MissingStep.Connect : MissingStep.None;
                case WorkspaceCommand.Compare:
                    return isBusy ? MissingStep.WaitForOperation : File == null ? MissingStep.OpenFile : MissingStep.None;
                case WorkspaceCommand.OnlyDifferences:
                case WorkspaceCommand.SetComparisonMode:
                    return Display != WorkspaceDisplay.Comparison ? MissingStep.Compare : MissingStep.None;
                case WorkspaceCommand.GoToDifference:
                    return Display == WorkspaceDisplay.Values ? MissingStep.Compare : MissingStep.None;
                case WorkspaceCommand.ShowFrames:
                    return Frames == null ? MissingStep.Connect : MissingStep.None;
                default:
                    return Rows == null ? MissingStep.OpenFile : MissingStep.None;
            }
        }

        /// <summary>
        /// Opens a file and shows its last version. After a failure everything stays as it was. A connection is kept
        /// if the file has the same description, byte for byte (research R-16).
        /// </summary>
        /// <param name="disconnect">The user agreed to disconnect a device with another description.</param>
        /// <param name="discard">The user agreed to lose <see cref="PendingLoss"/>; they are lost only if the file is opened.</param>
        public async Task<OpenResult> Open(string path, bool disconnect = false, bool discard = false)
        {
            Require(WorkspaceCommand.Open);
            RequireNoLoss(PendingLoss, discard);
            SetOpening(true);
            try
            {
                RowTree rows = null;
                RowValues values = null;
                var result = await Task.Run(() =>
                {
                    var read = Read(path);
                    if (read.File != null)
                    {
                        // The rows of a large description are also made outside the thread of the window.
                        rows = new RowTree(read.File.Description);
                        values = new RowValues(read.File.Description);
                        ApplyLanguage(rows, values);
                    }

                    return read;
                });
                if (result.File == null)
                    return result.Result;
                var showHidden = Rows?.ShowHidden == true;
                if (_online != null && !_connected.HasSameBytes(CreateEntry(result.File)))
                {
                    if (_worker != null && !disconnect)
                        return new OpenResult(result.Result.Path, false, result.Result.Problems, null, true);
                    await Disconnect(true);
                }

                EndComparison();
                // Without a file before, the changes in the device are not in any file yet.
                if (File != null)
                    _online?.ForgetChanged();
                if (_other?.Description.Device.Id != result.File.Description.Device.Id)
                    _other = null;
                Loaded = null;
                rows.ShowHidden = showHidden;
                File = result.File;
                FollowDescription(CreateEntry(File));
                SetVersion(File.Versions.Last());
                SetRows(rows, values);
                ShowValues();
                OnChanged(WorkspaceChange.Rows | WorkspaceChange.Version);
                return result.Result;
            }
            finally
            {
                SetOpening(false);
            }
        }

        /// <param name="discard">The user agreed to lose <see cref="PendingLoss"/>.</param>
        public void SelectVersion(int number, bool discard = false)
        {
            Require(WorkspaceCommand.SelectVersion);
            var version = File.Versions.FirstOrDefault(v => v.Number == number) ?? throw new ArgumentOutOfRangeException(nameof(number));
            if (version == Version && Loaded == null)
                return;
            RequireNoLoss(PendingLoss.LoadedValues | PendingLoss.OfflineEdits, discard);
            // Then there is nothing to save any more.
            var change = Loaded == null && EditCount == 0 && Display != WorkspaceDisplay.Comparison ? WorkspaceChange.Version : WorkspaceChange.Version | WorkspaceChange.State | WorkspaceChange.Connection;
            Loaded = null;
            SetVersion(version);
            // The user wants to see this one.
            EndComparison();
            ShowValues();
            OnChanged(change);
        }

        /// <summary>
        /// The serial ports of the computer, or while there is a connection to a router those that it offers; can be called
        /// from any thread.
        /// </summary>
        public IReadOnlyList<AdapterInfo> GetAdapters() => Volatile.Read(ref _route)?.Adapters ?? _access.GetAdapters();

        /// <summary>
        /// The addresses under which a router can call this computer, the most likely one first. Can be called from any thread.
        /// </summary>
        public IReadOnlyList<string> GetReachableAddresses() => _access.GetReachableAddresses();

        /// <summary>The key with which there was a connection since the program was started, or null.</summary>
        public RouterKey FindKey(Route route) => route != null && _keys.TryGetValue(route, out var key) ? key : null;

        /// <summary>
        /// Connects to a router, or waits until one calls. A connection to another one ends before. Nothing is sent to a device. <see cref="Cancel"/> ends it.
        /// </summary>
        /// <param name="key">Null if none was entered; then no router is accepted, and while waiting with one no converter.</param>
        /// <param name="consent">
        /// Asks the user whether a converter of another manufacturer may be used, although a router was expected if the second value is
        /// true; on the thread of the window. Null: only those to which the user has agreed already.
        /// </param>
        public Task<RouteResult> OpenRoute(Route route, RouterKey key, Func<RouteIdentity, bool, bool> consent = null)
        {
            Require(WorkspaceCommand.Connect);
            if (route == null)
                throw new ArgumentNullException(nameof(route));

            // Made first, because it can fail.
            _router = new DeviceWorker(_access, _events);
            EndRoute();
            _key = key;
            _consent = consent;
            _declined.Clear();
            _openingRoute = new TaskCompletionSource<RouteResult>();
            var task = _openingRoute.Task;
            (Route, RouteState) = (route, RouteState.Opening);
            OnChanged(WorkspaceChange.State | WorkspaceChange.Connection);
            _router.OpenRoute(route, key);
            return task;
        }

        /// <summary>Ends the connection to a router that no device is connected through. Nothing happens without one.</summary>
        public void CloseRoute()
        {
            if (RouteState == RouteState.Closed)
                return;
            Require(WorkspaceCommand.Connect);
            EndRoute();
            OnChanged(WorkspaceChange.State | WorkspaceChange.Connection);
        }

        private void EndRoute()
        {
            _route?.Dispose();
            Volatile.Write(ref _route, null);
            (Route, RouteState, RouteLoss, RouteRefusal, IsConverterAwaited) = (null, RouteState.Closed, null, null, false);
        }

        /// <summary>
        /// What to offer for connecting. The previous session is that of the file, otherwise the last successful one with the
        /// same description, otherwise the one that the program remembers (research R-19).
        /// </summary>
        /// <param name="chosen">Needed only without an open file and without a lost connection.</param>
        public ConnectionProposal GetProposal(ProgramSettings settings, DescriptionEntry chosen = null)
        {
            var description = GetPresentEntry() ?? chosen ?? throw new ArgumentNullException(nameof(chosen));
            FollowDescription(description);
            var sessions = new[] { Version }.Concat(File?.Versions.Reverse() ?? new ValueVersion[0])
                .Where(v => v?.Connection != null).Select(v => new PreviousSession(v.Connection, v.Device)).ToList();
            if (_lastDescription?.HasSameBytes(description) == true)
                sessions.Add(_last);
            var remembered = settings?.Connection;
            var definition = description.Description.Interfaces.FirstOrDefault(i => i.Accepts(remembered));
            if (definition != null && settings.Device?.DescriptionId == description.Description.Device.Id)
                sessions.Add(new PreviousSession(new ConnectionData(definition, remembered, settings.Route?.IsConverter == true ? null : new AdapterIdentity(null, null, null, settings.Port), settings.Route),
                    new DeviceIdentity(settings.Device.Model, null, settings.Device.Serial)));
            var proposal = new ConnectionProposal(description, sessions, _optionsDescription?.HasSameBytes(description) == true ? _options : null,
                route => route?.IsConverter == true ? null : FindKey(route) ?? settings?.Key, settings?.Key != null);
            FollowProposal(proposal);
            return proposal;
        }

        /// <summary>
        /// The devices found may be older than the description, which is read again although it has the same bytes, and older
        /// than the previous session.
        /// </summary>
        private void FollowProposal(ConnectionProposal proposal)
        {
            var description = proposal.Description.Description;
            for (var i = 0; i < _found.Count; i++)
            {
                var (found, old) = (_found[i], _found[i].Attempt);
                var definition = description.Interfaces.First(d => d.Id == old.Interface.Id);
                var isPrevious = IdentityComparer.IsSame(proposal.SavedDevice, proposal.Saved?.Settings, found.Identity, old.Settings);
                _found[i] = new FoundDevice(new ConnectionAttempt(definition, old.Settings, old.Adapter, old.IsSaved), found.Identity,
                    DeviceFinder.GetKind(description, found.Checks, isPrevious), found.Checks);
            }
        }

        /// <summary>The devices found belong to one description only.</summary>
        private void FollowDescription(DescriptionEntry description)
        {
            if (_searched?.HasSameBytes(description) == false)
                _found.Clear();
        }

        /// <summary>
        /// Looks for devices and only reads. The connection and the values stay as they are; the devices are in
        /// <see cref="FoundDevices"/>, also after <see cref="Cancel"/>.
        /// </summary>
        public Task<SearchResult> Search(SearchRequest request)
        {
            Require(WorkspaceCommand.Connect);
            if (request == null)
                throw new ArgumentNullException(nameof(request));
            RequireDescription(request.Description);
            if (request.Adapters.Any(a => a.Route != null && !a.Route.IsSameWay(_route?.Route)))
                throw new ArgumentException("There is no connection to the router of an adapter.", nameof(request));

            // Made first, because it can fail.
            _searcher = new DeviceWorker(_access, _events, _route);
            _searched = _optionsDescription = request.Description;
            _options = request.Options;
            _found.Clear();
            _searching = new TaskCompletionSource<SearchResult>();
            var task = _searching.Task;
            OnChanged(WorkspaceChange.State | WorkspaceChange.Devices);
            _searcher.Search(request);
            return task;
        }

        private void RequireDescription(DescriptionEntry description)
        {
            if (GetPresentEntry()?.HasSameBytes(description) == false)
                throw new ArgumentException("The description is not the one that is shown.", nameof(description));
        }

        /// <summary>
        /// The request that made the lost connection, to connect again; null otherwise, and also when the connection was
        /// lost by writing new communication settings. Then the user has to enter them, because the description does not
        /// tell which parameter holds which setting.
        /// </summary>
        public ConnectionRequest LostRequest => Connection == ConnectionState.Lost && !_needsNewSettings ? CreateLostRequest() : null;

        /// <summary>
        /// Connects and begins to read the visible rows. After a failure the state is the one before, so that values
        /// from before a loss are kept. A connection to the router is made first if it does not exist any more; it needs
        /// the key of <see cref="FindKey"/>.
        /// </summary>
        public Task<ConnectResult> Connect(ConnectionRequest request)
        {
            Require(WorkspaceCommand.Connect);
            if (request == null)
                throw new ArgumentNullException(nameof(request));
            RequireDescription(request.Description);

            // Made first, because it can fail.
            var route = request.Attempt.Adapter?.Route;
            var isOpen = route != null && route.IsSameWay(_route?.Route);
            _worker = new DeviceWorker(_access, _events, isOpen ? _route : null);
            if (!isOpen)
                EndRoute();
            _key = FindKey(route);
            _consent = null;
            if (route != null && !isOpen)
                (Route, RouteState) = (route, RouteState.Opening);
            _request = request;
            _optionsDescription = request.Description;
            _options = request.Options;
            _connecting = new TaskCompletionSource<ConnectResult>();
            var task = _connecting.Task;
            OnChanged(WorkspaceChange.State | WorkspaceChange.Connection);
            _worker.Connect(request, _key);
            return task;
        }

        /// <summary>
        /// Stops a search, connecting or the operation with the device after the present request; <see cref="Search"/>,
        /// <see cref="OpenRoute"/> and <see cref="Connect"/> then end as cancelled, <see cref="Load"/> with what was read so far, and <see cref="Execute"/> with a report.
        /// </summary>
        public void Cancel()
        {
            Require(WorkspaceCommand.Cancel);
            _isCancelling = true;
            OnChanged(WorkspaceChange.State);
            if (_running != null)
                _worker?.CancelOperation();
            else
                Worker?.Disconnect();
        }

        /// <summary>
        /// Reads some items and what is needed to show them, whether they are known or not. They are shown like all values of the device. Nothing is
        /// written.
        /// </summary>
        /// <returns>Null if the connection ended before; after an early end the values read so far.</returns>
        internal Task<ItemValues> ReadItems(IReadOnlyList<ItemKey> keys)
        {
            Require(WorkspaceCommand.ReadAgain);
            if (keys == null)
                throw new ArgumentNullException(nameof(keys));
            var task = Start<ItemValues>(WorkspaceOperation.Reading);
            _worker.ReadItems(keys);
            return task;
        }

        /// <summary>Begins an operation that gives way to the person. It must not write.</summary>
        internal async Task<T> RunYielding<T>(Func<Task<T>> begin)
        {
            if (_yielding != null)
                throw new InvalidOperationException("Another one is running.");
            var end = new TaskCompletionSource<bool>();
            _yielding = end.Task;
            try
            {
                return await begin();
            }
            finally
            {
                _yielding = null;
                end.SetResult(true);
                OnChanged(WorkspaceChange.State);
            }
        }

        /// <summary>
        /// Ends a search, connecting or reading of an agent after the present request, and waits for that. Nothing happens if none is running: a write
        /// is never ended by this, and neither is work of the person.
        /// </summary>
        public async Task YieldToPerson()
        {
            var end = _yielding;
            if (end == null)
                return;
            if (CanDo(WorkspaceCommand.Cancel) == MissingStep.None)
                Cancel();
            await end;
        }

        /// <summary>
        /// Reads everything that belongs in a backup. What was read is then in <see cref="Loaded"/> until it is saved,
        /// also after an early end. If nothing was read, everything stays as it was.
        /// </summary>
        /// <param name="program">Version of the program, for the file.</param>
        /// <param name="discard">The user agreed to lose <see cref="PendingLoss"/>.</param>
        /// <returns>Null if the connection ended before.</returns>
        public Task<ReadOutcome> Load(string program, bool discard = false)
        {
            Require(WorkspaceCommand.Load);
            RequireNoLoss(PendingLoss.LoadedValues | PendingLoss.OfflineEdits, discard);
            if (program == null)
                throw new ArgumentNullException(nameof(program));
            var task = Start<ReadOutcome>(WorkspaceOperation.Loading);
            _worker.ReadAll(program);
            return task;
        }

        /// <summary>
        /// Reads what is needed for the list of changes that lead the device to the chosen version. Nothing is written.
        /// </summary>
        /// <param name="program">Version of the program, for the copy of the present values.</param>
        /// <returns>Null if the connection ended before; a plan whose reading ended early is blocked.</returns>
        public Task<ChangePlan> PlanRestore(string program)
        {
            Require(WorkspaceCommand.LoadInto);
            if (program == null)
                throw new ArgumentNullException(nameof(program));
            var task = Start<ChangePlan>(WorkspaceOperation.Planning);
            _worker.PlanRestore(Version, program);
            return task;
        }

        /// <summary>Why no value can be entered in the row now. The only place with these rules.</summary>
        public EditObstacle FindObstacle(Row row)
        {
            if (row?.Key == null)
                return EditObstacle.NoValue;
            var item = row.Item;
            if (item == null)
                return EditObstacle.UnknownItem;
            if (item.Access == Access.Read)
                return EditObstacle.ReadOnly;
            if (item.IsDiagnostic)
                return EditObstacle.Diagnostic;
            if (IsBusy && !IsYielding)
                return EditObstacle.WaitForOperation;
            if (Display == WorkspaceDisplay.Comparison)
                return EditObstacle.Comparison;
            if (Connection == ConnectionState.Lost)
                return EditObstacle.Lost;
            if (Connection == ConnectionState.Online)
                return _session.CanWrite(item) ? EditObstacle.None : EditObstacle.NotWritable;
            return Loaded != null ? EditObstacle.SaveFirst :
                File == null ? EditObstacle.OpenFile :
                item.Access == Access.Write ? EditObstacle.NotInFile : EditObstacle.None;
        }

        /// <summary>What an editor for the row starts with; null if <see cref="FindObstacle"/> gives a reason.</summary>
        public EntryOffer GetEntryOffer(Row row) => FindObstacle(row) == EditObstacle.None ? Values.CreateOffer(row.Item, EditedSource) : null;

        /// <summary>
        /// Checks an entry without keeping it. Online a limit that another parameter holds may have changed since it was
        /// read, so such an entry is accepted here and decided by <see cref="PlanChange"/>, which reads it again.
        /// </summary>
        public EntryResult CheckValue(Row row, string text)
        {
            RequireEditable(row);
            var raw = _input.Read(row.Item, text, EditedSource, out var input);
            var isOpen = Connection == ConnectionState.Online && raw != null && input.RelatedItem != null;
            return input.Status == InputStatus.Valid || isOpen || IsFormer(row, raw) ? Accept(raw) : Values.Refuse(row.Item, input);
        }

        /// <param name="value">One of <see cref="EntryOffer.Choices"/>.</param>
        public EntryResult CheckValue(Row row, RawValue value)
        {
            RequireEditable(row);
            var input = _input.Check(row.Item, value ?? throw new ArgumentNullException(nameof(value)), EditedSource);
            return input.Status == InputStatus.Valid || IsFormer(row, value) ? Accept(value) : Values.Refuse(row.Item, input);
        }

        /// <summary>The value of the version can always be entered again, also if it never was a valid one.</summary>
        private bool IsFormer(Row row, RawValue raw) => Connection != ConnectionState.Online && raw != null && raw.Equals(_edits.Version.Find(row.Key));

        /// <summary>
        /// Enters a value. Offline it is kept in memory until it is saved. Online it is only checked, and the result has
        /// the value for <see cref="PlanChange"/>. It never writes anything, neither into the file nor into the device.
        /// </summary>
        public EntryResult SetValue(Row row, string text)
        {
            var result = CheckValue(row, text);
            if (result.IsAccepted && result.ToWrite == null)
                Keep(row, _input.Read(row.Item, text, EditedSource, out _));
            return result;
        }

        /// <param name="value">One of <see cref="EntryOffer.Choices"/>.</param>
        public EntryResult SetValue(Row row, RawValue value)
        {
            var result = CheckValue(row, value);
            if (result.IsAccepted && result.ToWrite == null)
                Keep(row, value);
            return result;
        }

        /// <summary>Takes back the change of the row, or the last one if this row is not changed.</summary>
        /// <param name="row">Can be null.</param>
        /// <returns>What has its former value again.</returns>
        public ItemKey Undo(Row row)
        {
            Require(WorkspaceCommand.Undo);
            var key = row?.Key != null && _edits.IsEdited(row.Key) ? row.Key : _edits.Last;
            _edits.Undo(key);
            ShowEdits();
            return key;
        }

        public void UndoAll()
        {
            Require(WorkspaceCommand.UndoAll);
            _edits.UndoAll();
            ShowEdits();
        }

        /// <summary>Reads what the user has to know before one value is written into the device. Nothing is written.</summary>
        /// <param name="value">From <see cref="EntryResult.ToWrite"/>.</param>
        /// <returns>Null if the connection ended before; a plan whose reading ended early is blocked.</returns>
        public Task<ChangePlan> PlanChange(Row row, RawValue value)
        {
            RequireEditable(row);
            Require(WorkspaceCommand.ReadAgain);
            if (value == null)
                throw new ArgumentNullException(nameof(value));
            var task = Start<ChangePlan>(WorkspaceOperation.Planning);
            _worker.PlanChange(row.Key, value);
            return task;
        }

        /// <summary>Whether the person may be asked about changes that an agent proposes. Nothing is written.</summary>
        /// <returns>Null if the connection ended before.</returns>
        internal Task<ProposalCheck> CheckProposal(IReadOnlyDictionary<ItemKey, RawValue> values)
        {
            Require(WorkspaceCommand.ReadAgain);
            if (values == null)
                throw new ArgumentNullException(nameof(values));
            var task = Start<ProposalCheck>(WorkspaceOperation.Planning);
            _worker.CheckProposal(values);
            return task;
        }

        /// <summary>
        /// Reads all present values, for the list of changes that an agent proposes and for the copy before them. Marked items are not in the plan until the
        /// person has chosen them; see <see cref="ChangePlanner.WithIncluded"/>.
        /// </summary>
        /// <param name="agent">The name that the agent told, or null.</param>
        /// <returns>Null if the connection ended before; a plan whose reading ended early is blocked.</returns>
        internal Task<ChangePlan> PlanProposal(IReadOnlyDictionary<ItemKey, RawValue> values, string agent)
        {
            Require(WorkspaceCommand.ReadAgain);
            if (values == null)
                throw new ArgumentNullException(nameof(values));
            var task = Start<ChangePlan>(WorkspaceOperation.Planning);
            _worker.PlanProposal(values, agent, Program);
            return task;
        }

        /// <summary>
        /// Where the copy before the changes of an agent goes: into the open file if it belongs to the connected device and everything in it is saved,
        /// otherwise into a new file (FR-033 of feature 008).
        /// </summary>
        /// <param name="folder">For new files.</param>
        internal ArchiveTarget CreateCopyTarget(string folder)
        {
            if (_session == null)
                throw new InvalidOperationException("No device is connected.");
            if (File != null && EditCount == 0 && Loaded == null &&
                _session.Compare(File.Versions.Last().Device).Checks.All(c => c.State != IdentityState.Mismatch || c.Property == IdentityProperty.Firmware))
                return File;
            // Both are told by others and could be anything.
            var parts = new[] { Description.Device.Name.Get("en"), _session.Identity?.Serial }.Select(Clean).Where(t => t.Length > 0);
            var name = string.Join("_", parts.Concat(new[] { _access.Clock.Now.LocalDateTime.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture) }));
            var path = Path.Combine(folder, name + ParameterArchive.FileExtension);
            for (var i = 2; System.IO.File.Exists(path); i++)
                path = Path.Combine(folder, name + "_" + i.ToString(CultureInfo.InvariantCulture) + ParameterArchive.FileExtension);
            return new ArchiveTarget(path, _connected.GetBytes());

            string Clean(string text) => string.Concat((text ?? "").Take(40).Select(c => c < 128 && char.IsLetterOrDigit(c) ? c : '-')).Trim('-');
        }

        /// <summary>What was changed singly in the device and not loaded since (FR-038).</summary>
        public IReadOnlyList<ChangedValue> GetChangedInDevice() => _online == null
            ? new ChangedValue[0]
            : (IReadOnlyList<ChangedValue>)_online.Changed.Select(i => new ChangedValue(i, Values.Format(i, _online.Find(i.Key), _online))).ToList();

        /// <summary>
        /// After a loss: takes what is known about the device as values to save, although they are not complete (FR-039).
        /// </summary>
        /// <param name="discard">The user agreed to lose other values that are not saved.</param>
        public void KeepKnown(bool discard = false)
        {
            if (Connection != ConnectionState.Lost || IsBusy)
                throw new InvalidOperationException("This is only possible after a loss of the connection.");
            RequireNoLoss(PendingLoss.LoadedValues | PendingLoss.OfflineEdits, discard);
            _edits?.UndoAll();
            Loaded = DeviceReader.CreateVersion(_session, new ItemValues(_online.Known, _online.Unread, ReadEnd.DeviceLost, null), _access.Clock.Now, ValueOrigin.Device, Program);
            _loadedBy = _connected;
            _online.ForgetChanged();
            ShowValues();
            OnChanged(WorkspaceChange.State | WorkspaceChange.Connection | WorkspaceChange.Values);
        }

        /// <summary>
        /// Writes what the user confirmed. Before a version is written, the present values are saved in the open file, unless
        /// the user declined that; the chosen version stays chosen. Afterwards the rows are read from the device again, after
        /// a single change only those that depend on it. A single change needs no file and does not change it.
        /// </summary>
        /// <param name="copy">Only for the changes of an agent, and needed for them: where the present values are saved first.</param>
        /// <returns>Null if the connection ended before; then nothing was written.</returns>
        public Task<ChangeReport> Execute(Confirmation confirmation, ArchiveTarget copy = null)
        {
            if (confirmation == null)
                throw new ArgumentNullException(nameof(confirmation));
            var isRestore = confirmation.Plan.Kind == ChangeKind.Restore;
            Require(isRestore ? WorkspaceCommand.LoadInto : WorkspaceCommand.ReadAgain);
            if (confirmation.Plan.Session != _session)
                throw new ArgumentException("The plan was made in another connection.", nameof(confirmation));
            if (isRestore && confirmation.Plan.Version != Version)
                throw new ArgumentException("The plan is for another version.", nameof(confirmation));
            if (confirmation.Plan.Kind == ChangeKind.Proposal == (copy == null))
                throw new ArgumentException("Only the changes of an agent need a place for the copy.", nameof(copy));
            var task = Start<ChangeReport>(WorkspaceOperation.Writing);
            _worker.Execute(confirmation, isRestore ? File : copy);
            return task;
        }

        /// <summary>The possibilities for the values that are not saved.</summary>
        /// <param name="asNewFile">Only a new file, also for a version without changes.</param>
        public SaveOffer GetSaveOffer(bool asNewFile = false)
        {
            Require(asNewFile ? WorkspaceCommand.SaveAs : WorkspaceCommand.Save);
            var targets = asNewFile || File == null ? new[] { SaveTarget.NewFile } :
                CanUpdateLast ? new[] { SaveTarget.NewVersion, SaveTarget.UpdateLast, SaveTarget.NewFile } :
                new[] { SaveTarget.NewVersion, SaveTarget.NewFile };
            var leftOut = Loaded != null ? new List<ItemKey>() : Version.Values.Keys.Where(k => Description.Find(k) == null).ToList();
            return new SaveOffer(CreateDraft(), Description, File, targets, leftOut);
        }

        /// <summary>Otherwise it would replace something that the values were not made from (FR-004).</summary>
        private bool CanUpdateLast => Loaded != null || Version == File.Versions.Last();

        private ValueVersion CreateDraft() => Loaded ?? _edits.CreateDraft(Description, _access.Clock.Now, Program);

        /// <summary>
        /// Saves the values that are not saved, or with a new file also a version without changes. The file is written
        /// outside the thread of the window; afterwards it is the open one, and shows the new version. After a failure
        /// everything stays as it was.
        /// </summary>
        /// <param name="path">Only for a new file.</param>
        /// <param name="includeSecrets">Only with the consent of the user for this save.</param>
        public async Task<SaveResult> Save(SaveTarget target, string path = null, string comment = null, bool includeSecrets = false)
        {
            Require(target == SaveTarget.NewFile ? WorkspaceCommand.SaveAs : WorkspaceCommand.Save);
            if (target != SaveTarget.NewFile && File == null)
                throw new InvalidOperationException("There is no file.");
            if (target == SaveTarget.UpdateLast && !CanUpdateLast)
                throw new InvalidOperationException("The changes were not made from the last version.");
            if (target == SaveTarget.NewFile && path == null)
                throw new ArgumentNullException(nameof(path));
            var file = File;
            var entry = GetPresentEntry();
            var version = CreateDraft().WithComment(comment);
            _isSaving = true;
            OnChanged(WorkspaceChange.State);
            try
            {
                ParameterArchive saved = null;
                var result = await Task.Run(() =>
                {
                    try
                    {
                        path = target == SaveTarget.NewFile ? Path.GetFullPath(path) : file.Path;
                        var written = target == SaveTarget.NewFile ? ParameterArchive.Create(path, entry.GetBytes(), version, includeSecrets) :
                            target == SaveTarget.UpdateLast ? file.ReplaceLast(file.Versions.Last(), version, includeSecrets) :
                            file.AddVersion(version, includeSecrets);
                        saved = written.Value;
                        return new SaveResult(path, written.Problems, null);
                    }
                    catch (Exception e) when (IsFileError(e))
                    {
                        return new SaveResult(path, new Problem[0], e);
                    }
                });
                if (saved == null)
                    return result;
                Loaded = null;
                File = saved;
                SetVersion(saved.Versions.Last());
                FollowSaved();
                ShowValues();
                OnChanged(WorkspaceChange.Version);
                return result;
            }
            finally
            {
                _isSaving = false;
                OnChanged(WorkspaceChange.State);
            }
        }

        /// <summary>Why the open file cannot be changed now for an agent, apart from a running command; null if it can.</summary>
        internal FileObstacle? FindFileObstacle(FileChangeKind kind) => File == null ? FileObstacle.NoFile :
            (PendingLoss & (PendingLoss.LoadedValues | PendingLoss.OfflineEdits)) != PendingLoss.None ? FileObstacle.UnsavedChanges :
            kind == FileChangeKind.Description && Connection != ConnectionState.Offline ? FileObstacle.Connected : (FileObstacle?)null;

        /// <summary>The window still has the file that the change was made for, and nothing that would be lost.</summary>
        internal bool CanStillChange(FileChangePlan plan) => plan.File == File && FindFileObstacle(plan.Kind) == null;

        /// <summary>A new version of the open file, made from one of its versions. Nothing is saved.</summary>
        /// <param name="values">Checked like an entry by hand.</param>
        /// <exception cref="FileChangeException">It is not possible.</exception>
        internal FileChangePlan PlanFileValues(int version, IReadOnlyDictionary<ItemKey, RawValue> values, string agent, string comment)
        {
            RequireFile(FileChangeKind.Values);
            return FileChangePlan.ForValues(File, version, values, _access.Clock.Now, Program, agent, comment);
        }

        /// <summary>Another description for the open file, whose versions stay. Nothing is saved.</summary>
        /// <exception cref="FileChangeException">It is not possible.</exception>
        /// <exception cref="IOException">The file cannot be read, or is not the one that was opened.</exception>
        internal async Task<FileChangePlan> PlanFileDescription(byte[] description)
        {
            RequireFile(FileChangeKind.Description);
            var (file, now) = (File, _access.Clock.Now);
            return await Task.Run(() => FileChangePlan.ForDescription(file, description, now));
        }

        private void RequireFile(FileChangeKind kind)
        {
            var obstacle = IsBusy ? FileObstacle.Busy : FindFileObstacle(kind);
            if (obstacle != null)
                throw new FileChangeException(obstacle.Value, obstacle == FileObstacle.NoFile ? "No file is open." : obstacle == FileObstacle.Busy ? "A command is running." :
                    obstacle == FileObstacle.Connected ? "The description can be changed only while no device is connected." : "The window has changes that are not saved.");
        }

        /// <summary>
        /// Changes the open file as the person has confirmed it. The whole file is copied first, and without the copy nothing is changed. Afterwards the new
        /// version is the chosen one; with a new description the chosen version stays. After a failure everything stays as it was.
        /// </summary>
        /// <param name="folder">For the copy.</param>
        /// <param name="onCopied">Gets the path of the copy or the error, on another thread and before the file is changed. It may throw an <see cref="IOException"/>.</param>
        internal async Task<FileChangeResult> Apply(FileConfirmation confirmation, string folder, Action<string, Exception> onCopied)
        {
            var plan = confirmation.Plan;
            if (IsBusy)
                throw new InvalidOperationException("A command is running.");
            confirmation.Use();
            if (!CanStillChange(plan))
                return new FileChangeResult(plan, FileChangeEnd.Changed, error: new ArchiveSaveException(SaveFailure.FileChanged, plan.Path));
            var now = _access.Clock.Now;
            _isSaving = true;
            OnChanged(WorkspaceChange.State);
            try
            {
                RowTree rows = null;
                RowValues values = null;
                ParameterArchive saved = null;
                var result = await Task.Run(() =>
                {
                    string copy = null;
                    try
                    {
                        try
                        {
                            copy = plan.File.CopyTo(folder, now);
                        }
                        catch (Exception e) when (IsFileError(e))
                        {
                            onCopied(null, e);
                            return new FileChangeResult(plan, IsChanged(e) ? FileChangeEnd.Changed : FileChangeEnd.BackupFailed, error: e);
                        }

                        onCopied(copy, null);
                        var written = plan.Kind == FileChangeKind.Values ? plan.File.AddVersionToSame(plan.NewVersion.WithTime(now)) : plan.File.ReplaceDescription(plan.DescriptionBytes, now);
                        saved = written.Value;
                        if (saved == null)
                            return new FileChangeResult(plan, FileChangeEnd.SaveFailed, copy, problems: written.Problems);
                        if (plan.Kind == FileChangeKind.Description)
                        {
                            rows = new RowTree(saved.Description);
                            values = new RowValues(saved.Description);
                        }

                        return new FileChangeResult(plan, FileChangeEnd.Saved, copy, plan.Kind == FileChangeKind.Values ? saved.Versions.Last().Number : (int?)null, problems: written.Problems);
                    }
                    catch (Exception e) when (IsFileError(e))
                    {
                        return new FileChangeResult(plan, IsChanged(e) ? FileChangeEnd.Changed : FileChangeEnd.SaveFailed, copy, error: e);
                    }
                });
                if (saved == null)
                    return result;
                File = saved;
                SetVersion(plan.Kind == FileChangeKind.Values ? saved.Versions.Last() : saved.Versions.First(v => v.Number == Version.Number));
                if (rows != null)
                {
                    rows.ShowHidden = Rows.ShowHidden;
                    EndComparison();
                    FollowDescription(CreateEntry(File));
                    SetRows(rows, values);
                }
                else
                {
                    FollowSaved();
                }

                ShowValues();
                OnChanged(rows != null ? WorkspaceChange.Rows | WorkspaceChange.Version : WorkspaceChange.Version);
                return result;
            }
            finally
            {
                _isSaving = false;
                OnChanged(WorkspaceChange.State);
            }

            bool IsChanged(Exception e) => (e as ArchiveSaveException)?.Failure == SaveFailure.FileChanged;
        }

        /// <summary>
        /// Cancels what the device is asked for, releases the port, ends the connection to a router and forgets the values of the device. It can be
        /// called in every state.
        /// </summary>
        /// <param name="discard">The user agreed to lose the knowledge of <see cref="GetChangedInDevice"/> (FR-038).</param>
        public Task Disconnect(bool discard = false)
        {
            if (_disconnecting == null)
                RequireNoLoss(PendingLoss.ChangedInDevice, discard);
            if (_disconnecting != null)
                return _disconnecting.Task;
            if (_worker == null)
            {
                if (_online != null)
                    GoOffline();
                else if (!IsBusy)
                    CloseRoute();
                return Task.CompletedTask;
            }

            _disconnecting = new TaskCompletionSource<bool>();
            var task = _disconnecting.Task;
            OnChanged(WorkspaceChange.State);
            _worker?.Disconnect();
            return task;
        }

        /// <summary>The rows that are visible now, from top to bottom; they are read if they have no value yet.</summary>
        public void SetVisible(IEnumerable<Row> rows)
        {
            if (_online == null)
                return;
            var keys = rows.Where(r => r.Item != null).Select(r => r.Key).ToList();
            _online.SetVisible(keys);
            _worker?.SetVisible(keys);
            if (keys.Any(_online.IsWaiting))
                OnChanged(WorkspaceChange.Values);
        }

        /// <summary>Reads the visible rows once more.</summary>
        public void ReadAgain()
        {
            Require(WorkspaceCommand.ReadAgain);
            _online.ReadAgain();
            _worker.ReadAgain(_online.Visible);
            // They must be read also if they leave the view before.
            SendNeeded();
            OnChanged(WorkspaceChange.Values);
        }

        /// <summary>Another display than a comparison, which ends.</summary>
        public void Show(WorkspaceDisplay display)
        {
            if (display == WorkspaceDisplay.Comparison)
                throw new ArgumentException("A comparison needs its sources.", nameof(display));
            if (display == Display)
                return;
            if (display == WorkspaceDisplay.FileAndDevice)
                Require(WorkspaceCommand.ShowFileAndDevice);
            EndComparison();
            Display = display;
            ShowValues();
            OnChanged(WorkspaceChange.Connection | WorkspaceChange.State);
        }

        /// <summary>The possible sources, with the present or the most likely ones chosen.</summary>
        public ComparisonOffer GetComparisonOffer()
        {
            Require(WorkspaceCommand.Compare);
            var index = File.Versions.ToList().IndexOf(Version);
            var second = _online != null ? ComparisonSource.Device :
                File.Versions.Count > 1 ? new ComparisonSource(File, File.Versions[index > 0 ? index - 1 : 1]) :
                _other != null ? new ComparisonSource(_other, _other.Versions.Last()) : null;
            return new ComparisonOffer(File, _other, _online != null, FirstSource ?? new ComparisonSource(File, Version), SecondSource ?? second);
        }

        /// <summary>
        /// Reads a second file for a comparison, outside the thread of the window. The open file stays open, and nothing
        /// that is shown changes. The second file is never written.
        /// </summary>
        public async Task<OtherFile> OpenOther(string path)
        {
            Require(WorkspaceCommand.Compare);
            SetOpening(true);
            try
            {
                var read = await Task.Run(() => Read(path));
                if (read.File == null)
                    return new OtherFile(read.Result, null, false);
                if (read.File.Description.Device.Id != File.Description.Device.Id)
                    return new OtherFile(read.Result, null, true);
                _other = string.Equals(read.File.Path, File.Path, StringComparison.OrdinalIgnoreCase) ? null : read.File;
                return new OtherFile(read.Result, _other ?? File, false);
            }
            finally
            {
                SetOpening(false);
            }
        }

        /// <summary>
        /// Shows two sources side by side and compares their settings completely. From the device everything that is
        /// compared is read for this, the visible rows first (FR-030).
        /// </summary>
        /// <param name="first">One of <see cref="GetComparisonOffer"/>.</param>
        public void Compare(ComparisonSource first, ComparisonSource second)
        {
            Require(WorkspaceCommand.Compare);
            if (first == null || second == null)
                throw new ArgumentNullException(first == null ? nameof(first) : nameof(second));
            if (first.IsSame(second))
                throw new ArgumentException("Two different sources are needed.", nameof(second));
            if ((first.IsDevice || second.IsDevice) && _online == null)
                throw new InvalidOperationException("There is no device.");
            if (new[] { first, second }.Any(s => !s.IsDevice && s.File.Description.Device.Id != File.Description.Device.Id))
                throw new ArgumentException("The device types are different.");
            FirstSource = first;
            SecondSource = second;
            ComparisonMode = ComparisonMode.Settings;
            Display = WorkspaceDisplay.Comparison;
            SendNeeded();
            ShowValues();
            OnChanged(WorkspaceChange.Connection | WorkspaceChange.State);
        }

        /// <summary>Goes on with the same sources. What is still missing from the device for this is read.</summary>
        public void SetComparisonMode(ComparisonMode mode)
        {
            Require(WorkspaceCommand.SetComparisonMode);
            if (mode == ComparisonMode)
                return;
            ComparisonMode = mode;
            SendNeeded();
            ShowValues();
            OnChanged(WorkspaceChange.Connection | WorkspaceChange.State);
        }

        /// <summary>
        /// The device compared with the description and with the device of the chosen version; null while offline.
        /// </summary>
        public IdentityResult CompareDevice() => _session?.Compare(Version?.Device);

        /// <summary>Adapters of this computer were plugged in or out: notices that the one in use has gone, without asking the device.</summary>
        /// <param name="adapters">Those that are present now.</param>
        public void CheckAdapter(IReadOnlyList<AdapterInfo> adapters)
        {
            if (Connection == ConnectionState.Online && Attempt.Adapter.Route == null && adapters.All(a => a.Port != Attempt.Adapter.Port))
                _worker.Lose(PortFailure.FromUse(1167)); // ERROR_DEVICE_NOT_CONNECTED
        }

        /// <summary>Releases the port without waiting. Afterwards nothing is reported any more.</summary>
        public void Dispose()
        {
            _worker?.Abandon();
            _worker = null;
            _searcher?.Abandon();
            _searcher = null;
            _router?.Abandon();
            _router = null;
            EndRoute();
        }

        private ConnectionRequest CreateLostRequest() => ConnectionRequest.Direct(_connected, _session.Attempt, _request.Options);

        private static DescriptionEntry CreateEntry(ParameterArchive file) =>
            new DescriptionEntry(DescriptionPlace.Archive, file.Path, file.DescriptionBytes, file.Description, new Problem[0]);

        /// <summary>The description that is shown, or null.</summary>
        internal DescriptionEntry GetPresentEntry() => File != null ? CreateEntry(File) : _online != null ? _connected : Loaded != null ? _loadedBy : null;

        /// <summary>Reads a file; can be called from any thread.</summary>
        private static (ParameterArchive File, OpenResult Result) Read(string path)
        {
            try
            {
                path = Path.GetFullPath(path);
                var read = ParameterArchive.Open(path);
                return (read.Value, new OpenResult(path, read.Value != null, read.Problems, null));
            }
            catch (Exception e) when (IsFileError(e))
            {
                return (null, new OpenResult(path, false, new Problem[0], e));
            }
        }

        private static bool IsFileError(Exception e) =>
            e is IOException || e is UnauthorizedAccessException || e is SecurityException || e is ArgumentException || e is NotSupportedException;

        /// <param name="kinds">What the command would lose.</param>
        private void RequireNoLoss(PendingLoss kinds, bool discard)
        {
            if (!discard && (PendingLoss & kinds) != PendingLoss.None)
                throw new InvalidOperationException("Values would be lost: " + (PendingLoss & kinds));
        }

        /// <summary>What an entry is laid over: the device while online, otherwise the chosen version.</summary>
        private IRowSource EditedSource => _online ?? (IRowSource)_edits;

        private void RequireEditable(Row row)
        {
            var obstacle = FindObstacle(row);
            if (obstacle != EditObstacle.None)
                throw new InvalidOperationException("No value can be entered: " + obstacle);
        }

        private EntryResult Accept(RawValue value) => new EntryResult(Connection == ConnectionState.Online ? value : null);

        private void Keep(Row row, RawValue value)
        {
            _edits.Set(row.Key, value);
            ShowEdits();
        }

        private void ShowEdits()
        {
            ShowValues();
            OnChanged(WorkspaceChange.Values | WorkspaceChange.State);
        }

        /// <summary>Another version, without changes.</summary>
        private void SetVersion(ValueVersion version)
        {
            Version = version;
            _edits = new OfflineEdits(version);
        }

        private void SetRows(RowTree rows, RowValues values)
        {
            ApplyLanguage(rows, values);
            Rows = rows;
            Values = values;
            _input = new ValueInput(Description);
        }

        /// <summary>Gives the table the values that belong to the state and the display.</summary>
        private void ShowValues()
        {
            if (Rows == null)
                return;
            Values.Mode = ComparisonMode;
            Values.FileSource = Display == WorkspaceDisplay.Values && _online != null ? _edits : null;
            if (Display == WorkspaceDisplay.Comparison)
            {
                Values.Source = CreateSource(FirstSource);
                Values.SecondSource = CreateSource(SecondSource);
                Rows.SetValues(Values.Source, new[] { FirstSource.Version, SecondSource.Version }.Where(v => v != null)
                    .SelectMany(v => v.Values.Keys.Concat(v.Unread.Keys)).Distinct(), Values.Compare);
                return;
            }

            var isBoth = Display == WorkspaceDisplay.FileAndDevice;
            // Values that are not saved must stay visible after going offline.
            var shown = isBoth || Loaded == null ? Version : Loaded;
            var version = shown == null ? null : shown == Loaded ? new VersionSource(shown, false) : (IRowSource)_edits;
            Values.Source = _online == null || isBoth ? version : (IRowSource)_online;
            Values.SecondSource = isBoth ? _online : null;
            Rows.SetValues(Values.Source, Values.Source == version ? shown.Values.Keys.Concat(shown.Unread.Keys) : new ItemKey[0],
                isBoth ? Values.Compare : (Func<Row, RowResult>)null);
        }

        private IRowSource CreateSource(ComparisonSource source) => source.IsDevice ? (IRowSource)_online : new VersionSource(source.Version);

        /// <summary>To the display of one source. The values are given to the table by the caller.</summary>
        private void EndComparison()
        {
            if (Display != WorkspaceDisplay.Comparison)
                return;
            Display = WorkspaceDisplay.Values;
            FirstSource = SecondSource = null;
            ComparisonMode = ComparisonMode.Settings;
            Rows.OnlyDifferences = false;
            SendNeeded();
        }

        /// <summary>Tells the worker what a comparison still needs from the device, if anything.</summary>
        private void SendNeeded()
        {
            var isNeeded = _online != null && (FirstSource?.IsDevice == true || SecondSource?.IsDevice == true);
            _needed = isNeeded ? Description.Items.Where(i => VersionComparer.IsCompared(i, ComparisonMode)).Select(i => i.Key).ToList() : new List<ItemKey>();
            _worker?.SetNeeded(_needed.Where(k => !_online.IsRead(k)).ToList());
        }

        /// <summary>The file has been saved: a comparison goes on with its versions, unless one was deleted.</summary>
        private void FollowSaved()
        {
            if (Display != WorkspaceDisplay.Comparison)
                return;
            var (first, second) = (Follow(FirstSource), Follow(SecondSource));
            if (first == null || second == null)
                EndComparison();
            else
                (FirstSource, SecondSource) = (first, second);

            ComparisonSource Follow(ComparisonSource source)
            {
                if (!source.IsIn(File))
                    return source;
                var version = File.Versions.FirstOrDefault(v => v.Number == source.Version.Number);
                return version == null ? null : new ComparisonSource(File, version);
            }
        }

        private void GoOffline()
        {
            // A comparison without the device goes on.
            if (FirstSource?.IsDevice == true || SecondSource?.IsDevice == true)
                EndComparison();
            if (Display == WorkspaceDisplay.FileAndDevice)
                Display = WorkspaceDisplay.Values;
            EndRoute();
            _online = null;
            _session = null;
            IsIdentified = true;
            _needsNewSettings = false;
            _connected = null;
            LossReason = null;
            var change = WorkspaceChange.Connection | WorkspaceChange.State;
            if (File == null && Loaded == null)
            {
                Rows = null;
                Values = null;
                change |= WorkspaceChange.Rows;
            }

            ShowValues();
            OnChanged(change);
        }

        private void ApplyLanguage(RowTree rows, RowValues values)
        {
            if (rows == null)
                return;
            values.Language = _language;
            rows.Language = _language;
        }

        private void Require(WorkspaceCommand command)
        {
            var missing = CanDo(command);
            if (missing != MissingStep.None)
                throw new InvalidOperationException($"{command} is not available: {missing}.");
        }

        private void SetOpening(bool isOpening)
        {
            _isOpening = isOpening;
            OnChanged(WorkspaceChange.State);
        }

        private void OnChanged(WorkspaceChange change) => Changed?.Invoke(this, new WorkspaceChangedEventArgs(change));

        /// <summary>The messages of the worker; a class of its own, so that the window cannot see them.</summary>
        private sealed class Events : IWorkerEvents
        {
            private readonly Workspace _owner;

            public Events(Workspace owner) => _owner = owner;

            public void OnProgress(OperationProgress progress)
            {
                _owner.Progress = progress;
                _owner.OnChanged(WorkspaceChange.Progress);
            }

            public void OnRouteOpened(IRouteConnection route)
            {
                // It was cancelled at the last moment. While connecting, the worker tells the end.
                if (_owner._isCancelling || _owner._disconnecting != null)
                {
                    route.Dispose();
                    if (_owner._openingRoute != null)
                        OnRouteNotOpened(new RouteFailure(RouteFailureKind.Cancelled));
                    return;
                }

                Volatile.Write(ref _owner._route, route);
                (_owner.Route, _owner.RouteState, _owner.RouteRefusal) = (route.Route, RouteState.Open, null);
                if (!route.Route.IsConverter)
                    _owner._keys[route.Route] = _owner._key;
                _owner.FollowRoute(route);
                var task = _owner.EndOpeningRoute();
                _owner.OnChanged(WorkspaceChange.State | WorkspaceChange.Connection);
                task?.SetResult(new RouteResult());
            }

            public void OnRouteNotOpened(RouteFailure failure)
            {
                _owner.EndRoute();
                if (_owner._isCancelling)
                    failure = new RouteFailure(RouteFailureKind.Cancelled);
                var task = _owner.EndOpeningRoute();
                _owner.OnChanged(WorkspaceChange.State | WorkspaceChange.Connection);
                task.SetResult(new RouteResult(failure));
            }

            public void OnRouteRefused(RouteRefusal refusal)
            {
                if (_owner.RouteState != RouteState.Opening && !_owner.IsConverterAwaited)
                    return;
                _owner.RouteRefusal = refusal;
                _owner.OnChanged(WorkspaceChange.State);
            }

            public void OnConsentNeeded(RouteIdentity identity, bool isRouterExpected, Action<bool> answer)
            {
                var isAccepted = false;
                try
                {
                    isAccepted = _owner.RouteState == RouteState.Opening && !_owner._isCancelling && _owner.Accepts(identity, isRouterExpected);
                }
                finally
                {
                    answer(isAccepted);
                }
            }

            public void OnConverterAwaited(bool isAwaited)
            {
                // It may have been closed meanwhile.
                if (_owner._route == null || _owner.IsConverterAwaited == isAwaited)
                    return;
                (_owner.IsConverterAwaited, _owner.RouteRefusal) = (isAwaited, null);
                _owner.OnChanged(WorkspaceChange.State);
            }

            public void OnConnected(DeviceSession session, ConnectResult result)
            {
                // It was cancelled at the last moment, and the worker is about to end.
                if (_owner._isCancelling || _owner._disconnecting != null)
                    return;
                var isOther = _owner._session != null && session.Compare(_owner._session.Identity).Checks.Any(c => c.State == IdentityState.Mismatch &&
                    (c.Property == IdentityProperty.Model || c.Property == IdentityProperty.Firmware || c.Property == IdentityProperty.Serial));
                _owner.IsIdentified = IsIdentified(session, isOther);
                _owner._last = new PreviousSession(session.GetConnection(), session.Identity);
                _owner._lastDescription = _owner._request.Description;
                _owner._session = session;
                _owner._connected = _owner._request.Description;
                _owner._online = _owner._online ?? new OnlineValues();
                _owner._online.Connect(isOther);
                _owner._needsNewSettings = false;
                _owner.LossReason = null;
                _owner.Frames = session.Frames;
                var change = WorkspaceChange.Connection | WorkspaceChange.State;
                if (_owner.Rows == null)
                {
                    _owner.SetRows(new RowTree(session.Description), new RowValues(session.Description));
                    change |= WorkspaceChange.Rows;
                }

                _owner.ShowValues();
                var task = _owner.EndConnecting();
                _owner._worker.SetVisible(_owner._online.Visible);
                _owner.SendNeeded();
                _owner.OnChanged(change);
                task.SetResult(result);
            }

            private bool IsIdentified(DeviceSession session, bool isOther)
            {
                if (DeviceFinder.GetKind(session.Description, session.Compare(null).Checks, false) != DeviceKind.NotIdentified)
                    return true;
                // The user saw the kind of a device that was found; without one, connecting again changes nothing.
                var found = _owner._found.FirstOrDefault(d => d.Attempt == session.Attempt);
                if (found == null)
                    return _owner._session != null && !isOther && _owner.IsIdentified;
                return found.Kind == DeviceKind.Previous && IdentityComparer.IsSame(found.Identity, found.Attempt.Settings, session.Identity, session.Attempt.Settings);
            }

            public void OnFound(FoundDevice device)
            {
                _owner._found.Add(device);
                _owner.OnChanged(WorkspaceChange.Devices);
            }

            public void OnSearched(SearchResult result)
            {
                _owner.Frames = result.Frames;
                _owner.EndSearching().SetResult(result);
            }

            public void OnNotConnected(ConnectResult result)
            {
                _owner._worker = null;
                if (_owner.RouteState == RouteState.Opening)
                    _owner.EndRoute();
                // Without the router no frame was sent.
                _owner.Frames = result.RouteFailure == null ? result.Frames : _owner.Frames;
                // The request that ran when the user gave up may have failed by itself.
                if (_owner._isCancelling || _owner._disconnecting != null)
                    result = CreateCancelled();
                var task = _owner.EndConnecting();
                if (!_owner.EndDisconnecting())
                    _owner.OnChanged(WorkspaceChange.Connection | WorkspaceChange.State);
                task.SetResult(result);
            }

            public void OnRead(ItemValues read)
            {
                _owner._online.Set(read);
                _owner.ShowValues();
                _owner.OnChanged(WorkspaceChange.Values);
            }

            public void OnItemsRead(ItemValues read)
            {
                // After an early end the reasons stand for the reading and not for the rows.
                _owner._online.Set(read.Values, read.End == ReadEnd.Finished ? read.Unread : new Dictionary<ItemKey, UnreadReason>());
                var operation = _owner.EndRunning();
                _owner.ShowValues();
                _owner.OnChanged(WorkspaceChange.Values | WorkspaceChange.State);
                operation.SetResult(read);
            }

            public void OnLoaded(ReadOutcome outcome)
            {
                if (outcome.Version.Values.Count > 0)
                {
                    _owner.Loaded = outcome.Version;
                    _owner._edits?.UndoAll();
                    _owner._online.ForgetChanged(outcome.End == ReadEnd.Finished ? null : outcome.Version);
                    _owner._loadedBy = _owner._connected;
                    // After an early end the reasons stand for the reading and not for the rows.
                    _owner._online.Set(outcome.Version.Values, outcome.End == ReadEnd.Finished ? outcome.Version.Unread : new Dictionary<ItemKey, UnreadReason>());
                }

                // What was read for the backup need not be read again.
                _owner.SendNeeded();
                var operation = _owner.EndRunning();
                _owner.ShowValues();
                _owner.OnChanged(WorkspaceChange.Values | WorkspaceChange.State | WorkspaceChange.Connection);
                operation.SetResult(outcome);
            }

            public void OnPlanned(ChangePlan plan)
            {
                var operation = _owner.EndRunning();
                var change = WorkspaceChange.State;
                if (plan.Kind == ChangeKind.Change)
                {
                    // Also if the user declines, the row shows what the device holds.
                    _owner._online.Set(plan.Present.Values, plan.ReadEnd == ReadEnd.Finished ? plan.Present.Unread : new Dictionary<ItemKey, UnreadReason>());
                    _owner.ShowValues();
                    change |= WorkspaceChange.Values;
                }

                _owner.OnChanged(change);
                operation.SetResult(plan);
            }

            public void OnChecked(ProposalCheck check)
            {
                var operation = _owner.EndRunning();
                _owner.OnChanged(WorkspaceChange.State);
                operation.SetResult(check);
            }

            public void OnExecuted(ChangeReport report)
            {
                // The copy before the changes of an agent can be in another file, which is not opened.
                if (report.Archive != null && report.Archive.Path == _owner.File?.Path)
                {
                    // The copy is the last version now, but the user still works with the chosen one (FR-035).
                    _owner.File = report.Archive;
                    _owner.SetVersion(report.Archive.Versions.First(v => v.Number == _owner.Version.Number));
                    _owner.FollowSaved();
                }

                _owner._needsNewSettings = report.Reconnection == Reconnection.Now;
                if (report.Plan.Kind == ChangeKind.Restore)
                    _owner._online.ForgetAfter(report);
                else if (report.Plan.Kind == ChangeKind.Proposal)
                    _owner._online.ForgetAfterProposal(report);
                else
                    _owner._online.ApplyChange(report, report.Results.SelectMany(r => ItemDependencies.DependingOn(report.Plan.Description, r.Write.Item)));
                _owner.SendNeeded();
                var operation = _owner.EndRunning();
                _owner.ShowValues();
                _owner.OnChanged(WorkspaceChange.Version | WorkspaceChange.Values | WorkspaceChange.State);
                operation.SetResult(report);
            }

            public void OnLost(ExchangeResult failure) => Lose(failure);

            public void OnClosed()
            {
                if (_owner._connecting != null)
                {
                    OnNotConnected(CreateCancelled());
                    return;
                }

                _owner._worker = null;
                var operation = _owner.EndRunning();
                _owner.EndDisconnecting();
                operation?.SetResult(null);
            }

            public void OnError(Exception error)
            {
                if (_owner.RouteState == RouteState.Opening)
                    _owner.EndRoute();
                if (_owner._openingRoute != null)
                {
                    var opening = _owner.EndOpeningRoute();
                    _owner.OnChanged(WorkspaceChange.State | WorkspaceChange.Connection);
                    opening.SetException(error);
                    return;
                }

                if (_owner._searching != null)
                {
                    _owner.EndSearching().SetException(error);
                    return;
                }

                var task = _owner.EndConnecting();
                if (task == null)
                {
                    var operation = _owner.EndRunning();
                    Lose(null);
                    if (operation != null)
                    {
                        operation.SetException(error);
                        return;
                    }

                    // To the handler of the window for unexpected errors.
                    ExceptionDispatchInfo.Capture(error).Throw();
                }

                _owner._worker = null;
                if (!_owner.EndDisconnecting())
                    _owner.OnChanged(WorkspaceChange.Connection | WorkspaceChange.State);
                task.SetException(error);
            }

            private ConnectResult CreateCancelled() => new ConnectResult(new Communication.OpenResult(null, ExchangeResult.Cancelled, _owner.Frames));

            private void Lose(ExchangeResult failure)
            {
                _owner._worker = null;
                var operation = _owner.EndRunning();
                if (_owner.EndDisconnecting())
                {
                    operation?.SetResult(null);
                    return;
                }

                _owner._online.Lose();
                _owner.LossReason = failure;
                _owner.OnChanged(WorkspaceChange.Connection | WorkspaceChange.State | WorkspaceChange.Values);
                operation?.SetResult(null);
            }
        }

        private abstract class DeviceOperation
        {
            protected DeviceOperation(WorkspaceOperation kind) => Kind = kind;

            public WorkspaceOperation Kind { get; }

            /// <param name="result">Null if the connection ended before.</param>
            public abstract void SetResult(object result);

            public abstract void SetException(Exception error);
        }

        private sealed class DeviceOperation<T> : DeviceOperation where T : class
        {
            private readonly TaskCompletionSource<T> _source = new TaskCompletionSource<T>();

            public DeviceOperation(WorkspaceOperation kind) : base(kind)
            {
            }

            public Task<T> Task => _source.Task;

            public override void SetResult(object result) => _source.SetResult((T)result);
            public override void SetException(Exception error) => _source.SetException(error);
        }

        private Task<T> Start<T>(WorkspaceOperation kind) where T : class
        {
            var operation = new DeviceOperation<T>(kind);
            _running = operation;
            OnChanged(WorkspaceChange.State);
            return operation.Task;
        }

        /// <summary>Whether the user agrees to a converter. Each one is asked about once, unless a router was expected in its place.</summary>
        private bool Accepts(RouteIdentity identity, bool isRouterExpected)
        {
            var place = identity.Address ?? _way.Host + " " + _way.Port;
            if (!isRouterExpected && _consents.Contains(place))
                return true;
            if (_declined.Contains(place) || _consent?.Invoke(identity, isRouterExpected) != true)
            {
                _declined.Add(place);
                return false;
            }

            _consents.Add(place);
            return true;
        }

        /// <summary>The end of the connection to a router is noticed on another thread, also while nothing is being read.</summary>
        private void FollowRoute(IRouteConnection route)
        {
            var window = _access.HasThread ? SynchronizationContext.Current : null;
            route.Lost += lost =>
            {
                if (window == null)
                    LoseRoute(lost);
                else
                    window.Post(state => LoseRoute(lost), null);
            };
            if (route.Failure != null)
                LoseRoute(route);
        }

        private void LoseRoute(IRouteConnection route)
        {
            // It may have been closed meanwhile.
            if (route != _route)
                return;
            route.Dispose();
            Volatile.Write(ref _route, null);
            (Route, RouteState, RouteLoss, IsConverterAwaited) = (route.Route, RouteState.Lost, route.Failure, false);
            // Also while connecting: the device may have answered just before.
            if (_worker != null && _request.Attempt.Adapter?.Route != null)
                _worker.Lose(route.Failure);
            OnChanged(WorkspaceChange.Connection | WorkspaceChange.State);
        }

        private TaskCompletionSource<RouteResult> EndOpeningRoute()
        {
            var task = _openingRoute;
            if (task == null)
                return null;
            _openingRoute = null;
            _router = null;
            _isCancelling = false;
            return task;
        }

        private TaskCompletionSource<SearchResult> EndSearching()
        {
            var task = _searching;
            _searching = null;
            _searcher = null;
            _isCancelling = false;
            Progress = null;
            OnChanged(WorkspaceChange.State);
            return task;
        }

        private TaskCompletionSource<ConnectResult> EndConnecting()
        {
            var task = _connecting;
            _connecting = null;
            _isCancelling = false;
            Progress = null;
            return task;
        }

        /// <summary>The operation that has ended, or null.</summary>
        private DeviceOperation EndRunning()
        {
            var operation = _running;
            if (operation == null)
                return null;
            _running = null;
            _isCancelling = false;
            Progress = null;
            return operation;
        }

        /// <summary>The connection has ended. True if the user wanted that, so that the state is now offline.</summary>
        private bool EndDisconnecting()
        {
            var task = _disconnecting;
            if (task == null)
                return false;
            _disconnecting = null;
            GoOffline();
            task.SetResult(true);
            return true;
        }
    }
}

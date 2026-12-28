using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Security;
using System.Threading.Tasks;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Problems;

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

        /// <summary>Ends connecting; the state is then the one before.</summary>
        Cancel,
        ReadAgain,

        /// <summary>The values of the file and of the device side by side.</summary>
        ShowFileAndDevice,
        ShowFrames
    }

    /// <summary>What has to be done before a command is available.</summary>
    public enum MissingStep { None, WaitForOperation, OpenFile, Connect, Disconnect }

    /// <summary>See "States of the connection" in data-model.md.</summary>
    public enum ConnectionState { Offline, Connecting, Online, Lost }

    /// <summary>What the program is doing. Reading the visible rows does not count.</summary>
    public enum WorkspaceOperation { None, Opening, Connecting, Disconnecting }

    public enum WorkspaceDisplay
    {
        /// <summary>Offline those of the version, otherwise those of the device.</summary>
        Values,
        FileAndDevice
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
        Progress = 32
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
        private bool _isCancelling;

        // The connection. A worker exists while connecting and online, the values also after a loss.
        private DeviceWorker _worker;
        private DeviceSession _session;
        private OnlineValues _online;
        private DescriptionEntry _connected;
        private ConnectionRequest _request;
        private TaskCompletionSource<ConnectResult> _connecting;
        private TaskCompletionSource<bool> _disconnecting;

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
        public DeviceDescription Description => File?.Description ?? (_online == null ? null : _connected.Description);

        public WorkspaceOperation Operation => _disconnecting != null ? WorkspaceOperation.Disconnecting :
            _connecting != null ? WorkspaceOperation.Connecting :
            _isOpening ? WorkspaceOperation.Opening : WorkspaceOperation.None;

        /// <summary>A long operation is running.</summary>
        public bool IsBusy => Operation != WorkspaceOperation.None;

        /// <summary>Of a search; null otherwise.</summary>
        public OperationProgress Progress { get; private set; }

        public ConnectionState Connection => _connecting != null ? ConnectionState.Connecting :
            _online == null ? ConnectionState.Offline :
            _worker != null ? ConnectionState.Online : ConnectionState.Lost;

        /// <summary>The settings of the connected device, also after a loss; null while offline.</summary>
        public ConnectionAttempt Attempt => _session?.Attempt;

        /// <summary>What the device told about itself, also after a loss; null while offline.</summary>
        public DeviceIdentity Device => _session?.Identity;

        /// <summary>Why the connection was lost, or null.</summary>
        public ExchangeResult LossReason { get; private set; }

        /// <summary>The frames of the present or last connection, or null.</summary>
        public FrameRecord Frames { get; private set; }

        public WorkspaceDisplay Display { get; private set; }

        internal DeviceWorker Worker => _worker;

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
        public MissingStep CanDo(WorkspaceCommand command)
        {
            switch (command)
            {
                case WorkspaceCommand.Open:
                    return IsBusy ? MissingStep.WaitForOperation : MissingStep.None;
                case WorkspaceCommand.SelectVersion:
                    return IsBusy ? MissingStep.WaitForOperation : File == null ? MissingStep.OpenFile : MissingStep.None;
                case WorkspaceCommand.Connect:
                    return IsBusy ? MissingStep.WaitForOperation : _worker != null ? MissingStep.Disconnect : MissingStep.None;
                case WorkspaceCommand.Disconnect:
                    return _disconnecting != null ? MissingStep.WaitForOperation :
                        Connection == ConnectionState.Offline ? MissingStep.Connect : MissingStep.None;
                case WorkspaceCommand.Cancel:
                    return Operation == WorkspaceOperation.Connecting && !_isCancelling ? MissingStep.None : MissingStep.WaitForOperation;
                case WorkspaceCommand.ReadAgain:
                    return IsBusy ? MissingStep.WaitForOperation : _worker == null ? MissingStep.Connect : MissingStep.None;
                case WorkspaceCommand.ShowFileAndDevice:
                    return File == null ? MissingStep.OpenFile : _online == null ? MissingStep.Connect : MissingStep.None;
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
        public async Task<OpenResult> Open(string path, bool disconnect = false)
        {
            Require(WorkspaceCommand.Open);
            SetOpening(true);
            try
            {
                RowTree rows = null;
                RowValues values = null;
                var result = await Task.Run(() =>
                {
                    try
                    {
                        path = Path.GetFullPath(path);
                        var read = ParameterArchive.Open(path);
                        if (read.Value != null)
                        {
                            // The rows of a large description are also made outside the thread of the window.
                            rows = new RowTree(read.Value.Description);
                            values = new RowValues(read.Value.Description);
                            ApplyLanguage(rows, values);
                        }

                        return new { File = read.Value, Result = new OpenResult(path, read.Value != null, read.Problems, null) };
                    }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is SecurityException ||
                                              e is ArgumentException || e is NotSupportedException)
                    {
                        return new { File = (ParameterArchive)null, Result = new OpenResult(path, false, new Problem[0], e) };
                    }
                });
                if (result.File == null)
                    return result.Result;
                var showHidden = Rows?.ShowHidden == true;
                if (_online != null && !_connected.HasSameBytes(CreateEntry(result.File)))
                {
                    if (_worker != null && !disconnect)
                        return new OpenResult(result.Result.Path, false, result.Result.Problems, null, true);
                    await Disconnect();
                }

                rows.ShowHidden = showHidden;
                File = result.File;
                Version = File.Versions.Last();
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

        public void SelectVersion(int number)
        {
            Require(WorkspaceCommand.SelectVersion);
            var version = File.Versions.FirstOrDefault(v => v.Number == number) ?? throw new ArgumentOutOfRangeException(nameof(number));
            if (version == Version)
                return;
            Version = version;
            ShowValues();
            OnChanged(WorkspaceChange.Version);
        }

        /// <summary>The serial ports of the computer; can be called from any thread.</summary>
        public IReadOnlyList<AdapterInfo> GetAdapters() => _access.GetAdapters();

        /// <summary>
        /// What to offer for connecting: the settings of the last attempt, of the file, those remembered by the
        /// program, or the factory settings.
        /// </summary>
        /// <param name="chosen">Needed only without an open file and without a lost connection.</param>
        public ConnectionProposal GetProposal(ProgramSettings settings, DescriptionEntry chosen = null)
        {
            var description = File != null ? CreateEntry(File) : _online != null ? _connected : chosen ?? throw new ArgumentNullException(nameof(chosen));
            var saved = new[] { Version }.Concat(File?.Versions.Reverse() ?? new ValueVersion[0]).FirstOrDefault(v => v?.Connection != null)?.Connection;
            return new ConnectionProposal(description, saved, _request, settings);
        }

        /// <summary>The request that made the lost connection, to connect again; null otherwise.</summary>
        public ConnectionRequest LostRequest => Connection == ConnectionState.Lost
            ? ConnectionRequest.Direct(_connected, _session.Attempt, _request.Options)
            : null;

        /// <summary>
        /// Connects and begins to read the visible rows. After a failure the state is the one before, so that values
        /// from before a loss are kept.
        /// </summary>
        public Task<ConnectResult> Connect(ConnectionRequest request)
        {
            Require(WorkspaceCommand.Connect);
            if (request == null)
                throw new ArgumentNullException(nameof(request));
            var expected = File != null ? CreateEntry(File) : _online != null ? _connected : request.Description;
            if (!expected.HasSameBytes(request.Description))
                throw new ArgumentException("The description is not the one that is shown.", nameof(request));

            // Made first, because it can fail.
            _worker = new DeviceWorker(_access, _events);
            _request = request;
            _connecting = new TaskCompletionSource<ConnectResult>();
            var task = _connecting.Task;
            OnChanged(WorkspaceChange.State | WorkspaceChange.Connection);
            _worker.Connect(request);
            return task;
        }

        /// <summary>Stops connecting after the present request; <see cref="Connect"/> then ends as cancelled.</summary>
        public void Cancel()
        {
            Require(WorkspaceCommand.Cancel);
            _isCancelling = true;
            OnChanged(WorkspaceChange.State);
            _worker?.Disconnect();
        }

        /// <summary>
        /// Cancels what the device is asked for, releases the port and forgets the values of the device. It can be
        /// called in every state.
        /// </summary>
        public Task Disconnect()
        {
            if (_disconnecting != null)
                return _disconnecting.Task;
            if (_worker == null)
            {
                if (_online != null)
                    GoOffline();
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
            OnChanged(WorkspaceChange.Values);
        }

        public void Show(WorkspaceDisplay display)
        {
            if (display == Display)
                return;
            if (display == WorkspaceDisplay.FileAndDevice)
                Require(WorkspaceCommand.ShowFileAndDevice);
            Display = display;
            ShowValues();
            OnChanged(WorkspaceChange.Connection | WorkspaceChange.State);
        }

        /// <summary>
        /// The device compared with the description and with the device of the chosen version; null while offline.
        /// </summary>
        public IdentityResult CompareDevice() => _session?.Compare(Version?.Device);

        /// <summary>Adapters were plugged in or out: notices that the one in use has gone, without asking the device.</summary>
        /// <param name="adapters">Those that are present now.</param>
        public void CheckAdapter(IReadOnlyList<AdapterInfo> adapters)
        {
            if (Connection == ConnectionState.Online && adapters.All(a => a.Port != Attempt.Adapter.Port))
                _worker.Lose(PortFailure.FromUse(1167)); // ERROR_DEVICE_NOT_CONNECTED
        }

        /// <summary>Releases the port without waiting. Afterwards nothing is reported any more.</summary>
        public void Dispose()
        {
            _worker?.Abandon();
            _worker = null;
        }

        private static DescriptionEntry CreateEntry(ParameterArchive file) =>
            new DescriptionEntry(DescriptionPlace.Archive, file.Path, file.DescriptionBytes, file.Description, new Problem[0]);

        private void SetRows(RowTree rows, RowValues values)
        {
            ApplyLanguage(rows, values);
            Rows = rows;
            Values = values;
        }

        /// <summary>Gives the table the values that belong to the state and the display.</summary>
        private void ShowValues()
        {
            if (Rows == null)
                return;
            var isBoth = Display == WorkspaceDisplay.FileAndDevice;
            var version = Version == null ? null : new VersionSource(Version);
            Values.Source = _online == null || isBoth ? version : (IRowSource)_online;
            Values.SecondSource = isBoth ? _online : null;
            Rows.SetValues(Values.Source, Values.Source == version ? Version.Values.Keys.Concat(Version.Unread.Keys) : new ItemKey[0]);
        }

        private void GoOffline()
        {
            _online = null;
            _session = null;
            _connected = null;
            LossReason = null;
            Display = WorkspaceDisplay.Values;
            var change = WorkspaceChange.Connection | WorkspaceChange.State;
            if (File == null)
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

            public void OnConnected(DeviceSession session, ConnectResult result)
            {
                // It was cancelled at the last moment, and the worker is about to end.
                if (_owner._isCancelling || _owner._disconnecting != null)
                    return;
                var isOther = _owner._session != null && session.Compare(_owner._session.Identity).Checks.Any(c => c.State == IdentityState.Mismatch &&
                    (c.Property == IdentityProperty.Model || c.Property == IdentityProperty.Firmware || c.Property == IdentityProperty.Serial));
                _owner._session = session;
                _owner._connected = _owner._request.Description;
                _owner._online = _owner._online ?? new OnlineValues();
                _owner._online.Connect(isOther);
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
                _owner.OnChanged(change);
                task.SetResult(result);
            }

            public void OnNotConnected(ConnectResult result)
            {
                _owner._worker = null;
                _owner.Frames = result.Frames;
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
                if (_owner.Display == WorkspaceDisplay.Values)
                    _owner.ShowValues();
                _owner.OnChanged(WorkspaceChange.Values);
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
                _owner.EndDisconnecting();
            }

            public void OnError(Exception error)
            {
                var task = _owner.EndConnecting();
                if (task == null)
                {
                    Lose(null);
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
                if (_owner.EndDisconnecting())
                    return;
                _owner._online.Lose();
                _owner.LossReason = failure;
                _owner.OnChanged(WorkspaceChange.Connection | WorkspaceChange.State | WorkspaceChange.Values);
            }
        }

        private TaskCompletionSource<ConnectResult> EndConnecting()
        {
            var task = _connecting;
            _connecting = null;
            _isCancelling = false;
            Progress = null;
            return task;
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

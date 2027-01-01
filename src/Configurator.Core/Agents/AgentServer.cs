using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Bridging;
using Configurator.Core.Communication;
using Configurator.Core.Routing;
using Configurator.Core.Workspaces;

namespace Configurator.Core.Agents
{
    /// <summary>What the access of agents needs from the computer; tests give something else.</summary>
    internal sealed class AgentAccessParts
    {
        /// <summary>It must not stand still while the computer sleeps.</summary>
        public IClock Clock { get; set; } = SystemClock.Instance;

        /// <summary>Of the port for agents, and of the exchange with the bridge.</summary>
        public BridgeTimes PortTimes { get; set; } = BridgeTimes.Default;

        /// <summary>For reaching the bridge.</summary>
        public RouteTimes CallTimes { get; set; } = RouteTimes.Default;

        public McpTimes Times { get; set; } = new McpTimes();

        /// <summary>How long a request waits while the person uses the program (research R-8).</summary>
        public TimeSpan Patience { get; set; } = TimeSpan.FromSeconds(10);

        /// <summary>For each cause the log has at most one line about refused callers in this time.</summary>
        public TimeSpan RefusedEvery { get; set; } = TimeSpan.FromMinutes(1);

        /// <summary>Called for the log of each access before its first line.</summary>
        public Action<AgentLog> OnLog { get; set; } = log => { };

        public ProposalTimes ProposalTimes { get; set; } = new ProposalTimes();

        /// <summary>Beside those of the program.</summary>
        public IReadOnlyList<Tool> MoreTools { get; set; } = new Tool[0];
    }

    /// <summary>
    /// The access of agents to the program (contracts/library-api.md of specs/008-mcp-server). It is used only on the thread of the window, which
    /// needs a synchronization context. Off until <see cref="Start"/>.
    /// </summary>
    public sealed class AgentServer : IDisposable
    {
        /// <summary>How long work that was cancelled may take to end, before its lines in the log are given up.</summary>
        private static readonly TimeSpan Ending = TimeSpan.FromSeconds(10);

        /// <summary>How long the end of the program waits for the end of the access. Work that needs the thread of the window cannot end meanwhile.</summary>
        private static readonly TimeSpan Closing = TimeSpan.FromSeconds(1);

        private readonly Workspace _workspace;
        private readonly AgentAccessSettings _settings;
        private readonly string _program;
        private readonly AgentAccessParts _parts;
        private readonly WindowThread _window = new WindowThread();

        /// <summary>They remember which connection is one of an agent, also after the end of the access.</summary>
        private readonly DeviceTools _deviceTools;

        /// <summary>Their numbers count up over all accesses.</summary>
        private readonly Proposals _proposals;

        private readonly ProposalTools _proposalTools;
        private readonly FileTools _fileTools;

        /// <summary>The present access, or null.</summary>
        private Access _access;

        /// <summary>The one that was ended last, or null.</summary>
        private Access _last;

        private AccessFailure _failure;

        /// <summary>The end of the one before, which can still hold the port.</summary>
        private Task _ending = Task.CompletedTask;

        private int _isChangePosted;

        /// <param name="getDescriptions">Those that the program offers. Called on any thread.</param>
        /// <param name="program">The version of the program.</param>
        public AgentServer(Workspace workspace, AgentAccessSettings settings, Func<IReadOnlyList<DescriptionEntry>> getDescriptions, string program)
            : this(workspace, settings, getDescriptions, program, new AgentAccessParts())
        {
        }

        internal AgentServer(Workspace workspace, AgentAccessSettings settings, Func<IReadOnlyList<DescriptionEntry>> getDescriptions, string program, AgentAccessParts parts)
        {
            _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _program = program ?? throw new ArgumentNullException(nameof(program));
            _parts = parts;
            _deviceTools = new DeviceTools(workspace, _window, getDescriptions ?? throw new ArgumentNullException(nameof(getDescriptions)), parts.Patience);
            _proposals = new Proposals(workspace, _window, parts.Clock, parts.ProposalTimes, () => _settings.Folder, Tell);
            _proposalTools = new ProposalTools(workspace, _window, _deviceTools, _proposals);
            _fileTools = new FileTools(workspace, _window, _deviceTools, parts.Clock);
        }

        /// <summary>After every change of <see cref="Status"/> and <see cref="Proposal"/>, and with every minute that passes for a proposal.</summary>
        public event EventHandler Changed;

        public AccessStatus Status
        {
            get
            {
                if (_access == null)
                    return new AccessStatus(AccessState.Off, _failure);
                var present = _access.Tools.Present;
                return new AccessStatus(_access.Entrance == null ? AccessState.Starting : AccessState.Waiting, _failure,
                    _access.Endpoint.Sessions.Select(s => new AgentPresence(s.AgentName, s.AgentVersion, s.LastUsed.Now)).ToList(),
                    present == null ? null : new AgentWork(present.Session.AgentName, present.Tool.Name, present.Progress.Done, present.Progress.Total), _access.Log.IsWorking,
                    _access.Kind, _access.Bridge, _access.NewFiles.Last, _access.NewFiles.Count);
            }
        }

        /// <summary>The one that waits for a decision or is being carried out, or null.</summary>
        public Proposal Proposal => _proposals.Current;

        /// <summary>Where a whole file is kept before an agent changes it.</summary>
        public string BackupFolder => Path.Combine(_settings.Folder, Proposals.BackupFolder);

        /// <summary>How long the proposal can still be confirmed.</summary>
        public TimeSpan GetTimeLeft(Proposal proposal) => _proposals.GetTimeLeft(proposal ?? throw new ArgumentNullException(nameof(proposal)));

        /// <summary>
        /// The person wants to see a proposal: reads what the list needs. Marked items are not in it; <see cref="ChangePlanner.WithIncluded"/> adds those that
        /// the person chooses. Afterwards comes <see cref="Confirm"/>, <see cref="Refuse"/> or <see cref="Close"/>.
        /// </summary>
        /// <returns>Null if the proposal has ended; a plan whose reading ended early is blocked.</returns>
        public Task<ChangePlan> Show(Proposal proposal) => _proposals.Show(proposal);

        /// <summary>The same for a proposal about the open file. Each protection that would be taken away needs its own decision in <see cref="FileChangePlan.Confirm"/>.</summary>
        /// <returns>Null if the proposal has ended.</returns>
        public Task<FileChangePlan> ShowFile(Proposal proposal) => _proposals.ShowFile(proposal);

        /// <summary>The person has closed the list without a decision; the proposal stays open.</summary>
        public void Close(Proposal proposal) => _proposals.Close(proposal);

        /// <summary>Carries out what the person has confirmed: saves the present values, writes and reads back.</summary>
        /// <param name="confirmation">Of the list from <see cref="Show"/>.</param>
        /// <returns>The report, or the list to show again if the device has other values than those shown; then nothing was written.</returns>
        public Task<ProposalOutcome> Confirm(Proposal proposal, Confirmation confirmation) => _proposals.Confirm(proposal, confirmation);

        /// <summary>Copies the whole file and changes it as the person has confirmed.</summary>
        /// <param name="confirmation">Of the change from <see cref="ShowFile"/>.</param>
        /// <returns>Null if nothing was tried; the state and the cause of the proposal tell why.</returns>
        public Task<FileChangeResult> Confirm(Proposal proposal, FileConfirmation confirmation) => _proposals.Confirm(proposal, confirmation);

        /// <summary>The person does not want it. Nothing happens if it has ended or was confirmed.</summary>
        public void Refuse(Proposal proposal) => _proposals.Refuse(proposal);

        /// <summary>
        /// Opens the port, or calls the bridge from now on until <see cref="Stop"/>. Whether it worked is told by <see cref="Status"/> later. Nothing
        /// happens if the access is on.
        /// </summary>
        /// <exception cref="InvalidOperationException">The address or the key of the bridge is missing.</exception>
        public void Start()
        {
            if (_access != null)
                return;
            if (_settings.Kind == AgentConnectionKind.Bridge)
            {
                StartCalling();
                return;
            }

            _failure = null;
            try
            {
                _settings.Prepare();
            }
            catch (CryptographicException e)
            {
                Fail(new AccessFailure(AccessFailureKind.Other, e.HResult));
                return;
            }

            var access = _access = new Access(this);
            var port = new AgentPort
            {
                Address = _settings.Address, Port = _settings.Port, Token = _settings.Token, Identity = _settings.Identity, Clock = _parts.Clock, Times = _parts.PortTimes,
                Serve = access.Serve, OnRefused = access.Refused.Add
            };
            var ending = _ending;
            Tell();
            access.Opening = Task.Run<IDisposable>(async () =>
            {
                await ending.ConfigureAwait(false);
                AgentListener listener = null;
                AccessFailure failure = null;
                try
                {
                    listener = new AgentListener(port);
                    access.Tools.NoteOn();
                }
                catch (SocketException e)
                {
                    failure = AccessFailure.From(e);
                }
                catch (CryptographicException e)
                {
                    failure = new AccessFailure(AccessFailureKind.Other, e.HResult);
                }

                _window.Post(() => Finish(access, listener, port.Token, failure));
                return listener;
            });
        }

        private void StartCalling()
        {
            if (_settings.BridgeHost == null || _settings.BridgeKey == null)
                throw new InvalidOperationException("The address and the key of the bridge are needed.");
            _failure = null;
            var access = _access = new Access(this);
            var target = new BridgeTarget
            {
                Host = _settings.BridgeHost, Port = _settings.BridgePort, Key = _settings.BridgeKey, Version = _program, Clock = _parts.Clock, Times = _parts.PortTimes,
                CallTimes = _parts.CallTimes, Serve = access.Endpoint.Serve, OnEnded = access.EndSessionsOfConnection,
                OnChanged = (bridge, failure) => _window.Post(() => NoteBridge(access, bridge, failure))
            };
            var ending = _ending;
            Tell();
            access.Opening = Task.Run<IDisposable>(async () =>
            {
                // The bridge takes only one connection, and the former one may not have ended yet.
                await ending.ConfigureAwait(false);
                access.Tools.NoteOn();
                var caller = new BridgeCaller(target);
                _window.Post(() => Finish(access, caller));
                return caller;
            });
        }

        /// <param name="bridge">Null if it is not connected, because of the failure.</param>
        private void NoteBridge(Access access, BridgePresence bridge, AccessFailure failure)
        {
            // It was stopped meanwhile.
            if (access != _access)
                return;
            (access.Bridge, _failure) = (bridge, failure);
            if (failure?.Kind == AccessFailureKind.Other)
            {
                _access = null;
                End(access, "failure");
            }

            Tell();
        }

        /// <summary>
        /// Ends the access at once: no request of an agent goes on after the present one to the device, and the port is closed within moments. It
        /// does not wait for that (FR-007).
        /// </summary>
        public void Stop() => Stop("person");

        private void Stop(string cause)
        {
            if (_access == null)
                return;
            var access = _access;
            // First, so that its end is still in the log.
            _proposals.Cancel(ProposalCause.Session);
            (_access, _failure) = (null, null);
            End(access, cause);
            Tell();
        }

        /// <summary>Permits exactly these functions, and keeps them. Takes effect at once, also for what is running (FR-005).</summary>
        public void SetFunctions(AgentFunctions functions)
        {
            _settings.Functions = functions;
            _settings.Save();
            if (_access != null)
                _access.Tools.Functions = functions;
            if (_proposals.Current is Proposal proposal && !functions.HasFlag(proposal.Needs))
                _proposals.Cancel(ProposalCause.Permission);
            Tell();
        }

        /// <summary>Makes another key for the agents. The former one is not valid any more, and its connections end (FR-013).</summary>
        /// <returns>False if it cannot be kept, so that it is only valid for this run.</returns>
        public bool ReplaceToken()
        {
            _settings.Token = AgentToken.Create();
            var isKept = _settings.Save();
            // At the bridge agents show another one, which the bridge has made.
            if (_access?.Kind == AgentConnectionKind.Direct)
            {
                _access.AddSecret(_settings.Token.Text);
                (_access.Entrance as AgentListener)?.ReplaceToken(_settings.Token);
                foreach (var session in _access.Endpoint.EndSessions(false))
                    _access.Endpoint.NoteEnd(session, "token");
            }

            Tell();
            return isKept;
        }

        /// <summary>The end of the program: also waits a moment, so that the log is complete.</summary>
        public void Dispose()
        {
            Stop("program");
            if (_last != null && !_ending.Wait(Closing))
                _last.Finish();
            _last = null;
        }

        private void Finish(Access access, AgentListener listener, AgentToken token, AccessFailure failure)
        {
            // It was stopped meanwhile.
            if (access != _access)
                return;

            if (failure == null)
            {
                if (token != _settings.Token)
                    listener.ReplaceToken(_settings.Token);
                Finish(access, listener);
                return;
            }

            _access = null;
            End(access, null);
            Fail(failure);
        }

        private void Finish(Access access, IDisposable entrance)
        {
            if (access != _access)
                return;
            access.Entrance = entrance;
            Tell();
        }

        private void Fail(AccessFailure failure)
        {
            _failure = failure;
            Tell();
        }

        /// <summary>Whatever takes time is done on another thread: connections can wait for the window.</summary>
        /// <param name="cause">For the log; without meaning if the port was never open.</param>
        private void End(Access access, string cause)
        {
            (_last, access.EndCause) = (access, cause);
            var sessions = access.Endpoint.EndSessions(true);
            // What the person has confirmed goes on, and its lines belong to this log.
            var written = _proposals.WhenWritten;
            _ending = Task.WhenAll(_ending, Task.Run(async () =>
            {
                // Also if it is still being opened: the next access needs the port.
                var entrance = await access.Opening.ConfigureAwait(false);
                foreach (var session in sessions)
                    access.Endpoint.NoteEnd(session, "access");
                access.Refused.End();
                entrance?.Dispose();
                await Task.WhenAny(access.Tools.WhenIdle(), Task.Delay(Ending)).ConfigureAwait(false);
                await written.ConfigureAwait(false);
                access.Finish();
            }));
        }

        /// <summary>From any thread. Several changes in a short time are told once.</summary>
        private void Tell()
        {
            if (Interlocked.Exchange(ref _isChangePosted, 1) == 0)
                _window.Post(() =>
                {
                    Interlocked.Exchange(ref _isChangePosted, 0);
                    Changed?.Invoke(this, EventArgs.Empty);
                });
        }

        private IEnumerable<Tool> CreateTools(Access access) => new[] { CreateProgramInfo(access) }.Concat(_deviceTools.Create(() => access.Tools.Functions))
            .Concat(_fileTools.Create(() => access.Tools, access.NewFiles)).Concat(_proposalTools.Create(() => access.Tools)).Concat(_parts.MoreTools);

        /// <summary>Always permitted (FR-003).</summary>
        private Tool CreateProgramInfo(Access access) => new Tool
        {
            Name = "get_program_info",
            Description = "Tells the version of the program, the functions that the person has permitted, and whether a device is connected. Always possible.",
            Run = async call => new JsonTree
            {
                { "name", "Configurator" },
                { "version", _program },
                { "contract", ContractVersion },
                { "permitted", JsonTree.List(FunctionNames.Get(access.Tools.Functions)) },
                { "connected", await _window.Run(() => _workspace.Connection == ConnectionState.Online).ConfigureAwait(false) }
            }
        };

        /// <summary>Of contracts/mcp-tools.md.</summary>
        private const int ContractVersion = 1;

        /// <summary>Everything from one start to its end.</summary>
        private sealed class Access
        {
            /// <summary>Read by other threads; replaced as a whole.</summary>
            private volatile IReadOnlyList<string> _secrets;

            private int _isFinished;

            public Access(AgentServer owner)
            {
                // The former keys stay in the list: they could be in a request that is still running.
                _secrets = new[] { owner._settings.Token?.Text, owner._settings.BridgeKey?.Text };
                Kind = owner._settings.Kind;
                Log = new AgentLog(owner._settings.LogFolder, "Configurator " + owner._program, () => owner._parts.Clock.Now, () => _secrets);
                owner._parts.OnLog(Log);
                NewFiles = new NewFiles(() => owner._settings.Folder, owner._settings.IsFolderAllowed);
                Tools = new ToolCatalog(owner.CreateTools(this), Log, owner._settings.Functions, Kind == AgentConnectionKind.Direct ? "direct" : "bridge",
                    Kind == AgentConnectionKind.Direct ? Describe(owner._settings.AddressText, owner._settings.Port) : Describe(owner._settings.BridgeHost, owner._settings.BridgePort));
                Refused = new RefusedCallers(owner._parts.RefusedEvery, Tools.NoteRefusedCallers);
                Endpoint = new McpEndpoint(Tools, owner._program, owner._parts.Clock, owner._parts.Times);
                Log.Changed += (sender, e) => owner.Tell();
                Tools.Changed += owner.Tell;
                Endpoint.Changed += owner.Tell;
            }

            public AgentConnectionKind Kind { get; }
            public AgentLog Log { get; }
            public NewFiles NewFiles { get; }
            public ToolCatalog Tools { get; }
            public McpEndpoint Endpoint { get; }
            public RefusedCallers Refused { get; }

            /// <summary>Set before the end.</summary>
            public string EndCause { get; set; }

            /// <summary>Ends with the open port or the caller of the bridge, or null.</summary>
            public Task<IDisposable> Opening { get; set; }

            /// <summary>The same; null while it is being opened.</summary>
            public IDisposable Entrance { get; set; }

            /// <summary>The one that is connected, or null.</summary>
            public BridgePresence Bridge { get; set; }

            /// <summary>The connection to the bridge has ended, and a session belongs to one connection. Their open proposals end with them.</summary>
            public void EndSessionsOfConnection()
            {
                foreach (var session in Endpoint.EndSessions(false))
                    Endpoint.NoteEnd(session, "connection");
            }

            /// <summary>The last lines of the log. On any thread, only the first time.</summary>
            public void Finish()
            {
                if (Interlocked.Exchange(ref _isFinished, 1) != 0)
                    return;
                Refused.End();
                Tools.NoteOff(EndCause);
                Log.Dispose();
            }

            private static string Describe(string address, int port) =>
                (address.Contains(":") ? "[" + address + "]" : address) + ":" + port.ToString(CultureInfo.InvariantCulture);

            public void AddSecret(string secret) => _secrets = _secrets.Concat(new[] { secret }).ToList();

            public bool Serve(HttpRequest request, byte[] body, HttpReader reader, HttpWriter writer)
            {
                // Not disposed: the end of the connection can be noticed later.
                var gone = new CancellationTokenSource();
                reader.Watch(gone.Cancel);
                Endpoint.Serve(request.Method, request.Get, body, new PortAnswer(writer, request.IsLast), gone.Token);
                return !gone.IsCancellationRequested;
            }
        }

        /// <summary>An answer at the direct port.</summary>
        private sealed class PortAnswer : IMcpAnswer
        {
            private readonly HttpWriter _writer;
            private readonly bool _isLast;

            public PortAnswer(HttpWriter writer, bool isLast) => (_writer, _isLast) = (writer, isLast);

            public void Write(int status, IReadOnlyList<KeyValuePair<string, string>> fields, byte[] body) => _writer.Write(status, fields, body, _isLast);
            public void Begin(IReadOnlyList<KeyValuePair<string, string>> fields) => _writer.Begin(200, fields, _isLast);
            public void WritePart(byte[] part) => _writer.WritePart(part);
            public void End() => _writer.End();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;
using Configurator.Core.Values;

namespace Configurator.Core.Workspaces
{
    /// <summary>The way to the devices; tests put a simulated one here.</summary>
    internal sealed class DeviceAccess
    {
        public static readonly DeviceAccess Default = new DeviceAccess();

        public Func<AdapterInfo, SerialConnection, ILine> OpenLine { get; set; } = SerialLine.Open;
        public Func<IReadOnlyList<AdapterInfo>> GetAdapters { get; set; } = SerialAdapters.GetPresent;
        public IClock Clock { get; set; } = SystemClock.Instance;

        /// <summary>The way to a router; throws a <see cref="RouteException"/>. The network always needs the real time.</summary>
        public Func<Route, RouterKey, RouteListener, CancellationToken, IRouteConnection> OpenRoute { get; set; } =
            (route, key, listener, token) => RouteConnection.Open(route, key, SystemClock.Instance, RouteTimes.Default, token, listener);

        public Func<IReadOnlyList<string>> GetReachableAddresses { get; set; } = ReachableAddresses.Get;

        /// <summary>False when a test calls <see cref="DeviceWorker.RunNext"/> itself.</summary>
        public bool HasThread { get; set; } = true;
    }

    /// <summary>
    /// One connection from its beginning to its end, or one search. A thread of its own holds the session and reads the visible rows
    /// in small steps, between which it carries out commands (research R-4, R-6). It writes only what a <see cref="Confirmation"/> permits.
    /// </summary>
    internal sealed class DeviceWorker
    {
        private const int RowsPerStep = 4;

        /// <summary>More at once, because neighbours need only one request, but few enough that visible rows do not wait long.</summary>
        private const int NeededPerStep = 16;

        private readonly DeviceAccess _access;
        private readonly IWorkerEvents _events;
        private readonly SynchronizationContext _window;
        private readonly CancellationTokenSource _cancellation = new CancellationTokenSource();

        // Shared by both threads; the lock is held only for moments.
        private readonly object _lock = new object();
        private readonly Queue<Action> _commands = new Queue<Action>();
        private IReadOnlyList<ItemKey> _visible = new ItemKey[0];
        private IReadOnlyList<ItemKey> _needed = new ItemKey[0];
        private bool _isAbandoned;

        /// <summary>Of the operation that is running or waiting; used only by the window.</summary>
        private CancellationTokenSource _operation;

        // Only for the thread of the device.
        private DeviceSession _session;
        private ItemReading _reading;
        private bool _isFinished;

        /// <summary>It belongs to the workspace and is only used here.</summary>
        private IRouteConnection _route;

        /// <summary>One question at a time.</summary>
        private readonly object _asking = new object();

        /// <param name="events">Told on the thread that calls this constructor.</param>
        /// <param name="route">The open way to a router, or null.</param>
        public DeviceWorker(DeviceAccess access, IWorkerEvents events, IRouteConnection route = null)
        {
            _access = access;
            _events = events;
            _route = route;
            if (!access.HasThread)
                return;
            _window = SynchronizationContext.Current ?? throw new InvalidOperationException("A thread that processes messages is needed.");
            new Thread(Run) { IsBackground = true, Name = nameof(DeviceWorker) }.Start();
        }

        /// <summary>To be called once. If the line is behind a router to which there is no connection, that one is made first.</summary>
        /// <param name="key">Of the router; may be null.</param>
        public void Connect(ConnectionRequest request, RouterKey key = null) => Enqueue(() => Open(request, key));

        /// <summary>Instead of <see cref="Connect"/>: only connects to a router, and then the worker has ended.</summary>
        public void OpenRoute(Route route, RouterKey key) => Enqueue(() =>
        {
            var failure = TryOpenRoute(route, key);
            Finish();
            if (failure != null)
                Post(() => _events.OnRouteNotOpened(failure));
        });

        /// <summary>Instead of <see cref="Connect"/>: looks for devices, and then the worker has ended.</summary>
        public void Search(SearchRequest request) => Enqueue(() =>
        {
            var result = DeviceFinder.Find(request, device =>
            {
                if (device.Attempt.Adapter.IsConverter)
                    _route?.Confirm(device.Attempt.Adapter);
                Post(() => _events.OnFound(device));
            }, new Progress(this), _cancellation.Token, (adapter, settings) => OpenLine(adapter, settings, true), _access.Clock);
            Finish();
            Post(() => _events.OnSearched(result));
        });

        /// <summary>Replaces the list of rows to read, the first ones first.</summary>
        public void SetVisible(IReadOnlyList<ItemKey> keys)
        {
            lock (_lock)
            {
                _visible = keys;
                Monitor.Pulse(_lock);
            }
        }

        /// <summary>Replaces the list of further rows to read, whenever no visible row is waiting.</summary>
        public void SetNeeded(IReadOnlyList<ItemKey> keys)
        {
            lock (_lock)
            {
                _needed = keys;
                Monitor.Pulse(_lock);
            }
        }

        /// <summary>Forgets the values of some rows and of everything they depend on, so that they are read again.</summary>
        public void ReadAgain(IReadOnlyList<ItemKey> keys) => Enqueue(() =>
            _reading?.Forget(keys.Select(_session.Description.Find).Where(i => i != null).SelectMany(GetNeeded).Select(i => i.Key)));

        /// <summary>Reads some items and what is needed to show them, whether they are known or not. The visible rows wait until this has ended.</summary>
        public void ReadItems(IReadOnlyList<ItemKey> keys) => Start(token =>
        {
            var items = keys.Select(_session.Description.Find).Where(i => i != null).SelectMany(GetNeeded).Distinct().ToList();
            var reading = _session.StartReading(token, new Progress(this), items.Count);
            using (_session.Enter())
                reading.Read(items);
            var read = reading.GetResult();
            Post(() => _events.OnItemsRead(read));
            EndAfter(read.End, read.PortFailure);
        });

        /// <summary>Reads everything that belongs in a backup. The visible rows wait until this has ended.</summary>
        public void ReadAll(string program) => Start(token =>
        {
            var outcome = DeviceReader.ReadAll(_session, _access.Clock.Now, program, new Progress(this), token);
            Post(() => _events.OnLoaded(outcome));
            EndAfter(outcome.End, outcome.PortFailure);
        });

        /// <summary>Reads what is needed for the list of changes that lead to a version.</summary>
        public void PlanRestore(ValueVersion version, string program) => Start(token =>
        {
            var plan = ChangePlanner.PlanRestore(_session, version, _access.Clock.Now, program, null, new Progress(this), token);
            Post(() => _events.OnPlanned(plan));
            EndAfter(plan.ReadEnd, plan.PortFailure);
        });

        /// <summary>Reads what is needed to show and check the change of one value.</summary>
        public void PlanChange(ItemKey key, RawValue value) => Start(token =>
        {
            var plan = ChangePlanner.PlanChanges(_session, new Dictionary<ItemKey, RawValue> { [key] = value }, new Progress(this), token);
            Post(() => _events.OnPlanned(plan));
            EndAfter(plan.ReadEnd, plan.PortFailure);
        });

        /// <summary>Reads what decides whether the person may be asked about changes of an agent.</summary>
        public void CheckProposal(IReadOnlyDictionary<ItemKey, RawValue> values) => Start(token =>
        {
            var check = ChangePlanner.CheckProposal(_session, values, new Progress(this), token);
            Post(() => _events.OnChecked(check));
            EndAfter(check.ReadEnd, check.PortFailure);
        });

        /// <summary>Reads everything for the list of changes of an agent and for the copy before them.</summary>
        public void PlanProposal(IReadOnlyDictionary<ItemKey, RawValue> values, string agent, string program) => Start(token =>
        {
            var plan = ChangePlanner.PlanProposal(_session, values, agent, _access.Clock.Now, program, null, new Progress(this), token);
            Post(() => _events.OnPlanned(plan));
            EndAfter(plan.ReadEnd, plan.PortFailure);
        });

        /// <summary>Carries out a plan that was made in this connection.</summary>
        /// <param name="archive">Receives the copy of the present values, unless the user declined it; null for single changes.</param>
        public void Execute(Confirmation confirmation, ArchiveTarget archive) => Start(token =>
        {
            var report = ChangeExecutor.Execute(confirmation, archive, new Progress(this), token);
            if (confirmation.Plan.Kind != ChangeKind.Change)
                // One value may change others, so everything is read again.
                _reading = _session.StartReading(_cancellation.Token);
            else
                _reading.Forget(report.Results.SelectMany(r => ItemDependencies.DependingOn(_session.Description, r.Write.Item)).Select(i => i.Key));
            Post(() => _events.OnExecuted(report));
            if (report.End == ChangeEnd.PortError)
                End(ExchangeResult.Failed(report.PortFailure));
            else if (report.End == ChangeEnd.DeviceLost || report.Reconnection == Reconnection.Now)
                End(ExchangeResult.NoAnswer);
        });

        /// <summary>Ends the operation after the present request; the connection stays.</summary>
        public void CancelOperation() => _operation?.Cancel();

        /// <summary>The adapter has gone, although nothing is being read now.</summary>
        public void Lose(PortFailure failure) => Enqueue(() =>
        {
            if (_session != null)
                End(ExchangeResult.Failed(failure));
        });

        /// <summary>Cancels what is running and releases the port after the present request.</summary>
        public void Disconnect()
        {
            Enqueue(() =>
            {
                Finish();
                Post(_events.OnClosed);
            });
            _cancellation.Cancel();
        }

        /// <summary>The same, but nobody is told any more.</summary>
        public void Abandon()
        {
            lock (_lock)
                _isAbandoned = true;
            Disconnect();
        }

        /// <summary>Does one step: a command, or reading a few rows. False when there is nothing to do.</summary>
        internal bool RunNext()
        {
            try
            {
                Action command;
                lock (_lock)
                    command = _commands.Count > 0 ? _commands.Dequeue() : null;
                if (command == null)
                    return ReadRows();
                command();
            }
            catch (Exception e)
            {
                // The connection cannot be trusted any more. The window tells the user about the error.
                Finish();
                Post(() => _events.OnError(e));
            }

            return true;
        }

        private void Run()
        {
            while (!_isFinished)
            {
                if (RunNext())
                    continue;
                lock (_lock)
                {
                    if (_commands.Count == 0 && FindUnread().Count == 0)
                        Monitor.Wait(_lock);
                }
            }
        }

        private void Enqueue(Action command)
        {
            lock (_lock)
            {
                _commands.Enqueue(command);
                Monitor.Pulse(_lock);
            }
        }

        /// <param name="otherwise">Done when nobody is told any more.</param>
        private void Post(Action action, Action otherwise = null)
        {
            if (_window == null)
                Tell(null);
            else
                _window.Post(Tell, null);

            void Tell(object state)
            {
                bool isAbandoned;
                lock (_lock)
                    isAbandoned = _isAbandoned;
                if (isAbandoned)
                    otherwise?.Invoke();
                else
                    action();
            }
        }

        /// <summary>One operation that can be cancelled without ending the connection.</summary>
        private void Start(Action<CancellationToken> operation)
        {
            _operation = CancellationTokenSource.CreateLinkedTokenSource(_cancellation.Token);
            var token = _operation.Token;
            Enqueue(() =>
            {
                // Otherwise the end of the connection has been told already.
                if (_session != null)
                    operation(token);
            });
        }

        private void EndAfter(ReadEnd end, PortFailure failure)
        {
            if (end == ReadEnd.PortError)
                End(ExchangeResult.Failed(failure));
            else if (end == ReadEnd.DeviceLost)
                End(ExchangeResult.NoAnswer);
        }

        /// <summary>Null after success; then the connection has been handed over to the workspace.</summary>
        private RouteFailure TryOpenRoute(Route route, RouterKey key)
        {
            try
            {
                var opened = _access.OpenRoute(route, key, new RouteListener
                {
                    OnRefused = refusal => Post(() => _events.OnRouteRefused(refusal)),
                    OnWaiting = isWaiting => Post(() => _events.OnConverterAwaited(isWaiting)),
                    Consent = AskConsent
                }, _cancellation.Token);
                _route = opened;
                Post(() => _events.OnRouteOpened(opened), opened.Dispose);
                return null;
            }
            catch (RouteException e)
            {
                return e.Failure;
            }
        }

        /// <summary>Asks the user, on the thread of the window, and waits for the answer or the end.</summary>
        private bool AskConsent(RouteIdentity identity, bool isRouterExpected)
        {
            lock (_asking)
            {
                var answer = new TaskCompletionSource<bool>();
                Post(() => _events.OnConsentNeeded(identity, isRouterExpected, isAccepted => answer.TrySetResult(isAccepted)), () => answer.TrySetResult(false));
                try
                {
                    answer.Task.Wait(_cancellation.Token);
                    return answer.Task.Result;
                }
                catch (OperationCanceledException)
                {
                    return false;
                }
            }
        }

        private ILine OpenLine(AdapterInfo adapter, SerialConnection settings, bool isSearch) =>
            adapter.Route == null ? _access.OpenLine(adapter, settings) :
            (_route ?? throw new PortException(new PortFailure(PortFailureKind.ConnectionLost, 0))).OpenLine(adapter, settings, isSearch, _cancellation.Token);

        private void Open(ConnectionRequest request, RouterKey key)
        {
            var route = request.Attempt.Adapter?.Route;
            var failure = route != null && _route == null ? TryOpenRoute(route, key) : null;
            if (failure != null)
            {
                Finish();
                Post(() => _events.OnNotConnected(new ConnectResult(failure)));
                return;
            }

            var opened = DeviceSession.Open(request.Description.Description, request.Attempt, request.Options, _cancellation.Token,
                (adapter, settings) => OpenLine(adapter, settings, false), _access.Clock);
            _session = opened.Session;
            var result = new ConnectResult(opened);
            if (_session == null)
            {
                Finish();
                Post(() => _events.OnNotConnected(result));
                return;
            }

            if (_session.IsEchoKnown && request.Attempt.Adapter.IsConverter)
                _route.Confirm(request.Attempt.Adapter);
            _reading = _session.StartReading(_cancellation.Token);
            var session = _session;
            Post(() => _events.OnConnected(session, result));
        }

        private bool ReadRows()
        {
            IReadOnlyList<Item> rows;
            lock (_lock)
                rows = FindUnread();
            if (rows.Count == 0)
                return false;
            var items = rows.SelectMany(GetNeeded).Distinct().Where(i => !_reading.IsKnown(i.Key)).ToList();
            using (_session.Enter())
                _reading.Read(items);

            var isFinished = _reading.End == ReadEnd.Finished;
            var keys = new HashSet<ItemKey>(items.Select(i => i.Key));
            var read = new ItemValues(_reading.Values.Where(v => keys.Contains(v.Key)).ToDictionary(v => v.Key, v => v.Value),
                // After an early end the reason stands for the whole connection and not for the row.
                _reading.Unread.Where(u => isFinished && keys.Contains(u.Key)).ToDictionary(u => u.Key, u => u.Value), _reading.End, null);
            Post(() => _events.OnRead(read));
            if (_reading.End == ReadEnd.DeviceLost || _reading.End == ReadEnd.PortError)
                End(_reading.LastFailure);
            return true;
        }

        /// <summary>
        /// The first visible rows without a value or a reason, or else further rows that are needed; none while there
        /// is no connection.
        /// </summary>
        private IReadOnlyList<Item> FindUnread()
        {
            if (_reading == null || _reading.End != ReadEnd.Finished)
                return new Item[0];
            var visible = Find(_visible, RowsPerStep);
            return visible.Count > 0 ? visible : Find(_needed, NeededPerStep);

            IReadOnlyList<Item> Find(IReadOnlyList<ItemKey> keys, int count) =>
                keys.Where(k => !_reading.IsKnown(k)).Select(_session.Description.Find).Where(i => i != null).Take(count).ToList();
        }

        /// <summary>The row and what is needed to show it (research R-5).</summary>
        private IEnumerable<Item> GetNeeded(Item item) =>
            ItemDependencies.OfVisibility(_session.Description, item).Concat(ItemDependencies.WithScales(_session.Description, new[] { item }));

        private void End(ExchangeResult failure)
        {
            Finish();
            Post(() => _events.OnLost(failure));
        }

        private void Finish()
        {
            _session?.Dispose();
            _session = null;
            _reading = null;
            _isFinished = true;
        }

        private sealed class Progress : IProgress<OperationProgress>
        {
            private readonly DeviceWorker _worker;

            public Progress(DeviceWorker worker) => _worker = worker;

            public void Report(OperationProgress value) => _worker.Post(() => _worker._events.OnProgress(value));
        }
    }

    /// <summary>
    /// What a worker tells; always on the thread of the window. After one of the last five nothing more comes, also no
    /// answer to a request to disconnect.
    /// </summary>
    internal interface IWorkerEvents
    {
        void OnProgress(OperationProgress progress);
        void OnConnected(DeviceSession session, ConnectResult result);
        void OnRead(ItemValues read);

        /// <summary>
        /// A connection to a router was made: the last answer to <see cref="DeviceWorker.OpenRoute"/>, but only the first one to
        /// <see cref="DeviceWorker.Connect"/>. Whoever is told has to dispose it.
        /// </summary>
        void OnRouteOpened(IRouteConnection route);

        /// <summary>The other answer to <see cref="DeviceWorker.OpenRoute"/>.</summary>
        void OnRouteNotOpened(RouteFailure failure);

        /// <summary>While waiting for a router or converter: somebody else has called.</summary>
        void OnRouteRefused(RouteRefusal refusal);

        /// <summary>A converter of another manufacturer is there. The answer must be given, on this thread.</summary>
        void OnConsentNeeded(RouteIdentity identity, bool isRouterExpected, Action<bool> answer);

        /// <summary>During a search or while connecting: a converter has to call again, or that has ended.</summary>
        void OnConverterAwaited(bool isAwaited);

        /// <summary>During a search, for each device.</summary>
        void OnFound(FoundDevice device);

        /// <summary>The answer to <see cref="DeviceWorker.ReadItems"/>, also after an early end.</summary>
        void OnItemsRead(ItemValues read);

        /// <summary>The answer to <see cref="DeviceWorker.ReadAll"/>, also after an early end.</summary>
        void OnLoaded(ReadOutcome outcome);

        /// <summary>The answer to <see cref="DeviceWorker.PlanRestore"/>, <see cref="DeviceWorker.PlanChange"/> and <see cref="DeviceWorker.PlanProposal"/>, also after an early end.</summary>
        void OnPlanned(ChangePlan plan);

        /// <summary>The answer to <see cref="DeviceWorker.CheckProposal"/>, also after an early end.</summary>
        void OnChecked(ProposalCheck check);

        /// <summary>The answer to <see cref="DeviceWorker.Execute"/>, after every kind of end.</summary>
        void OnExecuted(ChangeReport report);

        /// <summary>The answer to <see cref="DeviceWorker.Search"/>, after every kind of end.</summary>
        void OnSearched(SearchResult result);

        void OnNotConnected(ConnectResult result);
        void OnLost(ExchangeResult failure);

        /// <summary>The answer to <see cref="DeviceWorker.Disconnect"/>.</summary>
        void OnClosed();

        void OnError(Exception error);
    }
}

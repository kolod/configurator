using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Bridging;
using Configurator.Core.Communication;
using Configurator.Core.Routing;

namespace Configurator.Core.Agents
{
    /// <summary>A <see cref="BridgeCaller"/>: whom it calls, and what becomes of the requests that come from there.</summary>
    internal sealed class BridgeTarget
    {
        /// <param name="getField">The value of a field of the head, or null. Letter case does not matter.</param>
        /// <param name="gone">The agent does not wait any more.</param>
        public delegate void Handler(string method, Func<string, string> getField, byte[] body, IMcpAnswer answer, CancellationToken gone);

        public string Host { get; set; }
        public int Port { get; set; }
        public RouterKey Key { get; set; }

        /// <summary>What the bridge shows about this program.</summary>
        public string Name { get; set; } = Environment.MachineName;

        public string Version { get; set; }
        public IClock Clock { get; set; } = SystemClock.Instance;
        public BridgeTimes Times { get; set; } = BridgeTimes.Default;

        /// <summary>Of it only the times for making the network connection and before each further call.</summary>
        public RouteTimes CallTimes { get; set; } = RouteTimes.Default;

        /// <summary>Requests come at the same time, each on a thread of its own.</summary>
        public Handler Serve { get; set; }

        /// <summary>A connection has ended: called before its requests are cancelled, and before the next call.</summary>
        public Action OnEnded { get; set; } = () => { };

        /// <summary>The bridge that is connected now, or null and why it is not. On the thread of the caller.</summary>
        public Action<BridgePresence, AccessFailure> OnChanged { get; set; } = (bridge, failure) => { };
    }

    /// <summary>
    /// The side of the MCP server in specs/007-mcp-bridge/contracts/bridge-exchange.md: calls the bridge until <see cref="Dispose"/>, again after
    /// each loss, and answers the requests that it passes on. It opens no port (FR-010).
    /// </summary>
    internal sealed class BridgeCaller : IDisposable
    {
        /// <summary>A request that was cancelled can take a moment to end, so there can be more than calls.</summary>
        private const int MaxThreads = 2 * BridgeConnection.MaxCalls;

        private readonly BridgeTarget _target;
        private readonly CancellationTokenSource _isOver = new CancellationTokenSource();
        private readonly object _lock = new object();
        private readonly Thread _thread;
        private Connection _connection;

        public BridgeCaller(BridgeTarget target)
        {
            _target = target;
            _thread = new Thread(Run) { IsBackground = true, Name = "Bridge caller" };
            _thread.Start();
        }

        /// <summary>Says farewell and ends the connection. Requests that are running are cancelled, not awaited. Not from the actions of the target.</summary>
        public void Dispose()
        {
            _isOver.Cancel();
            Connection connection;
            lock (_lock)
                connection = _connection;
            connection?.Stop(BridgeMessage.Stopped);
            _thread.Join();
        }

        private void Run()
        {
            var pauses = _target.CallTimes.CallAgain;
            var failures = 0;
            while (!_isOver.IsCancellationRequested)
            {
                AccessFailure failure;
                try
                {
                    var connection = Connect();
                    failures = 0;
                    _target.OnChanged(new BridgePresence(connection.Name, connection.Version, connection.Address), null);
                    connection.Run();
                    lock (_lock)
                        _connection = null;
                    failure = new AccessFailure(connection.Farewell == BridgeMessage.KeyReplaced ? AccessFailureKind.WrongKey : AccessFailureKind.ConnectionLost);
                }
                catch (RouteException e)
                {
                    failure = Describe(e.Failure);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                if (_isOver.IsCancellationRequested)
                    return;
                _target.OnChanged(null, failure);
                if (failure.Kind == AccessFailureKind.Other)
                    return;
                // A person has to do something about these.
                var isSlow = failure.Kind == AccessFailureKind.WrongKey || failure.Kind == AccessFailureKind.BridgeBusy || failure.Kind == AccessFailureKind.VersionNotSupported;
                _isOver.Token.WaitHandle.WaitOne(isSlow ? pauses.Last() : pauses[Math.Min(failures, pauses.Length - 1)]);
                failures++;
            }
        }

        /// <exception cref="RouteException"/>
        /// <exception cref="OperationCanceledException"/>
        private Connection Connect()
        {
            TcpClient client;
            try
            {
                client = RouteCaller.Call(_target.Host, _target.Port, _target.CallTimes, _isOver.Token);
            }
            catch (SocketException e)
            {
                throw new RouteException(RouteFailure.From(e), e);
            }

            using (_isOver.Token.Register(client.Close))
            {
                BridgeStream stream;
                try
                {
                    stream = BridgeStream.Call(client, _target.Host, _target.Key, _target.Name, _target.Version, _target.Times);
                }
                catch (InvalidOperationException e)
                {
                    // It has ended before the protection could begin.
                    client.Close();
                    throw new RouteException(RouteFailureKind.NoAnswer, e);
                }

                var connection = new Connection(stream, _target);
                lock (_lock)
                    _connection = connection;
                // Whoever has ended it meanwhile did not find it.
                if (_isOver.IsCancellationRequested)
                    stream.Dispose();
                return connection;
            }
        }

        private static AccessFailure Describe(RouteFailure failure)
        {
            switch (failure.Kind)
            {
                case RouteFailureKind.WrongKey:
                    return new AccessFailure(AccessFailureKind.WrongKey);
                case RouteFailureKind.InUse:
                    return new AccessFailure(AccessFailureKind.BridgeBusy);
                case RouteFailureKind.WrongVersion:
                    return new AccessFailure(AccessFailureKind.VersionNotSupported);
                case RouteFailureKind.NotARouter:
                    return new AccessFailure(AccessFailureKind.NotProtected);
                case RouteFailureKind.NotAllowed:
                    return new AccessFailure(AccessFailureKind.Other, failure.SystemCode);
                default:
                    return new AccessFailure(AccessFailureKind.BridgeNotReachable, failure.SystemCode);
            }
        }

        /// <summary>One request of an agent.</summary>
        private sealed class Call
        {
            private readonly MemoryStream _body = new MemoryStream();

            public uint Number { get; set; }
            public string Method { get; set; }
            public IReadOnlyList<KeyValuePair<string, string>> Fields { get; set; }

            /// <summary>Not disposed: the end of the connection can be noticed later.</summary>
            public CancellationTokenSource Gone { get; } = new CancellationTokenSource();

            /// <summary>The whole request has come.</summary>
            public bool IsComplete { get; set; }

            public byte[] Body => _body.ToArray();

            /// <exception cref="FormatException">It is longer than agreed.</exception>
            public void Add(byte[] part)
            {
                if (IsComplete || _body.Length + part.Length > HttpReader.MaxBody)
                    throw new FormatException("The body is too long.");
                _body.Write(part, 0, part.Length);
            }

            public string Find(string name) => Fields.Where(f => f.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(f => f.Value).FirstOrDefault();
        }

        /// <summary>From the acceptance by the bridge to the end.</summary>
        private sealed class Connection : BridgeConnection
        {
            private readonly BridgeTarget _target;

            /// <summary>Those that are not answered yet.</summary>
            private readonly Dictionary<uint, Call> _calls = new Dictionary<uint, Call>();

            private int _threads;

            public Connection(BridgeStream stream, BridgeTarget target) : base(stream, target.Times, target.Clock) => _target = target;

            protected override bool ReceiveOfCall(BridgeMessage message)
            {
                if (message.Kind != BridgeMessage.Call && message.Kind != BridgeMessage.Body && message.Kind != BridgeMessage.End && message.Kind != BridgeMessage.Cancel)
                    return false;
                Call call;
                lock (Lock)
                {
                    // What still arrives after the own farewell is ignored.
                    if (IsOver)
                        return true;
                    if (message.Kind == BridgeMessage.Call)
                    {
                        var (method, fields) = message.ReadCall();
                        if (message.Number == 0 || _calls.ContainsKey(message.Number) || _calls.Count >= MaxCalls)
                            throw new FormatException("Not a call.");
                        _calls.Add(message.Number, new Call { Number = message.Number, Method = method, Fields = fields });
                        return true;
                    }

                    // Of a call that was answered, something may still have been under way.
                    if (!_calls.TryGetValue(message.Number, out call))
                        return true;
                    if (message.Kind == BridgeMessage.Cancel)
                        _calls.Remove(call.Number);
                }

                if (message.Kind == BridgeMessage.Cancel)
                    // Whatever follows from it must not hold up the reading.
                    Task.Run(() => call.Gone.Cancel());
                else if (message.Kind == BridgeMessage.Body)
                    call.Add(message.Data);
                else
                    Begin(call);
                return true;
            }

            protected override void EndCalls()
            {
                List<Call> calls;
                lock (Lock)
                {
                    calls = _calls.Values.ToList();
                    _calls.Clear();
                }

                _target.OnEnded();
                calls.ForEach(c => c.Gone.Cancel());
            }

            private void Begin(Call call)
            {
                if (call.IsComplete)
                    throw new FormatException("The request has ended already.");
                call.IsComplete = true;
                lock (Lock)
                {
                    if (_threads >= MaxThreads)
                    {
                        if (_calls.Remove(call.Number))
                        {
                            Post(BridgeMessage.BeginAnswer(call.Number, 503, new KeyValuePair<string, string>[0]));
                            Post(BridgeMessage.Simple(BridgeMessage.End, call.Number));
                        }

                        return;
                    }

                    _threads++;
                }

                new Thread(() => Serve(call)) { IsBackground = true, Name = "Request through the bridge" }.Start();
            }

            private void Serve(Call call)
            {
                try
                {
                    _target.Serve(call.Method, call.Find, call.Body, new Answer(this, call), call.Gone.Token);
                }
                catch (IOException)
                {
                    // The agent or the bridge has gone.
                }

                lock (Lock)
                {
                    _threads--;
                    // An answer that was not finished.
                    if (Forget(call))
                        Post(BridgeMessage.Simple(BridgeMessage.Cancel, call.Number));
                }
            }

            private bool IsOpen(Call call)
            {
                lock (Lock)
                    return _calls.TryGetValue(call.Number, out var present) && present == call;
            }

            private bool Forget(Call call)
            {
                lock (Lock)
                    return IsOpen(call) && _calls.Remove(call.Number);
            }

            /// <summary>An answer to where the request came from.</summary>
            private sealed class Answer : IMcpAnswer
            {
                private readonly Connection _connection;
                private readonly Call _call;

                public Answer(Connection connection, Call call) => (_connection, _call) = (connection, call);

                public void Write(int status, IReadOnlyList<KeyValuePair<string, string>> fields, byte[] body)
                {
                    Write(BridgeMessage.BeginAnswer(_call.Number, status, fields));
                    if (HttpWriter.HasBody(status))
                        WritePart(body);
                    End();
                }

                public void Begin(IReadOnlyList<KeyValuePair<string, string>> fields) => Write(BridgeMessage.BeginAnswer(_call.Number, 200, fields));

                public void WritePart(byte[] part)
                {
                    foreach (var message in BridgeMessage.Send(_call.Number, part).Where(m => m.Kind == BridgeMessage.Body))
                        Write(message);
                }

                public void End()
                {
                    // Before the bridge knows it: then it can begin another one at once.
                    if (!_connection.Forget(_call))
                        throw CreateGone();
                    Send(BridgeMessage.Simple(BridgeMessage.End, _call.Number));
                }

                private static IOException CreateGone(Exception cause = null) => new IOException("The agent does not wait any more.", cause);

                private void Write(BridgeMessage message)
                {
                    if (!_connection.IsOpen(_call))
                        throw CreateGone();
                    Send(message);
                }

                private void Send(BridgeMessage message)
                {
                    try
                    {
                        _connection.Write(message);
                    }
                    catch (Exception e) when (IsEnd(e))
                    {
                        // The reading thread notices it.
                        _connection.Break();
                        throw CreateGone(e);
                    }
                }
            }
        }
    }
}

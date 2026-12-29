using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Routing
{
    /// <summary>
    /// An open connection of the main program to a router. It shows signs of life, notices the end of the connection, and gives every
    /// request the time until which the router may still send it (research R-6, R-7). Requests are sent one at a time and never again.
    /// </summary>
    internal sealed class RouteConnection : IDisposable
    {
        private readonly ProtectedStream _stream;
        private readonly IClock _clock;
        private readonly RouteTimes _times;

        /// <summary>Held during a whole request.</summary>
        private readonly object _requesting = new object();

        /// <summary>For everything below.</summary>
        private readonly object _lock = new object();

        private readonly Timer _alive;
        private readonly Timer _loss;
        private int _isShowingLife;
        private ushort _transaction;

        /// <summary>The transaction that is waited for, and its answer.</summary>
        private int? _awaited;

        private RouterMessage _answer;

        /// <summary>The clock of the router in its last answer, and when that arrived.</summary>
        private uint _routerClock;

        private TimeSpan _routerClockAt;
        private bool _isDisposed;

        private RouteConnection(ProtectedStream stream, IClock clock, RouteTimes times)
        {
            _stream = stream;
            _clock = clock;
            _times = times;
            _alive = new Timer(state => ShowLife(), null, times.Alive, times.Alive);
            _loss = new Timer(state => End(PortFailureKind.ConnectionLost), null, times.Loss, Timeout.InfiniteTimeSpan);
            new Thread(Read) { IsBackground = true, Name = "Route" }.Start();
        }

        /// <summary>With the name that the router has told.</summary>
        public Route Route { get; private set; }

        public RouteIdentity Identity { get; private set; }

        /// <summary>The ports that the router offers.</summary>
        public IReadOnlyList<AdapterInfo> Adapters { get; private set; }

        private IReadOnlyList<RemoteLine> Lines { get; set; }

        /// <summary>Why the connection has ended; null while it is open, and after <see cref="Dispose"/>.</summary>
        public PortFailure Failure { get; private set; }

        /// <summary>The connection has ended without <see cref="Dispose"/>. On any thread, once.</summary>
        public event Action<RouteConnection> Lost;

        /// <summary>Calls a router. Blocks until the lines are known.</summary>
        /// <param name="route">With the direction <see cref="RouteDirection.Calls"/>.</param>
        /// <param name="key">Null if none was entered; then no router can be used.</param>
        /// <exception cref="RouteException">There is no connection.</exception>
        public static RouteConnection Open(Route route, RouterKey key, IClock clock, RouteTimes times, CancellationToken token)
        {
            TcpClient client = null;
            try
            {
                client = Call(route, times, token);
                using (token.Register(client.Close))
                    return Protect(client.GetStream(), route, key, clock, times);
            }
            catch (Exception e) when (e is RouteException || e is ObjectDisposedException || e is InvalidOperationException || e is IOException || e is OperationCanceledException)
            {
                client?.Close();
                if (token.IsCancellationRequested)
                    throw new RouteException(RouteFailureKind.Cancelled, e);
                throw e as RouteException ?? new RouteException(RouteFailureKind.NotReachable, e);
            }
        }

        /// <summary>Opens a line of <see cref="Adapters"/>.</summary>
        /// <exception cref="PortException">The router cannot open the port, or the connection has ended.</exception>
        public ILine OpenLine(AdapterInfo adapter, ModbusRtuConnection settings)
        {
            var line = Lines.FirstOrDefault(l => l.Port == adapter.Port) ?? throw new PortException(new PortFailure(PortFailureKind.NotFound, 0));
            return new RouterLine(this, line.Number, settings);
        }

        /// <exception cref="PortException">The router cannot open the port, or the connection has ended.</exception>
        internal void OpenLine(int number, ModbusRtuConnection settings)
        {
            var answer = Request(t => RouterMessage.OpenLine(t, number, settings), _times.Port, CancellationToken.None, out var failure);
            if (answer != null)
                failure = answer.IsRefusal ? new PortFailure(PortFailureKind.Other, answer.ReadRefusal(true)) : Read(answer.ReadOpened);
            if (failure != null)
                throw new PortException(failure);
        }

        /// <summary>Does nothing if the connection has ended; then the router has released the line.</summary>
        internal void ReleaseLine() => Request(RouterMessage.Release, _times.Port, CancellationToken.None, out _);

        /// <summary>Sends the frame at most once, and not at all when it would be too late.</summary>
        /// <param name="waiting">How long the router may have to wait for late answers to earlier requests.</param>
        /// <param name="byteMs">How long one byte takes on the line.</param>
        internal LineResult PassOn(int number, LineRequest request, TimeSpan waiting, double byteMs, CancellationToken token)
        {
            if (token.IsCancellationRequested)
                return new LineResult(LineStatus.Withdrawn);
            var validity = _times.Validity + waiting;
            // By then the router has either sent the frame and collected the answer, or it will never send it.
            var limit = validity + Milliseconds.ToTime((2 * request.Frame.Length + request.AnswerLength) * byteMs) + request.Timeout + _times.Network;
            var sentAt = _clock.Elapsed;
            var answer = Request(t => RouterMessage.PassOn(t, number, request, GetRouterClock() + (uint)validity.TotalMilliseconds), limit, token, out var failure);
            if (answer?.IsRefusal == true)
                failure = new PortFailure(PortFailureKind.Other, answer.ReadRefusal(true));
            if (failure != null)
            {
                // What is still under way in the network must not reach the line after the result was told (FR-012).
                if (failure.Kind == PortFailureKind.ConnectionLost)
                    WaitUntil(sentAt + validity + Milliseconds.ToTime(request.Frame.Length * byteMs));
                return new LineResult(LineStatus.PortFailed, sentAt: sentAt, failure: failure);
            }

            LineResult result = null;
            failure = Read(() =>
            {
                result = answer.ReadPassed();
                return null;
            });
            if (failure != null)
                return new LineResult(LineStatus.PortFailed, sentAt: sentAt, failure: failure);
            var now = _clock.Elapsed;
            var isSent = result.Status == LineStatus.Done || result.Status == LineStatus.PortFailed;
            return new LineResult(result.Status, result.Received, result.Received.Length == 0 ? (TimeSpan?)null : now, isSent ? sentAt : (TimeSpan?)null,
                result.Late, result.Late.Length == 0 ? (TimeSpan?)null : sentAt, result.Failure);
        }

        /// <summary>Ends the connection; the router releases its line.</summary>
        public void Dispose()
        {
            lock (_lock)
            {
                _isDisposed = true;
                Monitor.PulseAll(_lock);
            }

            Close();
        }

        /// <summary>Tries the addresses of the name one after the other.</summary>
        private static TcpClient Call(Route route, RouteTimes times, CancellationToken token)
        {
            var end = SystemClock.Instance.Elapsed + times.Connecting;
            var addresses = Wait(Dns.GetHostAddressesAsync(route.Host), end)
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork || a.AddressFamily == AddressFamily.InterNetworkV6).ToList();
            var failure = new RouteFailure(addresses.Count == 0 ? RouteFailureKind.NameUnknown : RouteFailureKind.NotReachable);
            for (var i = 0; i < addresses.Count; i++)
            {
                var now = SystemClock.Instance.Elapsed;
                var client = new TcpClient(addresses[i].AddressFamily) { NoDelay = true };
                try
                {
                    // One that does not answer leaves time for the others.
                    Wait(client.ConnectAsync(addresses[i], route.Port).ContinueWith(t =>
                    {
                        t.GetAwaiter().GetResult();
                        return true;
                    }, TaskScheduler), now + TimeSpan.FromTicks((end - now).Ticks / (addresses.Count - i)));
                    return client;
                }
                catch (RouteException e)
                {
                    client.Close();
                    failure = e.Failure;
                }
                catch
                {
                    client.Close();
                    throw;
                }
            }

            throw new RouteException(failure);

            T Wait<T>(System.Threading.Tasks.Task<T> task, TimeSpan until)
            {
                try
                {
                    var rest = until - SystemClock.Instance.Elapsed;
                    if (task.Wait(rest > TimeSpan.Zero ? (int)rest.TotalMilliseconds : 0, token))
                        return task.Result;
                    // Nobody looks at it any more.
                    task.ContinueWith(t => t.Exception, TaskScheduler);
                    throw new RouteException(RouteFailureKind.NotReachable);
                }
                catch (AggregateException e) when (e.GetBaseException() is SocketException error)
                {
                    throw new RouteException(RouteFailure.From(error), error);
                }
            }
        }

        private static System.Threading.Tasks.TaskScheduler TaskScheduler => System.Threading.Tasks.TaskScheduler.Default;

        private static RouteConnection Protect(Stream stream, Route route, RouterKey key, IClock clock, RouteTimes times)
        {
            Recognise(stream, times);
            if (key == null)
                throw new RouteException(RouteFailureKind.WrongKey);
            var connection = new RouteConnection(ProtectedStream.Open(stream, key, times), clock, times);
            try
            {
                connection.Introduce(route);
                return connection;
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }

        /// <summary>Asks who is there. Until foreign converters are supported, everything but a router is refused.</summary>
        private static void Recognise(Stream stream, RouteTimes times)
        {
            using (new Timer(state => stream.Dispose(), null, times.Recognition, Timeout.InfiniteTimeSpan))
            {
                try
                {
                    var question = RouterMessage.Identify();
                    var bytes = question.ToBytes();
                    stream.Write(bytes, 0, bytes.Length);
                    var answer = RouterMessage.Read(stream, RouterMessage.MaxPlain);
                    if (answer?.Transaction == question.Transaction && answer.Function == question.Function)
                    {
                        var names = answer.ReadIdentity();
                        if (names.TryGetValue(0, out var maker) && maker == RouterMessage.Maker && names.TryGetValue(1, out var product) && product == RouterMessage.Product)
                            return;
                    }
                }
                catch (Exception e) when (e is IOException || e is ObjectDisposedException || e is FormatException)
                {
                    throw new RouteException(RouteFailureKind.NotARouter, e);
                }
            }

            throw new RouteException(RouteFailureKind.NotARouter);
        }

        /// <summary>Learns the name and the lines of the router.</summary>
        private void Introduce(Route route)
        {
            var answer = Request(RouterMessage.AskInformation, _times.Protection, CancellationToken.None, out _);
            if (answer == null)
                throw new RouteException(RouteFailureKind.NoAnswer);
            if (answer.IsRefusal)
                throw new RouteException(answer.ReadRefusal(true) == RouterMessage.InUse ? RouteFailureKind.InUse : RouteFailureKind.NotARouter);
            try
            {
                var (name, version, lines) = answer.ReadInformation();
                Identity = new RouteIdentity(RouteKind.Router, name, version: version);
                Route = new Route(route.Direction, route.Host, route.Port, RouteKind.Router, name);
                // Names that cannot be shown or that are there twice cannot be chosen.
                Lines = lines.Where(l => RouteIdentity.Clean(l.Port) == l.Port).GroupBy(l => l.Port).Select(g => g.First()).ToList();
                Adapters = Lines.Select(l => new AdapterInfo(l.Port, Clean(l.Serial), Clean(l.Vid), Clean(l.Pid), Clean(l.Name), Route)).ToList();
            }
            catch (FormatException e)
            {
                throw new RouteException(RouteFailureKind.NotARouter, e);
            }

            string Clean(string text) => RouteIdentity.Clean(text);
        }

        /// <summary>Sends a request and waits for its answer, which can be a refusal.</summary>
        /// <param name="limit">Afterwards the connection is given up: the router works, but does not tell the result.</param>
        /// <param name="token">Withdraws the request; the answer tells whether that was in time.</param>
        /// <param name="failure">Why there is no answer, or null.</param>
        private RouterMessage Request(Func<int, RouterMessage> create, TimeSpan limit, CancellationToken token, out PortFailure failure)
        {
            lock (_requesting)
            {
                ushort transaction;
                lock (_lock)
                {
                    if ((failure = GetEnd()) != null)
                        return null;
                    _awaited = transaction = GetTransaction();
                    _answer = null;
                }

                var end = _clock.Elapsed + limit;
                var isWithdrawn = false;
                Write(create(transaction));
                using (token.Register(Wake))
                {
                    while (true)
                    {
                        lock (_lock)
                        {
                            while (_answer == null && GetEnd() == null && _clock.Elapsed < end && (isWithdrawn || !token.IsCancellationRequested))
                                Monitor.Wait(_lock, end - _clock.Elapsed + TimeSpan.FromMilliseconds(1));
                            var answer = _answer;
                            failure = answer == null ? GetEnd() : null;
                            if (answer != null || failure != null)
                            {
                                _awaited = null;
                                return answer;
                            }
                        }

                        if (_clock.Elapsed >= end)
                        {
                            End(PortFailureKind.ConnectionLost);
                            continue;
                        }

                        isWithdrawn = true;
                        ushort number;
                        lock (_lock)
                            number = GetTransaction();
                        Write(RouterMessage.Withdraw(number, transaction));
                    }
                }
            }

            void Wake()
            {
                lock (_lock)
                    Monitor.PulseAll(_lock);
            }
        }

        /// <summary>Unless the user has ended the connection.</summary>
        private void WaitUntil(TimeSpan time)
        {
            lock (_lock)
                while (!_isDisposed && _clock.Elapsed < time)
                    Monitor.Wait(_lock, time - _clock.Elapsed + TimeSpan.FromMilliseconds(1));
        }

        /// <summary>Within the lock.</summary>
        private PortFailure GetEnd() => Failure ?? (_isDisposed ? new PortFailure(PortFailureKind.ConnectionLost, 0) : null);

        /// <summary>Within the lock. 0 belongs to the router.</summary>
        private ushort GetTransaction() => _transaction = (ushort)(_transaction % ushort.MaxValue + 1);

        /// <summary>By the last answer; never ahead of the real one, because that answer was under way for a while.</summary>
        private uint GetRouterClock()
        {
            lock (_lock)
                return _routerClock + (uint)(long)(_clock.Elapsed - _routerClockAt).TotalMilliseconds;
        }

        private void ShowLife()
        {
            // While the network takes nothing, one is enough.
            if (Interlocked.Exchange(ref _isShowingLife, 1) == 1)
                return;
            ushort transaction;
            lock (_lock)
                transaction = GetTransaction();
            Write(RouterMessage.Alive(transaction));
            Volatile.Write(ref _isShowingLife, 0);
        }

        private void Write(RouterMessage message)
        {
            try
            {
                _stream.Write(message);
            }
            catch (Exception e) when (IsEnd(e))
            {
                End(PortFailureKind.ConnectionLost);
            }
        }

        private void Read()
        {
            var end = PortFailureKind.ConnectionLost;
            try
            {
                for (var message = _stream.Read(); message != null; message = _stream.Read())
                {
                    if (message.IsStopping)
                    {
                        end = PortFailureKind.RouterStopped;
                        break;
                    }

                    var clock = message.ReadClock();
                    lock (_lock)
                    {
                        if (GetEnd() != null)
                            break;
                        _loss.Change(_times.Loss, Timeout.InfiniteTimeSpan);
                        (_routerClock, _routerClockAt) = (clock, _clock.Elapsed);
                        if (message.Transaction == _awaited)
                        {
                            _answer = message;
                            Monitor.PulseAll(_lock);
                        }
                    }
                }
            }
            catch (Exception e) when (IsEnd(e))
            {
            }

            End(end);
        }

        /// <summary>An answer that is no answer ends the connection.</summary>
        private PortFailure Read(Func<PortFailure> read)
        {
            try
            {
                return read();
            }
            catch (FormatException)
            {
                End(PortFailureKind.ConnectionLost);
                return new PortFailure(PortFailureKind.ConnectionLost, 0);
            }
        }

        private static bool IsEnd(Exception e) => e is IOException || e is ObjectDisposedException || e is FormatException || e is InvalidOperationException;

        private void End(PortFailureKind kind)
        {
            lock (_lock)
            {
                if (GetEnd() != null)
                    return;
                Failure = new PortFailure(kind, 0);
                Monitor.PulseAll(_lock);
            }

            Close();
            Lost?.Invoke(this);
        }

        private void Close()
        {
            _alive.Dispose();
            _loss.Dispose();
            _stream.Dispose();
        }
    }
}

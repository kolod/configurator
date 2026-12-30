using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Routing
{
    /// <summary>What a router needs from the computer; tests give something else (research R-18).</summary>
    internal sealed class RouterAccess
    {
        /// <summary>Throws a <see cref="PortException"/> if the port cannot be used.</summary>
        public Func<AdapterInfo, ModbusRtuConnection, ILine> OpenLine { get; set; } = SerialLine.Open;

        public Func<IReadOnlyList<AdapterInfo>> GetAdapters { get; set; } = SerialAdapters.GetPresent;

        /// <summary>Of the lines, and what the main program is told in each answer. It must not stand still while the computer sleeps.</summary>
        public IClock Clock { get; set; } = SystemClock.Instance;

        public RouteTimes Times { get; set; } = RouteTimes.Default;

        /// <summary>Only callers on this computer.</summary>
        public bool IsLocal { get; set; }
    }

    /// <summary>
    /// The router: waits for one main program that knows the key, or calls it again and again, and passes its requests on to the serial ports that were chosen. It
    /// knows nothing about devices and has no member that gives the contents of a request or answer.
    /// </summary>
    public sealed class RouterHost : IDisposable
    {
        /// <summary>Connections that have not proved the key yet, at the same time.</summary>
        internal const int MaxCallers = 4;

        private readonly RouterSettings _settings;
        private readonly RouterAccess _access;
        private readonly object _lock = new object();

        /// <summary>The connections that have not proved the key, with those that are being refused.</summary>
        private readonly HashSet<TcpClient> _callers = new HashSet<TcpClient>();

        private RouteWaiter _waiter;

        /// <summary>Instead of the waiter, if the router calls.</summary>
        private Thread _calling;

        private CancellationTokenSource _callingEnd;
        private AdapterMemory _adapters;
        private RouterCertificate _certificate;
        private ScramSecret _secret;
        private RouterClient _client;
        private bool _isRunning;
        private RouterStatus _status = new RouterStatus(RouterState.Stopped);

        /// <exception cref="ArgumentException">A port or the key is missing.</exception>
        public RouterHost(RouterSettings settings) : this(settings, new RouterAccess())
        {
        }

        internal RouterHost(RouterSettings settings, RouterAccess access)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _access = access;
            // A number has to fit into one byte.
            if (settings.Ports.Count == 0 || settings.Ports.Count > byte.MaxValue)
                throw new ArgumentException("A serial port is needed.", nameof(settings));
            if (settings.Direction == RouteDirection.Calls && !Route.IsHost(settings.Host))
                throw new ArgumentException("The address of the main program is needed.", nameof(settings));
            if (settings.Key == null)
                throw new ArgumentException("A key is needed.", nameof(settings));
        }

        /// <summary>On any thread, after every change of <see cref="Status"/>.</summary>
        public event EventHandler Changed;

        public RouterStatus Status
        {
            get
            {
                lock (_lock)
                    return _status;
            }
        }

        /// <summary>The addresses under which a main program can call this computer, the most likely one first.</summary>
        public static IReadOnlyList<string> GetReachableAddresses() => ReachableAddresses.Get();

        /// <summary>The network port that is open, or 0.</summary>
        internal int Port => _waiter?.Port ?? 0;

        /// <summary>Begins to wait or to call. Serial ports are opened only when the main program uses them.</summary>
        /// <returns>Null, or why it cannot wait. A call without success is no reason to end; <see cref="Status"/> tells it.</returns>
        public RouteFailure Start()
        {
            lock (_lock)
            {
                if (_isRunning)
                    throw new InvalidOperationException("The router is running.");
                _isRunning = true;
            }

            RouteFailure failure = null;
            try
            {
                _certificate = new RouterCertificate();
                _secret = new ScramSecret(_settings.Key);
                _adapters = new AdapterMemory();
                var present = _access.GetAdapters();
                foreach (var port in _settings.Ports)
                    _adapters.Find(port, present);
                if (!IsCalling)
                    _waiter = new RouteWaiter(_settings.NetworkPort, _access.IsLocal, Accept);
            }
            catch (SocketException e)
            {
                failure = RouteFailure.From(e);
            }
            catch (CryptographicException e)
            {
                failure = new RouteFailure(RouteFailureKind.Other, e.HResult);
            }

            if (failure != null)
            {
                _certificate?.Dispose();
                _certificate = null;
                lock (_lock)
                    _isRunning = false;
                Report(s => new RouterStatus(RouterState.Stopped).With(failure));
                return failure;
            }

            Report(s => s.State == RouterState.Stopped ? new RouterStatus(Idle) : s);
            if (IsCalling)
            {
                _callingEnd = new CancellationTokenSource();
                _calling = new Thread(() => CallAgain(_callingEnd.Token)) { IsBackground = true, Name = "Router calling" };
                _calling.Start();
            }

            return null;
        }

        /// <summary>Finishes the present request, tells the main program, and releases all ports before it returns. Not from <see cref="Changed"/>.</summary>
        public void Stop()
        {
            lock (_lock)
            {
                if (!_isRunning)
                    return;
                _isRunning = false;
                foreach (var caller in _callers)
                    caller.Close();
                _client?.Stop();
            }

            _waiter?.Dispose();
            _callingEnd?.Cancel();
            _calling?.Join();
            _callingEnd?.Dispose();
            (_calling, _callingEnd) = (null, null);
            lock (_lock)
                while (_callers.Count > 0 || _client != null)
                    Monitor.Wait(_lock);
            _waiter = null;
            _certificate?.Dispose();
            _certificate = null;
            Report(s => new RouterStatus(RouterState.Stopped));
        }

        public void Dispose() => Stop();

        private bool IsCalling => _settings.Direction == RouteDirection.Calls;

        /// <summary>Without a main program.</summary>
        private RouterState Idle => IsCalling ? RouterState.Calling : RouterState.Waiting;

        /// <summary>Calls until the end, also after a connection that was lost. Only one at a time.</summary>
        private void CallAgain(CancellationToken token)
        {
            var pauses = _access.Times.CallAgain;
            for (var i = 0; !token.IsCancellationRequested; i = Math.Min(i + 1, pauses.Length - 1))
            {
                RouteFailure failure = null;
                try
                {
                    var client = RouteCaller.Call(_settings.Host, _settings.NetworkPort, _access.Times, token);
                    lock (_lock)
                    {
                        if (!_isRunning)
                        {
                            client.Close();
                            return;
                        }

                        _callers.Add(client);
                    }

                    if (Serve(client, out failure))
                        i = 0;
                }
                catch (RouteException e)
                {
                    failure = e.Failure;
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                if (failure?.Kind == RouteFailureKind.WrongKey || failure?.Kind == RouteFailureKind.WrongVersion)
                    i = pauses.Length - 1;
                // The same reason again is nothing new.
                if (failure != null)
                    Report(s => !_isRunning || s.Failure?.Kind == failure.Kind && s.Failure.SystemCode == failure.SystemCode ? s : s.With(failure));
                token.WaitHandle.WaitOne(pauses[i]);
            }
        }

        private void Accept(TcpClient caller)
        {
            lock (_lock)
            {
                if (!_isRunning || _callers.Count >= MaxCallers)
                {
                    caller.Close();
                    return;
                }

                _callers.Add(caller);
            }

            new Thread(() => ServeCaller(caller)) { IsBackground = true, Name = "Router connection" }.Start();
        }

        private void ServeCaller(TcpClient caller)
        {
            Serve(caller, out var failure);
            // Somebody without the key can be a mistake in typing; whoever says something else is not of interest.
            if (failure?.Kind == RouteFailureKind.WrongKey)
                Report(s => s.State == RouterState.Waiting ? s.With(failure) : s);
        }

        /// <summary>Works for the main program at the other end until the connection has ended, whoever has made it.</summary>
        /// <param name="failure">Why it was not let in, or null.</param>
        /// <returns>Whether it was let in.</returns>
        private bool Serve(TcpClient caller, out RouteFailure failure)
        {
            failure = null;
            RouterClient client = null;
            try
            {
                caller.NoDelay = true;
                var stream = caller.GetStream();
                var address = ((IPEndPoint)caller.Client.RemoteEndPoint).Address.ToString();
                var protection = ProtectedStream.Accept(stream, _certificate, _secret, _access.Times);
                lock (_lock)
                {
                    if (_isRunning && _client == null)
                    {
                        _client = client = new RouterClient(protection, _settings, _access, _adapters, Report);
                        _callers.Remove(caller);
                    }
                }

                if (client == null)
                {
                    RouterClient.Refuse(protection, _access);
                    return false;
                }

                Report(s => new RouterStatus(RouterState.Connected, address));
                client.Run();
                return true;
            }
            catch (RouteException e)
            {
                failure = e.Failure;
                return false;
            }
            catch (Exception e) when (e is SocketException || e is ObjectDisposedException || e is InvalidOperationException)
            {
                // The other side has gone before anything could be said.
                return false;
            }
            finally
            {
                caller.Close();
                // Before the next main program can come in.
                if (client != null)
                    Report(s => _isRunning ? new RouterStatus(Idle) : s);
                lock (_lock)
                {
                    _callers.Remove(caller);
                    if (client != null)
                        _client = null;
                    Monitor.PulseAll(_lock);
                }
            }
        }

        private void Report(Func<RouterStatus, RouterStatus> change)
        {
            lock (_lock)
            {
                var status = change(_status);
                if (status == _status)
                    return;
                _status = status;
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}

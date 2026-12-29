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
    /// The router: waits for one main program that knows the key, and passes its requests on to the serial ports that were chosen. It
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

        /// <summary>The network port that is open, or 0.</summary>
        internal int Port => _waiter?.Port ?? 0;

        /// <summary>Begins to wait. Serial ports are opened only when the main program uses them.</summary>
        /// <returns>Null, or why it cannot wait.</returns>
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

            Report(s => s.State == RouterState.Stopped ? new RouterStatus(RouterState.Waiting) : s);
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
            lock (_lock)
                while (_callers.Count > 0 || _client != null)
                    Monitor.Wait(_lock);
            _waiter = null;
            _certificate?.Dispose();
            _certificate = null;
            Report(s => new RouterStatus(RouterState.Stopped));
        }

        public void Dispose() => Stop();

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

            new Thread(() => Serve(caller)) { IsBackground = true, Name = "Router connection" }.Start();
        }

        private void Serve(TcpClient caller)
        {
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
                        _client = client = new RouterClient(protection, _settings, _access, Report);
                        _callers.Remove(caller);
                    }
                }

                if (client == null)
                {
                    RouterClient.Refuse(protection, _access);
                    return;
                }

                Report(s => new RouterStatus(RouterState.Connected, address));
                client.Run();
            }
            catch (RouteException e)
            {
                // Somebody without the key can be a mistake in typing; whoever says something else is not of interest.
                if (e.Failure.Kind == RouteFailureKind.WrongKey)
                    Report(s => s.State == RouterState.Waiting ? s.With(e.Failure) : s);
            }
            catch (Exception e) when (e is SocketException || e is ObjectDisposedException || e is InvalidOperationException)
            {
                // The caller has gone before anything could be said.
            }
            finally
            {
                caller.Close();
                // Before the next main program can come in.
                if (client != null)
                    Report(s => _isRunning ? new RouterStatus(RouterState.Waiting) : s);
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

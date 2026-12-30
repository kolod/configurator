using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace Configurator.Core.Routing
{
    /// <summary>Somebody who called while the main program waited, and was not let in.</summary>
    public sealed class RouteRefusal
    {
        internal RouteRefusal(string address, RouteFailure failure) => (Address, Failure) = (address, failure);

        public string Address { get; }
        public RouteFailure Failure { get; }
    }

    /// <summary>
    /// Waits for the call of a router or converter. The network port is open only until one has proved the key or was accepted by the user; whoever cannot is refused, and the
    /// waiting goes on (FR-003, FR-018).
    /// </summary>
    internal sealed class RouteReceiver
    {
        /// <summary>That have not proved the key yet, at the same time.</summary>
        internal const int MaxCallers = 4;

        private readonly Func<TcpClient, string, IRouteConnection> _protect;
        private readonly Action<RouteRefusal> _onRefused;
        private readonly object _lock = new object();
        private readonly HashSet<TcpClient> _callers = new HashSet<TcpClient>();
        private IRouteConnection _connection;
        private bool _isOver;

        private RouteReceiver(Func<TcpClient, string, IRouteConnection> protect, Action<RouteRefusal> onRefused) => (_protect, _onRefused) = (protect, onRefused);

        /// <param name="protect">Gives the connection with a caller at this address, or throws.</param>
        /// <exception cref="RouteException">The port cannot be used, or the waiting was cancelled.</exception>
        public static IRouteConnection Wait(int port, bool isLocal, Func<TcpClient, string, IRouteConnection> protect, Action<RouteRefusal> onRefused, CancellationToken token) =>
            new RouteReceiver(protect, onRefused).Wait(port, isLocal, token);

        private IRouteConnection Wait(int port, bool isLocal, CancellationToken token)
        {
            try
            {
                using (new RouteWaiter(port, isLocal, Accept))
                using (token.Register(Wake))
                    lock (_lock)
                    {
                        while (_connection == null && !token.IsCancellationRequested)
                            Monitor.Wait(_lock);
                        _isOver = true;
                    }
            }
            catch (SocketException e)
            {
                throw new RouteException(RouteFailure.From(e), e);
            }

            // Nobody else gets in any more: neither a second router nor somebody who is still trying.
            lock (_lock)
                foreach (var caller in _callers)
                    caller.Close();
            return _connection ?? throw new RouteException(RouteFailureKind.Cancelled);

            void Wake()
            {
                lock (_lock)
                    Monitor.PulseAll(_lock);
            }
        }

        private void Accept(TcpClient caller)
        {
            lock (_lock)
            {
                if (_isOver || _connection != null || _callers.Count >= MaxCallers)
                {
                    caller.Close();
                    return;
                }

                _callers.Add(caller);
            }

            new Thread(() => Examine(caller)) { IsBackground = true, Name = "Route caller" }.Start();
        }

        private void Examine(TcpClient caller)
        {
            IRouteConnection connection = null;
            string address = null;
            RouteFailure failure = null;
            try
            {
                caller.NoDelay = true;
                address = ((IPEndPoint)caller.Client.RemoteEndPoint).Address.ToString();
                connection = _protect(caller, address);
            }
            catch (RouteException e)
            {
                failure = e.Failure;
            }
            catch (Exception e) when (e is SocketException || e is ObjectDisposedException || e is InvalidOperationException || e is IOException)
            {
                // Gone before anything could be said.
            }

            bool isRefused;
            lock (_lock)
            {
                _callers.Remove(caller);
                if (connection != null && !_isOver && _connection == null)
                {
                    _connection = connection;
                    Monitor.PulseAll(_lock);
                    return;
                }

                isRefused = failure != null && !_isOver && _connection == null;
            }

            connection?.Dispose();
            caller.Close();
            if (isRefused)
                _onRefused?.Invoke(new RouteRefusal(address, failure));
        }
    }
}

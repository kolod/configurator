using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;

namespace Configurator.Core.Routing
{
    /// <summary>An open network port, for IPv4 and IPv6, which nobody else can use at the same time (research R-14).</summary>
    internal sealed class RouteWaiter : IDisposable
    {
        private readonly List<TcpListener> _listeners = new List<TcpListener>();
        private readonly Action<TcpClient> _onCaller;
        private volatile bool _isDisposed;

        /// <param name="port">0 lets Windows choose, for tests.</param>
        /// <param name="isLocal">Only for callers on this computer; then no firewall has to be asked.</param>
        /// <param name="onCaller">Called on any thread for each connection, which belongs to the receiver; must not block.</param>
        /// <exception cref="SocketException">The port cannot be used.</exception>
        public RouteWaiter(int port, bool isLocal, Action<TcpClient> onCaller)
        {
            _onCaller = onCaller;
            try
            {
                if (Socket.OSSupportsIPv4)
                    Open(isLocal ? IPAddress.Loopback : IPAddress.Any, port);
                if (Socket.OSSupportsIPv6)
                    Open(isLocal ? IPAddress.IPv6Loopback : IPAddress.IPv6Any, Port);
            }
            catch
            {
                Dispose();
                throw;
            }

            _listeners.ForEach(Wait);

            void Open(IPAddress address, int number)
            {
                var listener = new TcpListener(address, _listeners.Count == 0 ? port : number) { ExclusiveAddressUse = true };
                listener.Start();
                _listeners.Add(listener);
            }
        }

        public int Port => _listeners.Count == 0 ? 0 : ((IPEndPoint)_listeners[0].LocalEndpoint).Port;

        public void Dispose()
        {
            _isDisposed = true;
            _listeners.ForEach(l => l.Stop());
        }

        private void Wait(TcpListener listener)
        {
            try
            {
                listener.BeginAcceptTcpClient(Accept, listener);
            }
            catch (Exception e) when (_isDisposed && (e is ObjectDisposedException || e is InvalidOperationException || e is SocketException))
            {
            }
        }

        private void Accept(IAsyncResult result)
        {
            var listener = (TcpListener)result.AsyncState;
            try
            {
                _onCaller(listener.EndAcceptTcpClient(result));
            }
            catch (Exception e) when (e is ObjectDisposedException || e is SocketException)
            {
                // The caller has gone again, or the waiting has ended.
            }

            if (!_isDisposed)
                Wait(listener);
        }
    }
}

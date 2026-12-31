using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Configurator.Core.Routing;

namespace Configurator.Core.Bridging
{
    /// <summary>
    /// The outer port: finds among all callers the one MCP server that knows the key (FR-001, FR-004, FR-018). It can be open to the whole
    /// internet, so nothing that a caller does ends the waiting.
    /// </summary>
    internal sealed class ServerReceiver : IDisposable
    {
        /// <summary>That have not proved the key yet, at the same time.</summary>
        internal const int MaxCallers = 32;

        internal const int MaxCallersOfOneAddress = 4;

        /// <summary>Of the key containers of this program.</summary>
        internal const string KeyPrefix = "ConfiguratorBridge-";

        private readonly BridgeAccess _access;
        private readonly BridgeSettings _settings;
        private readonly Action<ServerConnection, bool> _onChanged;
        private readonly Action<BridgeRefusal> _onRefused;
        private readonly RouterCertificate _certificate;
        private readonly CallerPlaces _callers;
        private readonly RouteWaiter _waiter;

        /// <summary>Only one caller at a time takes the place of the MCP server.</summary>
        private readonly object _admission = new object();

        private readonly object _lock = new object();
        private ScramSecret _secret;
        private int _threads;
        private ServerConnection _present;
        private bool _isOver;

        /// <param name="onChanged">On any thread. An MCP server was let in, or its connection has ended.</param>
        /// <param name="onRefused">On any thread.</param>
        /// <exception cref="SocketException">The port cannot be used.</exception>
        /// <exception cref="System.Security.Cryptography.CryptographicException">Windows cannot make the certificate.</exception>
        public ServerReceiver(BridgeSettings settings, BridgeAccess access, Action<ServerConnection, bool> onChanged, Action<BridgeRefusal> onRefused)
        {
            (_settings, _access, _onChanged, _onRefused) = (settings, access, onChanged, onRefused);
            _callers = new CallerPlaces(MaxCallers, MaxCallersOfOneAddress, access.Times.SafePlace, access.Clock);
            _secret = new ScramSecret(settings.Key);
            // Nobody without the key should learn from it more than necessary.
            _certificate = new RouterCertificate(KeyPrefix, "configurator");
            try
            {
                _waiter = new RouteWaiter(settings.OuterPort, access.IsLocal, Accept);
            }
            catch
            {
                _certificate.Dispose();
                throw;
            }
        }

        public int Port => _waiter.Port;

        /// <summary>The MCP server that is connected, or null.</summary>
        public ServerConnection Present
        {
            get
            {
                lock (_lock)
                    return _isOver ? null : _present;
            }
        }

        /// <summary>Ends the connection with the present key, and those that are still proving it (FR-016).</summary>
        public void ReplaceKey(RouterKey key)
        {
            var secret = new ScramSecret(key);
            ServerConnection present;
            lock (_lock)
                (_secret, present) = (secret, _present);
            _callers.CloseAll();
            if (present == null)
                return;
            present.Stop(BridgeMessage.KeyReplaced);
            // Until the state is right too.
            lock (_lock)
                while (_present == present)
                    Monitor.Wait(_lock);
        }

        /// <summary>Closes the port and all connections.</summary>
        public void Dispose()
        {
            ServerConnection present;
            lock (_lock)
            {
                if (_isOver)
                    return;
                _isOver = true;
                present = _present;
            }

            _waiter.Dispose();
            _callers.CloseAll();
            present?.Stop(BridgeMessage.Stopped);
            lock (_lock)
                while (_threads > 0)
                    Monitor.Wait(_lock);
            _certificate.Dispose();
        }

        private void Accept(TcpClient caller)
        {
            IPAddress address;
            try
            {
                caller.NoDelay = true;
                address = ((IPEndPoint)caller.Client.RemoteEndPoint).Address;
            }
            catch (Exception e) when (e is SocketException || e is ObjectDisposedException || e is NullReferenceException)
            {
                caller.Close();
                return;
            }

            lock (_lock)
            {
                if (_isOver)
                {
                    caller.Close();
                    return;
                }

                _threads++;
                _callers.Add(caller, address);
            }

            new Thread(() => Serve(caller, address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address)) { IsBackground = true, Name = "Bridge MCP server" }.Start();
        }

        private void Serve(TcpClient caller, IPAddress address)
        {
            ScramSecret secret;
            lock (_lock)
                secret = _secret;
            try
            {
                var stream = BridgeStream.Accept(caller, address.ToString(), _certificate, secret, _access.Times);
                _callers.Remove(caller);
                Work(stream, secret);
            }
            catch (RouteException e)
            {
                // Whoever had to make room was not refused.
                if (_callers.Remove(caller))
                    Refuse(address.ToString(), BridgeFailure.From(e.Failure));
            }
            catch (Exception e) when (e is IOException || e is SocketException || e is ObjectDisposedException || e is InvalidOperationException)
            {
                // Gone before anything could be said.
            }
            finally
            {
                _callers.Remove(caller);
                caller.Close();
                lock (_lock)
                {
                    _threads--;
                    Monitor.PulseAll(_lock);
                }
            }
        }

        /// <param name="secret">With which it has proved the key.</param>
        private void Work(BridgeStream stream, ScramSecret secret)
        {
            ServerConnection connection;
            lock (_admission)
            {
                var present = Present;
                // It often notices a broken connection before the bridge and calls again at once (research R-8).
                if (present != null && present.IsAlive(_access.Times.Replacing))
                {
                    stream.Write(BridgeMessage.RefuseSecond());
                    stream.Finish(_access.Times);
                    Refuse(stream.Address, new BridgeFailure(BridgeFailureKind.InUse));
                    return;
                }

                present?.Close();
                lock (_lock)
                {
                    while (_present != null && !_isOver)
                        Monitor.Wait(_lock);
                    if (_isOver || _secret != secret)
                    {
                        stream.Dispose();
                        return;
                    }
                }

                stream.Write(BridgeMessage.Accept(_settings.Name, _settings.Version));
                connection = new ServerConnection(stream, _access.Times, _access.Clock);
                lock (_lock)
                {
                    if (_isOver || _secret != secret)
                    {
                        stream.Dispose();
                        return;
                    }

                    _present = connection;
                }

                _onChanged(connection, true);
            }

            try
            {
                connection.Run();
            }
            finally
            {
                // Before the next one can come in.
                _onChanged(connection, false);
                lock (_lock)
                {
                    _present = null;
                    Monitor.PulseAll(_lock);
                }
            }
        }

        private void Refuse(string address, BridgeFailure failure)
        {
            lock (_lock)
                if (_isOver)
                    return;
            _onRefused(new BridgeRefusal(address, failure, _access.Clock.Now));
        }
    }
}

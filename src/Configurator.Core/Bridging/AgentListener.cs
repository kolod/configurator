using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Threading;
using Configurator.Core.Communication;
using Configurator.Core.Routing;

namespace Configurator.Core.Bridging
{
    /// <summary>An <see cref="AgentListener"/> of one program: where it is, who may use it, and what becomes of a request that was let in.</summary>
    internal sealed class AgentPort
    {
        /// <returns>False if the agent has gone.</returns>
        public delegate bool Handler(HttpRequest request, byte[] body, HttpReader reader, HttpWriter writer);

        public IPAddress Address { get; set; }

        /// <summary>0 lets Windows choose, for tests.</summary>
        public int Port { get; set; }

        public AgentToken Token { get; set; }
        public BridgeIdentity Identity { get; set; }
        public IClock Clock { get; set; } = SystemClock.Instance;
        public BridgeTimes Times { get; set; } = BridgeTimes.Default;

        /// <summary>Requests of several connections come at the same time.</summary>
        public Handler Serve { get; set; }

        /// <summary>The change of the number of connections with the token, and when one of them was used; null if its token does not count any more.</summary>
        public Action<int, TimeSpan?> OnUsed { get; set; } = (change, usedAt) => { };

        /// <summary>Somebody without the token was sent away: from where, and with which status; 0 if it was no HTTPS at all.</summary>
        public Action<IPAddress, int> OnRefused { get; set; } = (address, status) => { };
    }

    /// <summary>
    /// The agent port: HTTPS with the identity of the program (contracts/agent-port.md of feature 007). It has one thread for each connection,
    /// whose requests come one after the other.
    /// </summary>
    internal sealed class AgentListener : IDisposable
    {
        /// <summary>Connections without a request whose token was right.</summary>
        internal const int MaxStrangers = 16;

        /// <summary>Connections that have shown the token.</summary>
        internal const int MaxAgents = 48;

        private readonly AgentPort _settings;
        private readonly BridgeCertificate _certificate;
        private readonly CallerPlaces _strangers;
        private readonly HashSet<TcpClient> _agents = new HashSet<TcpClient>();
        private readonly object _lock = new object();
        private readonly RouteWaiter _waiter;
        private readonly IPEndPoint _port;
        private AgentToken _token;
        private int _threads;
        private bool _isOver;

        /// <exception cref="SocketException">The port cannot be used.</exception>
        /// <exception cref="CryptographicException">Windows does not take the key.</exception>
        public AgentListener(AgentPort settings)
        {
            (_settings, _token) = (settings, settings.Token);
            _strangers = new CallerPlaces(MaxStrangers, MaxStrangers, settings.Times.SafePlace, settings.Clock);
            _certificate = new BridgeCertificate(settings.Identity);
            try
            {
                _port = new IPEndPoint(settings.Address, settings.Port);
                lock (_lock)
                {
                    _waiter = new RouteWaiter(settings.Port, settings.Address, Accept);
                    _port.Port = _waiter.Port;
                }
            }
            catch
            {
                _certificate.Dispose();
                throw;
            }
        }

        public int Port => _port.Port;

        /// <summary>Ends all connections that have shown the present token (FR-016).</summary>
        public void ReplaceToken(AgentToken token)
        {
            lock (_lock)
            {
                _token = token;
                foreach (var agent in _agents)
                    agent.Close();
            }
        }

        /// <summary>Closes the port and all connections.</summary>
        public void Dispose()
        {
            lock (_lock)
            {
                if (_isOver)
                    return;
                _isOver = true;
            }

            _waiter.Dispose();
            _strangers.CloseAll();
            lock (_lock)
            {
                foreach (var agent in _agents)
                    agent.Close();
                while (_threads > 0)
                    Monitor.Wait(_lock);
            }

            _certificate.Dispose();
        }

        private void Accept(TcpClient caller)
        {
            lock (_lock)
            {
                if (_isOver)
                {
                    caller.Close();
                    return;
                }

                _threads++;
                // All come from this computer or a local network; one address is as good as another.
                _strangers.Add(caller, IPAddress.Any);
            }

            new Thread(() => Serve(caller)) { IsBackground = true, Name = "Bridge agent" }.Start();
        }

        private void Serve(TcpClient caller)
        {
            AgentToken token = null;
            var isProtected = false;
            var address = IPAddress.None;
            try
            {
                address = GetAddress(caller);
                caller.NoDelay = true;
                caller.SendTimeout = (int)_settings.Times.Taking.TotalMilliseconds;
                var network = caller.GetStream();
                var stream = Protection.Limit(network, _settings.Times.Protection, () =>
                {
                    var protection = new SslStream(network, false);
                    protection.AuthenticateAsServer(_certificate.Certificate, false, SslProtocols.Tls12, false);
                    Protection.Check(protection);
                    return protection;
                });
                isProtected = true;
                if (!Serve(caller, address, new HttpReader(stream), new HttpWriter(stream), ref token))
                    BridgeStream.LetArrive(caller, network, _settings.Times);
            }
            catch (Exception e) when (e is RouteException || e is IOException || e is SocketException || e is ObjectDisposedException || e is InvalidOperationException ||
                                      e is TimeoutException || e is AuthenticationException || e is Win32Exception)
            {
                // The agent has gone, or never was one.
                if (!isProtected)
                    _settings.OnRefused(address, 0);
            }
            finally
            {
                caller.Close();
                _strangers.Remove(caller);
                bool wasAgent;
                lock (_lock)
                    wasAgent = _agents.Remove(caller);
                if (wasAgent)
                    _settings.OnUsed(-1, IsValid(token) ? _settings.Clock.Elapsed : (TimeSpan?)null);
                lock (_lock)
                {
                    _threads--;
                    Monitor.PulseAll(_lock);
                }
            }
        }

        private bool IsValid(AgentToken token)
        {
            lock (_lock)
                return token == _token;
        }

        /// <param name="token">The one that the last request had to show.</param>
        /// <returns>False if this side ends the connection, whose last answer still has to arrive.</returns>
        private bool Serve(TcpClient caller, IPAddress address, HttpReader reader, HttpWriter writer, ref AgentToken token)
        {
            var isAgent = false;
            try
            {
                while (true)
                {
                    if (isAgent && !reader.Wait(_settings.Times.Idle))
                        return true;
                    var request = reader.ReadHead(_settings.Times.Head);
                    if (request == null)
                        return true;
                    lock (_lock)
                        token = _token;
                    var status = AgentAccess.Check(request, _port, token);
                    if (status != 0 && status != 405)
                        _settings.OnRefused(address, status);
                    if (status == 401)
                        Thread.Sleep(_settings.Times.WrongSecret);
                    if (status != 0)
                    {
                        Refuse(writer, status, status == 405);
                        return false;
                    }

                    if (!isAgent)
                    {
                        isAgent = Admit(caller, token, out var isFull);
                        if (isFull)
                            Refuse(writer, 503, true);
                        if (!isAgent)
                            return false;
                    }
                    else
                        _settings.OnUsed(0, _settings.Clock.Elapsed);

                    if (request.IsAwaitingContinue && request.Length <= HttpReader.MaxBody)
                        writer.Continue();
                    var body = reader.ReadBody(request, _settings.Times.Body);
                    // It may have been replaced while the request was coming.
                    if (!IsValid(token) || !_settings.Serve(request, body, reader, writer))
                        return true;
                    if (request.IsLast)
                        return false;
                }
            }
            catch (HttpException e)
            {
                if (!isAgent)
                    _settings.OnRefused(address, e.Status);
                Refuse(writer, e.Status, isAgent);
                return false;
            }
        }

        private static IPAddress GetAddress(TcpClient caller) => (caller.Client?.RemoteEndPoint as IPEndPoint)?.Address ?? IPAddress.None;

        /// <summary>The connection has shown the token and does not belong to the strangers any more.</summary>
        private bool Admit(TcpClient caller, AgentToken token, out bool isFull)
        {
            isFull = false;
            if (!_strangers.Remove(caller))
                return false;
            lock (_lock)
            {
                if (_isOver || token != _token)
                    return false;
                isFull = _agents.Count >= MaxAgents;
                if (isFull)
                    return false;
                _agents.Add(caller);
            }

            _settings.OnUsed(1, _settings.Clock.Elapsed);
            return true;
        }

        /// <param name="isKnown">Whoever has not shown the token gets no explanation.</param>
        private static void Refuse(HttpWriter writer, int status, bool isKnown)
        {
            var fields = new List<KeyValuePair<string, string>>();
            // HTTP demands both.
            if (status == 401)
                fields.Add(new KeyValuePair<string, string>("WWW-Authenticate", "Bearer"));
            if (status == 405)
                fields.Add(new KeyValuePair<string, string>("Allow", AgentAccess.Methods));
            var text = !isKnown ? null
                : status == 405 ? "The method is not possible here."
                : status == 408 ? "The request was not complete in time."
                : status == 413 ? "The request is longer than 4 MB."
                : status == 431 ? "The header fields of the request are too long."
                : status == 503 ? "Too many connections are open."
                : "Not a request of HTTP/1.1.";
            if (text != null)
                fields.Add(new KeyValuePair<string, string>("Content-Type", "application/json"));
            writer.Write(status, fields, text == null ? new byte[0] : AgentExchange.CreateError(text), true);
        }
    }
}

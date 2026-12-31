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
using Configurator.Core.Routing;

namespace Configurator.Core.Bridging
{
    /// <summary>
    /// The agent port: HTTPS with the identity of the bridge (contracts/agent-port.md). It has one thread for each connection, whose requests
    /// come one after the other.
    /// </summary>
    internal sealed class AgentListener : IDisposable
    {
        /// <summary>Connections without a request whose token was right.</summary>
        internal const int MaxStrangers = 16;

        /// <summary>Connections that have shown the token.</summary>
        internal const int MaxAgents = 48;

        private readonly BridgeSettings _settings;
        private readonly BridgeAccess _access;
        private readonly Func<ServerConnection> _getServer;
        private readonly Action<Func<BridgeStatus, BridgeStatus>> _report;
        private readonly BridgeCertificate _certificate;
        private readonly CallerPlaces _strangers;
        private readonly HashSet<TcpClient> _agents = new HashSet<TcpClient>();
        private readonly object _lock = new object();
        private readonly RouteWaiter _waiter;
        private readonly IPEndPoint _port;
        private int _threads;
        private bool _isOver;

        /// <param name="getServer">The MCP server that is connected, or null.</param>
        /// <exception cref="SocketException">The port cannot be used.</exception>
        /// <exception cref="CryptographicException">Windows does not take the key.</exception>
        public AgentListener(BridgeSettings settings, BridgeAccess access, Func<ServerConnection> getServer, Action<Func<BridgeStatus, BridgeStatus>> report)
        {
            (_settings, _access, _getServer, _report) = (settings, access, getServer, report);
            _strangers = new CallerPlaces(MaxStrangers, MaxStrangers, access.Times.SafePlace, access.Clock);
            _certificate = new BridgeCertificate(settings.Identity);
            try
            {
                _port = new IPEndPoint(settings.AgentAddress, settings.AgentPort);
                lock (_lock)
                {
                    _waiter = new RouteWaiter(settings.AgentPort, settings.AgentAddress, Accept);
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
            try
            {
                caller.NoDelay = true;
                caller.SendTimeout = (int)_access.Times.Taking.TotalMilliseconds;
                var network = caller.GetStream();
                var stream = Protection.Limit(network, _access.Times.Protection, () =>
                {
                    var protection = new SslStream(network, false);
                    protection.AuthenticateAsServer(_certificate.Certificate, false, SslProtocols.Tls12, false);
                    Protection.Check(protection);
                    return protection;
                });
                if (!Serve(caller, new HttpReader(stream), new HttpWriter(stream)))
                    BridgeStream.LetArrive(caller, network, _access.Times);
            }
            catch (Exception e) when (e is RouteException || e is IOException || e is SocketException || e is ObjectDisposedException || e is InvalidOperationException ||
                                      e is TimeoutException || e is AuthenticationException || e is Win32Exception)
            {
                // The agent has gone, or never was one.
            }
            finally
            {
                caller.Close();
                _strangers.Remove(caller);
                bool wasAgent;
                lock (_lock)
                    wasAgent = _agents.Remove(caller);
                if (wasAgent)
                    _report(s => s.WithAgents(-1));
                lock (_lock)
                {
                    _threads--;
                    Monitor.PulseAll(_lock);
                }
            }
        }

        /// <returns>False if the bridge ends the connection, whose last answer still has to arrive.</returns>
        private bool Serve(TcpClient caller, HttpReader reader, HttpWriter writer)
        {
            var isAgent = false;
            try
            {
                while (true)
                {
                    if (isAgent && !reader.Wait(_access.Times.Idle))
                        return true;
                    var request = reader.ReadHead(_access.Times.Head);
                    if (request == null)
                        return true;
                    var status = AgentAccess.Check(request, _port, _settings.Token);
                    if (status == 401)
                        Thread.Sleep(_access.Times.WrongSecret);
                    if (status != 0)
                    {
                        Refuse(writer, status, status == 405);
                        return false;
                    }

                    if (!isAgent)
                    {
                        isAgent = Admit(caller, out var isFull);
                        if (isFull)
                            Refuse(writer, 503, true);
                        if (!isAgent)
                            return false;
                    }

                    if (request.IsAwaitingContinue && request.Length <= HttpReader.MaxBody)
                        writer.Continue();
                    var body = reader.ReadBody(request, _access.Times.Body);
                    if (!new AgentExchange(request, body, reader, writer, _report).Run(_getServer()))
                        return true;
                    if (request.IsLast)
                        return false;
                }
            }
            catch (HttpException e)
            {
                Refuse(writer, e.Status, isAgent);
                return false;
            }
        }

        /// <summary>The connection has shown the token and does not belong to the strangers any more.</summary>
        private bool Admit(TcpClient caller, out bool isFull)
        {
            isFull = false;
            if (!_strangers.Remove(caller))
                return false;
            lock (_lock)
            {
                if (_isOver)
                    return false;
                isFull = _agents.Count >= MaxAgents;
                if (isFull)
                    return false;
                _agents.Add(caller);
            }

            _report(s => s.WithAgents(1));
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
                : status == 503 ? "Too many connections are open at the bridge."
                : "Not a request of HTTP/1.1.";
            if (text != null)
                fields.Add(new KeyValuePair<string, string>("Content-Type", "application/json"));
            writer.Write(status, fields, text == null ? new byte[0] : AgentExchange.CreateError(text), true);
        }
    }
}

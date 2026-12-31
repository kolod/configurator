using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using Configurator.Core.Communication;
using Configurator.Core.Routing;

namespace Configurator.Core.Bridging
{
    /// <summary>What a bridge needs from the computer; tests give something else.</summary>
    internal sealed class BridgeAccess
    {
        /// <summary>It must not stand still while the computer sleeps.</summary>
        public IClock Clock { get; set; } = SystemClock.Instance;

        public BridgeTimes Times { get; set; } = BridgeTimes.Default;

        /// <summary>To the internet router; null without one.</summary>
        public Func<WayToInternet> FindWay { get; set; } = WayToInternet.Find;

        /// <summary>The outer port is only for callers on this computer.</summary>
        public bool IsLocal { get; set; }
    }

    /// <summary>
    /// The bridge: waits for one MCP server that knows the key, and passes the requests of agents that have the token on to it. It does not
    /// understand what it passes on, and has no member that gives any of it (FR-029, FR-030).
    /// </summary>
    public sealed class BridgeHost : IDisposable
    {
        private readonly BridgeSettings _settings;
        private readonly BridgeAccess _access;
        private readonly object _lock = new object();

        /// <summary>Only one start or stop at a time.</summary>
        private readonly object _switching = new object();

        private ServerReceiver _receiver;
        private AgentListener _listener;
        private PortForwarding _forwarding;
        private bool _isRunning;
        private BridgeStatus _status = new BridgeStatus(BridgeState.Stopped);

        /// <param name="settings">After <see cref="BridgeSettings.Prepare"/>.</param>
        /// <exception cref="ArgumentException">Something is missing or not possible.</exception>
        public BridgeHost(BridgeSettings settings) : this(settings, new BridgeAccess())
        {
        }

        internal BridgeHost(BridgeSettings settings, BridgeAccess access)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _access = access;
            if (settings.Key == null || settings.Token == null || settings.Identity == null)
                throw new ArgumentException("The key, the token and the identity are needed.", nameof(settings));
            if (!AgentAccess.IsAllowed(settings.AgentAddress))
                throw new ArgumentException("Not an address for the agent port.", nameof(settings));
            // 0 lets Windows choose, for tests.
            if (settings.OuterPort == settings.AgentPort && settings.OuterPort != 0)
                throw new ArgumentException("Both ports are the same.", nameof(settings));
        }

        /// <summary>On any thread, after every change of <see cref="Status"/>.</summary>
        public event EventHandler Changed;

        public BridgeStatus Status
        {
            get
            {
                lock (_lock)
                    return _status;
            }
        }

        /// <summary>The addresses under which an MCP server can call this computer, the most likely one first.</summary>
        public static IReadOnlyList<string> GetReachableAddresses() => ReachableAddresses.Get();

        /// <summary>The addresses that <see cref="BridgeSettings.AgentAddress"/> can be, this computer alone first.</summary>
        public static IReadOnlyList<IPAddress> GetAgentAddresses() => AgentAccess.GetPossible();

        /// <summary>
        /// A connection of an agent with the present token is open, or was a moment ago: agents close them between requests. It ends by itself,
        /// without <see cref="Changed"/>.
        /// </summary>
        public bool IsAgentConnected
        {
            get
            {
                var status = Status;
                return status.Agents > 0 || _access.Clock.Elapsed - status.AgentUsedAt < _access.Times.AgentPresence;
            }
        }

        // The ports that are open, or 0.
        internal int OuterPort => _receiver?.Port ?? 0;
        internal int AgentPort => _listener?.Port ?? 0;

        /// <summary>Opens both ports, or none.</summary>
        /// <returns>Null, or why it is not possible.</returns>
        public BridgeFailure Start()
        {
            lock (_switching)
            {
                if (_isRunning)
                    throw new InvalidOperationException("The bridge is running.");
                var isAgentPort = false;
                BridgeFailure failure = null;
                try
                {
                    _receiver = new ServerReceiver(_settings, _access, Show, r => Report(s => s.With(r)));
                    isAgentPort = true;
                    _listener = new AgentListener(new AgentPort
                    {
                        Address = _settings.AgentAddress,
                        Port = _settings.AgentPort,
                        Token = _settings.Token,
                        Identity = _settings.Identity,
                        Clock = _access.Clock,
                        Times = _access.Times,
                        Serve = (request, body, reader, writer) => new AgentExchange(request, body, reader, writer, Report).Run(_receiver?.Present, _access.Clock.Now),
                        OnUsed = (change, usedAt) => Report(s => s.WithAgents(change, usedAt))
                    });
                }
                catch (SocketException e)
                {
                    failure = BridgeFailure.From(e, isAgentPort);
                }
                catch (CryptographicException e)
                {
                    failure = new BridgeFailure(BridgeFailureKind.Other, e.HResult);
                }

                if (failure == null)
                {
                    _isRunning = true;
                    // Somebody may have called already.
                    Report(s => s.State == BridgeState.Stopped ? new BridgeStatus(BridgeState.Waiting) : s);
                    // Only now that the port is open. Whatever comes of it, the bridge waits.
                    _forwarding = PortForwarding.TryStart(_settings, _access, _receiver.Port, c => Report(s => s.With(c(s.Forwarding))));
                    return null;
                }

                Close();
                Report(s => new BridgeStatus(BridgeState.Stopped).With(failure));
                return failure;
            }
        }

        /// <summary>
        /// Removes a forwarding without an end that an earlier run has left (FR-009), without opening anything. <see cref="Start"/> does it too.
        /// Without such a one nothing is sent.
        /// </summary>
        public LeftForwarding RemoveLeftForwarding(CancellationToken cancelled) => PortForwarding.RemoveLeft(_settings, _access, cancelled);

        /// <summary>Ends both connections, closes both ports and removes the forwarding before it returns. Not from <see cref="Changed"/>.</summary>
        public void Stop()
        {
            lock (_switching)
            {
                if (!_isRunning)
                    return;
                _isRunning = false;
                Close();
                Report(s => new BridgeStatus(BridgeState.Stopped));
            }
        }

        /// <summary>
        /// Takes another key into the settings. An MCP server with the present one is told and has to go before this returns; nobody can come in
        /// with it any more (FR-016). Not from <see cref="Changed"/>.
        /// </summary>
        public void ReplaceKey(RouterKey key)
        {
            lock (_switching)
            {
                _settings.Key = key ?? throw new ArgumentNullException(nameof(key));
                _receiver?.ReplaceKey(key);
            }
        }

        /// <summary>The same for the agents.</summary>
        /// <inheritdoc cref="ReplaceKey"/>
        public void ReplaceToken(AgentToken token)
        {
            lock (_switching)
            {
                _settings.Token = token ?? throw new ArgumentNullException(nameof(token));
                if (_listener == null)
                    return;
                _listener.ReplaceToken(token);
                Report(s => s.WithoutUse());
            }
        }

        public void Dispose() => Stop();

        private void Close()
        {
            // It takes its time while the connections end.
            _forwarding?.BeginStop();
            // First the MCP server: a request that comes now is told that there is none.
            _receiver?.Dispose();
            _listener?.Dispose();
            _forwarding?.Dispose();
            (_receiver, _listener, _forwarding) = (null, null, null);
        }

        private void Show(ServerConnection server, bool isConnected) =>
            Report(s => isConnected ? s.WithServer(server.Name, server.Version, server.Address, server.Since) : s.WithoutServer());

        private void Report(Func<BridgeStatus, BridgeStatus> change)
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

using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;

namespace Configurator.Core.Workspaces
{
    /// <summary>The connection that the user chose.</summary>
    public sealed class ConnectionRequest
    {
        private ConnectionRequest(DescriptionEntry description, ConnectionAttempt attempt, SessionOptions options)
        {
            Description = description?.Description == null ? throw new ArgumentException("A description is needed.", nameof(description)) : description;
            Attempt = attempt ?? throw new ArgumentNullException(nameof(attempt));
            Options = options ?? SessionOptions.Default;
        }

        public DescriptionEntry Description { get; }
        public ConnectionAttempt Attempt { get; }
        public SessionOptions Options { get; }

        /// <param name="attempt">For a device found that of <see cref="FoundDevice.Attempt"/>.</param>
        public static ConnectionRequest Direct(DescriptionEntry description, ConnectionAttempt attempt, SessionOptions options = null) =>
            new ConnectionRequest(description, attempt, options);
    }

    /// <summary>How connecting ended.</summary>
    public sealed class ConnectResult
    {
        internal ConnectResult(Communication.OpenResult opened)
        {
            Failure = opened.Failure;
            Frames = opened.Frames;
        }

        internal ConnectResult(RouteFailure failure) => RouteFailure = failure;

        public bool Succeeded => Failure == null && RouteFailure == null;
        public bool IsCancelled => Failure?.Kind == ExchangeKind.Cancelled || RouteFailure?.Kind == RouteFailureKind.Cancelled;

        /// <summary>Why the device was not reached; null otherwise.</summary>
        public ExchangeResult Failure { get; }

        /// <summary>Why the router was not reached, so that no device was asked; null otherwise.</summary>
        public RouteFailure RouteFailure { get; }

        internal FrameRecord Frames { get; }

        /// <summary>Why there is no connection; empty after success.</summary>
        public string GetText(string language) => RouteFailure != null ? DeviceText.Get(RouteFailure, language) :
            Failure == null ? "" : DeviceText.Get(Failure, null, language);
    }

    /// <summary>How opening the way to a router ended.</summary>
    public sealed class RouteResult
    {
        internal RouteResult(RouteFailure failure = null) => Failure = failure;

        public bool Succeeded => Failure == null;
        public bool IsCancelled => Failure?.Kind == RouteFailureKind.Cancelled;

        /// <summary>Null after success.</summary>
        public RouteFailure Failure { get; }

        /// <summary>Why there is no connection to the router; empty after success.</summary>
        public string GetText(string language) => Failure == null ? "" : DeviceText.Get(Failure, language);
    }

    /// <summary>What the dialog for connecting starts with.</summary>
    public sealed class ConnectionProposal
    {
        /// <param name="previous">Sessions, the most important one first; the first one with a usable connection counts.</param>
        /// <param name="findKey">The key that is known for a way; the way is null without one.</param>
        /// <param name="keepsKey">The key is remembered also after the end of the program.</param>
        internal ConnectionProposal(DescriptionEntry description, IEnumerable<PreviousSession> previous, SessionOptions options, Func<Route, RouterKey> findKey = null, bool keepsKey = false)
        {
            Description = description;
            Interfaces = description.Description.Interfaces.Where(ProtocolDrivers.Supports).ToList();
            var session = previous.FirstOrDefault(p => p?.Connection?.Settings is SerialConnection && FindInterface(p) != null);
            Saved = session?.Connection;
            SavedDevice = session?.Device;
            Interface = session == null ? Interfaces.FirstOrDefault() : FindInterface(session);
            Options = options ?? SessionOptions.Default;
            Key = findKey?.Invoke(Route);
            KeepsKey = keepsKey;

            InterfaceDefinition FindInterface(PreviousSession p) => Interfaces.FirstOrDefault(i => i.Id == p.Connection.InterfaceId && i.Accepts(p.Connection.Settings));
        }

        public DescriptionEntry Description { get; }

        /// <summary>Those that the program can use: the serial ones.</summary>
        public IReadOnlyList<InterfaceDefinition> Interfaces { get; }

        /// <summary>That of the previous session, otherwise the first one; null if there is none.</summary>
        public InterfaceDefinition Interface { get; }

        /// <summary>The connection of the previous session, or null.</summary>
        public ConnectionData Saved { get; }

        /// <summary>The way of the previous session; null for a direct one or without one.</summary>
        public Route Route => Saved?.Route;

        /// <summary>The key of the router, from this run of the program or from its settings; null if it has to be entered.</summary>
        public RouterKey Key { get; }

        /// <summary>The user wanted the key to be kept.</summary>
        public bool KeepsKey { get; }

        /// <summary>What is known about the device of the previous session, or null.</summary>
        public DeviceIdentity SavedDevice { get; }

        public SessionOptions Options { get; }
    }

    /// <summary>A connection that existed before, and its device.</summary>
    internal sealed class PreviousSession
    {
        public PreviousSession(ConnectionData connection, DeviceIdentity device)
        {
            Connection = connection;
            Device = device;
        }

        public ConnectionData Connection { get; }

        /// <summary>May be null.</summary>
        public DeviceIdentity Device { get; }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Interfaces;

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

        public bool Succeeded => Failure == null;
        public bool IsCancelled => Failure?.Kind == ExchangeKind.Cancelled;

        /// <summary>Why the connection failed; null otherwise.</summary>
        public ExchangeResult Failure { get; }

        internal FrameRecord Frames { get; }

        /// <summary>Why there is no connection; empty after success.</summary>
        public string GetText(string language) => Failure == null ? "" : DeviceText.Get(Failure, null, language);
    }

    /// <summary>What the dialog for connecting starts with.</summary>
    public sealed class ConnectionProposal
    {
        /// <param name="previous">Sessions, the most important one first; the first one with a usable connection counts.</param>
        internal ConnectionProposal(DescriptionEntry description, IEnumerable<PreviousSession> previous, SessionOptions options)
        {
            Description = description;
            Interfaces = description.Description.Interfaces.Where(i => i.Settings is ModbusRtuSettings).ToList();
            var session = previous.FirstOrDefault(p => p?.Connection?.Settings is ModbusRtuConnection && FindInterface(p) != null);
            Saved = session?.Connection;
            SavedDevice = session?.Device;
            Interface = session == null ? Interfaces.FirstOrDefault() : FindInterface(session);
            Options = options ?? SessionOptions.Default;

            InterfaceDefinition FindInterface(PreviousSession p) => Interfaces.FirstOrDefault(i => i.Id == p.Connection.InterfaceId);
        }

        public DescriptionEntry Description { get; }

        /// <summary>Those that the program can use; only Modbus RTU so far.</summary>
        public IReadOnlyList<InterfaceDefinition> Interfaces { get; }

        /// <summary>That of the previous session, otherwise the first one; null if there is none.</summary>
        public InterfaceDefinition Interface { get; }

        /// <summary>The connection of the previous session, or null.</summary>
        public ConnectionData Saved { get; }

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

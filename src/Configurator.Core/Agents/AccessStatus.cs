using System;
using System.Collections.Generic;
using System.Net.Sockets;

namespace Configurator.Core.Agents
{
    /// <summary>See "AccessState" in specs/008-mcp-server/data-model.md.</summary>
    public enum AccessState
    {
        Off,
        Starting,

        /// <summary>Agents can come: the port is open, or the bridge is connected or being called.</summary>
        Waiting
    }

    /// <summary>Why agents cannot come (FR-016). The first three end the access.</summary>
    public enum AccessFailureKind
    {
        PortInUse,

        /// <summary>The address does not belong to this computer any more.</summary>
        AddressNotAvailable,

        /// <summary>Windows does not permit the port or the key; see <see cref="AccessFailure.SystemCode"/>.</summary>
        Other,
        BridgeNotReachable,
        WrongKey,
        BridgeBusy,
        VersionNotSupported,
        ConnectionLost,

        /// <summary>The other side could not be protected or has not proved the key.</summary>
        NotProtected
    }

    public sealed class AccessFailure
    {
        internal AccessFailure(AccessFailureKind kind, int systemCode = 0) => (Kind, SystemCode) = (kind, systemCode);

        public AccessFailureKind Kind { get; }

        /// <summary>The error code of Windows, or 0.</summary>
        public int SystemCode { get; }

        /// <summary>The port cannot be opened.</summary>
        internal static AccessFailure From(SocketException error) => new AccessFailure(
            error.SocketErrorCode == SocketError.AddressAlreadyInUse ? AccessFailureKind.PortInUse :
            error.SocketErrorCode == SocketError.AddressNotAvailable ? AccessFailureKind.AddressNotAvailable : AccessFailureKind.Other, error.ErrorCode);

        public override string ToString() => $"{Kind} ({SystemCode})";
    }

    /// <summary>The bridge that has let the program in.</summary>
    public sealed class BridgePresence
    {
        internal BridgePresence(string name, string version, string address) => (Name, Version, Address) = (name, version, address);

        /// <summary>What it tells about itself: at most 100 characters that can be shown in one line, or null.</summary>
        public string Name { get; }

        public string Version { get; }

        /// <summary>As the person has entered it.</summary>
        public string Address { get; }
    }

    /// <summary>An agent with a session. What it tells about itself is not proven.</summary>
    public sealed class AgentPresence
    {
        internal AgentPresence(string name, string version, DateTimeOffset lastRequest) => (Name, Version, LastRequest) = (name, version, lastRequest);

        /// <summary>At most 100 characters that can be shown in one line, or null.</summary>
        public string Name { get; }

        public string Version { get; }
        public DateTimeOffset LastRequest { get; }
    }

    /// <summary>For the window, which names no tools.</summary>
    public enum AgentWorkKind { Other, Searching, Connecting, Reading }

    /// <summary>What an agent lets the program do just now.</summary>
    public sealed class AgentWork
    {
        internal AgentWork(string agent, string tool, double done, double? total) => (Agent, Tool, Done, Total) = (agent, tool, done, total);

        /// <summary>The name of the agent, or null.</summary>
        public string Agent { get; }

        /// <summary>As in contracts/mcp-tools.md.</summary>
        public string Tool { get; }

        public AgentWorkKind Kind => Tool == "search_devices" ? AgentWorkKind.Searching : Tool == "connect_device" ? AgentWorkKind.Connecting :
            Tool == "read_parameters" || Tool == "compare_with_device" ? AgentWorkKind.Reading : AgentWorkKind.Other;

        public double Done { get; }

        /// <summary>Null if it is not known.</summary>
        public double? Total { get; }
    }

    /// <summary>What the window shows about the access of agents (FR-006).</summary>
    public sealed class AccessStatus
    {
        internal AccessStatus(AccessState state, AccessFailure failure = null, IReadOnlyList<AgentPresence> agents = null, AgentWork work = null, bool isLogWorking = true,
            AgentConnectionKind kind = AgentConnectionKind.Direct, BridgePresence bridge = null, string lastFile = null, int fileCount = 0)
        {
            State = state;
            Failure = failure;
            Agents = agents ?? new AgentPresence[0];
            Work = work;
            IsLogWorking = isLogWorking;
            (Kind, Bridge) = (kind, bridge);
            (LastFile, FileCount) = (lastFile, fileCount);
        }

        public AccessState State { get; }

        /// <summary>Of the access that is on.</summary>
        public AgentConnectionKind Kind { get; }

        /// <summary>The one that is connected, or null.</summary>
        public BridgePresence Bridge { get; }

        /// <summary>The access is on, but the bridge has to be reached first. It is called again after each <see cref="Failure"/>.</summary>
        public bool IsCalling => State == AccessState.Waiting && Kind == AgentConnectionKind.Bridge && Bridge == null;

        /// <summary>The last one, or null; also null as soon as the bridge is connected.</summary>
        public AccessFailure Failure { get; }

        /// <summary>The one that has asked last comes first.</summary>
        public IReadOnlyList<AgentPresence> Agents { get; }

        /// <summary>That which has begun last, or null.</summary>
        public AgentWork Work { get; }

        public bool IsLogWorking { get; }

        /// <summary>The name of the file that an agent has created last during this access, or null (FR-036b).</summary>
        public string LastFile { get; }

        /// <summary>How many it has created.</summary>
        public int FileCount { get; }
    }
}

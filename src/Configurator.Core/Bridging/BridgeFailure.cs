using System;
using System.Net.Sockets;
using Configurator.Core.Routing;

namespace Configurator.Core.Bridging
{
    /// <summary>Why the bridge cannot wait, or why an MCP server was not let in.</summary>
    public enum BridgeFailureKind
    {
        /// <summary>The outer port is used by another program.</summary>
        OuterPortInUse,

        /// <summary>The agent port is used by another program.</summary>
        AgentPortInUse,

        /// <summary>By Windows: rights, a reserved port or the firewall.</summary>
        NotAllowed,

        /// <summary>The address for the agent does not belong to this computer any more.</summary>
        AddressMissing,

        /// <summary>The caller has another key.</summary>
        WrongKey,

        /// <summary>The caller speaks another version of the exchange.</summary>
        WrongVersion,

        /// <summary>Another MCP server is connected.</summary>
        InUse,

        /// <summary>The caller is no MCP server, or has said nothing in time.</summary>
        NotAServer,
        Other
    }

    public sealed class BridgeFailure
    {
        internal BridgeFailure(BridgeFailureKind kind, int systemCode = 0) => (Kind, SystemCode) = (kind, systemCode);

        public BridgeFailureKind Kind { get; }

        /// <summary>The error code of Windows, or 0.</summary>
        public int SystemCode { get; }

        /// <summary>A port cannot be opened.</summary>
        internal static BridgeFailure From(SocketException error, bool isAgentPort)
        {
            switch (error.SocketErrorCode)
            {
                case SocketError.AddressAlreadyInUse:
                    return new BridgeFailure(isAgentPort ? BridgeFailureKind.AgentPortInUse : BridgeFailureKind.OuterPortInUse, error.ErrorCode);
                case SocketError.AccessDenied:
                    return new BridgeFailure(BridgeFailureKind.NotAllowed, error.ErrorCode);
                case SocketError.AddressNotAvailable:
                    return new BridgeFailure(BridgeFailureKind.AddressMissing, error.ErrorCode);
                default:
                    return new BridgeFailure(BridgeFailureKind.Other, error.ErrorCode);
            }
        }

        /// <summary>A caller at the outer port was not let in.</summary>
        internal static BridgeFailure From(RouteFailure failure)
        {
            switch (failure.Kind)
            {
                case RouteFailureKind.WrongKey: return new BridgeFailure(BridgeFailureKind.WrongKey);
                case RouteFailureKind.WrongVersion: return new BridgeFailure(BridgeFailureKind.WrongVersion);
                default: return new BridgeFailure(BridgeFailureKind.NotAServer);
            }
        }

        public override string ToString() => $"{Kind} ({SystemCode})";
    }

    /// <summary>Somebody who called at the outer port and was not let in.</summary>
    public sealed class BridgeRefusal
    {
        internal BridgeRefusal(string address, BridgeFailure failure, DateTimeOffset time) => (Address, Failure, Time) = (address, failure, time);

        public string Address { get; }
        public BridgeFailure Failure { get; }
        public DateTimeOffset Time { get; }
    }
}

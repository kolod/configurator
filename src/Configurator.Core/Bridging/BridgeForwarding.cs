using System;

namespace Configurator.Core.Bridging
{
    public enum ForwardingState
    {
        /// <summary>Not wanted, or the bridge is stopped.</summary>
        Off,
        Searching,

        /// <summary>The internet router forwards the public port to the outer port.</summary>
        Active,

        /// <summary>The bridge waits all the same, and tries it again after a while.</summary>
        Failed
    }

    /// <summary>Why the internet router does not forward the outer port.</summary>
    public enum ForwardingFailureKind
    {
        /// <summary>No internet router answers to UPnP.</summary>
        NotFound,

        /// <summary>It does not allow it.</summary>
        Refused,

        /// <summary>The outer port and the next ones are forwarded to somebody else.</summary>
        Taken,

        /// <summary>It allows only a forwarding without an end, and the settings cannot be written, so that nobody would remove it after a crash.</summary>
        CannotBeNoted,

        /// <summary>Its answers cannot be used.</summary>
        Unusable,
        Other
    }

    public sealed class ForwardingFailure
    {
        internal ForwardingFailure(ForwardingFailureKind kind, int code = 0) => (Kind, Code) = (kind, code);

        public ForwardingFailureKind Kind { get; }

        /// <summary>That of UPnP, or 0.</summary>
        public int Code { get; }
    }

    /// <summary>What has become of a forwarding without an end that an earlier run has left (FR-009).</summary>
    public enum LeftForwarding
    {
        None,
        Removed,

        /// <summary>The internet router could not be asked; the next start tries it again.</summary>
        Remaining
    }

    /// <summary>The port forwarding for the outer port.</summary>
    public sealed class BridgeForwarding
    {
        /// <summary>By which the user finds it in the pages of the internet router.</summary>
        public const string Description = "Configurator MCP bridge";

        internal static readonly BridgeForwarding Off = new BridgeForwarding();

        private BridgeForwarding()
        {
        }

        private BridgeForwarding(BridgeForwarding other) => (State, PublicAddress, IsReachable, PublicPort, End, Failure, Left) =
            (other.State, other.PublicAddress, other.IsReachable, other.PublicPort, other.End, other.Failure, other.Left);

        public ForwardingState State { get; private set; }

        /// <summary>That of the internet router, as it says; null if it tells none.</summary>
        public string PublicAddress { get; private set; }

        /// <summary>False if the address is not one of the internet, so that a call from there will not arrive.</summary>
        public bool IsReachable { get; private set; }

        /// <summary>Not always the outer port; 0 unless <see cref="ForwardingState.Active"/>.</summary>
        public int PublicPort { get; private set; }

        /// <summary>When it ends without being renewed; null if it is not limited.</summary>
        public DateTimeOffset? End { get; private set; }

        /// <summary>It ends only when somebody removes it.</summary>
        public bool IsUnlimited => State == ForwardingState.Active && End == null;

        public ForwardingFailure Failure { get; private set; }
        public LeftForwarding Left { get; private set; }

        internal BridgeForwarding Search() => new BridgeForwarding(this) { State = ForwardingState.Searching };

        internal BridgeForwarding Become(string address, bool isReachable, int port, DateTimeOffset? end) => new BridgeForwarding(this)
            { State = ForwardingState.Active, PublicAddress = address, IsReachable = isReachable, PublicPort = port, End = end, Failure = null };

        internal BridgeForwarding Fail(ForwardingFailure failure) => new BridgeForwarding
            { State = ForwardingState.Failed, Failure = failure, Left = Left };

        internal BridgeForwarding With(LeftForwarding left) => new BridgeForwarding(this) { Left = left };
    }
}

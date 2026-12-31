using System;

namespace Configurator.Core.Bridging
{
    public enum BridgeState
    {
        Stopped,

        /// <summary>Both ports are open, and no MCP server is connected.</summary>
        Waiting,
        Connected
    }

    /// <summary>What the bridge is doing. It never has anything of the contents, the key or the token (FR-020, FR-030).</summary>
    public sealed class BridgeStatus
    {
        internal BridgeStatus(BridgeState state) => State = state;

        private BridgeStatus(BridgeStatus other) => (State, ServerName, ServerVersion, ServerAddress, Since, Agents, AgentUsedAt, Requests, Answers, Failures, LastRequest, Failure, Refusal, Refusals, Forwarding) =
            (other.State, other.ServerName, other.ServerVersion, other.ServerAddress, other.Since, other.Agents, other.AgentUsedAt, other.Requests, other.Answers, other.Failures, other.LastRequest,
                other.Failure, other.Refusal, other.Refusals, other.Forwarding);

        public BridgeState State { get; private set; }

        /// <summary>What the MCP server tells about itself; nobody has checked it. Null if none is connected or it tells nothing.</summary>
        public string ServerName { get; private set; }

        public string ServerVersion { get; private set; }

        /// <summary>From where the MCP server has called.</summary>
        public string ServerAddress { get; private set; }

        /// <summary>When the MCP server was let in.</summary>
        public DateTimeOffset? Since { get; private set; }

        /// <summary>Connections of agents with the right token.</summary>
        public int Agents { get; private set; }

        /// <summary>When a connection of an agent was used last, by the clock of the bridge; null if none with the present token was.</summary>
        internal TimeSpan? AgentUsedAt { get; private set; }

        /// <summary>Passed on since the start; standing streams for unasked messages are not counted.</summary>
        public long Requests { get; private set; }

        public long Answers { get; private set; }

        /// <summary>Requests that ended without a complete answer, or that could not be passed on.</summary>
        public long Failures { get; private set; }

        /// <summary>When the last request came, also one that could not be passed on.</summary>
        public DateTimeOffset? LastRequest { get; private set; }

        /// <summary>Why the bridge could not start, or null.</summary>
        public BridgeFailure Failure { get; private set; }

        /// <summary>The last caller at the outer port who was not let in, or null.</summary>
        public BridgeRefusal Refusal { get; private set; }

        /// <summary>How many callers were not let in since the start, or since the last one that was.</summary>
        public long Refusals { get; private set; }

        /// <summary>By the internet router; never null.</summary>
        public BridgeForwarding Forwarding { get; private set; } = BridgeForwarding.Off;

        internal BridgeStatus With(BridgeForwarding forwarding) => new BridgeStatus(this) { Forwarding = forwarding };
        internal BridgeStatus With(BridgeFailure failure) => new BridgeStatus(this) { Failure = failure };
        internal BridgeStatus With(BridgeRefusal refusal) => new BridgeStatus(this) { Refusal = refusal, Refusals = Refusals + 1 };

        internal BridgeStatus WithServer(string name, string version, string address, DateTimeOffset since) => new BridgeStatus(this)
            { State = BridgeState.Connected, ServerName = name, ServerVersion = version, ServerAddress = address, Since = since, Refusal = null, Refusals = 0 };

        internal BridgeStatus WithoutServer() => new BridgeStatus(this)
            { State = BridgeState.Waiting, ServerName = null, ServerVersion = null, ServerAddress = null, Since = null };

        /// <param name="usedAt">Null if the connection does not count any more.</param>
        internal BridgeStatus WithAgents(int change, TimeSpan? usedAt) => new BridgeStatus(this) { Agents = Agents + change, AgentUsedAt = usedAt ?? AgentUsedAt };
        internal BridgeStatus WithoutUse() => new BridgeStatus(this) { AgentUsedAt = null };
        internal BridgeStatus WithRequest(DateTimeOffset time) => new BridgeStatus(this) { Requests = Requests + 1, LastRequest = time };
        internal BridgeStatus WithRefusedRequest(DateTimeOffset time) => new BridgeStatus(this) { Failures = Failures + 1, LastRequest = time };
        internal BridgeStatus WithAnswer() => new BridgeStatus(this) { Answers = Answers + 1 };
        internal BridgeStatus WithFailedRequest() => new BridgeStatus(this) { Failures = Failures + 1 };
    }
}

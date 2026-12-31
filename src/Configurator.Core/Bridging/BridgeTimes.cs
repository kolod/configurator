using System;

namespace Configurator.Core.Bridging
{
    /// <summary>The times of both ports (contracts/bridge-exchange.md, contracts/agent-port.md); tests give others.</summary>
    internal sealed class BridgeTimes
    {
        public static readonly BridgeTimes Default = new BridgeTimes();

        /// <summary>At either port, from the beginning of a connection until its protection is there; at the outer port also with the proof.</summary>
        public TimeSpan Protection { get; set; } = TimeSpan.FromSeconds(10);

        /// <summary>How long the answer to a wrong key or token is held back, to slow down guessing.</summary>
        public TimeSpan WrongSecret { get; set; } = TimeSpan.FromSeconds(1);

        /// <summary>Without sending anything else, a sign of life is sent after this time.</summary>
        public TimeSpan Alive { get; set; } = TimeSpan.FromSeconds(2);

        /// <summary>Without a complete message the connection to the MCP server is lost.</summary>
        public TimeSpan Loss { get; set; } = TimeSpan.FromSeconds(8);

        /// <summary>In which the present MCP server has to give a sign of life when another one calls (research R-8).</summary>
        public TimeSpan Replacing { get; set; } = TimeSpan.FromSeconds(3);

        /// <summary>A caller without a proof may keep its place for this time, if places are left (research R-7).</summary>
        public TimeSpan SafePlace { get; set; } = TimeSpan.FromSeconds(3);

        /// <summary>For the head of a request of an agent.</summary>
        public TimeSpan Head { get; set; } = TimeSpan.FromSeconds(10);

        /// <summary>From one part of the body of a request to the next.</summary>
        public TimeSpan Body { get; set; } = TimeSpan.FromSeconds(10);

        /// <summary>How long a connection of an agent may be without a request.</summary>
        public TimeSpan Idle { get; set; } = TimeSpan.FromSeconds(60);

        /// <summary>How long an agent may take nothing of its answer.</summary>
        public TimeSpan Taking { get; set; } = TimeSpan.FromSeconds(60);

        /// <summary>In which the MCP server has to take the last message; otherwise it is not told why the connection ends.</summary>
        public TimeSpan LastMessage { get; set; } = TimeSpan.FromSeconds(1);

        /// <summary>An agent counts as connected for this time after its last connection, because agents close connections between requests.</summary>
        public TimeSpan AgentPresence { get; set; } = TimeSpan.FromSeconds(30);

        /// <summary>For the answers to a search for the internet router.</summary>
        public TimeSpan ForwardingSearch { get; set; } = TimeSpan.FromSeconds(4);

        /// <summary>For one whole answer of the internet router.</summary>
        public TimeSpan ForwardingAnswer { get; set; } = TimeSpan.FromSeconds(5);

        /// <summary>For the removal at the end, all together (SC-008).</summary>
        public TimeSpan ForwardingRemoval { get; set; } = TimeSpan.FromSeconds(3);

        /// <summary>The time until the end of a forwarding allows two more attempts.</summary>
        public TimeSpan ForwardingRenewal { get; set; } = TimeSpan.FromMinutes(20);

        /// <summary>After a failure.</summary>
        public TimeSpan ForwardingRetry { get; set; } = TimeSpan.FromMinutes(5);

        /// <summary>How often the own address is looked at; nothing is sent for that.</summary>
        public TimeSpan ForwardingCheck { get; set; } = TimeSpan.FromSeconds(30);

        /// <summary>How long a connection stays after the last message, so that it still arrives.</summary>
        public TimeSpan Farewell { get; set; } = TimeSpan.FromMilliseconds(500);
    }
}

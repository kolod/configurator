using System.Net;
using Configurator.Core.Bridging;

namespace Configurator.Core.Agents
{
    /// <summary>What an agent has to know about the port of a program, the bridge or the main one.</summary>
    public interface IAgentPortSettings
    {
        IPAddress AgentAddress { get; }
        int AgentPort { get; }
        AgentToken Token { get; }

        /// <summary>The file with the public certificate.</summary>
        string CertificatePath { get; }

        /// <summary>The SHA-256 of the certificate.</summary>
        string Fingerprint { get; }
    }
}

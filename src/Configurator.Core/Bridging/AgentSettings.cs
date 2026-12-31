using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Configurator.Core.Agents;
using Configurator.Core.Text;

namespace Configurator.Core.Bridging
{
    /// <summary>
    /// What an agent needs to use such a port, to be taken over by the user (contracts/agent-port.md, FR-026, FR-027). Each result except
    /// <see cref="CreateEnvironmentPart"/> contains the token. The settings have been prepared before.
    /// </summary>
    public static class AgentSettings
    {
        /// <summary>The files of Claude Code to which the two parts belong.</summary>
        public const string ServerFile = ".mcp.json";
        public const string EnvironmentFile = "settings.json";

        private const string Access = "Authorization";

        public static string GetAddress(IAgentPortSettings settings) => "https://" + settings.AgentAddress + ":" + settings.AgentPort.ToString(CultureInfo.InvariantCulture) + AgentAccess.Path;

        /// <summary>For ".mcp.json" of a project, or the field "mcpServers" of the configuration of the user.</summary>
        public static string CreateServerPart(IAgentPortSettings settings)
        {
            var writer = new JsonWriter();
            WriteServer(writer, settings);
            return Finish(writer);
        }

        /// <summary>For "settings.json" of Claude Code. Without a secret.</summary>
        public static string CreateEnvironmentPart(IAgentPortSettings settings)
        {
            var writer = new JsonWriter();
            WriteEnvironment(writer, settings);
            return Finish(writer);
        }

        /// <summary>Both parts in one JSON object, whose fields have the names of the files.</summary>
        public static string CreateClaudeCode(IAgentPortSettings settings)
        {
            var writer = new JsonWriter();
            writer.BeginObject(ServerFile);
            WriteServer(writer, settings);
            writer.EndObject();
            writer.BeginObject(EnvironmentFile);
            WriteEnvironment(writer, settings);
            writer.EndObject();
            return Finish(writer);
        }

        /// <summary>The single values for another agent, with English names.</summary>
        public static IReadOnlyList<KeyValuePair<string, string>> GetGeneral(IAgentPortSettings settings) => new[]
        {
            new KeyValuePair<string, string>("Address", GetAddress(settings)),
            new KeyValuePair<string, string>("Header field", Access),
            new KeyValuePair<string, string>("Header value", GetAccess(settings)),
            new KeyValuePair<string, string>("Token", settings.Token.Text),
            new KeyValuePair<string, string>("Certificate file", settings.CertificatePath),
            new KeyValuePair<string, string>("Certificate SHA-256", settings.Fingerprint)
        };

        private static string GetAccess(IAgentPortSettings settings) => "Bearer " + settings.Token.Text;

        private static void WriteServer(JsonWriter writer, IAgentPortSettings settings)
        {
            writer.BeginObject("mcpServers");
            writer.BeginObject("configurator");
            writer.Write("type", "http");
            writer.Write("url", GetAddress(settings));
            writer.BeginObject("headers");
            writer.Write(Access, GetAccess(settings));
            writer.EndObject();
            writer.EndObject();
            writer.EndObject();
        }

        private static void WriteEnvironment(JsonWriter writer, IAgentPortSettings settings)
        {
            writer.BeginObject("env");
            writer.Write("NODE_EXTRA_CA_CERTS", settings.CertificatePath);
            writer.EndObject();
        }

        private static string Finish(JsonWriter writer) => Encoding.UTF8.GetString(writer.Finish());
    }
}

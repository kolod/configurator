using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Authentication;
using Configurator.Core.Bridging;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Routing;
using Xunit;

namespace Configurator.Core.Tests.Bridging
{
    /// <summary>What the user takes over for the agent is complete, and stays valid (FR-026 to FR-028; "Settings" in contracts/agent-port.md).</summary>
    public class AgentSettingsTests : TemporaryFolder
    {
        private readonly int _agentPort = TestRouter.GetFreePort();

        private BridgeSettings Load(string folder = "Цех 3 \"ä\"")
        {
            var home = Directory.CreateDirectory(Path.Combine(Folder, folder.Replace('"', '\''))).FullName;
            var settings = BridgeSettings.Load(Path.Combine(home, BridgeSettings.FileName));
            (settings.OuterPort, settings.AgentPort) = (0, _agentPort);
            Assert.True(settings.Prepare());
            return settings;
        }

        private static int Ask(string server, string environment)
        {
            using (var agent = SimulatedAgent.Create(server, environment))
                return agent.Ask("POST", "{}").Status;
        }

        /// <summary>A client that has nothing but the settings connects, also after a new start of the bridge.</summary>
        [Fact]
        public void TheyAreAllThatAnAgentNeeds()
        {
            var settings = Load();
            var (server, environment) = (AgentSettings.CreateServerPart(settings), AgentSettings.CreateEnvironmentPart(settings));
            for (var i = 0; i < 2; i++)
                using (var bridge = new LocalBridge(settings: i == 0 ? settings : Load()))
                {
                    bridge.Serve();
                    Assert.Equal(200, Ask(server, environment));
                }

            // The names in the file are those that Windows understands.
            Assert.Contains("Цех 3", environment);
            Assert.DoesNotContain(settings.Token.Text, environment);
        }

        [Fact]
        public void ANewTokenMakesThemInvalid()
        {
            var settings = Load();
            var (server, environment) = (AgentSettings.CreateServerPart(settings), AgentSettings.CreateEnvironmentPart(settings));
            settings.Token = AgentToken.Create();
            Assert.True(settings.Save());
            using (var bridge = new LocalBridge(settings: Load()))
            {
                bridge.Serve();
                Assert.Equal(401, Ask(server, environment));
                Assert.Equal(200, Ask(AgentSettings.CreateServerPart(settings), environment));
            }
        }

        /// <summary>Another program that has taken the port is not trusted, and does not get the token.</summary>
        [Fact]
        public void AnotherIdentityIsNotTrusted()
        {
            var settings = Load();
            var (server, environment) = (AgentSettings.CreateServerPart(settings), AgentSettings.CreateEnvironmentPart(settings));
            var other = Load("other");
            other.Token = settings.Token;
            using (var bridge = new LocalBridge(settings: other))
                Assert.Throws<AuthenticationException>(() => Ask(server, environment));
        }

        [Fact]
        public void HaveTheFormOfTheContract()
        {
            var settings = Load("Tools");
            var path = settings.CertificatePath.Replace("\\", "\\\\");
            var server = "{\r\n  \"mcpServers\": {\r\n    \"configurator\": {\r\n      \"type\": \"http\",\r\n      \"url\": \"https://127.0.0.1:" + _agentPort +
                         "/mcp\",\r\n      \"headers\": {\r\n        \"Authorization\": \"Bearer " + settings.Token.Text + "\"\r\n      }\r\n    }\r\n  }\r\n}\r\n";
            Assert.Equal(server, AgentSettings.CreateServerPart(settings));
            Assert.Equal("{\r\n  \"env\": {\r\n    \"NODE_EXTRA_CA_CERTS\": \"" + path + "\"\r\n  }\r\n}\r\n", AgentSettings.CreateEnvironmentPart(settings));

            var both = SimulatedAgent.Read(AgentSettings.CreateClaudeCode(settings));
            Assert.Equal(new[] { ".mcp.json", "settings.json" }, both.Keys);
            Assert.Equal(settings.CertificatePath, ((Dictionary<string, object>)((Dictionary<string, object>)both["settings.json"])["env"])["NODE_EXTRA_CA_CERTS"]);
            Assert.True(((Dictionary<string, object>)both[".mcp.json"]).ContainsKey("mcpServers"));
        }

        [Fact]
        public void TheGeneralFormHasEveryValue()
        {
            var settings = Load();
            settings.AgentAddress = System.Net.IPAddress.Parse("192.168.1.35");
            var values = AgentSettings.GetGeneral(settings).ToDictionary(v => v.Key, v => v.Value);
            Assert.Equal("https://192.168.1.35:" + _agentPort + "/mcp", values["Address"]);
            Assert.Equal(("Authorization", "Bearer " + settings.Token.Text, settings.Token.Text), (values["Header field"], values["Header value"], values["Token"]));
            Assert.Equal(settings.CertificatePath, values["Certificate file"]);
            using (var certificate = new System.Security.Cryptography.X509Certificates.X509Certificate2(values["Certificate file"]))
            {
                Assert.False(certificate.HasPrivateKey);
                Assert.Equal(certificate.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256), values["Certificate SHA-256"].Replace(":", ""));
            }
        }
    }
}

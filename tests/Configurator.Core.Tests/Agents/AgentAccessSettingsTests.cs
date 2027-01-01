using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using Configurator.Core.Agents;
using Configurator.Core.Bridging;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.Core.Tests.Agents
{
    /// <summary>What the program remembers about the access of agents (specs/008-mcp-server/data-model.md).</summary>
    public class AgentAccessSettingsTests : TemporaryFolder
    {
        private static readonly IPAddress Other = IPAddress.Parse("192.168.1.35");

        private string SettingsPath => Path.Combine(Folder, ProgramSettings.FileName);
        private string CertificatePath => Path.Combine(Folder, "ConfiguratorAgent.pem");
        private AgentAccessSettings Load() => ProgramSettings.Load(SettingsPath).Agents;

        private void AssertDefaults(AgentAccessSettings settings)
        {
            Assert.Equal((AgentFunctions.None, AgentConnectionKind.Direct, IPAddress.Loopback, 47505), (settings.Functions, settings.Kind, settings.Address, settings.Port));
            Assert.Equal((null, 47503, false), (settings.BridgeHost, settings.BridgePort, settings.IsNoticeAccepted));
            Assert.Equal((Path.Combine(Folder, "agent"), Path.Combine(Folder, "agent-log")), (settings.Folder, settings.LogFolder));
            Assert.Null(settings.Token);
            Assert.Null(settings.Identity);
            Assert.Null(settings.BridgeKey);
        }

        private AgentAccessSettings Fill()
        {
            var settings = Load();
            settings.Functions = AgentFunctions.Search | AgentFunctions.Read;
            settings.Kind = AgentConnectionKind.Bridge;
            (settings.Address, settings.Port) = (Other, 50123);
            (settings.BridgeHost, settings.BridgePort, settings.BridgeKey) = ("bridge.example.com", 50124, RouterKey.Create());
            settings.KeepsBridgeKey = true;
            (settings.Folder, settings.LogFolder, settings.IsNoticeAccepted) = (Path.Combine(Folder, "Цех = 3"), Path.Combine(Folder, "log"), true);
            Assert.True(settings.Prepare());
            return settings;
        }

        [Fact]
        public void NothingIsPermittedAtFirst()
        {
            AssertDefaults(Load());
            Assert.Empty(Directory.GetFiles(Folder));
        }

        [Fact]
        public void RemembersEverything()
        {
            var before = Fill();
            var settings = Load();
            Assert.Equal((AgentFunctions.Search | AgentFunctions.Read, AgentConnectionKind.Bridge, Other, 50123), (settings.Functions, settings.Kind, settings.Address, settings.Port));
            Assert.Equal(("bridge.example.com", 50124, before.BridgeKey.Text), (settings.BridgeHost, settings.BridgePort, settings.BridgeKey.Text));
            Assert.Equal((Path.Combine(Folder, "Цех = 3"), Path.Combine(Folder, "log"), true), (settings.Folder, settings.LogFolder, settings.IsNoticeAccepted));
            Assert.Equal((before.Token.Text, before.Identity.Fingerprint), (settings.Token.Text, settings.Identity.Fingerprint));
            Assert.Equal(settings.Identity.Pem, File.ReadAllText(CertificatePath));

            var content = File.ReadAllText(SettingsPath);
            Assert.True(settings.Prepare());
            Assert.Equal(content, File.ReadAllText(SettingsPath));

            // The other kind of connection keeps its settings (FR-008).
            settings.Kind = AgentConnectionKind.Direct;
            Assert.True(settings.KeepsBridgeKey);
            settings.KeepsBridgeKey = false;
            Assert.True(settings.Prepare());
            // For this run it is still there.
            Assert.Equal(before.BridgeKey.Text, settings.BridgeKey.Text);
            Assert.False(Load().KeepsBridgeKey);
            Assert.Equal((AgentConnectionKind.Direct, "bridge.example.com", 50124, null, before.Token.Text), (Load().Kind, Load().BridgeHost, Load().BridgePort, Load().BridgeKey, Load().Token.Text));
        }

        /// <summary>Whether access was on is not known after a start (FR-001).</summary>
        [Fact]
        public void EveryLineIsKnown()
        {
            Fill();
            Assert.Equal(new[] { "address", "bridge-host", "bridge-key", "bridge-port", "folder", "functions", "identity", "kind", "log-folder", "notice", "port", "token" }.Select(n => "agent-" + n),
                File.ReadAllLines(SettingsPath).Select(l => l.Split('=')[0]));
        }

        [Fact]
        public void OtherLinesStay()
        {
            File.WriteAllText(SettingsPath, "key=AAAA\nlanguage=uk\nlater=1\nport=COM7\n");
            var settings = ProgramSettings.Load(SettingsPath);
            settings.Agents.Functions = AgentFunctions.Read;
            Assert.True(settings.Save());
            Assert.Equal("agent-functions=read\nkey=AAAA\nlanguage=uk\nlater=1\nport=COM7\n", File.ReadAllText(SettingsPath));
        }

        [Fact]
        public void SecretsAreOnlyEncrypted()
        {
            var settings = Fill();
            var content = File.ReadAllText(SettingsPath);
            foreach (var secret in new[] { Encoding.UTF8.GetBytes(settings.BridgeKey.Text), Encoding.UTF8.GetBytes(settings.Token.Text), settings.Identity.Key })
            {
                foreach (var file in new[] { content, File.ReadAllText(CertificatePath) })
                {
                    Assert.DoesNotContain(Encoding.UTF8.GetString(secret), file);
                    Assert.DoesNotContain(Convert.ToBase64String(secret).Substring(0, 20), file.Replace("\n", ""));
                }

                foreach (var line in content.Split('\n').Where(l => new[] { "agent-token", "agent-identity", "agent-bridge-key" }.Contains(l.Split('=')[0])))
                    Assert.DoesNotContain(BitConverter.ToString(secret), BitConverter.ToString(Convert.FromBase64String(line.Substring(line.IndexOf('=') + 1))));
            }
        }

        /// <summary>As for another user of Windows: what cannot be read is missing, and a new one is made. No secret can take the place of another one.</summary>
        [Theory]
        [InlineData("AAAA")]
        [InlineData("?")]
        [InlineData(null)]
        public void UnreadableSecretsAreMissing(string text)
        {
            var before = Fill();
            var lines = File.ReadAllLines(SettingsPath);
            text = text ?? lines.Single(l => l.StartsWith("agent-bridge-key=")).Substring("agent-bridge-key=".Length);
            File.WriteAllLines(SettingsPath, lines.Select(l => l.StartsWith("agent-token=") || l.StartsWith("agent-identity=") ? l.Split('=')[0] + "=" + text : l));
            var settings = Load();
            Assert.Null(settings.Token);
            Assert.Null(settings.Identity);
            Assert.Equal(before.BridgeKey.Text, settings.BridgeKey.Text);
            Assert.True(settings.Prepare());
            Assert.NotEqual(before.Token.Text, Load().Token.Text);
        }

        [Theory]
        [InlineData("agent-functions=all\nagent-kind=both\nagent-address=0.0.0.0\nagent-port=0\nagent-bridge-host=a b\nagent-bridge-port=65536\nagent-notice=1\nagent-folder=agent\nagent-log-folder=x")]
        [InlineData("agent-functions=\nagent-kind=\nagent-address=8.8.8.8\nagent-port=x\nagent-bridge-host=https://x\nagent-bridge-port=-1\nagent-notice=\nagent-folder=C:|\nagent-log-folder=:")]
        [InlineData("agent-address=::1\nagent-functions=Read\nagent-kind=Bridge")]
        [InlineData("\0\u0001garbage\n===\n=x\nagent-")]
        public void UnusableValuesGiveDefaults(string content)
        {
            File.WriteAllText(SettingsPath, content);
            AssertDefaults(Load());
        }

        [Fact]
        public void KnownFunctionsAreKept()
        {
            File.WriteAllText(SettingsPath, "agent-functions=write change-files later interfaces files");
            Assert.Equal(AgentFunctions.Write | AgentFunctions.ChangeFiles | AgentFunctions.Interfaces | AgentFunctions.Files, Load().Functions);
        }

        [Theory]
        [InlineData("8.8.8.8")]
        [InlineData("0.0.0.0")]
        [InlineData("::1")]
        public void AddressesOfTheInternetAreRefused(string address)
        {
            Assert.Throws<ArgumentException>(() => Load().Address = IPAddress.Parse(address));
            Assert.False(AgentAccessSettings.TryParseAddress(address, out _));
        }

        [Fact]
        public void PortsHaveLimits()
        {
            foreach (var port in new[] { 0, 65536, -1 })
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => Load().Port = port);
                Assert.Throws<ArgumentOutOfRangeException>(() => Load().BridgePort = port);
            }
        }

        /// <summary>An agent must not be able to change a description (FR-036b).</summary>
        [Fact]
        public void TheFolderIsApartFromTheDescriptions()
        {
            var settings = Load();
            foreach (var folder in new[] { "devices", "devices\\", "DEVICES", "devices\\new", "agent\\..\\devices", ".", "devices\\..", ".." })
            {
                Assert.False(settings.IsFolderAllowed(Path.Combine(Folder, folder)), folder);
                Assert.Throws<ArgumentException>(() => settings.Folder = Path.Combine(Folder, folder));
            }

            foreach (var folder in new[] { "", "agent", "C:", "\\x", null })
                Assert.False(settings.IsFolderAllowed(folder), folder);
            foreach (var folder in new[] { "devices2", "new\\devices", "agent" })
                Assert.True(settings.IsFolderAllowed(Path.Combine(Folder, folder)), folder);
            // Written into the file by hand.
            File.WriteAllText(SettingsPath, "agent-folder=" + Path.Combine(Folder, "devices"));
            AssertDefaults(Load());
        }

        [Fact]
        public void AnotherAddressNeedsAnotherIdentity()
        {
            var settings = Load();
            Assert.True(settings.Prepare());
            var (first, token) = (settings.Identity.Fingerprint, settings.Token.Text);
            settings.Address = Other;
            Assert.True(settings.Prepare());
            Assert.NotEqual(first, settings.Identity.Fingerprint);
            Assert.Equal(new[] { IPAddress.Loopback, Other }, settings.Identity.Addresses);
            Assert.Equal((settings.Identity.Pem, token), (File.ReadAllText(CertificatePath), settings.Token.Text));
            var second = settings.Identity.Fingerprint;
            settings.Address = IPAddress.Loopback;
            Assert.True(settings.Prepare());
            Assert.Equal(second, settings.Identity.Fingerprint);
        }

        /// <summary>A program that looks for viruses holds it; what it has must not be lost.</summary>
        [Fact]
        public void AFileThatCannotBeReadIsNotWrittenOver()
        {
            Fill();
            var content = File.ReadAllText(SettingsPath);
            ProgramSettings settings;
            using (new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
                settings = ProgramSettings.Load(SettingsPath);
            AssertDefaults(settings.Agents);
            Assert.False(settings.Agents.Prepare());
            Assert.NotNull(settings.Agents.Token);
            Assert.False(settings.Save());
            Assert.Equal(content, File.ReadAllText(SettingsPath));
        }

        /// <summary>A write-protected stick: access is possible for this run.</summary>
        [Fact]
        public void WorksWithoutAFile()
        {
            Directory.CreateDirectory(SettingsPath);
            var settings = Load();
            Assert.False(settings.Prepare());
            Assert.NotNull(settings.Token);
            Assert.NotNull(settings.Identity);
        }

        /// <summary>The settings for the agent are made as in the bridge.</summary>
        [Fact]
        public void GivesTheSettingsForTheAgent()
        {
            IAgentPortSettings settings = Fill();
            Assert.Equal((Other, 50123, CertificatePath), (settings.AgentAddress, settings.AgentPort, settings.CertificatePath));
            Assert.Equal(((AgentAccessSettings)settings).Identity.Fingerprint, settings.Fingerprint);
            Assert.Contains(settings.Token.Text, AgentSettings.CreateServerPart(settings));
        }
    }
}

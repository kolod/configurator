using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Bridging;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.Core.Tests.Bridging
{
    /// <summary>The files of the bridge program (FR-020, FR-028, FR-031; data-model.md, research R-2).</summary>
    public class BridgeSettingsTests : TemporaryFolder
    {
        private static readonly IPAddress Other = IPAddress.Parse("192.168.1.35");

        private string SettingsPath => Path.Combine(Folder, BridgeSettings.FileName);
        private string CertificatePath => Path.Combine(Folder, "ConfiguratorBridge.pem");

        private static void AssertDefaults(BridgeSettings settings)
        {
            Assert.Equal((47503, 47504, IPAddress.Loopback, false), (settings.OuterPort, settings.AgentPort, settings.AgentAddress, settings.IsForwardingWanted));
            Assert.Equal((Environment.MachineName, null, null, null), (settings.Name, settings.Language, settings.Window, settings.ForwardingLeftBehind));
            Assert.Null(settings.Key);
            Assert.Null(settings.Token);
            Assert.Null(settings.Identity);
        }

        private BridgeSettings Fill()
        {
            var settings = BridgeSettings.Load(SettingsPath);
            (settings.Name, settings.OuterPort, settings.AgentPort, settings.AgentAddress) = ("Цех = 3", 50123, 50124, Other);
            (settings.IsForwardingWanted, settings.ForwardingLeftBehind, settings.Language, settings.Window) = (true, "http://192.168.1.1/x 50123", "uk", new WindowPlacement(-1900, 20, 400, 300, false));
            Assert.True(settings.Prepare());
            return settings;
        }

        [Fact]
        public void RemembersEverything()
        {
            AssertDefaults(BridgeSettings.Load(SettingsPath));
            var before = Fill();
            Assert.True(before.IsKeyNew);
            Assert.Equal(LostValidity.None, before.Lost);
            var settings = BridgeSettings.Load(SettingsPath);
            Assert.Equal(("Цех = 3", 50123, 50124, Other), (settings.Name, settings.OuterPort, settings.AgentPort, settings.AgentAddress));
            Assert.Equal((true, "http://192.168.1.1/x 50123", "uk", new WindowPlacement(-1900, 20, 400, 300, false)),
                (settings.IsForwardingWanted, settings.ForwardingLeftBehind, settings.Language, settings.Window));
            Assert.Equal((before.Key.Text, before.Token.Text, before.Identity.Fingerprint), (settings.Key.Text, settings.Token.Text, settings.Identity.Fingerprint));

            var content = File.ReadAllText(SettingsPath);
            Assert.True(settings.Prepare());
            Assert.Equal((false, LostValidity.None), (settings.IsKeyNew, settings.Lost));
            Assert.Equal(content, File.ReadAllText(SettingsPath));
        }

        /// <summary>The certificate file is public, and is all that an agent gets of the identity.</summary>
        [Fact]
        public void SecretsAreOnlyEncrypted()
        {
            var settings = Fill();
            var content = File.ReadAllText(SettingsPath);
            Assert.Equal(settings.Identity.Pem, File.ReadAllText(CertificatePath));
            Assert.Equal(new[] { SettingsPath, CertificatePath }.OrderBy(p => p), Directory.GetFiles(Folder).OrderBy(p => p));
            foreach (var secret in new[] { Encoding.UTF8.GetBytes(settings.Key.Text), Encoding.UTF8.GetBytes(settings.Token.Text), settings.Identity.Key })
            {
                foreach (var file in new[] { content, settings.Identity.Pem })
                {
                    Assert.DoesNotContain(Encoding.UTF8.GetString(secret), file);
                    Assert.DoesNotContain(Convert.ToBase64String(secret).Substring(0, 40 < secret.Length ? 40 : 20), file.Replace("\n", ""));
                }

                // Nor in what is encoded.
                foreach (var line in content.Split('\n').Where(l => l.StartsWith("key=") || l.StartsWith("token=") || l.StartsWith("identity=")))
                    Assert.DoesNotContain(BitConverter.ToString(secret), BitConverter.ToString(Convert.FromBase64String(line.Substring(line.IndexOf('=') + 1))));
            }
        }

        [Theory]
        [InlineData("")]
        [InlineData("\0\u0001garbage\n===\n=x\nport")]
        [InlineData("port=0\nagent-port=65536\nagent-address=0.0.0.0\nforward=1\nname= \nlanguage=xx\nwindow=1 2 3\nkey=1234\ntoken=?\nidentity=")]
        [InlineData("port=4x\nagent-port=-1\nagent-address=8.8.8.8\nforward=Yes\nkey=AAAA\ntoken=AAAA\nidentity=AAAA")]
        [InlineData("agent-address=::1")]
        [InlineData("agent-address=localhost")]
        public void UnusableValuesGiveDefaults(string content)
        {
            File.WriteAllText(SettingsPath, content);
            AssertDefaults(BridgeSettings.Load(SettingsPath));
        }

        /// <summary>The two ports have to differ, also when only one of them stands in the file.</summary>
        [Theory]
        [InlineData("port=50123\nagent-port=50123")]
        [InlineData("port=47504")]
        [InlineData("agent-port=47503")]
        public void EqualPortsAreNotUsed(string content)
        {
            File.WriteAllText(SettingsPath, content);
            AssertDefaults(BridgeSettings.Load(SettingsPath));
        }

        /// <summary>One secret cannot be put in the place of another one, and what another user has encrypted cannot be read.</summary>
        [Fact]
        public void UnreadableSecretsAreReplacedAndItIsTold()
        {
            var before = Fill();
            var lines = File.ReadAllLines(SettingsPath);
            var sealedKey = lines.Single(l => l.StartsWith("key=")).Substring(4);
            File.WriteAllLines(SettingsPath, lines.Select(l => l.StartsWith("token=") ? "token=" + sealedKey : l));
            var settings = BridgeSettings.Load(SettingsPath);
            Assert.Null(settings.Token);
            Assert.Equal(before.Key.Text, settings.Key.Text);
            Assert.Equal(LostValidity.Unreadable, settings.Lost);
            Assert.True(settings.Prepare());
            Assert.Equal(LostValidity.Unreadable, settings.Lost);
            Assert.NotEqual(before.Token.Text, settings.Token.Text);
            Assert.Equal(before.Identity.Fingerprint, settings.Identity.Fingerprint);
            // Only once.
            Assert.Equal(LostValidity.None, BridgeSettings.Load(SettingsPath).Lost);
        }

        [Fact]
        public void AnotherAddressNeedsAnotherIdentity()
        {
            var settings = BridgeSettings.Load(SettingsPath);
            settings.Prepare();
            var first = settings.Identity.Fingerprint;
            settings.AgentAddress = Other;
            Assert.True(settings.Prepare());
            Assert.Equal(LostValidity.OtherAddress, settings.Lost);
            Assert.NotEqual(first, settings.Identity.Fingerprint);
            Assert.Equal(new[] { IPAddress.Loopback, Other }, settings.Identity.Addresses);
            Assert.Equal(settings.Identity.Pem, File.ReadAllText(CertificatePath));

            // Going back does not.
            settings = BridgeSettings.Load(SettingsPath);
            settings.AgentAddress = IPAddress.Loopback;
            Assert.True(settings.Prepare());
            Assert.Equal((LostValidity.None, IPAddress.Loopback), (settings.Lost, BridgeSettings.Load(SettingsPath).AgentAddress));
        }

        [Fact]
        public void AMovedProgramIsNoticed()
        {
            var before = Fill();
            var folder = Directory.CreateDirectory(Path.Combine(Folder, "new")).FullName;
            File.Copy(SettingsPath, Path.Combine(folder, BridgeSettings.FileName));
            var settings = BridgeSettings.Load(Path.Combine(folder, BridgeSettings.FileName));
            Assert.True(settings.Prepare());
            Assert.Equal((LostValidity.Moved, before.Token.Text), (settings.Lost, settings.Token.Text));
            Assert.Equal(before.Identity.Pem, File.ReadAllText(Path.Combine(folder, "ConfiguratorBridge.pem")));
            Assert.Equal(LostValidity.None, BridgeSettings.Load(Path.Combine(folder, BridgeSettings.FileName)).Lost);
        }

        /// <summary>For the command line: the settings of the window stay as they are, and are not used.</summary>
        [Fact]
        public void OneRunUsesOnlyTheSecretsOfTheFile()
        {
            File.WriteAllText(SettingsPath, "agent-port=50124\nlater=1\nname=Hall 7\nport=50123\n");
            var settings = new BridgeSettings { AgentPort = 50200 };
            Assert.True(settings.Prepare(SettingsPath, false));
            Assert.Equal((null, false), (settings.Key, settings.IsKeyNew));
            Assert.Equal((47503, 50200, Environment.MachineName, CertificatePath), (settings.OuterPort, settings.AgentPort, settings.Name, settings.CertificatePath));
            Assert.True(File.Exists(CertificatePath));

            var second = new BridgeSettings();
            Assert.True(second.Prepare(SettingsPath, true));
            Assert.True(second.IsKeyNew);
            Assert.Equal(settings.Token.Text, second.Token.Text);
            var third = new BridgeSettings();
            Assert.True(third.Prepare(SettingsPath, true));
            Assert.Equal((false, second.Key.Text), (third.IsKeyNew, third.Key.Text));
            Assert.Equal(new[] { "agent-port=50124", "later=1", "name=Hall 7", "port=50123" },
                File.ReadAllLines(SettingsPath).Where(l => !new[] { "key", "token", "identity", "certificate-path" }.Contains(l.Split('=')[0])).OrderBy(l => l));
        }

        /// <summary>For example on a write-protected stick. Not fatal, but it is told.</summary>
        [Fact]
        public void WorksWithoutAccessToTheFiles()
        {
            Directory.CreateDirectory(SettingsPath);
            var settings = BridgeSettings.Load(SettingsPath);
            Assert.False(settings.Prepare());
            Assert.All(new object[] { settings.Key, settings.Token, settings.Identity }, Assert.NotNull);
            using (var host = new BridgeHost(settings, new BridgeAccess { IsLocal = true }))
                Assert.NotNull(host);
            Assert.False(new BridgeSettings().Prepare());
        }

        /// <summary>Another program holds the file: nothing in it may be lost.</summary>
        [Fact]
        public void AFileThatCannotBeReadIsNotReplaced()
        {
            Fill();
            var content = File.ReadAllText(SettingsPath);
            using (new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.False(BridgeSettings.SaveKey(SettingsPath, RouterKey.Create()));
                Assert.False(BridgeSettings.SaveToken(SettingsPath, AgentToken.Create()));
            }

            BridgeSettings window, run = new BridgeSettings();
            using (new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                window = BridgeSettings.Load(SettingsPath);
                Assert.False(run.Prepare(SettingsPath, true));
            }

            // It is free again, but its secrets are not known here.
            Assert.False(window.Prepare());
            Assert.Equal(content, File.ReadAllText(SettingsPath));
        }

        [Fact]
        public async Task AFileThatIsHeldForAMomentIsChanged()
        {
            Fill();
            var key = RouterKey.Create();
            Task<bool> saving;
            using (new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                saving = Task.Run(() => BridgeSettings.SaveKey(SettingsPath, key));
                Thread.Sleep(70);
            }

            Assert.True(await saving);
            var settings = BridgeSettings.Load(SettingsPath);
            Assert.Equal(key.Text, settings.Key.Text);
            Assert.NotNull(settings.Token);
        }

        [Fact]
        public void ACertificateFileThatWasChangedIsWrittenAgain()
        {
            var settings = Fill();
            File.WriteAllText(CertificatePath, "something else");
            Assert.True(BridgeSettings.Load(SettingsPath).Prepare());
            Assert.Equal(settings.Identity.Pem, File.ReadAllText(CertificatePath));
        }
    }
}

using System;
using System.Net;
using Configurator.Core.Bridging;
using Configurator.Core.Routing;
using Xunit;

namespace Configurator.Core.Tests.Bridging
{
    /// <summary>The arguments in "Command line" of contracts/bridge-program.md, as far as they exist (FR-033).</summary>
    public class BridgeCommandLineTests
    {
        private static BridgeCommandLine Parse(string arguments) => BridgeCommandLine.Parse(arguments.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));

        [Fact]
        public void TakesEveryArgument()
        {
            var line = BridgeCommandLine.Parse(new[] { "--name", " Hall\t3 ", "--language", "UK", "--agent-port", "50124", "--start", "--port", "50123" });
            Assert.Null(line.Mistake);
            Assert.Equal((BridgeCommand.Start, "Hall 3", "uk", 50123, 50124), (line.Command, line.Settings.Name, line.Settings.Language, line.Settings.OuterPort, line.Settings.AgentPort));
        }

        [Fact]
        public void HasDefaults()
        {
            var line = Parse("--start");
            Assert.Null(line.Mistake);
            var settings = line.Settings;
            Assert.Equal((47503, 47504, IPAddress.Loopback, false), (settings.OuterPort, settings.AgentPort, settings.AgentAddress, settings.IsForwardingWanted));
            Assert.Equal((Environment.MachineName, null, null, null), (settings.Name, settings.Language, settings.Key, settings.Token));
        }

        /// <summary>The options for the agent are the same as with "--start", so those of a start can simply stay.</summary>
        [Theory]
        [InlineData("claude-code", AgentKind.ClaudeCode)]
        [InlineData("general", AgentKind.General)]
        public void TakesTheKindOfTheAgent(string kind, AgentKind expected)
        {
            var line = Parse("--agent-settings " + kind + " --port 50123 --agent-port 50124 --name x --language de");
            Assert.Null(line.Mistake);
            Assert.Equal((BridgeCommand.AgentSettings, expected, 50124), (line.Command, line.AgentKind, line.Settings.AgentPort));
        }

        [Fact]
        public void TheHelpStandsAlone()
        {
            Assert.Equal((BridgeCommand.Help, null), (Parse("--help").Command, Parse("--help").Mistake));
            Assert.Null(Parse("--language de --help").Mistake);
            foreach (var other in new[] { "--start", "--agent-settings general", "--port 5", "--name x" })
                Assert.Equal(BridgeMistakeKind.NotAlone, Parse("--help " + other).Mistake.Kind);
        }

        [Theory]
        [InlineData("", BridgeMistakeKind.NoCommand, null)]
        [InlineData("--port 50123", BridgeMistakeKind.NoCommand, null)]
        [InlineData("--start --agent-settings general", BridgeMistakeKind.BothCommands, null)]
        [InlineData("start", BridgeMistakeKind.Unknown, "start")]
        [InlineData("--Start", BridgeMistakeKind.Unknown, "--Start")]
        [InlineData("--start --port=5", BridgeMistakeKind.Unknown, "--port=5")]
        [InlineData("--start yes", BridgeMistakeKind.Unknown, "yes")]
        [InlineData("--start --start", BridgeMistakeKind.Twice, "--start")]
        [InlineData("--start --port 5 --port 5", BridgeMistakeKind.Twice, "--port")]
        [InlineData("--agent-settings", BridgeMistakeKind.NoValue, "--agent-settings")]
        [InlineData("--start --port --name x", BridgeMistakeKind.NoValue, "--port")]
        [InlineData("--agent-settings Claude", BridgeMistakeKind.WrongKind, "Claude")]
        [InlineData("--start --port 0", BridgeMistakeKind.WrongPort, "0")]
        [InlineData("--start --agent-port 65536", BridgeMistakeKind.WrongPort, "65536")]
        [InlineData("--start --port +5", BridgeMistakeKind.WrongPort, "+5")]
        [InlineData("--start --port 50123 --agent-port 50123", BridgeMistakeKind.SamePort, null)]
        [InlineData("--start --port 47504", BridgeMistakeKind.SamePort, null)]
        [InlineData("--start --language it", BridgeMistakeKind.WrongLanguage, "it")]
        public void FindsTheMistake(string arguments, BridgeMistakeKind kind, string text)
        {
            var mistake = Parse(arguments).Mistake;
            Assert.NotNull(mistake);
            Assert.Equal((kind, text), (mistake.Kind, mistake.Text));
        }

        [Fact]
        public void AnEmptyNameIsNoName()
        {
            Assert.Equal(BridgeMistakeKind.NoValue, BridgeCommandLine.Parse(new[] { "--start", "--name", "\u0001 " }).Mistake.Kind);
            Assert.Equal(BridgeMistakeKind.NoValue, BridgeCommandLine.Parse(new[] { "--start", "--name", "" }).Mistake.Kind);
        }

        /// <summary>Wherever a secret stands, no message repeats it.</summary>
        [Fact]
        public void SecretsAreRefusedAndNotRepeated()
        {
            var (key, token) = (RouterKey.Create().Text, AgentToken.Create().Text);
            foreach (var arguments in new[]
            {
                new[] { "--start", "--key", key }, new[] { "--start", "--key=" + key }, new[] { "--start", "--token", token }, new[] { "--token=" + token }, new[] { key }, new[] { token },
                new[] { "--start", "--port", token }, new[] { "--start", "--language", key.ToLowerInvariant() }, new[] { "--wrong", "--agent-settings", token }
            })
            {
                var mistake = BridgeCommandLine.Parse(arguments).Mistake;
                Assert.Equal((BridgeMistakeKind.VisibleSecret, null), (mistake.Kind, mistake.Text));
            }
        }

        [Fact]
        public void AMistakeIsToldInTheWantedLanguage()
        {
            Assert.Equal("de", Parse("--wrong --language de").Settings.Language);
            Assert.Null(Parse("--language xx").Settings.Language);
        }
    }
}

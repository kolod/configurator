using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Configurator.App.Localization;
using Configurator.Core.Bridging;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Bridging;
using Configurator.Core.Tests.Routing;
using Xunit;

namespace Configurator.Bridge.Tests
{
    /// <summary>"Command line" in contracts/bridge-program.md. Nothing here waits on an address that others can reach.</summary>
    [Collection(nameof(AppText))]
    public class CommandLineTests : TemporaryFolder, IDisposable
    {
        private readonly StringWriter _output = new StringWriter();
        private readonly StringWriter _error = new StringWriter();
        private readonly ManualResetEvent _end = new ManualResetEvent(false);
        private readonly int _port = TestRouter.GetFreePort();
        private readonly int _agentPort = TestRouter.GetFreePort();
        private int _created;

        /// <summary>Null without any.</summary>
        private SimulatedInternetRouter _router;

        public CommandLineTests() => AppText.SetLanguage("en");

        private string SettingsPath => Path.Combine(Folder, BridgeSettings.FileName);
        private string Output => Read(_output);
        private string Error => Read(_error);

        private static string Read(StringWriter writer)
        {
            lock (writer)
                return writer.ToString();
        }

        /// <summary>The lines about states, without their times.</summary>
        private string[] States => Regex.Matches(Output, @"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d (.*?)\r$", RegexOptions.Multiline).Cast<Match>().Select(m => m.Groups[1].Value).ToArray();

        private int Run(params string[] arguments) => new CommandLine(new LockedWriter(_output), new LockedWriter(_error), SettingsPath, settings =>
        {
            Interlocked.Increment(ref _created);
            return LocalBridge.CreateHost(settings, TimeSpan.Zero, _router);
        }).Run(arguments, _end);

        private string[] Ports => new[] { "--port", _port.ToString(), "--agent-port", _agentPort.ToString() };

        private Task<int> Start(params string[] arguments)
        {
            var task = TestRouter.Run(() => Run(new[] { "--start" }.Concat(Ports).Concat(arguments).ToArray()));
            TestRouter.Wait(() => task.IsCompleted || States.Length > 0);
            Assert.False(task.IsCompleted, Error);
            return task;
        }

        /// <summary>What an agent gets from the program, and nothing else.</summary>
        private SimulatedAgent Connect()
        {
            _output.GetStringBuilder().Clear();
            Assert.Equal(CommandLine.Success, Run("--agent-settings", "claude-code", "--agent-port", _agentPort.ToString()));
            var both = SimulatedAgent.Read(Output);
            var json = new JavaScriptSerializer();
            return SimulatedAgent.Create(json.Serialize(both[".mcp.json"]), json.Serialize(both["settings.json"]));
        }

        [Fact]
        public void ExplainsItself()
        {
            Assert.Equal(CommandLine.Success, Run("--help"));
            Assert.StartsWith("Configurator MCP bridge ", Output);
            Assert.Contains("  ConfiguratorBridge --start [--port 47503]", Output);
            // Every argument has its line.
            foreach (var name in typeof(BridgeCommandLine).GetFields().Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()))
                Assert.Matches("(?m)^  " + name + " +\\w", Output);
            Assert.All(BridgeCommandLine.Kinds, k => Assert.Contains(k, Output));
            Assert.Equal(("", 0), (Error, _created));
        }

        /// <summary>One for each kind; the others are in BridgeCommandLineTests.</summary>
        [Theory]
        [InlineData("--start --ports", "Unknown argument: --ports")]
        [InlineData("--start --key 7K2M", "A key or a token cannot be an argument, because other programs can see it.")]
        [InlineData("--start --port 5 --port 5", "--port is given twice.")]
        [InlineData("--start --port", "A value is missing after --port.")]
        [InlineData("--port 5", "Either --start or --agent-settings is needed.")]
        [InlineData("--start --agent-settings general", "--start and --agent-settings exclude each other.")]
        [InlineData("--help --start", "--help can be used only alone or together with --language.")]
        [InlineData("--start --port 0", "“0” is not a network port.")]
        [InlineData("--start --port 5 --agent-port 5", "--port and --agent-port must be different ports.")]
        [InlineData("--agent-settings x", "“x” is not one of the kinds claude-code, general.")]
        [InlineData("--start --language it", "“it” is not one of the languages en, uk, de, fr, es, ja.")]
        public void WrongArgumentsOpenNothing(string arguments, string expected)
        {
            Assert.Equal(CommandLine.WrongArguments, Run(arguments.Split(' ')));
            Assert.StartsWith(expected, Error);
            Assert.Contains("Usage:", Error);
            Assert.DoesNotContain("7K2M", Error);
            Assert.Equal(("", 0), (Output, _created));
            Assert.Empty(Directory.GetFileSystemEntries(Folder));
        }

        /// <summary>FR-009: also if no forwarding is wanted.</summary>
        [Fact]
        public async Task AForwardingLeftBehindIsRemovedAndTold()
        {
            using (_router = new SimulatedInternetRouter())
            {
                _router.LeaveBehind(SettingsPath);
                var task = Start();
                TestRouter.Wait(() => Error.Contains(" A port forwarding without an end that an earlier run had left is gone from the internet router."));
                Assert.Empty(_router.Entries);
                _end.Set();
                Assert.Equal(CommandLine.Success, await task);
            }
        }

        /// <summary>The whole way: an MCP server with the key that is shown, and an agent with the settings that are written out.</summary>
        [Fact]
        public async Task AnAgentUsesATool()
        {
            var task = Start("--name", "Office 2");
            Assert.True(RouterKey.TryParse(Regex.Match(Output, "^New key: (.*?)\r$", RegexOptions.Multiline).Groups[1].Value, out var key));
            Assert.Contains($"Agents on this computer use https://127.0.0.1:{_agentPort}/mcp. “ConfiguratorBridge --agent-settings claude-code --agent-port {_agentPort}” writes their settings.", Output);
            Assert.Contains("Ctrl+C ends the program.", Output);
            Assert.Equal(new[] { "Waiting for an MCP server on network port " + _port }, States);
            Assert.Throws<RefusedException>(() => new SimulatedServer(_port, RouterKey.Create()));
            Assert.Throws<RefusedException>(() => new SimulatedServer(_port, RouterKey.Create()));
            using (var server = new SimulatedServer(_port, key, c => McpServer.Answer(c, "s", l => { })))
            {
                Assert.Equal(("Office 2", CommandLine.GetVersion()), (server.BridgeName, server.BridgeVersion));
                TestRouter.Wait(() => States.Length == 2);
                Assert.Equal("Connected with Hall 3 (127.0.0.1)", States[1]);
                using (var agent = Connect())
                {
                    Assert.Equal("s", agent.Ask("POST", "{\"jsonrpc\":\"2.0\",\"id\":0,\"method\":\"initialize\",\"params\":{}}")["Mcp-Session-Id"]);
                    var answer = agent.Ask("POST", "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"wait_and_echo\",\"arguments\":{\"text\":\"abc\"}}}", "Mcp-Session-Id: s\r\n");
                    Assert.Contains("\"Echo: abc\"", answer.Text);
                }
            }

            TestRouter.Wait(() => States.Length == 1);
            _end.Set();
            Assert.Equal(CommandLine.Success, await task);
            Assert.Equal(new[] { "Waiting for an MCP server on network port " + _port, "Stopped" }, States);
            // Who tries again and again is told once.
            Assert.Matches(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d 127\.0\.0\.1 was refused: The key is different\.\r\n$", Error);
            Assert.DoesNotContain(key.Text, Error);
        }

        /// <summary>The secrets are made once, and nothing else in the file of the window is used or changed.</summary>
        [Fact]
        public void KeepsKeyAndTokenInTheSettings()
        {
            File.WriteAllText(SettingsPath, "agent-port=50124\nlanguage=xx\nname=Hall 7\n");
            _end.Set();
            // Without a key there would be nobody who tells it.
            Assert.Equal(CommandLine.Success, Run("--agent-settings", "general"));
            Assert.Contains("Address: https://127.0.0.1:47504/mcp\r\n", Output);
            Assert.Null(BridgeSettings.Load(SettingsPath).Key);
            for (var i = 0; i < 2; i++)
                Assert.Equal(CommandLine.Success, Run(new[] { "--start" }.Concat(Ports).ToArray()));
            Assert.Single(Regex.Matches(Output, "New key").Cast<Match>());
            var settings = BridgeSettings.Load(SettingsPath);
            Assert.Contains("New key: " + settings.Key.Text, Output);
            Assert.Contains("Token: " + settings.Token.Text, Output);
            Assert.Equal((50124, "Hall 7", ""), (settings.AgentPort, settings.Name, Error));
        }

        [Fact]
        public void APortInUseIsAFailure()
        {
            var other = new TcpListener(IPAddress.Loopback, _agentPort) { ExclusiveAddressUse = true };
            other.Start();
            Assert.Equal(CommandLine.Failure, Run(new[] { "--start" }.Concat(Ports).ToArray()));
            Assert.Equal("The port for the agent is used by another program. Choose another one and take the settings for the agent over again.\r\n", Error);
            Assert.Empty(States);
            other.Stop();
        }

        /// <summary>For example on a write-protected stick: the bridge works, but settings that nobody can keep are not given.</summary>
        [Fact]
        public async Task TellsThatNothingCanBeKept()
        {
            Directory.CreateDirectory(SettingsPath);
            Assert.Equal(CommandLine.Failure, Run("--agent-settings", "claude-code"));
            Assert.Equal("", Output);
            Assert.StartsWith("Key, token and certificate cannot be kept, because this folder cannot be written to: " + Folder, Error);
            _error.GetStringBuilder().Clear();
            var task = Start();
            Assert.StartsWith("Key, token and certificate cannot be kept", Error);
            Assert.Contains("New key: ", Output);
            _end.Set();
            Assert.Equal(CommandLine.Success, await task);
        }

        [Fact]
        public void TellsThatTheSettingsOfTheAgentAreNotValidAnyMore()
        {
            _end.Set();
            Run(new[] { "--start" }.Concat(Ports).ToArray());
            File.WriteAllText(SettingsPath, Regex.Replace(File.ReadAllText(SettingsPath), "(?m)^token=.*$", "token=AAAA"));
            Assert.Equal(("", CommandLine.Success), (Error, Run(new[] { "--start" }.Concat(Ports).ToArray())));
            Assert.StartsWith("The token and the certificate could not be read", Error);
        }

        /// <summary>A console stands still while something is marked in it, for example by a click.</summary>
        [Fact]
        public async Task AConsoleThatStandsStillDoesNotStopTheBridge()
        {
            var task = Start();
            var settings = BridgeSettings.Load(SettingsPath);
            using (var isStill = new ManualResetEventSlim())
            using (var goesOn = new ManualResetEventSlim())
            {
                var mark = TestRouter.Run(() =>
                {
                    lock (_output)
                    {
                        isStill.Set();
                        return goesOn.Wait(30000);
                    }
                });
                TestRouter.Wait(() => isStill.IsSet);
                using (new SimulatedServer(_port, settings.Key))
                using (var agent = SimulatedAgent.Create(AgentSettings.CreateServerPart(settings).Replace(":47504/", $":{_agentPort}/"), AgentSettings.CreateEnvironmentPart(settings)))
                    Assert.Equal(200, agent.Ask("POST", "{}").Status);
                Assert.False(mark.IsCompleted);
                goesOn.Set();
                Assert.True(await mark);
            }

            _end.Set();
            Assert.Equal(CommandLine.Success, await task);
            Assert.Equal("Stopped", States.Last());
        }

        public new void Dispose()
        {
            _end.Set();
            base.Dispose();
        }

        /// <summary>The bridge writes on its threads while the test reads.</summary>
        private sealed class LockedWriter : StringWriter
        {
            private readonly StringWriter _writer;
            public LockedWriter(StringWriter writer) => _writer = writer;

            public override void WriteLine(string value)
            {
                lock (_writer)
                    _writer.WriteLine(value);
            }
        }
    }
}

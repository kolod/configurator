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
        [InlineData("--start --key 7K2M", "A key or a token cannot be an argument, because other programs can see it. Write a key into a file and use --key-file.")]
        [InlineData("--start --port 5 --port 5", "--port is given twice.")]
        [InlineData("--start --port", "A value is missing after --port.")]
        [InlineData("--port 5", "Either --start or --agent-settings is needed.")]
        [InlineData("--start --agent-settings general", "--start and --agent-settings exclude each other.")]
        [InlineData("--help --start", "--help can be used only alone or together with --language.")]
        [InlineData("--start --port 0", "“0” is not a network port.")]
        [InlineData("--start --port 5 --agent-port 5", "--port and --agent-port must be different ports.")]
        [InlineData("--start --agent-address 8.8.8.8", "“8.8.8.8” is not an address of a computer in a local network,")]
        [InlineData("--new-key --show-key", "--new-key can be used only alone or together with --language.")]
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

        /// <summary>FR-003, FR-007 and FR-011: the warning at each start, and every change once.</summary>
        [Fact]
        public async Task TheForwardingIsTold()
        {
            using (_router = new SimulatedInternetRouter())
            {
                var warning = "While the bridge runs, the internet router will let calls from the whole internet reach the port for the MCP server.";
                Assert.StartsWith(warning, AppText.Get("Forward_Question"));
                var task = Start("--forward");
                Assert.StartsWith(warning, Error);
                TestRouter.Wait(() => States.Length == 3);
                Assert.Equal(new[]
                {
                    "Waiting for an MCP server on network port " + _port, "The internet router is being asked for the port forwarding …",
                    "Over the internet the MCP server calls 203.0.113.7:" + _port
                }, States);
                await End(task);
                Assert.Empty(_router.Entries);

                _router.AllowsOnlyUnlimited = true;
                task = Start("--forward");
                TestRouter.Wait(() => States.Length == 3);
                Assert.EndsWith(". The internet router allows only a port forwarding without an end. It is removed when the bridge stops, or at the next start of the program.", States[2]);
                await End(task);

                _router.Refuse = (action, port) => action == "AddPortMapping" ? 606 : 0;
                task = Start("--forward");
                TestRouter.Wait(() => Error.Contains($" The internet router does not allow the port forwarding. For calls from the internet, forward TCP port {_port} to this computer by hand"));
                Assert.False(task.IsCompleted);
                await End(task);

                // Not wanted, no warning, nothing sent.
                var searches = _router.Searches;
                await End(Start());
                Assert.Equal(("", searches), (Error, _router.Searches));
            }

            async Task End(Task<int> task)
            {
                _end.Set();
                Assert.Equal(CommandLine.Success, await task);
                _end.Reset();
                if (!Error.Contains("internet"))
                    return;
                _output.GetStringBuilder().Clear();
                _error.GetStringBuilder().Clear();
            }
        }

        /// <summary>FR-021. The address is not one of this computer, so nothing is opened to the network of whoever runs the tests.</summary>
        [Fact]
        public void AnotherAddressForAgentsIsWarnedOf()
        {
            Assert.Equal(CommandLine.Failure, Run("--start", "--port", "47504", "--agent-port", "47503", "--agent-address", "10.255.254.253"));
            Assert.StartsWith("With the address 10.255.254.253 the agent port can be reached by every computer in the local network.", Error);
            Assert.EndsWith("This computer does not have the address for the agent any more. Choose another one.\r\n", Error);
            var command = Regex.Match(Output, "Agents on this computer and in the local network use https://10\\.255\\.254\\.253:47503/mcp\\. “ConfiguratorBridge (.*?)” writes their settings\\.").Groups[1].Value;
            Assert.Equal("--agent-settings claude-code --agent-port 47503 --port 47504 --agent-address 10.255.254.253", command);
            _output.GetStringBuilder().Clear();
            Assert.Equal(CommandLine.Success, Run(command.Split(' ')));
            Assert.Contains("https://10.255.254.253:47503/mcp", Output);
        }

        [Fact]
        public void KeyAndTokenAreShownAndReplaced()
        {
            Assert.Equal(CommandLine.Failure, Run("--show-key"));
            Assert.Equal(("", "There is no key yet. --new-key makes one.\r\n"), (Output, Error));
            Assert.Empty(Directory.GetFileSystemEntries(Folder));
            Run("--agent-settings", "general");
            var before = BridgeSettings.Load(SettingsPath);
            _output.GetStringBuilder().Clear();

            Assert.Equal(CommandLine.Success, Run("--new-key"));
            Assert.Equal(CommandLine.Success, Run("--show-key"));
            var key = BridgeSettings.Load(SettingsPath).Key.Text;
            Assert.Equal(key + "\r\n" + key + "\r\n", Output);
            _output.GetStringBuilder().Clear();
            Assert.Equal(CommandLine.Success, Run("--new-token"));
            var after = BridgeSettings.Load(SettingsPath);
            Assert.Equal((after.Token.Text + "\r\n", key), (Output, after.Key.Text));
            Assert.NotEqual(before.Token.Text, after.Token.Text);
            // The agent trusts the same certificate as before.
            Assert.Equal(AgentSettings.CreateEnvironmentPart(before), AgentSettings.CreateEnvironmentPart(after));
            Assert.Equal(0, _created);
        }

        /// <summary>A key that nobody keeps would be of no use.</summary>
        [Fact]
        public void ANewKeyThatCannotBeKeptIsNotShown()
        {
            Directory.CreateDirectory(SettingsPath);
            foreach (var command in new[] { "--new-key", "--new-token" })
                Assert.Equal(CommandLine.Failure, Run(command));
            Assert.Equal("", Output);
            Assert.StartsWith("Key, token and certificate cannot be kept", Error);
        }

        [Fact]
        public async Task TheKeyCanComeFromAFile()
        {
            var (path, key) = (Path.Combine(Folder, "key.txt"), RouterKey.Create());
            Assert.Equal(CommandLine.Failure, Run("--start", "--key-file", path));
            Assert.Equal("The file with the key cannot be read: " + path + "\r\n", Error);
            File.WriteAllText(path, "abc\r\n" + key.Text);
            Assert.Equal(CommandLine.Failure, Run("--start", "--key-file", path));
            Assert.EndsWith("The first line of the file is not a valid key: " + path + "\r\n", Error);
            Assert.Equal(("", 0), (Output, _created));

            Run("--new-key");
            var kept = Output;
            File.WriteAllText(path, key.Text + "\r\nof hall 3");
            var task = Start("--key-file", path);
            using (var server = new SimulatedServer(_port, key))
                Assert.NotNull(server.BridgeName);
            _end.Set();
            Assert.Equal(CommandLine.Success, await task);
            Assert.DoesNotContain(key.Text, Output);
            // That of the settings stays.
            Assert.Equal(kept, BridgeSettings.Load(SettingsPath).Key.Text + "\r\n");
        }

        /// <summary>The note about a forwarding does not bring the former key back.</summary>
        [Fact]
        public async Task AKeyMadeWhileTheBridgeRunsStays()
        {
            using (_router = new SimulatedInternetRouter { AllowsOnlyUnlimited = true })
            {
                var task = Start("--forward");
                TestRouter.Wait(() => States.Length == 3);
                Assert.Equal(CommandLine.Success, Run("--new-key"));
                var key = BridgeSettings.Load(SettingsPath).Key.Text;
                _end.Set();
                Assert.Equal(CommandLine.Success, await task);
                var settings = BridgeSettings.Load(SettingsPath);
                Assert.Equal((key, null), (settings.Key.Text, settings.ForwardingLeftBehind));
                Assert.Contains("\n" + key + "\r\n", Output);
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

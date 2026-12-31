using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Configurator.App.Localization;
using Configurator.Core.Bridging;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Bridging;
using Configurator.Core.Tests.Routing;
using Configurator.Router;
using Xunit;

namespace Configurator.Bridge.Tests
{
    /// <summary>The command line in processes with consoles of their own, as a script uses it (user story 5, SC-008).</summary>
    // Not beside tests with network ports: a process started here inherits them and keeps them open.
    [Collection(nameof(AppText))]
    public class ConsoleTests : TemporaryFolder
    {
        private const int Limit = 30000;
        private static readonly string TestProgramPath = new Uri(typeof(TestProgram).Assembly.CodeBase).LocalPath;
        private readonly int _port = TestRouter.GetFreePort();
        private readonly int _agentPort = TestRouter.GetFreePort();

        private static Process Start(string program, string arguments, SimulatedInternetRouter router = null)
        {
            var start = new ProcessStartInfo(program, arguments)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8, RedirectStandardError = true,
                StandardErrorEncoding = Encoding.UTF8
            };
            if (router != null)
                start.EnvironmentVariables[TestProgram.RouterVariable] = router.SearchPort.ToString();
            return Process.Start(start);
        }

        internal static async Task<(int Code, string Output, string Error)> Run(string program, string arguments)
        {
            using (var process = Start(program, arguments))
                return await Finish(process);
        }

        private static async Task<(int Code, string Output, string Error)> Finish(Process process)
        {
            try
            {
                var output = process.StandardOutput.ReadToEndAsync();
                var error = process.StandardError.ReadToEndAsync();
                Assert.True(await Task.Run(() => process.WaitForExit(Limit)));
                return (process.ExitCode, await output, await error);
            }
            finally
            {
                if (!process.HasExited)
                    process.Kill();
            }
        }

        internal static bool IsOpen(int port) => IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(l => l.Port == port);

        private string SettingsPath => Path.Combine(Folder, BridgeSettings.FileName);

        private Task<(int Code, string Output, string Error)> Run(string arguments) => Run(TestProgramPath, $"run \"{Folder}\" {arguments}");

        /// <summary>A bridge whose ports are open.</summary>
        private Process StartBridge(string arguments, SimulatedInternetRouter router = null)
        {
            var process = Start(TestProgramPath, $"run \"{Folder}\" --start --port {_port} --agent-port {_agentPort} {arguments}", router);
            Assert.True(SpinWait.SpinUntil(() => process.HasExited || IsOpen(_agentPort), Limit));
            Assert.True(IsOpen(_port));
            return process;
        }

        private static async Task Send(Process process, uint reason) => Assert.Equal(0, (await Run(TestProgramPath, $"{TestProgram.Send} {process.Id} {reason}")).Code);

        /// <summary>What a script does: a key and settings from the output, a tool, the end, and the exit code.</summary>
        [Fact]
        public async Task AScriptUsesATool()
        {
            var made = await Run("--new-key");
            Assert.Equal((0, ""), (made.Code, made.Error));
            Assert.True(RouterKey.TryParse(made.Output.TrimEnd(), out var key));
            Assert.Equal((0, key.Text + "\r\n", ""), await Run("--show-key"));
            var settings = await Run($"--agent-settings claude-code --agent-port {_agentPort}");
            Assert.Equal((0, ""), (settings.Code, settings.Error));
            using (var process = StartBridge("--language ja --name \"Büro 2\""))
            {
                var end = Finish(process);
                var answer = await LocalBridge.Run(() =>
                {
                    using (var server = new SimulatedServer(_port, key, c => McpServer.Answer(c, "s", l => { })))
                    {
                        Assert.Equal("Büro 2", server.BridgeName);
                        var parts = SimulatedAgent.Read(settings.Output);
                        var json = new System.Web.Script.Serialization.JavaScriptSerializer();
                        using (var agent = SimulatedAgent.Create(json.Serialize(parts[".mcp.json"]), json.Serialize(parts["settings.json"])))
                        {
                            agent.Ask("POST", "{\"jsonrpc\":\"2.0\",\"id\":0,\"method\":\"initialize\",\"params\":{}}");
                            return agent.Ask("POST", "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"wait_and_echo\",\"arguments\":{\"text\":\"abc\"}}}",
                                "Mcp-Session-Id: s\r\n").Text;
                        }
                    }
                });
                Assert.Contains("\"Echo: abc\"", answer);
                await Send(process, NativeMethods.ControlC);
                var result = await end;
                Assert.Equal((0, ""), (result.Code, result.Error));
                // The key was there already, and the output is UTF-8.
                Assert.DoesNotContain(key.Text, result.Output);
                Assert.Contains(" " + string.Format(AppText.GetTable("ja")["State_Waiting"], _port) + "\r\n", result.Output);
                Assert.EndsWith(" " + AppText.GetTable("ja")["State_Stopped"] + "\r\n", result.Output);
            }
        }

        /// <summary>Acceptance scenario 2.</summary>
        [Fact]
        public async Task AMistakeOpensAndWritesNothing()
        {
            using (var router = new SimulatedInternetRouter())
            using (var process = Start(TestProgramPath, $"run \"{Folder}\" --start --forward --port {_port} --agent-port {_agentPort} --agent-address 203.0.113.7 --language uk", router))
            {
                var result = await Finish(process);
                Assert.Equal((2, ""), (result.Code, result.Output));
                Assert.StartsWith(string.Format(AppText.GetTable("uk")["Argument_Address"], "203.0.113.7") + "\r\n", result.Error);
                Assert.Equal(0, router.Searches);
            }

            Assert.Empty(Directory.GetFileSystemEntries(Folder));
        }

        /// <summary>Acceptance scenario 4.</summary>
        [Theory]
        [InlineData(NativeMethods.ControlC)]
        [InlineData(NativeMethods.ControlBreak)]
        public async Task TheEndReleasesPortsAndForwarding(uint reason)
        {
            using (var router = new SimulatedInternetRouter())
            using (var process = StartBridge("--forward --language uk", router))
            {
                var end = Finish(process);
                TestRouter.Wait(() => router.Entries.ContainsKey(_port) && router.Calls.Last().StartsWith("GetExternal"));
                Assert.Equal(_port.ToString(), router.Entries[_port].Port);
                var watch = Stopwatch.StartNew();
                await Send(process, reason);
                var result = await end;
                Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(8));
                Assert.Empty(router.Entries);
                Assert.Equal(AppText.GetTable("uk")["Forward_Question"] + "\r\n", result.Error);
                Assert.EndsWith(" " + AppText.GetTable("uk")["State_Stopped"], result.Output.TrimEnd());
                Assert.Equal(0, result.Code);
                Assert.Equal(0, LocalBridge.CountKeys(process.Id));
            }

            Assert.False(IsOpen(_port) || IsOpen(_agentPort));
        }

        /// <summary>Windows gives only a few seconds. A console that can be closed needs a window, and so the shell.</summary>
        [Fact]
        public async Task ClosingTheConsoleReleasesPortsAndForwarding()
        {
            using (var router = new SimulatedInternetRouter())
            {
                Process process;
                Environment.SetEnvironmentVariable(TestProgram.RouterVariable, router.SearchPort.ToString());
                try
                {
                    process = Process.Start(new ProcessStartInfo(TestProgramPath, $"run \"{Folder}\" --start --forward --port {_port} --agent-port {_agentPort}")
                        { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden });
                }
                finally
                {
                    Environment.SetEnvironmentVariable(TestProgram.RouterVariable, null);
                }

                using (process)
                {
                    try
                    {
                        TestRouter.Wait(() => router.Entries.ContainsKey(_port));
                        // Whoever closes a console belongs to it for a moment and may be ended with it.
                        await Run(TestProgramPath, $"{TestProgram.Send} {process.Id} {NativeMethods.ConsoleClosed}");
                        Assert.True(process.WaitForExit(Limit));
                        Assert.Empty(router.Entries);
                        Assert.Equal(0, LocalBridge.CountKeys(process.Id));
                        Assert.False(IsOpen(_port) || IsOpen(_agentPort));
                    }
                    finally
                    {
                        if (!process.HasExited)
                            process.Kill();
                    }
                }
            }
        }

        /// <summary>What a killed bridge leaves: a forwarding that ends by itself or is noted, and keys that the next start
        /// of any bridge removes, also one of another test.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task AfterAnEndByForceTheNextStartCleansUp(bool isUnlimited)
        {
            using (var router = new SimulatedInternetRouter { AllowsOnlyUnlimited = isUnlimited })
            {
                int killed;
                using (var process = StartBridge("--forward", router))
                {
                    var end = Finish(process);
                    TestRouter.Wait(() => router.Entries.ContainsKey(_port));
                    killed = process.Id;
                    process.Kill();
                    await end;
                }

                Assert.False(IsOpen(_port) || IsOpen(_agentPort));
                Assert.Equal(isUnlimited ? "0" : "3600", router.Entries.Single().Value.Seconds);
                Assert.Equal(isUnlimited, BridgeSettings.Load(SettingsPath).ForwardingLeftBehind != null);

                // The unlimited one is removed also if none is wanted any more; the other one is taken over.
                var adds = router.Count("AddPortMapping");
                using (var process = StartBridge(isUnlimited ? "--language en" : "--forward --language en", router))
                {
                    var end = Finish(process);
                    TestRouter.Wait(() => isUnlimited ? router.Entries.IsEmpty : router.Count("AddPortMapping") > adds);
                    Assert.Equal(isUnlimited ? 0 : 1, router.Entries.Count);
                    Assert.Equal(0, LocalBridge.CountKeys(killed));
                    // Until it is told too.
                    await Task.Delay(500);
                    await Send(process, NativeMethods.ControlC);
                    var result = await end;
                    Assert.Equal(0, result.Code);
                    Assert.Equal(isUnlimited, result.Error.Contains(AppText.GetTable("en")["Forward_LeftRemoved"]));
                }

                Assert.Empty(router.Entries);
                Assert.Null(BridgeSettings.Load(SettingsPath).ForwardingLeftBehind);
            }
        }
    }
}

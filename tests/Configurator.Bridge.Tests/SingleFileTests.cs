using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Configurator.App.Localization;
using Configurator.Core.Bridging;
using Configurator.Core.Resources;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Bridging;
using Configurator.Core.Tests.Routing;
using Configurator.Router;
using Xunit;

namespace Configurator.Bridge.Tests
{
    /// <summary>The program as one file, and its command line in processes with consoles of their own (FR-031, FR-033).</summary>
    // Not beside tests with network ports: a process started here inherits them and keeps them open.
    [Collection(nameof(AppText))]
    public class SingleFileTests : TemporaryFolder
    {
        private const int Limit = 30000;
        private static readonly string BuiltProgram = new Uri(typeof(Program).Assembly.CodeBase).LocalPath;
        private static readonly string TestProgramPath = new Uri(typeof(TestProgram).Assembly.CodeBase).LocalPath;

        private static Process Start(string program, string arguments) => Process.Start(new ProcessStartInfo(program, arguments)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8, RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8
        });

        private static async Task<(int Code, string Output, string Error)> Run(string program, string arguments)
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

        /// <summary>The program needs no other file, and writes only its settings and the certificate beside it.</summary>
        [Fact]
        public async Task WorksFromAnEmptyFolder()
        {
            var program = Path.Combine(Directory.CreateDirectory(Path.Combine(Folder, "empty folder")).FullName, "ConfiguratorBridge.exe");
            File.Copy(BuiltProgram, program);
            string[] GetFiles() => Directory.GetFileSystemEntries(Path.GetDirectoryName(program)).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray();

            foreach (var language in TextTables.Languages)
            {
                var expected = string.Format(AppText.GetTable(language)["Usage"], "ConfiguratorBridge", BridgeSettings.FileName) + "\r\n";
                var help = await Run(program, "--help --language " + language);
                Assert.Equal((0, ""), (help.Code, help.Error));
                Assert.EndsWith("\r\n" + expected, help.Output);
                Assert.Equal((2, "", string.Format(AppText.GetTable(language)["Argument_Port"], "abc") + "\r\n" + expected), await Run(program, "--start --port abc --language " + language));
            }

            Assert.Equal(new[] { "ConfiguratorBridge.exe" }, GetFiles());
            var result = await Run(program, "--agent-settings claude-code");
            Assert.Equal((0, ""), (result.Code, result.Error));
            Assert.Equal(new[] { ".mcp.json", "settings.json" }, SimulatedAgent.Read(result.Output).Keys);
            Assert.Equal(new[] { "ConfiguratorBridge.exe", BridgeSettings.FileName, "ConfiguratorBridge.pem" }, GetFiles());
        }

        /// <summary>Started by the shell of Windows without arguments, as with a double click: a window, and no open port.</summary>
        [Fact]
        public async Task ShowsItsWindow()
        {
            var home = Directory.CreateDirectory(Path.Combine(Folder, "empty folder")).FullName;
            var program = Path.Combine(home, "ConfiguratorBridge.exe");
            File.Copy(BuiltProgram, program);
            var wereOpen = (IsOpen(BridgeSettings.DefaultOuterPort), IsOpen(BridgeSettings.DefaultAgentPort));
            using (var process = Process.Start(new ProcessStartInfo(program) { UseShellExecute = true, WorkingDirectory = home }))
            {
                try
                {
                    var titles = TextTables.Languages.Select(l => AppText.GetTable(l)["AppName"]).ToList();
                    for (var i = 0; i < 600 && !process.HasExited && !titles.Contains(process.MainWindowTitle); i++)
                    {
                        await Task.Delay(50);
                        process.Refresh();
                    }

                    Assert.Contains(process.MainWindowTitle, titles);
                    Assert.Equal(wereOpen, (IsOpen(BridgeSettings.DefaultOuterPort), IsOpen(BridgeSettings.DefaultAgentPort)));
                    Assert.True(process.CloseMainWindow());
                    Assert.True(process.WaitForExit(10000));
                    Assert.Equal(0, process.ExitCode);
                }
                finally
                {
                    if (!process.HasExited)
                        process.Kill();
                }
            }

            Assert.Equal(new[] { "ConfiguratorBridge.exe", BridgeSettings.FileName, "ConfiguratorBridge.pem" },
                Directory.GetFileSystemEntries(home).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal));
            Assert.NotNull(BridgeSettings.Load(Path.Combine(home, BridgeSettings.FileName)).Key);
        }

        [Theory]
        [InlineData(NativeMethods.ControlC)]
        [InlineData(NativeMethods.ControlBreak)]
        public async Task EndsByTheKeyboard(uint reason)
        {
            var (port, agentPort) = (TestRouter.GetFreePort(), TestRouter.GetFreePort());
            using (var process = Start(TestProgramPath, $"run \"{Folder}\" --start --port {port} --agent-port {agentPort} --language uk"))
            {
                var end = Finish(process);
                Assert.True(System.Threading.SpinWait.SpinUntil(() => process.HasExited || IsOpen(agentPort), Limit));
                Assert.True(IsOpen(port));
                Assert.Equal(0, (await Run(TestProgramPath, $"{TestProgram.Send} {process.Id} {reason}")).Code);
                var result = await end;
                Assert.Equal((0, ""), (result.Code, result.Error));
                Assert.EndsWith(" " + AppText.GetTable("uk")["State_Stopped"], result.Output.TrimEnd());
            }

            Assert.False(IsOpen(port) || IsOpen(agentPort));
        }

        private static bool IsOpen(int port) => System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(l => l.Port == port);

        [Fact]
        public void IsSmall() => Assert.InRange(new FileInfo(BuiltProgram).Length, 1, 5 * 1024 * 1024);

        /// <summary>Principle IV of the constitution, and research R-13 of feature 004.</summary>
        [Fact]
        public void TheManifestAsksForNoRights()
        {
            var content = Encoding.ASCII.GetString(File.ReadAllBytes(BuiltProgram));
            Assert.Contains("level=\"asInvoker\"", content);
            Assert.Contains(">true</dpiAware>", content);
            Assert.Contains(">detached</consoleAllocationPolicy>", content);
        }

#if !DEBUG
        /// <summary>Its folder often has the name of the user.</summary>
        [Fact]
        public void DoesNotTellWhereItWasBuilt() => Assert.DoesNotMatch(@"[A-Za-z]:\\[^\0]*\.pdb", Encoding.ASCII.GetString(File.ReadAllBytes(BuiltProgram)));
#endif

        /// <summary>The bridge knows nothing about devices (FR-029).</summary>
        [Fact]
        public void ContainsNoDescriptions() =>
            Assert.DoesNotContain(typeof(Program).Assembly.GetManifestResourceNames(), n => n.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase));
    }
}

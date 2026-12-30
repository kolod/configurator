using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Configurator.App.Localization;
using Configurator.Core.Resources;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Archives;
using Xunit;

namespace Configurator.Router.Tests
{
    /// <summary>The command line in processes with consoles of their own (acceptance scenarios 1, 3 and 4 of user story 4).</summary>
    // Not beside tests with network ports: a process started here inherits them and keeps them open.
    [Collection(nameof(AppText))]
    public class ConsoleTests : TemporaryFolder
    {
        private const int Limit = 30000;
        private static readonly string BuiltProgram = new Uri(typeof(Program).Assembly.CodeBase).LocalPath;
        private static readonly string TestProgramPath = new Uri(typeof(TestProgram).Assembly.CodeBase).LocalPath;

        private string StatesPath => Path.Combine(Folder, "states.txt");
        private string[] States => File.Exists(StatesPath) ? ReadShared(StatesPath).Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries) : new string[0];

        private static string ReadShared(string path)
        {
            using (var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
                return reader.ReadToEnd();
        }

        private static ProcessStartInfo Redirected(string program, string arguments) => new ProcessStartInfo(program, arguments)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8, RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8
        };

        private static async Task<(int Code, string Output, string Error)> Run(string program, string arguments)
        {
            using (var process = Process.Start(Redirected(program, arguments)))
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

        /// <summary>Whoever closes a console belongs to it for a moment and may be ended with it.</summary>
        private static async Task Send(Process process, uint reason)
        {
            var result = await Run(TestProgramPath, $"{TestProgram.Send} {process.Id} {reason}");
            Assert.True(result.Code == 0 || reason == NativeMethods.ConsoleClosed, result.ToString());
        }

        private string GetArguments(string kind, string arguments) => $"{kind} \"{Folder}\" {arguments}";

        private void WaitForState(RouterState state) => Assert.True(SpinWait.SpinUntil(() => States.LastOrDefault() == state.ToString(), Limit));

        [Theory]
        [InlineData(NativeMethods.ControlC)]
        [InlineData(NativeMethods.ControlBreak)]
        public async Task EndsByTheKeyboard(uint reason)
        {
            using (var process = Process.Start(Redirected(TestProgramPath, GetArguments("run", "--ports COM5 --listen --language uk"))))
            {
                var end = Finish(process);
                WaitForState(RouterState.Waiting);
                await Send(process, reason);
                var result = await end;
                Assert.Equal((0, ""), (result.Code, result.Error));
                Assert.Matches("^\\S+ \\S+ " + AppText.GetTable("uk")["State_Stopped"] + "$", result.Output.TrimEnd().Split('\n').Last());
            }

            Assert.Equal(new[] { "Waiting", "Stopped" }, States);
        }

        [Fact]
        public async Task ASecondTimeEndsAtOnce()
        {
            using (var process = Process.Start(Redirected(TestProgramPath, GetArguments(TestProgram.Hanging, "--ports COM5 --listen"))))
            {
                var end = Finish(process);
                WaitForState(RouterState.Waiting);
                await Send(process, NativeMethods.ControlC);
                WaitForState(RouterState.Stopped);
                Assert.False(process.WaitForExit(500));
                await Send(process, NativeMethods.ControlC);
                Assert.NotEqual(0, (await end).Code);
            }
        }

        [Fact]
        public async Task ClosingTheConsoleReleasesEverything()
        {
            using (var process = Process.Start(new ProcessStartInfo(TestProgramPath, GetArguments("run", "--ports COM5 --listen")) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden }))
            {
                try
                {
                    WaitForState(RouterState.Waiting);
                    await Send(process, NativeMethods.ConsoleClosed);
                    Assert.True(process.WaitForExit(Limit));
                    Assert.Equal(new[] { "Waiting", "Stopped" }, States);
                    // After 5 s Windows would have ended it by force.
                    Assert.InRange(process.ExitTime - File.GetLastWriteTime(StatesPath), TimeSpan.FromSeconds(-1), TimeSpan.FromSeconds(4));
                }
                finally
                {
                    if (!process.HasExited)
                        process.Kill();
                }
            }
        }

        [Fact]
        public async Task ARedirectedOutputHasEveryLanguage()
        {
            foreach (var language in TextTables.Languages)
            {
                var expected = string.Format(AppText.GetTable(language)["Usage"], "ConfiguratorRouter", RouterSettings.FileName);
                var help = await Run(BuiltProgram, "--help --language " + language);
                Assert.Equal((0, ""), (help.Code, help.Error));
                Assert.EndsWith("\r\n" + expected + "\r\n", help.Output);
                var mistake = await Run(BuiltProgram, "--list 1 --language " + language);
                Assert.Equal((2, "", string.Format(AppText.GetTable(language)["Argument_Unknown"], "1") + "\r\n" + expected + "\r\n"), mistake);
            }
        }

        /// <summary>For example started by a service or a program with a window.</summary>
        [Fact]
        public async Task ARedirectedOutputNeedsNoConsole()
        {
            var result = await Run(TestProgramPath, GetArguments(TestProgram.WithoutConsole, "--help --language ja"));
            Assert.Equal((0, ""), (result.Code, result.Error));
            Assert.Contains(AppText.GetTable("ja")["AppName"], result.Output);
        }

        [Fact]
        public async Task TheConsoleKeepsItsCodePage()
        {
            var arguments = GetArguments(TestProgram.CodePage, $"\"{BuiltProgram}\"");
            using (var process = Process.Start(new ProcessStartInfo(TestProgramPath, arguments) { UseShellExecute = false, CreateNoWindow = true }))
            {
                Assert.True(await Task.Run(() => process.WaitForExit(Limit)));
                Assert.Equal(437, process.ExitCode);
            }
        }

        /// <summary>The output is the file with the key; the settings file is beside the program.</summary>
        [Fact]
        public async Task MakesAKey()
        {
            var program = Path.Combine(Folder, "ConfiguratorRouter.exe");
            File.Copy(BuiltProgram, program);
            var result = await Run(program, "--new-key");
            Assert.Equal((0, ""), (result.Code, result.Error));
            Assert.True(RouterKey.TryParse(result.Output.TrimEnd(), out var key));
            Assert.Equal("key=" + key.Text + "\n", File.ReadAllText(Path.Combine(Folder, RouterSettings.FileName)));
        }
    }
}

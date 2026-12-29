using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Configurator.App.Localization;
using Configurator.Core.Resources;
using Configurator.Core.Tests.Archives;
using Xunit;

namespace Configurator.Router.Tests
{
    public class SingleFileTests : TemporaryFolder
    {
        private static readonly string BuiltProgram = new Uri(typeof(Program).Assembly.CodeBase).LocalPath;

        private static async Task<(int Code, string Output, string Error)> Run(string program, string arguments = "")
        {
            using (var process = Process.Start(new ProcessStartInfo(program, arguments)
            {
                UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(program), CreateNoWindow = true,
                RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8, RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8
            }))
            {
                try
                {
                    var error = process.StandardError.ReadToEndAsync();
                    var output = await process.StandardOutput.ReadToEndAsync();
                    Assert.True(process.WaitForExit(30000));
                    return (process.ExitCode, output.TrimStart('\uFEFF'), (await error).TrimStart('\uFEFF'));
                }
                finally
                {
                    if (!process.HasExited)
                        process.Kill();
                }
            }
        }

        /// <summary>The program needs no other file and leaves none (FR-022).</summary>
        [Fact]
        public async Task StartsFromAnEmptyFolder()
        {
            var home = Directory.CreateDirectory(Path.Combine(Folder, "empty folder")).FullName;
            var program = Path.Combine(home, "ConfiguratorRouter.exe");
            File.Copy(BuiltProgram, program);
            var result = await Run(program);
            Assert.Equal((0, ""), (result.Code, result.Error));
            Assert.Contains(TextTables.Languages, l => result.Output.StartsWith(AppText.GetTable(l)["AppName"], StringComparison.Ordinal));
            Assert.Equal(0, (await Run(program, "--list")).Code);
            Assert.Equal(new[] { "ConfiguratorRouter.exe" }, Directory.GetFileSystemEntries(home).Select(Path.GetFileName));
        }

        [Fact]
        public async Task ShellsGetTheExitCodeAndTheMistake()
        {
            var result = await Run(BuiltProgram, "--ports COM5 --listen abc");
            Assert.Equal((2, ""), (result.Code, result.Output));
            Assert.Contains(TextTables.Languages, l => result.Error.StartsWith(string.Format(AppText.GetTable(l)["Argument_Port"], "abc"), StringComparison.Ordinal));
            Assert.Equal(1, (await Run(BuiltProgram, "--ports NOPORT --listen")).Code);
        }

        [Fact]
        public void IsSmall() => Assert.InRange(new FileInfo(BuiltProgram).Length, 1, 5 * 1024 * 1024);

        /// <summary>Principle IV of the constitution, and research R-13.</summary>
        [Fact]
        public void TheManifestAsksForNoRights()
        {
            var content = Encoding.ASCII.GetString(File.ReadAllBytes(BuiltProgram));
            Assert.Contains("level=\"asInvoker\"", content);
            Assert.Contains(">true</dpiAware>", content);
            Assert.Contains(">detached</consoleAllocationPolicy>", content);
        }

        /// <summary>The router knows nothing about devices (FR-005).</summary>
        [Fact]
        public void ContainsNoDescriptions() =>
            Assert.DoesNotContain(typeof(Program).Assembly.GetManifestResourceNames(), n => n.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase));
    }
}

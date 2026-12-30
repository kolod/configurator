using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Configurator.App.Localization;
using Configurator.App.Tests;
using Configurator.Core.Resources;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Archives;
using Xunit;

namespace Configurator.Router.Tests
{
    // Not beside tests with network ports: a process started here inherits them and keeps them open.
    [Collection(nameof(AppText))]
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

        /// <summary>The program needs no other file, and writes only its settings (FR-022). Its window opens nothing by itself.</summary>
        [WindowFact]
        public async Task StartsFromAnEmptyFolder()
        {
            var home = Directory.CreateDirectory(Path.Combine(Folder, "empty folder")).FullName;
            var program = Path.Combine(home, "ConfiguratorRouter.exe");
            File.Copy(BuiltProgram, program);
            Assert.Equal(0, (await Run(program, "--list")).Code);
            Assert.Equal(new[] { "ConfiguratorRouter.exe" }, Directory.GetFileSystemEntries(home).Select(Path.GetFileName));

            // Started by the shell of Windows, as with a double click.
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

            Assert.Equal(new[] { "ConfiguratorRouter.exe", RouterSettings.FileName }, Directory.GetFileSystemEntries(home).Select(Path.GetFileName).OrderBy(n => n));
            Assert.NotNull(RouterSettings.Load(Path.Combine(home, RouterSettings.FileName)).Key);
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

#if !DEBUG
        /// <summary>Its folder often has the name of the user.</summary>
        [Fact]
        public void DoesNotTellWhereItWasBuilt() => Assert.DoesNotMatch(@"[A-Za-z]:\\[^\0]*\.pdb", Encoding.ASCII.GetString(File.ReadAllBytes(BuiltProgram)));
#endif

        /// <summary>The router knows nothing about devices (FR-005).</summary>
        [Fact]
        public void ContainsNoDescriptions() =>
            Assert.DoesNotContain(typeof(Program).Assembly.GetManifestResourceNames(), n => n.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase));
    }
}

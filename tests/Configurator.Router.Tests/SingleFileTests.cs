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

        /// <summary>The program needs no other file and leaves none (FR-022).</summary>
        [Fact]
        public async Task StartsFromAnEmptyFolder()
        {
            var home = Directory.CreateDirectory(Path.Combine(Folder, "empty folder")).FullName;
            var program = Path.Combine(home, "ConfiguratorRouter.exe");
            File.Copy(BuiltProgram, program);
            using (var process = Process.Start(new ProcessStartInfo(program)
            {
                UseShellExecute = false, WorkingDirectory = home, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8, CreateNoWindow = true
            }))
            {
                try
                {
                    var output = (await process.StandardOutput.ReadToEndAsync()).TrimStart('\uFEFF');
                    Assert.True(process.WaitForExit(30000));
                    Assert.Equal(0, process.ExitCode);
                    Assert.Contains(TextTables.Languages, l => output.StartsWith(AppText.GetTable(l)["AppName"], StringComparison.Ordinal));
                }
                finally
                {
                    if (!process.HasExited)
                        process.Kill();
                }
            }

            Assert.Equal(new[] { "ConfiguratorRouter.exe" }, Directory.GetFileSystemEntries(home).Select(Path.GetFileName));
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

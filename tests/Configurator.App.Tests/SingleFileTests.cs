using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.App.Tests
{
    [Collection(nameof(WindowTests))]
    public class SingleFileTests : TemporaryFolder
    {
        /// <summary>The program needs no other file, shows the file of the argument and writes only its settings (FR-043).</summary>
        [WindowFact]
        public void StartsFromAnEmptyFolder()
        {
            var home = Directory.CreateDirectory(Path.Combine(Folder, "empty folder")).FullName;
            var program = Path.Combine(home, "Configurator.exe");
            File.Copy(new Uri(typeof(Program).Assembly.CodeBase).LocalPath, program);
            WorkspaceFixtures.WritePanelFile(ArchivePath);
            // Without a warning, which would open a dialog.
            Assert.True(Core.Archives.ParameterArchive.Create(Path.Combine(Folder, "good.dpar"),
                System.Text.Encoding.UTF8.GetBytes(WorkspaceFixtures.Yaml), WorkspaceFixtures.Version()).Succeeded);
            var before = Directory.GetFiles(Folder);

            using (var process = Process.Start(new ProcessStartInfo(program, "\"" + Path.Combine(Folder, "good.dpar") + "\"") { UseShellExecute = false, WorkingDirectory = home }))
            {
                try
                {
                    var end = DateTime.UtcNow.AddSeconds(30);
                    while (!process.HasExited && !process.MainWindowTitle.StartsWith("good.dpar", StringComparison.Ordinal) && DateTime.UtcNow < end)
                    {
                        Thread.Sleep(50);
                        process.Refresh();
                    }

                    Assert.False(process.HasExited);
                    Assert.StartsWith("good.dpar", process.MainWindowTitle);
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

            Assert.Equal(new[] { "Configurator.exe", ProgramSettings.FileName }, Directory.GetFileSystemEntries(home).Select(Path.GetFileName).OrderBy(n => n));
            Assert.Equal(before, Directory.GetFiles(Folder));
        }
    }
}

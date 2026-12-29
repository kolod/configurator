using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Problems;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.Core.Tests.Workspaces
{
    [Collection(nameof(TimedTests))]
    public class WorkspaceFileTests : TemporaryFolder
    {
        private static Row Find(Workspace workspace, string name) => workspace.Rows.Rows.Single(r => r.ToString() == name);

        private static string Text(Workspace workspace, string name) => workspace.Values.Get(Find(workspace, name)).Text;

        private async Task<Workspace> OpenPanel()
        {
            WorkspaceFixtures.WritePanelFile(ArchivePath);
            var workspace = new Workspace();
            Assert.True((await workspace.Open(ArchivePath)).Succeeded);
            return workspace;
        }

        [Fact]
        public async Task ShowsTheLastVersion()
        {
            var workspace = await OpenPanel();
            Assert.Equal(3, workspace.Version.Number);
            Assert.Equal(3, workspace.File.Versions.Count);
            Assert.Equal("Simple", Text(workspace, "B1"));
            Assert.DoesNotContain(workspace.Rows.Rows, r => r.ToString() == "B2");
        }

        [Fact]
        public async Task ShowsAnotherVersion()
        {
            var workspace = await OpenPanel();
            var changes = new List<WorkspaceChange>();
            workspace.Changed += (sender, e) => changes.Add(e.Change);
            workspace.SelectVersion(1);
            Assert.Equal("after repair", workspace.Version.Comment);
            Assert.Equal("Expert", Text(workspace, "B1"));
            Assert.Contains(workspace.Rows.Rows, r => r.ToString() == "B2");
            workspace.SelectVersion(1);
            Assert.Equal(new[] { WorkspaceChange.Version }, changes);
            Assert.Throws<ArgumentOutOfRangeException>(() => workspace.SelectVersion(9));
        }

        [Fact]
        public async Task HiddenRowsStayShownInTheNextFile()
        {
            var workspace = await OpenPanel();
            workspace.Rows.ShowHidden = true;
            await workspace.Open(ArchivePath);
            Assert.True(Find(workspace, "B2").IsHidden);
        }

        [Fact]
        public async Task ShowsWhatIsMissingAndWhatIsUnknown()
        {
            WorkspaceFixtures.WritePanelFile(ArchivePath);
            var workspace = new Workspace { Language = "uk" };
            var result = await workspace.Open(ArchivePath);
            Assert.Equal("unknown-item", ArchiveFixtures.Codes(result.Problems));
            Assert.All(result.Problems, p => Assert.Equal(Severity.Warning, p.Severity));
            workspace.SelectVersion(2);
            Assert.False(workspace.Version.IsComplete);
            workspace.Rows.OpenAll();
            Assert.Equal(RowState.RawOnly, workspace.Values.Get(Find(workspace, "B1")).State);
            Assert.Equal("немає відповіді", Text(workspace, "M1[2]"));
            Assert.Equal(RowState.NotRead, workspace.Values.Get(Find(workspace, "B4")).State);
            Assert.Equal("77", Text(workspace, "OLD.9"));
            Assert.Same(Find(workspace, "OLD.9"), workspace.Rows.Rows.Last());
        }

        [Fact]
        public async Task AFileThatCannotBeOpenedLeavesTheOpenOne()
        {
            var workspace = await OpenPanel();
            var file = workspace.File;
            var rows = workspace.Rows;
            var changes = WorkspaceChange.None;
            workspace.Changed += (sender, e) => changes |= e.Change;

            var damaged = Path.Combine(Folder, "damaged.dpar");
            File.WriteAllText(damaged, "not a file of this program");
            var newer = Path.Combine(Folder, "newer.dpar");
            File.WriteAllBytes(newer, ArchiveFixtures.Zip(("device.yaml", Encoding.UTF8.GetBytes(WorkspaceFixtures.Yaml.Replace("format: 1", "format: 2"))),
                ("values/0001.json", new byte[] { 1 })));
            var several = Path.Combine(Folder, "several.dpar");
            File.WriteAllBytes(several, ArchiveFixtures.Zip(("device.yaml", Encoding.UTF8.GetBytes(WorkspaceFixtures.Yaml.Replace("access: read,", "access: maybe,").Replace("name: Decimals,", ""))),
                ("values/0001.json", new byte[] { 1 })));

            var result = await workspace.Open(damaged);
            Assert.False(result.Succeeded);
            Assert.Equal("not-an-archive", ArchiveFixtures.Codes(result.Problems));
            Assert.Equal("format-too-new", ArchiveFixtures.Codes((await workspace.Open(newer)).Problems));
            result = await workspace.Open(several);
            Assert.True(result.Problems.Count > 1);
            Assert.All(result.Problems, p => Assert.NotNull(p.Line));

            foreach (var path in new[] { Path.Combine(Folder, "missing.dpar"), Folder, "a|b", "" })
            {
                result = await workspace.Open(path);
                Assert.False(result.Succeeded);
                Assert.NotNull(result.Error);
                Assert.Empty(result.Problems);
            }

            Assert.Same(file, workspace.File);
            Assert.Same(rows, workspace.Rows);
            Assert.Equal(3, workspace.Version.Number);
            Assert.Equal(WorkspaceChange.State, changes);
            Assert.False(workspace.IsBusy);
        }

        [Fact]
        public async Task TellsWhatACommandNeeds()
        {
            var workspace = new Workspace();
            Assert.Equal(MissingStep.None, workspace.CanDo(WorkspaceCommand.Open));
            foreach (var command in new[] { WorkspaceCommand.SelectVersion, WorkspaceCommand.Search, WorkspaceCommand.ChangeRows })
                Assert.Equal(MissingStep.OpenFile, workspace.CanDo(command));
            Assert.Throws<InvalidOperationException>(() => workspace.SelectVersion(1));

            WorkspaceFixtures.WritePanelFile(ArchivePath);
            var whileBusy = MissingStep.None;
            Task second = null;
            workspace.Changed += (sender, e) =>
            {
                // The first message comes before the reading begins.
                if (second != null)
                    return;
                Assert.True(workspace.IsBusy);
                whileBusy = workspace.CanDo(WorkspaceCommand.Open);
                second = workspace.Open(ArchivePath);
            };
            await workspace.Open(ArchivePath);
            Assert.Equal(MissingStep.WaitForOperation, whileBusy);
            await Assert.ThrowsAsync<InvalidOperationException>(() => second);
            foreach (var command in new[] { WorkspaceCommand.Open, WorkspaceCommand.SelectVersion, WorkspaceCommand.Search, WorkspaceCommand.ChangeRows, WorkspaceCommand.Connect })
                Assert.Equal(MissingStep.None, workspace.CanDo(command));
        }

        [Fact]
        public void ALargeFileIsReadInThreeSecondsOutsideTheCallingThread()
        {
            WorkspaceFixtures.WriteLargeFile(ArchivePath);
            var best = Enumerable.Range(0, 3).Min(_ =>
            {
                var workspace = new Workspace();
                var watch = Stopwatch.StartNew();
                // Without a synchronization context the call returns as soon as the work is handed over.
                var opening = Task.Run(() =>
                {
                    SynchronizationContext.SetSynchronizationContext(null);
                    var task = workspace.Open(ArchivePath);
                    Assert.True(watch.ElapsedMilliseconds < 1000);
                    Assert.False(task.IsCompleted);
                    return task;
                });
                Assert.True(opening.GetAwaiter().GetResult().Succeeded);
                watch.Stop();
                Assert.Equal(50, workspace.File.Versions.Count);
                Assert.Equal(2020, workspace.Rows.Rows.Count);
                return watch.Elapsed;
            });
            Assert.True(best < TimeSpan.FromSeconds(3), best.ToString());
        }
    }
}

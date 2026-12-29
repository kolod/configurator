using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Workspaces;
using Xunit;
using static Configurator.Core.Tests.Workspaces.OnlineFixtures;

namespace Configurator.Core.Tests.Workspaces
{
    /// <summary>Story 4: versions, files and the device compared completely (FR-026 to FR-030, SC-005).</summary>
    public class CompareSourcesTests : TemporaryFolder
    {
        private readonly SimulatedDevice _device = DriveFixtures.Create();

        private string OtherPath => Path.Combine(Folder, "other.dpar");

        private async Task<Workspace> OpenPanel()
        {
            WorkspaceFixtures.WritePanelFile(ArchivePath);
            var workspace = new Workspace();
            Assert.True((await workspace.Open(ArchivePath)).Succeeded);
            return workspace;
        }

        private async Task<Workspace> StartWithDevice()
        {
            WriteDriveFile(ArchivePath, _device);
            var workspace = Create(_device);
            Assert.True((await workspace.Open(ArchivePath)).Succeeded);
            await Connect(workspace, Direct(workspace.GetProposal(null).Description));
            _device.Requests.Clear();
            return workspace;
        }

        private static ComparisonSource Source(Workspace workspace, int number) =>
            workspace.GetComparisonOffer().GetSources(null).Single(s => s.Version?.Number == number);

        private static void Compare(Workspace workspace, int first, int second) => workspace.Compare(Source(workspace, first), Source(workspace, second));

        private static string List(IEnumerable<Row> rows) => string.Join(" ", rows.Select(r => r.ToString()));

        private static RowResult ResultOf(Workspace workspace, string name)
        {
            workspace.Rows.OpenAll();
            return workspace.Values.Get(Find(workspace, name)).Result;
        }

        [Fact]
        public async Task TwoVersionsOfTheFile()
        {
            var workspace = await OpenPanel();
            Assert.Equal(MissingStep.Compare, workspace.CanDo(WorkspaceCommand.OnlyDifferences));
            Assert.Equal(MissingStep.Compare, workspace.CanDo(WorkspaceCommand.GoToDifference));
            var offer = workspace.GetComparisonOffer();
            Assert.Equal(new[] { 3, 2, 1 }, offer.GetSources(null).Select(s => s.Version.Number));
            Assert.Equal((3, 2), (offer.First.Version.Number, offer.Second.Version.Number));

            Compare(workspace, 1, 2);
            Assert.Equal(WorkspaceDisplay.Comparison, workspace.Display);
            Assert.Null(workspace.ComparisonProgress);
            Assert.Equal((3, 2), (workspace.Rows.Differences, workspace.Rows.NotComparable));
            Assert.Equal(RowResult.Different, ResultOf(workspace, "B1"));
            Assert.Equal(RowResult.OnlyFirst, ResultOf(workspace, "B4"));
            Assert.Equal(RowResult.NotComparable, ResultOf(workspace, "M1[2]"));
            Assert.Equal(RowResult.OnlySecond, ResultOf(workspace, "OLD.9"));
            Assert.Equal(RowResult.Equal, ResultOf(workspace, "CODE"));
            Assert.Equal(RowResult.None, ResultOf(workspace, "T"));

            workspace.Show(WorkspaceDisplay.Values);
            Assert.Null(workspace.FirstSource);
            Assert.Equal((0, 0), (workspace.Rows.Differences, workspace.Rows.NotComparable));
            Assert.Null(workspace.Values.SecondSource);
        }

        [Fact]
        public async Task OnlyDifferencesKeepsThemAndTheirParents()
        {
            var workspace = await OpenPanel();
            Assert.True(workspace.File.AddVersion(WorkspaceFixtures.Version(values: WorkspaceFixtures.PanelValues(("M1[3]", WorkspaceFixtures.Number(9)))), true).Succeeded);
            Assert.True((await workspace.Open(ArchivePath)).Succeeded);
            Compare(workspace, 1, 4);
            var parameter = workspace.Rows.Rows.Single(r => r.Number == "M1");
            Assert.False(parameter.IsOpen);
            Assert.Equal((1, 1), (parameter.Differences, parameter.Parent.Differences));
            workspace.Rows.OnlyDifferences = true;
            Assert.Equal("Motor M1 M1[3]", List(workspace.Rows.Rows));

            // Equal sources leave nothing; the number of rows that say nothing remains.
            Compare(workspace, 1, 2);
            Assert.True(workspace.Rows.OnlyDifferences);
            Assert.Equal(new[] { "B1", "B4", "OLD.9" }, workspace.Rows.Rows.Where(r => r.Key != null).Select(r => r.ToString()));
            Assert.Equal(2, workspace.Rows.NotComparable);

            // It ends with the comparison.
            workspace.SelectVersion(1);
            Assert.Equal(WorkspaceDisplay.Values, workspace.Display);
            Assert.False(workspace.Rows.OnlyDifferences);
            Assert.Contains(workspace.Rows.Rows, r => r.ToString() == "CODE");
        }

        /// <summary>The first source hides the parameter, but both values are different.</summary>
        [Fact]
        public async Task AHiddenRowThatDiffersIsShown()
        {
            var workspace = await OpenPanel();
            Assert.True(workspace.File.AddVersion(WorkspaceFixtures.Version(values: WorkspaceFixtures.PanelValues(("B1", WorkspaceFixtures.Number(0)), ("M2[1]", WorkspaceFixtures.Number(9)))), true).Succeeded);
            Assert.True((await workspace.Open(ArchivePath)).Succeeded);
            workspace.SelectVersion(3);
            workspace.Rows.OpenAll();
            Assert.DoesNotContain(workspace.Rows.Rows, r => r.ToString().StartsWith("M2", StringComparison.Ordinal));
            Compare(workspace, 3, 4);
            Assert.Equal(1, workspace.Rows.Differences);
            Assert.Contains(workspace.Rows.Rows, r => r.ToString() == "M2[1]");
            Assert.DoesNotContain(workspace.Rows.Rows, r => r.ToString() == "M2[2]");
        }

        [Fact]
        public async Task GoesToTheNextAndThePreviousDifference()
        {
            var workspace = await OpenPanel();
            Compare(workspace, 1, 2);
            var rows = workspace.Rows;
            rows.CloseAll();
            var found = new List<Row>();
            Row row = null;
            for (var i = 0; i < 4; i++)
                found.Add(row = rows.FindDifference(row, true));
            Assert.Equal("B1 B4 OLD.9 B1", List(found));
            Assert.All(found, r => Assert.Contains(r, rows.Rows));
            Assert.Equal("OLD.9", (row = rows.FindDifference(row, false)).ToString());
            Assert.Equal("B4", rows.FindDifference(row, false).ToString());
            // From a closed heading the first one is below it.
            Assert.Equal("B1", rows.FindDifference(rows.Rows.Single(r => r.ToString() == "Basic"), true).ToString());

            rows.Search("OLD");
            Assert.Equal("OLD.9", rows.FindDifference(null, true).ToString());
            rows.Search("CODE");
            Assert.Null(rows.FindDifference(null, true));
        }

        [Fact]
        public async Task AVersionOfASecondFileThatIsNotChanged()
        {
            var workspace = await OpenPanel();
            var revised = WorkspaceFixtures.Yaml.Replace("revision: 1", "revision: 2");
            var values = WorkspaceFixtures.PanelValues(("LIM", WorkspaceFixtures.Number(6)));
            var description = Describe(revised).Description;
            Assert.True(ParameterArchive.Create(OtherPath, System.Text.Encoding.UTF8.GetBytes(revised),
                new ValueVersion(description, ArchiveFixtures.Time, ValueOrigin.Device, "1", values,
                    new Dictionary<ItemKey, UnreadReason> { [ArchiveFixtures.Key("RST")] = UnreadReason.WriteOnly }), true).Succeeded);
            var before = (File.ReadAllBytes(OtherPath), File.GetLastWriteTimeUtc(OtherPath));

            var other = await workspace.OpenOther(OtherPath);
            Assert.Equal((true, false), (other.Result.Succeeded, other.IsOtherDevice));
            Assert.Equal(ArchivePath, workspace.File.Path);
            Assert.Equal(WorkspaceDisplay.Values, workspace.Display);
            var offer = workspace.GetComparisonOffer();
            Assert.Same(other.File, offer.Other);
            var second = offer.GetSources(offer.Other).Last();
            Assert.True(offer.HasOtherDescription(second));
            Assert.False(offer.HasOtherDescription(offer.First));
            workspace.Compare(Source(workspace, 1), second);
            workspace.Rows.OnlyDifferences = true;
            Assert.Equal("LIM", List(workspace.Rows.Rows.Where(r => r.Key != null)));
            Assert.Equal(before.Item1, File.ReadAllBytes(OtherPath));
            Assert.Equal(before.Item2, File.GetLastWriteTimeUtc(OtherPath));
        }

        [Fact]
        public async Task OtherFilesThatCannotBeCompared()
        {
            var workspace = await OpenPanel();
            WriteDriveFile(OtherPath, _device);
            var other = await workspace.OpenOther(OtherPath);
            Assert.True(other.IsOtherDevice);
            Assert.Null(other.File);
            var drive = new ComparisonSource(ParameterArchive.Open(OtherPath).Value, ParameterArchive.Open(OtherPath).Value.Versions[0]);
            Assert.Throws<ArgumentException>(() => workspace.Compare(Source(workspace, 1), drive));

            File.WriteAllText(OtherPath, "nothing");
            other = await workspace.OpenOther(OtherPath);
            Assert.Equal((false, false), (other.Result.Succeeded, other.IsOtherDevice));
            Assert.NotEmpty(other.Result.Problems);
            other = await workspace.OpenOther(Path.Combine(Folder, "missing.dpar"));
            Assert.NotNull(other.Result.Error);
            Assert.False(workspace.IsBusy);

            // The open file is no second one.
            other = await workspace.OpenOther(ArchivePath);
            Assert.Same(workspace.File, other.File);
            Assert.Null(workspace.GetComparisonOffer().Other);

            Assert.Throws<ArgumentException>(() => Compare(workspace, 1, 1));
            Assert.Throws<InvalidOperationException>(() => workspace.Compare(Source(workspace, 1), ComparisonSource.Device));
            Assert.Throws<ArgumentException>(() => workspace.Show(WorkspaceDisplay.Comparison));
        }

        [Fact]
        public async Task WithTheDeviceEverythingIsReadAndVisibleRowsComeFirst()
        {
            var workspace = await StartWithDevice();
            DriveFixtures.Set(_device, "F1.00", 99);
            DriveFixtures.Set(_device, "F0.07", 6000);
            workspace.Rows.OpenAll();
            var last = Find(workspace, "F0.10");
            var offer = workspace.GetComparisonOffer();
            Assert.Same(ComparisonSource.Device, offer.Second);
            workspace.SetVisible(new[] { last });
            workspace.Compare(offer.First, offer.Second);
            Assert.Equal(0, workspace.ComparisonProgress.Done);
            Assert.Equal((0, workspace.ComparisonProgress.Total), (workspace.Rows.Differences, workspace.Rows.NotComparable));
            Assert.True(workspace.Worker.RunNext());
            Assert.Equal(RowResult.Equal, workspace.Values.Get(last).Result);
            // This step read only the row and what is needed to show it.
            var register = DriveFixtures.Address(last.Item).Register;
            Assert.Contains(_device.Requests, r => r.Register <= register && register < r.Register + r.Value);
            Assert.True(_device.Requests.Count <= 2);

            // Rows that come into view overtake the others, and nothing unread is called equal.
            Assert.True(workspace.Worker.RunNext());
            var done = workspace.ComparisonProgress.Done;
            Assert.InRange(done, 2, workspace.ComparisonProgress.Total - 1);
            foreach (var row in workspace.Rows.Rows.Where(r => r.Item != null))
            {
                var value = workspace.Values.Get(row);
                if (value.Second.State == RowState.NotRead || value.Second.State == RowState.Unread || value.Second.State == RowState.Waiting)
                    Assert.Contains(value.Result, new[] { RowResult.NotComparable, RowResult.None });
            }

            var next = workspace.Rows.Rows.Last(r => r.Item != null && r.Item.Access != Access.Write && workspace.Values.Get(r).Second.State == RowState.NotRead);
            workspace.SetVisible(new[] { next });
            Assert.True(workspace.Worker.RunNext());
            Assert.NotEqual(RowState.Waiting, workspace.Values.Get(next).Second.State);

            Run(workspace);
            Assert.Null(workspace.ComparisonProgress);
            workspace.Rows.OnlyDifferences = true;
            Assert.Equal("F0.07 F1.00", List(workspace.Rows.Rows.Where(r => r.Key != null)));
            Assert.Empty(_device.Writes);

            // The same as the comparison of versions says.
            var read = workspace.Load("1");
            Run(workspace);
            Assert.Equal(new[] { "F0.07", "F1.00" }, VersionComparer.Compare(workspace.Description, workspace.Version, (await read).Version, ComparisonMode.Settings)
                .Where(d => d.Kind == DifferenceKind.Different).Select(d => d.Key.ToString()));
        }

        [Fact]
        public async Task WhatWasReadIsNotReadAgain()
        {
            var workspace = await StartWithDevice();
            var loading = workspace.Load("1");
            Run(workspace);
            await loading;
            _device.Requests.Clear();
            var offer = workspace.GetComparisonOffer();
            workspace.Compare(offer.First, offer.Second);
            Run(workspace);
            Assert.Empty(_device.Requests);

            // Reading again concerns the visible rows, also if they leave the view before.
            workspace.Rows.OpenAll();
            DriveFixtures.Set(_device, "F1.00", 99);
            workspace.SetVisible(FindAll(workspace, "F1.00"));
            workspace.ReadAgain();
            workspace.SetVisible(new Row[0]);
            Run(workspace);
            Assert.Equal(RowResult.Different, ResultOf(workspace, "F1.00"));
        }

        [Fact]
        public async Task ALossLeavesTheRestNotComparableAndConnectingAgainGoesOn()
        {
            var workspace = await StartWithDevice();
            var offer = workspace.GetComparisonOffer();
            workspace.Compare(offer.First, offer.Second);
            workspace.Worker.RunNext();
            workspace.CheckAdapter(new AdapterInfo[0]);
            Run(workspace);
            Assert.Equal(ConnectionState.Lost, workspace.Connection);
            Assert.Equal(WorkspaceDisplay.Comparison, workspace.Display);
            Assert.Null(workspace.ComparisonProgress);
            var open = workspace.Rows.NotComparable;
            Assert.True(open > 100);

            await Connect(workspace, workspace.LostRequest);
            Run(workspace);
            Assert.True(workspace.Rows.NotComparable < open);
            Assert.Null(workspace.ComparisonProgress);
            Assert.Equal(0, workspace.Rows.Differences);

            // Without the device this comparison has no second side.
            var disconnecting = workspace.Disconnect();
            Run(workspace);
            await disconnecting;
            Assert.Equal(WorkspaceDisplay.Values, workspace.Display);
        }

        [Fact]
        public async Task EndingTheComparisonEndsItsReading()
        {
            var workspace = await StartWithDevice();
            var offer = workspace.GetComparisonOffer();
            workspace.Compare(offer.First, offer.Second);
            workspace.Worker.RunNext();
            var requests = _device.Requests.Count;
            workspace.Show(WorkspaceDisplay.Values);
            Run(workspace);
            Assert.Equal(requests, _device.Requests.Count);
            Assert.Null(workspace.ComparisonProgress);
        }

        [Theory]
        [InlineData(SaveTarget.NewVersion, true)]
        [InlineData(SaveTarget.UpdateLast, false)]
        [InlineData(SaveTarget.NewFile, true)]
        public async Task SavingKeepsTheComparisonUnlessItsVersionIsDeleted(SaveTarget target, bool isKept)
        {
            var workspace = await StartWithDevice();
            var loading = workspace.Load("1");
            Run(workspace);
            await loading;
            var offer = workspace.GetComparisonOffer();
            workspace.Compare(offer.First, offer.Second);
            Assert.True((await workspace.Save(target, target == SaveTarget.NewFile ? OtherPath : null)).Succeeded);
            Assert.Equal(isKept, workspace.Display == WorkspaceDisplay.Comparison);
            Assert.Equal(isKept, workspace.FirstSource?.Version.Number == 1);
            Assert.Equal(isKept, workspace.Values.SecondSource != null);
        }

        /// <summary>The panel with a version 4, in which one setting and two diagnostic values are different.</summary>
        private async Task<Workspace> OpenPanelWithDiagnostics()
        {
            var workspace = await OpenPanel();
            Assert.True(workspace.File.AddVersion(WorkspaceFixtures.Version(values: WorkspaceFixtures.PanelValues(("LIM", WorkspaceFixtures.Number(6)),
                ("IO", WorkspaceFixtures.Number(9)), ("T", Configurator.Core.Values.RawValue.FromFloat(3)))), true).Succeeded);
            Assert.True((await workspace.Open(ArchivePath)).Succeeded);
            return workspace;
        }

        [Fact]
        public async Task TheModeOfTwoVersions()
        {
            var workspace = await OpenPanelWithDiagnostics();
            Assert.Equal(MissingStep.Compare, workspace.CanDo(WorkspaceCommand.SetComparisonMode));
            Assert.Throws<InvalidOperationException>(() => workspace.SetComparisonMode(ComparisonMode.Everything));
            Compare(workspace, 1, 4);
            Assert.Equal(MissingStep.None, workspace.CanDo(WorkspaceCommand.SetComparisonMode));
            Assert.Equal(ComparisonMode.Settings, workspace.ComparisonMode);
            Assert.Equal(1, workspace.Rows.Differences);
            // Both values are shown all the same.
            Assert.Equal(RowResult.None, ResultOf(workspace, "T"));
            Assert.Equal(("21.5", "3.0"), Texts("T"));
            var sources = (workspace.FirstSource, workspace.SecondSource);

            workspace.Rows.CloseAll();
            var open = List(workspace.Rows.Rows);
            workspace.SetComparisonMode(ComparisonMode.Everything);
            Assert.Equal(open, List(workspace.Rows.Rows));
            Assert.Equal(3, workspace.Rows.Differences);
            Assert.Equal("LIM IO T LIM", Differences(4));
            Assert.Equal(sources, (workspace.FirstSource, workspace.SecondSource));

            workspace.Rows.OnlyDifferences = true;
            Assert.Equal("LIM IO T", List(workspace.Rows.Rows.Where(r => r.Key != null)));
            workspace.SetComparisonMode(ComparisonMode.Settings);
            Assert.True(workspace.Rows.OnlyDifferences);
            Assert.Equal("LIM", List(workspace.Rows.Rows.Where(r => r.Key != null)));
            Assert.Equal("LIM LIM", Differences(2));
            workspace.SetComparisonMode(ComparisonMode.Everything);
            Assert.Equal("LIM IO T", List(workspace.Rows.Rows.Where(r => r.Key != null)));

            // Every new comparison begins with the settings, and nothing remains after the last one.
            Compare(workspace, 4, 1);
            Assert.Equal((ComparisonMode.Settings, 1), (workspace.ComparisonMode, workspace.Rows.Differences));
            workspace.SetComparisonMode(ComparisonMode.Everything);
            workspace.Show(WorkspaceDisplay.Values);
            Assert.Equal(ComparisonMode.Settings, workspace.ComparisonMode);
            Assert.Equal(MissingStep.Compare, workspace.CanDo(WorkspaceCommand.SetComparisonMode));

            (string, string) Texts(string name)
            {
                var value = workspace.Values.Get(Find(workspace, name));
                return (value.Text.Replace(',', '.'), value.Second.Text.Replace(',', '.'));
            }

            string Differences(int count)
            {
                var found = new List<Row>();
                for (var i = 0; i < count; i++)
                    found.Add(workspace.Rows.FindDifference(found.LastOrDefault(), true));
                return List(found);
            }
        }

        [Fact]
        public async Task TheModeOfTwoFiles()
        {
            var workspace = await OpenPanelWithDiagnostics();
            File.Copy(ArchivePath, OtherPath);
            var other = (await workspace.OpenOther(OtherPath)).File;
            workspace.Compare(Source(workspace, 1), workspace.GetComparisonOffer().GetSources(other).Single(s => s.File == other && s.Version.Number == 4));
            Assert.Equal(1, workspace.Rows.Differences);
            workspace.SetComparisonMode(ComparisonMode.Everything);
            Assert.Equal((3, OtherPath), (workspace.Rows.Differences, workspace.SecondSource.File.Path));
        }

        [Fact]
        public async Task OnlyWhatTheModeComparesIsReadFromTheDevice()
        {
            var yaml = DriveFixtures.AddMeasured(_device, 30);
            WriteDriveFile(ArchivePath, _device, yaml);
            var workspace = Create(_device);
            Assert.True((await workspace.Open(ArchivePath)).Succeeded);
            await Connect(workspace, Direct(workspace.GetProposal(null).Description));
            _device.Requests.Clear();
            _device.Registers[DriveFixtures.MeasuredRegister + 7] = 999;
            var offer = workspace.GetComparisonOffer();
            workspace.Compare(offer.First, offer.Second);
            var settings = workspace.ComparisonProgress.Total;
            Run(workspace);
            Assert.Null(workspace.ComparisonProgress);
            Assert.Equal(0, workspace.Rows.Differences);
            Assert.DoesNotContain(_device.Requests, r => r.Register < DriveFixtures.MeasuredRegister + 30 && DriveFixtures.MeasuredRegister < r.Register + r.Value);

            // The rest is read with progress, and nothing twice.
            var asked = _device.Requests.ToList();
            _device.Requests.Clear();
            workspace.SetComparisonMode(ComparisonMode.Everything);
            Assert.InRange(workspace.ComparisonProgress.Done, settings, workspace.ComparisonProgress.Total - 30);
            Assert.Equal(workspace.Description.Items.Count, workspace.ComparisonProgress.Total);
            Assert.True(workspace.Rows.NotComparable >= 30);
            Run(workspace);
            Assert.Null(workspace.ComparisonProgress);
            Assert.Equal(1, workspace.Rows.Differences);
            Assert.Equal("U9.07", workspace.Rows.FindDifference(null, true).ToString());
            Assert.NotEmpty(_device.Requests);
            Assert.All(_device.Requests, r => Assert.DoesNotContain(asked, a => a.Register < r.Register + r.Value && r.Register < a.Register + a.Value));
            _device.Requests.Clear();
            workspace.SetComparisonMode(ComparisonMode.Settings);
            workspace.SetComparisonMode(ComparisonMode.Everything);
            Run(workspace);
            Assert.Empty(_device.Requests);
            Assert.Equal(1, workspace.Rows.Differences);

            // Side by side it is always the settings.
            workspace.Show(WorkspaceDisplay.FileAndDevice);
            Assert.Equal(RowResult.None, ResultOf(workspace, "U9.07"));
            Assert.Equal(0, workspace.Rows.Differences);
            Assert.Empty(_device.Writes);
        }

        [Fact]
        public async Task GoingBackToTheSettingsEndsReadingTheRest()
        {
            WriteDriveFile(ArchivePath, _device, DriveFixtures.AddMeasured(_device, 300, 3));
            var workspace = Create(_device);
            Assert.True((await workspace.Open(ArchivePath)).Succeeded);
            await Connect(workspace, Direct(workspace.GetProposal(null).Description));
            var offer = workspace.GetComparisonOffer();
            workspace.Compare(offer.First, offer.Second);
            Run(workspace);
            workspace.SetComparisonMode(ComparisonMode.Everything);
            Assert.True(workspace.Worker.RunNext());
            Assert.NotNull(workspace.ComparisonProgress);
            var requests = _device.Requests.Count;
            workspace.SetComparisonMode(ComparisonMode.Settings);
            Assert.Null(workspace.ComparisonProgress);
            Run(workspace);
            Assert.Equal(requests, _device.Requests.Count);
        }

        [Fact]
        public async Task TheModeStaysAfterALossAndAfterSaving()
        {
            WriteDriveFile(ArchivePath, _device, DriveFixtures.AddMeasured(_device, 30));
            var workspace = Create(_device);
            Assert.True((await workspace.Open(ArchivePath)).Succeeded);
            await Connect(workspace, Direct(workspace.GetProposal(null).Description));
            var loading = workspace.Load("1");
            Run(workspace);
            await loading;
            var offer = workspace.GetComparisonOffer();
            workspace.Compare(offer.First, offer.Second);
            workspace.SetComparisonMode(ComparisonMode.Everything);
            Assert.True((await workspace.Save(SaveTarget.NewVersion)).Succeeded);
            Assert.Equal((WorkspaceDisplay.Comparison, ComparisonMode.Everything), (workspace.Display, workspace.ComparisonMode));
            Assert.Null(workspace.ComparisonProgress);

            workspace.CheckAdapter(new AdapterInfo[0]);
            Run(workspace);
            Assert.Equal((ConnectionState.Lost, ComparisonMode.Everything), (workspace.Connection, workspace.ComparisonMode));
            _device.Registers[DriveFixtures.MeasuredRegister + 7] = 999;
            await Connect(workspace, workspace.LostRequest);
            Run(workspace);
            Assert.Equal(ComparisonMode.Everything, workspace.ComparisonMode);
            Assert.Null(workspace.ComparisonProgress);
            Assert.Equal(1, workspace.Rows.Differences);
        }

        [Fact]
        public async Task ComparingVersionsGoesOnWhenTheDeviceGoes()
        {
            var workspace = await StartWithDevice();
            Assert.True(workspace.File.AddVersion(workspace.Version).Succeeded);
            Assert.True((await workspace.Open(ArchivePath)).Succeeded);
            Assert.Equal(ConnectionState.Online, workspace.Connection);
            Compare(workspace, 1, 2);
            Run(workspace);
            Assert.Empty(_device.Requests);
            var disconnecting = workspace.Disconnect();
            Run(workspace);
            await disconnecting;
            Assert.Equal(WorkspaceDisplay.Comparison, workspace.Display);

            Assert.True((await workspace.Open(ArchivePath)).Succeeded);
            Assert.Equal(WorkspaceDisplay.Values, workspace.Display);
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Text;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.Core.Tests.Workspaces
{
    /// <summary>Changes of the open file for an agent (FR-035, FR-036a and FR-036d of feature 008).</summary>
    public class FileChangeTests : TemporaryFolder
    {
        private static readonly string AgentYaml = WorkspaceFixtures.Yaml.Replace("verified: false", "verified: false, agent: true");

        private readonly Workspace _workspace = new Workspace();

        private string Backups => Path.Combine(Folder, "agent", "backups");

        [Fact]
        public async Task ValuesBecomeANewVersion()
        {
            await OpenPanel();
            var before = File.ReadAllBytes(ArchivePath);
            var plan = _workspace.PlanFileValues(1, Values(("B2", 40000), ("B4", 2), ("B1", 1)), "Agent 7", " tuned ");
            Assert.Equal((FileChangeKind.Values, ArchivePath, 1), (plan.Kind, plan.Path, plan.BaseVersion.Number));
            // B1 has this value already.
            Assert.Equal("B2: 24690 > 40000, B4: 1 > 2", string.Join(", ", plan.Values.Select(v => $"{v.Item}: {v.Before} > {v.After}")));
            Assert.Empty(plan.Losses);
            // Planning changes nothing.
            Assert.Equal(before, File.ReadAllBytes(ArchivePath));
            Assert.False(Directory.Exists(Backups));

            Assert.Equal("CODE", string.Join(" ", plan.Missing));
            Assert.Null(plan.Confirm(null));
            Assert.Null(plan.Confirm(new FileDecisions()));
            var copies = new List<string>();
            var result = await _workspace.Apply(plan.Confirm(new FileDecisions { MissingAccepted = true }), Backups, (path, error) =>
            {
                Assert.Null(error);
                // Before the file is changed.
                Assert.Equal(before, File.ReadAllBytes(ArchivePath));
                copies.Add(path);
            });
            Assert.Equal((FileChangeEnd.Saved, 4, ""), (result.End, result.Version, result.GetText("en")));
            Assert.Equal(new[] { result.BackupPath }, copies);
            Assert.Equal(before, File.ReadAllBytes(result.BackupPath));
            Assert.Equal(Backups, Path.GetDirectoryName(result.BackupPath));
            AssertSameVersions(result.BackupPath, 3);

            var version = _workspace.Version;
            Assert.Equal((4, ValueOrigin.Manual, "Agent 7", "tuned", false), (version.Number, version.Origin, version.Agent, version.Comment, version.Values.ContainsKey(ArchiveFixtures.Key("CODE"))));
            Assert.Equal(WorkspaceFixtures.Number(40000), version.Find(ArchiveFixtures.Key("B2")));
            Assert.Equal(WorkspaceFixtures.Number(12), version.Find(ArchiveFixtures.Key("M1[1]")));
            Assert.Equal(UnreadReason.Secret, version.Unread[ArchiveFixtures.Key("CODE")]);
            Assert.Equal(WorkspaceOperation.None, _workspace.Operation);
            Assert.Equal(4, ParameterArchive.Open(ArchivePath).Value.Versions.Count);
        }

        /// <summary>Version 2 has an item that the description does not know, and no secret would be there without the person knowing.</summary>
        [Fact]
        public async Task WhatTheNewVersionWillNotHaveIsNamed()
        {
            await OpenPanel();
            var plan = _workspace.PlanFileValues(2, Values(("B4", 2)), null, null);
            Assert.Equal(new[] { "CODE", "OLD.9" }, plan.Missing.Select(k => k.ToString()).OrderBy(k => k, StringComparer.Ordinal));
            Assert.Null(plan.Values.Single().Before);
            var result = await Apply(plan);
            Assert.Equal(FileChangeEnd.Saved, result.End);
            // Also an agent without a name is told apart from a person.
            Assert.Equal("unnamed agent", _workspace.Version.Agent);
            Assert.Null(_workspace.Version.Find(ArchiveFixtures.Key("OLD.9")));
        }

        [Fact]
        public async Task ImpossibleValuesAreRefused()
        {
            await OpenPanel();
            foreach (var key in new[] { "CODE", "B3", "IO", "RST", "T", "NO.1" })
                AssertObstacle(FileObstacle.InvalidItem, () => _workspace.PlanFileValues(1, Values((key, 1)), null, null));
            AssertObstacle(FileObstacle.InvalidItem, () => _workspace.PlanFileValues(1, Values(("B4", 70000)), null, null));
            AssertObstacle(FileObstacle.UnknownVersion, () => _workspace.PlanFileValues(9, Values(("B4", 2)), null, null));
            AssertObstacle(FileObstacle.NoDifference, () => _workspace.PlanFileValues(1, Values(("B4", 1)), null, null));
            AssertObstacle(FileObstacle.NoDifference, () => _workspace.PlanFileValues(1, Values(), null, null));
        }

        [Fact]
        public async Task ADescriptionIsReplacedAndTheVersionsStay()
        {
            await OpenPanel();
            _workspace.SelectVersion(1);
            _workspace.Rows.ShowHidden = true;
            var before = ArchiveFixtures.Unzip(ArchivePath);
            var changed = AgentYaml.Replace("name: Inputs", "name: Inputs of the panel").Replace("flags: [secret]", "flags: [dangerous]");
            var plan = await Plan(changed);
            Assert.Equal((FileChangeKind.Description, "SecretMark"), (plan.Kind, string.Join(" ", plan.Losses.Select(l => l.Part))));
            Assert.Null(plan.Confirm(new FileDecisions { MissingAccepted = true }));
            Assert.Contains(plan.Lines, l => l.Change == LineChange.Added && l.Text.Contains("Inputs of the panel"));
            Assert.Contains(plan.Lines, l => l.Change == LineChange.Removed && l.Text.Contains("name: Inputs,"));
            Assert.DoesNotContain(plan.Lines, l => l.Text.Contains("format: 1") && l.Change != LineChange.None);

            var changes = new List<WorkspaceChange>();
            _workspace.Changed += (sender, e) => changes.Add(e.Change);
            var result = await Apply(plan);
            Assert.Equal((FileChangeEnd.Saved, (int?)null), (result.End, result.Version));
            Assert.Contains(WorkspaceChange.Rows | WorkspaceChange.Version, changes);
            Assert.Equal((1, true, true), (_workspace.Version.Number, _workspace.Rows.ShowHidden, _workspace.Description.Device.IsFromAgent));
            Assert.Contains(_workspace.Rows.Rows, r => r.Item?.Name.Get("en") == "Inputs of the panel");
            var after = ArchiveFixtures.Unzip(ArchivePath);
            Assert.Equal(changed, Encoding.UTF8.GetString(after["device.yaml"]));
            Assert.Equal(before.Keys, after.Keys);
            foreach (var name in before.Keys.Where(k => k != "device.yaml"))
                Assert.Equal(before[name], after[name]);
            AssertSameVersions(result.BackupPath, 3);
        }

        [Fact]
        public async Task ABadDescriptionIsRefused()
        {
            await OpenPanel();
            var problems = (await AssertObstacle(FileObstacle.InvalidDescription, AgentYaml.Replace("type: bits16", "type: bits17"))).Problems;
            Assert.True(problems[0].Line > 1 && problems[0].Column > 1);
            await AssertObstacle(FileObstacle.InvalidDescription, "");
            await AssertObstacle(FileObstacle.OtherDevice, AgentYaml.Replace("example.panel5", "example.panel6"));
            await AssertObstacle(FileObstacle.NotMarked, WorkspaceFixtures.Yaml.Replace("name: Inputs", "name: In"));
            await AssertObstacle(FileObstacle.NotMarked, AgentYaml.Replace("verified: false", "verified: true"));
            // A stored value without its parameter, and one that does not fit any more.
            var lost = await AssertObstacle(FileObstacle.ValueLost, AgentYaml.Replace("id: \"IO\"", "id: \"IN\""));
            Assert.Contains("IO", lost.Message);
            lost = await AssertObstacle(FileObstacle.ValueLost, AgentYaml.Replace("register: 31 } }, type: uint16", "register: 31 } }, type: float32"));
            Assert.Contains("LIM", lost.Message);
            // The secret 48151 is larger than what this type can hold; its value is not told.
            lost = await AssertObstacle(FileObstacle.ValueLost, AgentYaml.Replace("register: 30 } }, type: uint16, max: 60000", "register: 30 } }, type: int16, max: 30000"));
            Assert.DoesNotContain("48151", lost.Message);
        }

        /// <summary>Another parameter than before is possible; older versions do not have it.</summary>
        [Fact]
        public async Task ANewParameterIsPossible()
        {
            await OpenPanel();
            var plan = await Plan(AgentYaml + "  - { id: \"NEW\", name: New, address: { modbus: { area: holding, register: 99 } }, type: uint16, access: read }\n");
            Assert.Empty(plan.Losses);
            Assert.Equal(FileChangeEnd.Saved, (await Apply(plan)).End);
            Assert.Equal(3, _workspace.File.Versions.Count);
            await AssertObstacle(FileObstacle.NoDifference, Encoding.UTF8.GetString(_workspace.File.DescriptionBytes));
        }

        [Fact]
        public async Task TheWindowComesFirst()
        {
            AssertObstacle(FileObstacle.NoFile, () => _workspace.PlanFileValues(1, Values(("B4", 2)), null, null));
            await AssertObstacle(FileObstacle.NoFile, AgentYaml);
            await OpenPanel();
            var plan = _workspace.PlanFileValues(1, Values(("B4", 2)), null, null);
            _workspace.SetValue(_workspace.Rows.Rows.Single(r => r.ToString() == "B4"), "3");
            AssertObstacle(FileObstacle.UnsavedChanges, () => _workspace.PlanFileValues(1, Values(("B4", 2)), null, null));
            await AssertObstacle(FileObstacle.UnsavedChanges, AgentYaml);
            await AssertNothingHappens(plan);
            _workspace.UndoAll();
            // Another file, or the same once more, is not the one that was shown.
            Assert.True((await _workspace.Open(ArchivePath)).Succeeded);
            await AssertNothingHappens(plan);
        }

        [Fact]
        public async Task ADescriptionIsNotChangedUnderAConnection()
        {
            var device = DriveFixtures.Create();
            OnlineFixtures.WriteDriveFile(ArchivePath, device);
            using (var workspace = OnlineFixtures.Create(device))
            {
                Assert.True((await workspace.Open(ArchivePath)).Succeeded);
                var bytes = Encoding.UTF8.GetBytes(OnlineFixtures.DriveYaml.Replace("verified: false", "verified: false\n  agent: true"));
                var plan = await workspace.PlanFileDescription(bytes);
                await OnlineFixtures.Connect(workspace, OnlineFixtures.Direct(workspace.GetPresentEntry()));
                Assert.Equal(FileObstacle.Connected, (await Assert.ThrowsAsync<FileChangeException>(() => workspace.PlanFileDescription(bytes))).Obstacle);
                Assert.Equal(FileChangeEnd.Changed, (await workspace.Apply(plan.Confirm(Everything(plan)), Backups, NotCopied)).End);
                // Values do not touch the connection.
                var values = workspace.PlanFileValues(1, Values(("F1.01", 7)), "A", null);
                Assert.Equal(FileChangeEnd.Saved, (await workspace.Apply(values.Confirm(Everything(values)), Backups, (path, error) => { })).End);
                Assert.Equal(ConnectionState.Online, workspace.Connection);
                Assert.Empty(device.Writes);
            }
        }

        [Fact]
        public async Task AFileThatWasChangedIsNotTouched()
        {
            await OpenPanel();
            var plan = _workspace.PlanFileValues(1, Values(("B4", 2)), null, null);
            Assert.True(ParameterArchive.Open(ArchivePath).Value.AddVersion(WorkspaceFixtures.Version()).Succeeded);
            await AssertNothingHappens(plan);
            // Nor is a description made for it.
            var error = await Assert.ThrowsAsync<ArchiveSaveException>(() => Plan(AgentYaml));
            Assert.Equal(SaveFailure.FileChanged, error.Failure);
            File.Delete(ArchivePath);
            plan = _workspace.PlanFileValues(1, Values(("B4", 2)), null, null);
            Assert.Equal(FileChangeEnd.BackupFailed, (await Apply(plan)).End);
            Assert.False(File.Exists(ArchivePath));
        }

        [Fact]
        public async Task WithoutTheCopyNothingIsChanged()
        {
            await OpenPanel();
            var before = File.ReadAllBytes(ArchivePath);
            Directory.CreateDirectory(Path.GetDirectoryName(Backups));
            File.WriteAllText(Backups, "a file in the place of the folder");
            var plan = _workspace.PlanFileValues(1, Values(("B4", 2)), null, null);
            Exception failure = null;
            var result = await _workspace.Apply(plan.Confirm(Everything(plan)), Backups, (path, error) => failure = error);
            Assert.Equal((FileChangeEnd.BackupFailed, null), (result.End, result.BackupPath));
            Assert.NotNull(failure);
            Assert.NotEqual("", result.GetText("en"));
            Assert.Equal(before, File.ReadAllBytes(ArchivePath));
            Assert.Equal((3, 3), (_workspace.File.Versions.Count, _workspace.Version.Number));
            Assert.False(_workspace.IsBusy);

            // Nor if the line of the log is missing.
            File.Delete(Backups);
            plan = _workspace.PlanFileValues(1, Values(("B4", 2)), null, null);
            result = await _workspace.Apply(plan.Confirm(Everything(plan)), Backups, (path, error) => throw new IOException("no log"));
            Assert.Equal(FileChangeEnd.SaveFailed, result.End);
            Assert.Equal(before, File.ReadAllBytes(ArchivePath));
            Assert.True(File.Exists(result.BackupPath));
        }

        [Fact]
        public async Task AFailedSaveChangesNothing()
        {
            await OpenPanel();
            var before = File.ReadAllBytes(ArchivePath);
            File.WriteAllText(ArchivePath + ".tmp", "");
            var plan = await Plan(AgentYaml);
            var result = await Apply(plan);
            Assert.Equal((FileChangeEnd.SaveFailed, true), (result.End, File.Exists(result.BackupPath)));
            Assert.Equal(before, File.ReadAllBytes(ArchivePath));
            Assert.False(_workspace.Description.Device.IsFromAgent);
        }

        [Fact]
        public async Task AConfirmationWorksOnce()
        {
            await OpenPanel();
            var plan = _workspace.PlanFileValues(1, Values(("B4", 2)), null, null);
            var confirmation = plan.Confirm(Everything(plan));
            Assert.Equal(FileChangeEnd.Saved, (await _workspace.Apply(confirmation, Backups, (path, error) => { })).End);
            await Assert.ThrowsAsync<InvalidOperationException>(() => _workspace.Apply(confirmation, Backups, NotCopied));
            // Nor does another one of the same plan, because the file has changed by the first.
            await AssertNothingHappens(plan);
            Assert.Equal(4, _workspace.File.Versions.Count);
        }

        [Fact]
        public async Task EachCopyHasItsOwnName()
        {
            await OpenPanel();
            var now = ArchiveFixtures.Time;
            var file = _workspace.File;
            var names = new[] { file.CopyTo(Backups, now), file.CopyTo(Backups, now), file.CopyTo(Backups, now) }.Select(Path.GetFileName).ToList();
            var name = Path.GetFileNameWithoutExtension(ArchivePath) + " 2026-12-28 09-30-15";
            Assert.Equal(new[] { name + ".dpar", name + " (2).dpar", name + " (3).dpar" }, names);
        }

        /// <summary>Each step of saving can fail; the file is then the old or the new one, never another.</summary>
        [Theory]
        [InlineData("create")]
        [InlineData("write")]
        [InlineData("write-half")]
        [InlineData("write-wrong")]
        [InlineData("read-original")]
        [InlineData("read-written")]
        [InlineData("move")]
        public void AnInterruptedSaveKeepsTheFile(string step)
        {
            WorkspaceFixtures.WritePanelFile(ArchivePath);
            var before = File.ReadAllBytes(ArchivePath);
            var bytes = Encoding.UTF8.GetBytes(AgentYaml);
            foreach (var save in new Action<ParameterArchive>[] { a => a.ReplaceDescription(bytes, ArchiveFixtures.Time), a => a.AddVersionToSame(WorkspaceFixtures.Version()) })
            {
                var archive = ParameterArchive.Open(ArchivePath, new ParameterArchiveTests.FailingFiles(step)).Value;
                Assert.ThrowsAny<IOException>(() => save(archive));
                Assert.Equal(before, File.ReadAllBytes(ArchivePath));
                // Only after the last step the checked new file is kept.
                Assert.Equal(step == "move", File.Exists(ArchivePath + ".tmp"));
                File.Delete(ArchivePath + ".tmp");
            }

            if (step == "read-written" || step == "move")
                return;
            var copied = ParameterArchive.Open(ArchivePath, new ParameterArchiveTests.FailingFiles(step)).Value;
            Assert.ThrowsAny<IOException>(() => copied.CopyTo(Backups, ArchiveFixtures.Time));
            Assert.Empty(Directory.GetFiles(Backups));
        }

        [Theory]
        [InlineData("a b c", "a b c", "")]
        [InlineData("a b c", "a x c", " a -b +x  c")]
        [InlineData("a b c d e f g h", "a b c d e f g i", " f  g -h +i")]
        [InlineData("a b c d e f g h", "b c d e f g h", "-a  b  c")]
        [InlineData("a", "x a y", "+x  a +y")]
        [InlineData("a b c a b b a", "c b a b a c", "-a -b  c +b  a  b -b  a +c")]
        public void LinesAreCompared(string before, string after, string expected)
        {
            var lines = LineDifference.Compare(before.Replace(' ', '\n'), after.Replace(" ", "\r\n"));
            Assert.Equal(expected, string.Join(" ", lines.Select(l => (l.Change == LineChange.Added ? "+" : l.Change == LineChange.Removed ? "-" : " ") + l.Text)));
        }

        /// <summary>Whatever the texts are, the lines without the added ones are the old text, and without the removed ones the new one.</summary>
        [Fact]
        public void TheLinesGiveBothTexts()
        {
            var random = new Random(5);
            for (var i = 0; i < 300; i++)
            {
                string Create() => string.Join("\n", Enumerable.Range(0, random.Next(1, 12)).Select(n => "abcd"[random.Next(4)].ToString()));
                var (before, after) = (Create(), Create());
                var lines = LineDifference.Compare(before, after);
                foreach (var (text, left) in new[] { (before, LineChange.Removed), (after, LineChange.Added) })
                    Assert.All(lines.Where(l => l.Change == left || (left == LineChange.Added && l.Change == LineChange.None)), l => Assert.Equal(text.Split('\n')[l.Number - 1], l.Text));
                var (added, removed) = (lines.Count(l => l.Change == LineChange.Added), lines.Count(l => l.Change == LineChange.Removed));
                Assert.Equal(after.Split('\n').Length - before.Split('\n').Length, added - removed);
                Assert.Equal(before == after, lines.Count == 0);
            }
        }

        [Fact]
        public void LargeTextsAreComparedToo()
        {
            var before = string.Join("\n", Enumerable.Range(0, 20000));
            var lines = LineDifference.Compare(before, string.Join("\n", Enumerable.Range(0, 20000).Select(i => "x" + i)));
            Assert.Equal(40000, lines.Count);
            Assert.Equal(LineChange.Removed, lines[0].Change);
        }

        private async Task OpenPanel()
        {
            WorkspaceFixtures.WritePanelFile(ArchivePath);
            Assert.True((await _workspace.Open(ArchivePath)).Succeeded);
        }

        private Task<FileChangePlan> Plan(string yaml) => _workspace.PlanFileDescription(Encoding.UTF8.GetBytes(yaml));
        private Task<FileChangeResult> Apply(FileChangePlan plan) => _workspace.Apply(plan.Confirm(Everything(plan)), Backups, (path, error) => { });

        private async Task AssertNothingHappens(FileChangePlan plan)
        {
            var (bytes, version) = (File.ReadAllBytes(ArchivePath), _workspace.Version);
            var result = await _workspace.Apply(plan.Confirm(Everything(plan)), Path.Combine(Folder, "never"), NotCopied);
            Assert.Equal(FileChangeEnd.Changed, result.End);
            Assert.Equal(bytes, File.ReadAllBytes(ArchivePath));
            Assert.Same(version, _workspace.Version);
            Assert.False(Directory.Exists(Path.Combine(Folder, "never")));
        }

        private static void NotCopied(string path, Exception error) => Assert.Null(path);

        private static FileDecisions Everything(FileChangePlan plan) => new FileDecisions { AcceptedLosses = plan.Losses.ToList(), MissingAccepted = true };

        private static Dictionary<ItemKey, RawValue> Values(params (string Key, long Value)[] values) =>
            values.ToDictionary(v => ArchiveFixtures.Key(v.Key), v => WorkspaceFixtures.Number(v.Value));

        private static void AssertObstacle(FileObstacle obstacle, Action plan) => Assert.Equal(obstacle, Assert.Throws<FileChangeException>(plan).Obstacle);

        private async Task<FileChangeException> AssertObstacle(FileObstacle obstacle, string yaml)
        {
            var error = await Assert.ThrowsAsync<FileChangeException>(() => Plan(yaml));
            Assert.Equal(obstacle, error.Obstacle);
            return error;
        }

        private static void AssertSameVersions(string path, int count)
        {
            var copy = ParameterArchive.Open(path).Value;
            Assert.Equal(count, copy.Versions.Count);
            Assert.False(copy.Description.Device.IsFromAgent);
        }
    }
}

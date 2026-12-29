using System;
using System.IO;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Problems;
using Configurator.Core.Tests.Descriptions;
using Xunit;

namespace Configurator.Core.Tests.Archives
{
    /// <summary>Updating the last version (FR-003 of the user interface, research R-7).</summary>
    public class ReplaceLastTests : TemporaryFolder
    {
        private static readonly DeviceDescription Relay = DescriptionFixtures.Device("relay.yaml");

        private string TemporaryPath => ArchivePath + ".tmp";

        private static ValueVersion Version(int delay) => ArchiveFixtures.RelayVersion(Relay, delay);

        private static ParameterArchive Success(ReadResult<ParameterArchive> result)
        {
            Assert.True(result.Value != null && result.Problems.Count == 0, string.Join("\n", result.Problems));
            return result.Value;
        }

        private ParameterArchive Create(int count)
        {
            var archive = Success(ParameterArchive.Create(ArchivePath, ArchiveFixtures.RelayBytes, Version(1)));
            for (var i = 2; i <= count; i++)
                archive = Success(archive.AddVersion(Version(i)));
            return archive;
        }

        [Theory]
        [InlineData(1)]
        [InlineData(3)]
        public void TheOthersStayByteForByteAndTheNumberIsNew(int count)
        {
            var archive = Create(count);
            var before = ArchiveFixtures.Unzip(ArchivePath);
            var result = Success(archive.ReplaceLast(archive.Versions.Last(), Version(99)));
            var numbers = Enumerable.Range(1, count - 1).Concat(new[] { count + 1 }).ToList();
            Assert.Equal(numbers, result.Versions.Select(v => v.Number));

            var after = ArchiveFixtures.Unzip(ArchivePath);
            Assert.Equal(new[] { "device.yaml" }.Concat(numbers.Select(n => $"values/{n:D4}.json")), after.Keys);
            foreach (var entry in before.Where(e => e.Key != $"values/{count:D4}.json"))
                Assert.Equal(entry.Value, after[entry.Key]);

            // An ordinary archive, that goes on with the next number.
            var opened = Success(ParameterArchive.Open(ArchivePath));
            Assert.Equal(99, opened.Versions.Last().Find(ArchiveFixtures.Key("1")).Integer);
            Assert.Equal(count + 2, Success(opened.AddVersion(Version(5))).Versions.Last().Number);
            Assert.Equal(new[] { ArchivePath }, Directory.GetFiles(Folder));
        }

        [Theory]
        [InlineData("added")]
        [InlineData("replaced")]
        [InlineData("other time")]
        [InlineData("other description")]
        public void AFileThatWasChangedMeanwhileIsRefused(string change)
        {
            var archive = Create(2);
            var other = Success(ParameterArchive.Open(ArchivePath));
            if (change == "added")
                Success(other.AddVersion(Version(7)));
            else if (change == "replaced")
                Success(other.ReplaceLast(other.Versions.Last(), Version(7)));
            else
            {
                var entries = ArchiveFixtures.Unzip(ArchivePath);
                var name = change == "other time" ? "values/0002.json" : "device.yaml";
                var text = System.Text.Encoding.UTF8.GetString(entries[name]);
                var changed = change == "other time" ? text.Replace("09:30:15", "09:30:16") : text + "# another comment\n";
                Assert.NotEqual(text, changed);
                entries[name] = System.Text.Encoding.UTF8.GetBytes(changed);
                File.WriteAllBytes(ArchivePath, ArchiveFixtures.Zip(entries.Select(e => (e.Key, e.Value)).ToArray()));
            }

            var before = File.ReadAllBytes(ArchivePath);
            var error = Assert.Throws<ArchiveSaveException>(() => archive.ReplaceLast(archive.Versions.Last(), Version(99)));
            Assert.Equal((SaveFailure.LastVersionChanged, ArchivePath), (error.Failure, error.FilePath));
            Assert.Equal(before, File.ReadAllBytes(ArchivePath));
            Assert.False(File.Exists(TemporaryPath));
        }

        [Fact]
        public void OnlyTheLastVersionCanBeReplaced()
        {
            var archive = Create(2);
            Assert.Throws<ArgumentException>(() => archive.ReplaceLast(archive.Versions[0], Version(99)));
            Assert.Throws<ArgumentException>(() => archive.ReplaceLast(null, Version(99)));
        }

        [Fact]
        public void AVersionWithProblemsLeavesTheLastOne()
        {
            var archive = Create(1);
            var before = File.ReadAllBytes(ArchivePath);
            var foreign = new ValueVersion(DescriptionFixtures.Device("drive.yaml"), ArchiveFixtures.Time, ValueOrigin.Device, "1", ArchiveFixtures.Values());
            var result = archive.ReplaceLast(archive.Versions[0], foreign);
            Assert.Null(result.Value);
            Assert.Equal("foreign-version", ArchiveFixtures.Codes(result.Problems));
            Assert.Equal(before, File.ReadAllBytes(ArchivePath));
        }

        [Theory]
        [InlineData("create")]
        [InlineData("read-original")]
        [InlineData("write")]
        [InlineData("write-half")]
        [InlineData("write-wrong")]
        [InlineData("read-written")]
        [InlineData("move")]
        public void FailureAtAnyStepLeavesThePreviousArchive(string step)
        {
            Create(1);
            var before = File.ReadAllBytes(ArchivePath);
            var archive = ParameterArchive.Open(ArchivePath, new ParameterArchiveTests.FailingFiles(step)).Value;
            Assert.ThrowsAny<IOException>(() => archive.ReplaceLast(archive.Versions.Last(), Version(2)));
            Assert.Equal(before, File.ReadAllBytes(ArchivePath));
            Assert.Equal(step == "move", File.Exists(TemporaryPath));
        }
    }
}

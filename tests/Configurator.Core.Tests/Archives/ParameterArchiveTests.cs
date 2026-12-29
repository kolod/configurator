using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Problems;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Archives
{
    public class ParameterArchiveTests : TemporaryFolder
    {
        private static readonly DeviceDescription Relay = DescriptionFixtures.Device("relay.yaml");

        private string TemporaryPath => ArchivePath + ".tmp";

        private ParameterArchive Create(int delay = 10) =>
            Success(ParameterArchive.Create(ArchivePath, ArchiveFixtures.RelayBytes, ArchiveFixtures.RelayVersion(Relay, delay)));

        private static ParameterArchive Success(ReadResult<ParameterArchive> result)
        {
            Assert.True(result.Value != null && result.Problems.Count == 0, string.Join("\n", result.Problems));
            return result.Value;
        }

        private static long Delay(ValueVersion version) => version.Find(ArchiveFixtures.Key("1")).Integer;

        [Fact]
        public void AddingAVersionKeepsTheOthersByteForByte()
        {
            var archive = Create();
            var before = ArchiveFixtures.Unzip(ArchivePath);
            Assert.Equal(ArchiveFixtures.RelayBytes, before["device.yaml"]);
            archive = Success(archive.AddVersion(ArchiveFixtures.RelayVersion(Relay, 20)));
            Assert.Equal(new[] { 1, 2 }, archive.Versions.Select(v => v.Number));
            var after = ArchiveFixtures.Unzip(ArchivePath);
            Assert.Equal(new[] { "device.yaml", "values/0001.json", "values/0002.json" }, after.Keys);
            foreach (var entry in before)
                Assert.Equal(entry.Value, after[entry.Key]);

            // The path is all that is needed to open it again.
            var opened = Success(ParameterArchive.Open(ArchivePath));
            Assert.Equal("Example Relay", opened.Description.Device.Name.Get("en"));
            Assert.Equal(new long[] { 10, 20 }, opened.Versions.Select(Delay));
            Assert.Equal(new[] { ArchivePath }, Directory.GetFiles(Folder));
        }

        [Fact]
        public void UnreadItemsMakeTheVersionIncomplete()
        {
            var values = ArchiveFixtures.RelayValues();
            values.Remove(ArchiveFixtures.Key("T-low"));
            var unread = new Dictionary<ItemKey, UnreadReason> { [ArchiveFixtures.Key("T-low")] = UnreadReason.Timeout };
            var archive = Success(Create().AddVersion(new ValueVersion(Relay, ArchiveFixtures.Time, ValueOrigin.Device, "1", values, unread)));
            Assert.True(archive.Versions[0].IsComplete);
            Assert.False(archive.Versions[1].IsComplete);
            Assert.Equal(UnreadReason.Timeout, archive.Versions[1].Unread[ArchiveFixtures.Key("T-low")]);
        }

        [Theory]
        [InlineData("device.yaml", "format: 1", "format: 2")]
        [InlineData("values/0001.json", "\"format\": 1", "\"format\": 2")]
        public void NewerFormatIsRefusedAndTheFileStaysAsItIs(string name, string part, string replacement)
        {
            var archive = Create();
            var entries = ArchiveFixtures.Unzip(ArchivePath);
            entries[name] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(entries[name]).Replace(part, replacement));
            File.WriteAllBytes(ArchivePath, ArchiveFixtures.Zip(entries.Select(e => (e.Key, e.Value)).ToArray()));
            var content = File.ReadAllBytes(ArchivePath);
            foreach (var result in new[] { ParameterArchive.Open(ArchivePath), archive.AddVersion(ArchiveFixtures.RelayVersion(Relay)) })
            {
                Assert.Null(result.Value);
                var problem = Assert.Single(result.Problems);
                Assert.Equal(ProblemCode.FormatTooNew, problem.Code);
                Assert.Equal(name, problem.File);
            }

            Assert.Equal(content, File.ReadAllBytes(ArchivePath));
            Assert.False(File.Exists(TemporaryPath));
        }

        [Theory]
        [InlineData("uk-UA")]
        [InlineData("de-DE")]
        [InlineData("ja-JP")]
        [InlineData("ar-SA")]
        public void TwoThousandValuesInAnyCulture(string culture)
        {
            var types = new[] { "int16", "float32", "uint32", "text, length: 30" };
            var device = Tests.Values.ValueFixtures.Device(Enumerable.Range(0, 2000).Select(i => $"P{i / 100:D2}.{i % 100:D2} type: {types[i % 4]}").ToArray());
            var yaml = Encoding.UTF8.GetBytes(Tests.Values.ValueFixtures.Text(Enumerable.Range(0, 2000).Select(i => $"P{i / 100:D2}.{i % 100:D2} type: {types[i % 4]}").ToArray()));
            var random = new Random(7);
            var values = device.Items.Where(i => i.Key.Number.StartsWith("P", StringComparison.Ordinal)).Select((item, i) => new { item.Key, i }).ToDictionary(x => x.Key, x =>
                x.i % 4 == 0 ? RawValue.FromInteger(random.Next(-32768, 32768)) :
                x.i % 4 == 1 ? RawValue.FromFloatBits((uint)random.Next()) :
                x.i % 4 == 2 ? RawValue.FromInteger((uint)random.Next() * 2L) : RawValue.FromText("Дані," + random.Next() + ";1.5"));
            var before = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo(culture);
                Success(ParameterArchive.Create(ArchivePath, yaml, new ValueVersion(device, ArchiveFixtures.Time, ValueOrigin.Device, "1", values)));
                Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
                var version = Success(ParameterArchive.Open(ArchivePath)).Versions.Single();
                Assert.Equal(2000, version.Values.Count);
                Assert.All(values, v => Assert.Equal(v.Value, version.Find(v.Key)));
                Assert.Equal(ArchiveFixtures.Time, version.Created);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = before;
            }
        }

        [Fact]
        public void VersionAddedByAnotherProgramIsKept()
        {
            var first = Create(1);
            var second = Success(ParameterArchive.Open(ArchivePath));
            Success(second.AddVersion(ArchiveFixtures.RelayVersion(Relay, 2)));
            var archive = Success(first.AddVersion(ArchiveFixtures.RelayVersion(Relay, 3)));
            Assert.Equal(new long[] { 1, 2, 3 }, archive.Versions.Select(Delay));
            Assert.Single(first.Versions);
        }

        [Fact]
        public void NumbersContinueAfterGapsAndPast9999()
        {
            var archive = Create();
            var entries = ArchiveFixtures.Unzip(ArchivePath);
            File.WriteAllBytes(ArchivePath, ArchiveFixtures.Zip(("values/9999.json", entries["values/0001.json"]),
                ("VALUES/0003.json", entries["values/0001.json"]), ("device.yaml", entries["device.yaml"])));
            archive = Success(archive.AddVersion(ArchiveFixtures.RelayVersion(Relay)));
            Assert.Equal(new[] { 3, 9999, 10000 }, archive.Versions.Select(v => v.Number));
            Assert.Contains("values/10000.json", ArchiveFixtures.Unzip(ArchivePath).Keys);
        }

        [Fact]
        public void NoNumberIsLeft()
        {
            var archive = Create();
            var entries = ArchiveFixtures.Unzip(ArchivePath);
            File.WriteAllBytes(ArchivePath, ArchiveFixtures.Zip(("values/999999999.json", entries["values/0001.json"]), ("device.yaml", entries["device.yaml"])));
            Assert.Null(archive.AddVersion(ArchiveFixtures.RelayVersion(Relay)).Value);
            Assert.Equal(new[] { ArchivePath }, Directory.GetFiles(Folder));
        }

        [Fact]
        public void OrderDoesNotDependOnTheClock()
        {
            var archive = Create(1);
            foreach (var year in new[] { 1601, 2200, 2020 })
                archive = Success(archive.AddVersion(new ValueVersion(Relay, new DateTimeOffset(year, 1, 1, 0, 0, 0, TimeSpan.Zero),
                    ValueOrigin.Device, "1", ArchiveFixtures.RelayValues(year))));
            Assert.Equal(new long[] { 1, 1601, 2200, 2020 }, archive.Versions.Select(Delay));
            Assert.Equal(new[] { 2026, 1601, 2200, 2020 }, archive.Versions.Select(v => v.Created.Year));
        }

        [Fact]
        public void ForeignVersionIsRefused()
        {
            var converter = DescriptionFixtures.Device("converter.yaml");
            var foreign = new ValueVersion(converter, ArchiveFixtures.Time, ValueOrigin.Device, "1", ArchiveFixtures.Values());
            var archive = Create();
            var before = File.ReadAllBytes(ArchivePath);
            var result = archive.AddVersion(foreign);
            Assert.Null(result.Value);
            Assert.Equal("foreign-version", ArchiveFixtures.Codes(result.Problems));
            Assert.Equal(before, File.ReadAllBytes(ArchivePath));

            var entries = ArchiveFixtures.Unzip(ArchivePath);
            File.WriteAllBytes(ArchivePath, ArchiveFixtures.Zip(("device.yaml", entries["device.yaml"]), ("values/0001.json", entries["values/0001.json"]),
                ("values/0002.json", Encoding.UTF8.GetBytes(ArchiveFixtures.Write(foreign, converter)))));
            result = ParameterArchive.Open(ArchivePath);
            Assert.Equal("foreign-version", ArchiveFixtures.Codes(result.Problems));
            Assert.Equal("values/0002.json", result.Problems[0].File);
        }

        [Fact]
        public void NewArchiveDoesNotReplaceAFile()
        {
            File.WriteAllText(ArchivePath, "mine");
            var error = Assert.Throws<ArchiveSaveException>(() => Create());
            Assert.Equal(SaveFailure.FileExists, error.Failure);
            Assert.Equal("mine", File.ReadAllText(ArchivePath));
            Assert.False(File.Exists(TemporaryPath));
        }

        [Fact]
        public void NewArchiveNeedsAValidDescription()
        {
            var result = ParameterArchive.Create(ArchivePath, Encoding.UTF8.GetBytes("format: 1\n"), ArchiveFixtures.RelayVersion(Relay));
            Assert.Null(result.Value);
            Assert.All(result.Problems, p => Assert.Equal("device.yaml", p.File));
            Assert.Empty(Directory.GetFiles(Folder));
        }

        [Fact]
        public void ExistingTemporaryFileIsReportedAndKept()
        {
            var archive = Create();
            var before = File.ReadAllBytes(ArchivePath);
            File.WriteAllText(TemporaryPath, "earlier save");
            var error = Assert.Throws<ArchiveSaveException>(() => archive.AddVersion(ArchiveFixtures.RelayVersion(Relay)));
            Assert.Equal(SaveFailure.TemporaryFileExists, error.Failure);
            Assert.Equal(TemporaryPath, error.FilePath);
            Assert.Equal("earlier save", File.ReadAllText(TemporaryPath));
            Assert.Equal(before, File.ReadAllBytes(ArchivePath));
        }

        [Fact]
        public void LockedArchiveStaysAndTheNewOneIsLeftForRecovery()
        {
            var archive = Create(1);
            using (new FileStream(ArchivePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var error = Assert.Throws<ArchiveSaveException>(() => archive.AddVersion(ArchiveFixtures.RelayVersion(Relay, 2)));
                Assert.Equal(SaveFailure.ReplaceFailed, error.Failure);
                Assert.Equal(TemporaryPath, error.FilePath);
            }

            Assert.Single(Success(ParameterArchive.Open(ArchivePath)).Versions);
            Assert.Equal(2, Success(ParameterArchive.Open(TemporaryPath)).Versions.Count);
        }

        [Fact]
        public void MissingFileIsAnAccessError() =>
            Assert.Throws<FileNotFoundException>(() => ParameterArchive.Open(ArchivePath));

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
            var archive = ParameterArchive.Open(ArchivePath, new FailingFiles(step)).Value;
            var error = Assert.ThrowsAny<IOException>(() => archive.AddVersion(ArchiveFixtures.RelayVersion(Relay, 2)));
            Assert.Equal(before, File.ReadAllBytes(ArchivePath));
            Assert.Equal(step == "move", File.Exists(TemporaryPath));
            if (step == "write-half" || step == "write-wrong")
                Assert.Equal(SaveFailure.WrittenFileDiffers, ((ArchiveSaveException)error).Failure);

            File.Delete(TemporaryPath);
            Assert.Equal(2, Success(Success(ParameterArchive.Open(ArchivePath)).AddVersion(ArchiveFixtures.RelayVersion(Relay, 2))).Versions.Count);
        }

        [Fact]
        public void DamagedVersionRefusesTheArchiveAndIsNamed()
        {
            Success(Create().AddVersion(ArchiveFixtures.RelayVersion(Relay)));
            var entries = ArchiveFixtures.Unzip(ArchivePath);
            entries["values/0002.json"] = entries["values/0002.json"].Take(100).ToArray();
            File.WriteAllBytes(ArchivePath, ArchiveFixtures.Zip(entries.Select(e => (e.Key, e.Value)).ToArray()));
            var result = ParameterArchive.Open(ArchivePath);
            Assert.Null(result.Value);
            Assert.All(result.Problems, p => Assert.Equal("values/0002.json", p.File));
        }

        [Fact]
        public void ErrorIsReportedAfterManyWarnings()
        {
            Create();
            var entries = ArchiveFixtures.Unzip(ArchivePath);
            var json = Encoding.UTF8.GetString(entries["values/0001.json"]);
            var many = json.Replace("\"values\": {", "\"values\": {" + string.Concat(Enumerable.Range(0, 300).Select(i => $"\"X{i}\": 1,")));
            File.WriteAllBytes(ArchivePath, ArchiveFixtures.Zip(("device.yaml", entries["device.yaml"]),
                ("values/0001.json", Encoding.UTF8.GetBytes(many)), ("values/0002.json", Encoding.UTF8.GetBytes("{}"))));
            var result = ParameterArchive.Open(ArchivePath);
            Assert.Null(result.Value);
            Assert.Contains(result.Problems, p => p.Severity == Severity.Error && p.File == "values/0002.json");
        }

        /// <summary>The real files with one step that fails.</summary>
        internal sealed class FailingFiles : IArchiveFiles
        {
            private readonly string _step;
            private bool _isSaving;

            public FailingFiles(string step) => _step = step;

            public bool Exists(string path) => FileReplacer.Instance.Exists(path);

            public byte[] Read(string path, int limit)
            {
                if (_isSaving)
                    Fail(path.EndsWith(".tmp", StringComparison.Ordinal) ? "read-written" : "read-original");
                return FileReplacer.Instance.Read(path, limit);
            }

            public Stream CreateNew(string path)
            {
                Fail("create");
                _isSaving = true;
                return FileReplacer.Instance.CreateNew(path);
            }

            public void Write(Stream stream, byte[] content)
            {
                Fail("write");
                if (_step == "write-half")
                    content = content.Take(content.Length / 2).ToArray();
                if (_step == "write-wrong")
                    content = content.Select((b, i) => i == 40 ? (byte)~b : b).ToArray();
                FileReplacer.Instance.Write(stream, content);
            }

            public void Move(string temporary, string path, bool replace)
            {
                Fail("move");
                FileReplacer.Instance.Move(temporary, path, replace);
            }

            public void Delete(string path) => FileReplacer.Instance.Delete(path);

            private void Fail(string step)
            {
                if (step == _step)
                    throw new IOException("Simulated: " + step);
            }
        }
    }
}

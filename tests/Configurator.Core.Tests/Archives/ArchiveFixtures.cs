using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Problems;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Archives
{
    /// <summary>A folder that is removed after the test.</summary>
    public abstract class TemporaryFolder : IDisposable
    {
        protected string Folder { get; } = Path.Combine(Path.GetTempPath(), "configurator-tests-" + Guid.NewGuid().ToString("N"));

        protected string ArchivePath => Path.Combine(Folder, "device.dpar");

        protected TemporaryFolder() => Directory.CreateDirectory(Folder);

        public void Dispose() => Directory.Delete(Folder, true);
    }

    internal static class ArchiveFixtures
    {
        public static readonly DateTimeOffset Time = new DateTimeOffset(2026, 12, 28, 9, 30, 15, TimeSpan.FromHours(2));

        public static byte[] RelayBytes => Encoding.UTF8.GetBytes(DescriptionFixtures.DeviceText("relay.yaml"));

        public static ItemKey Key(string text)
        {
            Assert.True(ItemKey.TryParse(text, out var key));
            return key;
        }

        public static Dictionary<ItemKey, RawValue> Values(params (string Key, RawValue Value)[] values) =>
            values.ToDictionary(v => Key(v.Key), v => v.Value);

        public static Dictionary<ItemKey, RawValue> RelayValues(int delay = 10) => Values(
            ("1", RawValue.FromInteger(delay)), ("2", RawValue.FromInteger(1)), ("SN", RawValue.FromText("A-17")),
            ("T-low", RawValue.FromInteger(-5)), ("ALM", RawValue.FromBoolean(true)));

        public static ValueVersion RelayVersion(DeviceDescription description, int delay = 10, string comment = null) =>
            new ValueVersion(description, Time, ValueOrigin.Device, "1.0", RelayValues(delay), comment: comment);

        public static ValueVersion Read(string json, DeviceDescription description, out IReadOnlyList<Problem> problems)
        {
            var list = new ProblemList("values/0001.json");
            var result = VersionReader.Read(Encoding.UTF8.GetBytes(json), 1, description, list);
            problems = list.Items;
            return result;
        }

        public static string Write(ValueVersion version, DeviceDescription description, bool includeSecrets = false)
        {
            var list = new ProblemList("values/0001.json");
            var content = VersionWriter.Write(version, description, includeSecrets, list);
            Assert.Empty(list.Items);
            return Encoding.UTF8.GetString(content);
        }

        public static byte[] Zip(params (string Name, byte[] Content)[] entries)
        {
            var stream = new MemoryStream();
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
            {
                foreach (var (name, content) in entries)
                {
                    using (var target = zip.CreateEntry(name).Open())
                        target.Write(content, 0, content.Length);
                }
            }

            return stream.ToArray();
        }

        /// <summary>The entries of a file by name, read without the code under test.</summary>
        public static Dictionary<string, byte[]> Unzip(string path)
        {
            using (var zip = ZipFile.OpenRead(path))
            {
                return zip.Entries.ToDictionary(e => e.FullName, e =>
                {
                    var content = new MemoryStream();
                    using (var stream = e.Open())
                        stream.CopyTo(content);
                    return content.ToArray();
                });
            }
        }

        public static string Codes(IEnumerable<Problem> problems) =>
            string.Join(" ", problems.Select(p => ProblemText.KeyOf(p.Code)));
    }
}

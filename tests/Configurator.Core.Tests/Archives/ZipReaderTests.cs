using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Configurator.Core.Archives;
using Configurator.Core.Problems;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Text;
using Xunit;

namespace Configurator.Core.Tests.Archives
{
    public class ZipReaderTests
    {
        private static readonly byte[] Description = ArchiveFixtures.RelayBytes;

        private static readonly byte[] Version = Encoding.UTF8.GetBytes(ArchiveFixtures.Write(
            ArchiveFixtures.RelayVersion(DescriptionFixtures.Device("relay.yaml")), DescriptionFixtures.Device("relay.yaml")));

        private static readonly byte[] Good = ArchiveFixtures.Zip(("device.yaml", Description), ("values/0001.json", Version));

        private static IReadOnlyList<ArchiveEntry> Read(byte[] file, out string codes)
        {
            var problems = new ProblemList("a.dpar");
            var result = SafeZipReader.Read(file, problems);
            codes = ArchiveFixtures.Codes(problems.Items);
            Assert.Equal(result == null, problems.HasErrors);
            foreach (var problem in problems.Items)
                Assert.NotEmpty(problem.ToString());
            return result;
        }

        [Fact]
        public void ReadsEntriesByNumber()
        {
            var entries = Read(ArchiveFixtures.Zip(("values/", new byte[0]), ("values/10000.json", Version), ("VALUES/0002.JSON", Version),
                ("Device.yaml", Description), ("values/0007.json", Version)), out var codes);
            Assert.Equal("", codes);
            Assert.Equal(new[] { 0, 2, 7, 10000 }, entries.Select(e => e.Number));
            Assert.Equal(Description, entries[0].Content);
            Assert.Equal(Version, entries[3].Content);
        }

        [Theory]
        [InlineData("../device.yaml")]
        [InlineData("values/../device.yaml")]
        [InlineData("values\\0002.json")]
        [InlineData("/values/0002.json")]
        [InlineData("C:/values/0002.json")]
        [InlineData("values/0002.json/")]
        [InlineData("values/002.json")]
        [InlineData("values/0000.json")]
        [InlineData("values/1234567890.json")]
        [InlineData("values/0001.json")]
        [InlineData("values/00001.json")]
        [InlineData("VALUES/0001.json")]
        [InlineData("values/٠٠٠٢.json")]
        [InlineData("DEVICE.yaml")]
        [InlineData("readme.txt")]
        [InlineData("other/")]
        public void UnexpectedNamesAreRefused(string name)
        {
            Read(ArchiveFixtures.Zip(("device.yaml", Description), ("values/0001.json", Version), (name, Version)), out var codes);
            Assert.Equal("unexpected-entry", codes);
        }

        [Fact]
        public void FolderEntryWithContentIsRefused()
        {
            Read(ArchiveFixtures.Zip(("device.yaml", Description), ("values/0001.json", Version), ("values/", Version)), out var codes);
            Assert.Equal("unexpected-entry", codes);
        }

        [Fact]
        public void MissingContentIsNamed()
        {
            Read(ArchiveFixtures.Zip(("values/0001.json", Version)), out var codes);
            Assert.Equal("missing-entry", codes);
            Read(ArchiveFixtures.Zip(("device.yaml", Description)), out codes);
            Assert.Equal("no-versions", codes);
            Read(ArchiveFixtures.Zip(), out codes);
            Assert.Equal("missing-entry no-versions", codes);
        }

        [Fact]
        public void EveryTruncationIsRefused()
        {
            for (var length = 0; length < Good.Length; length++)
                Assert.Null(Read(Good.Take(length).ToArray(), out _));
            Assert.Null(Read(Good.Concat(new byte[] { 0 }).ToArray(), out _));
        }

        [Fact]
        public void NoFlippedBitGivesWrongData()
        {
            var original = Read(Good, out _);
            var refused = 0;
            for (var i = 0; i < Good.Length; i++)
            {
                var file = (byte[])Good.Clone();
                file[i] ^= (byte)(1 << (i % 8));
                var entries = Read(file, out _);
                if (entries == null)
                {
                    refused++;
                    continue;
                }

                // Some fields, e.g. the time, carry no content.
                Assert.Equal(original.Select(e => e.Number), entries.Select(e => e.Number));
                Assert.All(entries.Zip(original, (a, b) => a.Content.SequenceEqual(b.Content)), Assert.True);
            }

            Assert.True(refused > Good.Length * 9 / 10, refused.ToString());
        }

        /// <summary>Changes a field of the first entry in the central directory.</summary>
        private static byte[] ChangeDirectory(int offset, params byte[] value)
        {
            var file = (byte[])Good.Clone();
            var end = file.Length - 22;
            var start = BitConverter.ToInt32(file, end + 16);
            Array.Copy(value, 0, file, start + offset, value.Length);
            return file;
        }

        [Fact]
        public void FalseFieldsAreRefused()
        {
            foreach (var file in new[]
            {
                ChangeDirectory(8, 1, 0), // encrypted
                ChangeDirectory(10, 12, 0), // another method
                ChangeDirectory(24, 255, 255, 255, 255), // ZIP64
                ChangeDirectory(34, 1, 0) // another part
            })
            {
                Read(file, out var codes);
                Assert.Equal("not-an-archive", codes);
            }

            Read(ChangeDirectory(24, 1, 0, 0, 0), out var damaged); // smaller size than the content
            Assert.Equal("damaged-entry", damaged);
            Read(ChangeDirectory(24, 0, 0, 0, 127), out damaged); // larger size than the content
            Assert.Equal("damaged-entry", damaged);
        }

        [Fact]
        public void SizesAreLimited()
        {
            Read(ArchiveFixtures.Zip(("device.yaml", new byte[ReadLimits.MaxFileBytes + 1]), ("values/0001.json", Version)), out var codes);
            Assert.Equal("limit-exceeded", codes);
            Assert.NotNull(Read(ArchiveFixtures.Zip(("device.yaml", new byte[ReadLimits.MaxFileBytes]), ("values/0001.json", Version)), out _));

            var many = Enumerable.Range(1, 8).Select(i => ($"values/{i:D4}.json", new byte[ReadLimits.MaxFileBytes]));
            Read(ArchiveFixtures.Zip(new[] { ("device.yaml", Description) }.Concat(many).ToArray()), out codes);
            Assert.Equal("limit-exceeded", codes);

            Read(new byte[ReadLimits.MaxArchiveBytes + 1], out codes);
            Assert.Equal("limit-exceeded", codes);
        }

        [Fact]
        public void NumberOfEntriesIsLimited()
        {
            var entries = Enumerable.Range(1, ReadLimits.MaxArchiveEntries).Select(i => ($"values/{i:D4}.json", new byte[1]))
                .Concat(new[] { ("device.yaml", Description) }).ToArray();
            Read(ArchiveFixtures.Zip(entries), out var codes);
            Assert.Equal("limit-exceeded", codes);
            Assert.NotNull(Read(ArchiveFixtures.Zip(entries.Skip(1).ToArray()), out _));
        }

        [Fact]
        public void CrcOfAKnownText() => Assert.Equal(0xCBF43926u, Crc32.Compute(Encoding.ASCII.GetBytes("123456789")));
    }
}

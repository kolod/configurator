using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using Configurator.Core.Problems;
using Configurator.Core.Text;

namespace Configurator.Core.Archives
{
    /// <summary>One unpacked and checked file of an archive.</summary>
    internal sealed class ArchiveEntry
    {
        public ArchiveEntry(string name, int number, byte[] content, DateTimeOffset time)
        {
            Name = name;
            Number = number;
            Content = content;
            Time = time;
        }

        /// <summary>As written in the ZIP file.</summary>
        public string Name { get; }

        /// <summary>Number of the version; 0 for the description.</summary>
        public int Number { get; }

        public byte[] Content { get; }
        public DateTimeOffset Time { get; }
    }

    /// <summary>
    /// Unpacks an untrusted ZIP file into memory. Nothing in the file causes an exception, stated sizes are not
    /// trusted, and every checksum is compared (contracts/archive.md).
    /// </summary>
    internal static class SafeZipReader
    {
        public const string DescriptionName = "device.yaml";

        /// <summary>Other ZIP tools add an entry for the folder.</summary>
        private const string FolderName = "values/";

        private static readonly Regex VersionName = new Regex(@"\Avalues/([0-9]{4,9})\.json\z",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        /// <summary>The description first, then the versions by number; null when there is a problem.</summary>
        public static IReadOnlyList<ArchiveEntry> Read(byte[] file, ProblemList problems)
        {
            if (file.Length > ReadLimits.MaxArchiveBytes)
            {
                Report(ProblemCode.LimitExceeded, Term.FileSize, ReadLimits.MaxArchiveBytes);
                return null;
            }

            var directory = ZipDirectory.TryRead(file);
            if (directory == null)
            {
                Report(ProblemCode.NotAnArchive);
                return null;
            }

            var numbers = CheckNames(directory, problems);
            if (problems.HasErrors)
                return null;

            try
            {
                using (var zip = new ZipArchive(new MemoryStream(file, false), ZipArchiveMode.Read))
                {
                    if (zip.Entries.Count != directory.Count)
                    {
                        Report(ProblemCode.NotAnArchive);
                        return null;
                    }

                    var result = Unpack(zip, directory, numbers, problems);
                    return problems.HasErrors ? null : result.OrderBy(e => e.Number).ToList();
                }
            }
            catch (Exception e) when (e is InvalidDataException || e is IOException || e is ArgumentException || e is NotSupportedException)
            {
                Report(ProblemCode.NotAnArchive);
                return null;
            }

            void Report(ProblemCode code, params object[] arguments) =>
                problems.Add(Severity.Error, code, null, null, null, arguments);
        }

        /// <summary>The version number of each entry: 0 for the description, -1 for the folder.</summary>
        private static IReadOnlyList<int> CheckNames(IReadOnlyList<ZipDirectory.Entry> directory, ProblemList problems)
        {
            var result = new List<int>();
            var seen = new HashSet<int>();
            foreach (var entry in directory)
            {
                var number = GetNumber(entry);
                if (number == null || !seen.Add(number.Value))
                    problems.Add(Severity.Error, ProblemCode.UnexpectedEntry, null, null, null, entry.Name);
                result.Add(number ?? -1);
            }

            if (seen.Count(n => n >= 0) > ReadLimits.MaxArchiveEntries)
                problems.Add(Severity.Error, ProblemCode.LimitExceeded, null, null, null, Term.ItemCount, ReadLimits.MaxArchiveEntries);
            if (!seen.Contains(0))
                problems.Add(Severity.Error, ProblemCode.MissingEntry, null, null, null, DescriptionName);
            if (!seen.Any(n => n > 0))
                problems.Add(Severity.Error, ProblemCode.NoVersions, null, null, null);
            return result;
        }

        private static int? GetNumber(ZipDirectory.Entry entry)
        {
            if (entry.Name.Equals(DescriptionName, StringComparison.OrdinalIgnoreCase))
                return 0;
            if (entry.Name.Equals(FolderName, StringComparison.OrdinalIgnoreCase) && entry.Size == 0)
                return -1;
            var match = VersionName.Match(entry.Name);
            var number = match.Success ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
            return number > 0 ? number : (int?)null;
        }

        private static List<ArchiveEntry> Unpack(ZipArchive zip, IReadOnlyList<ZipDirectory.Entry> directory,
            IReadOnlyList<int> numbers, ProblemList problems)
        {
            var result = new List<ArchiveEntry>();
            long total = 0;
            for (var i = 0; i < directory.Count; i++)
            {
                if (numbers[i] < 0)
                    continue;
                var name = directory[i].Name;
                var content = directory[i].IsNameConfirmed ? TryUnpack(zip.Entries[i], name, ReadLimits.MaxFileBytes) : null;
                if (content == null || (content.Length <= ReadLimits.MaxFileBytes &&
                                        (content.Length != directory[i].Size || Crc32.Compute(content) != directory[i].Crc)))
                {
                    problems.Add(Severity.Error, ProblemCode.DamagedEntry, null, null, null, name);
                    continue;
                }

                total += content.Length;
                var limit = content.Length > ReadLimits.MaxFileBytes ? ReadLimits.MaxFileBytes :
                    total > ReadLimits.MaxUnpackedBytes ? ReadLimits.MaxUnpackedBytes : 0;
                if (limit != 0)
                {
                    problems.Add(Severity.Error, ProblemCode.LimitExceeded, null, null, name, Term.FileSize, limit);
                    break;
                }

                result.Add(new ArchiveEntry(name, numbers[i], content, zip.Entries[i].LastWriteTime));
            }

            return result;
        }

        /// <summary>At most one byte more than the limit; null when the entry cannot be unpacked.</summary>
        private static byte[] TryUnpack(ZipArchiveEntry entry, string name, int limit)
        {
            if (entry.FullName != name)
                return null;
            try
            {
                using (var stream = entry.Open())
                    return StreamReading.ReadUpTo(stream, limit + 1);
            }
            catch (Exception e) when (!(e is OutOfMemoryException))
            {
                // Damaged data can fail in many ways inside the unpacking code.
                return null;
            }
        }
    }
}

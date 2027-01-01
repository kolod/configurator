using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using Configurator.Core.Descriptions;
using Configurator.Core.Problems;
using Configurator.Core.Text;

namespace Configurator.Core.Archives
{
    /// <summary>
    /// The description and all versions of one physical device (contracts/archive.md). This object is the state
    /// of the file when it was read; adding a version gives a new object.
    /// </summary>
    public sealed class ParameterArchive
    {
        public const string FileExtension = ".dpar";
        private const string TemporaryExtension = ".tmp";

        private readonly IArchiveFiles _files;
        private readonly byte[] _descriptionBytes;

        private ParameterArchive(string path, IArchiveFiles files, byte[] descriptionBytes, DeviceDescription description,
            IReadOnlyList<ValueVersion> versions, string hash)
        {
            Hash = hash;
            _descriptionBytes = descriptionBytes;
            Path = path;
            _files = files;
            Description = description;
            Versions = versions;
        }

        public string Path { get; }
        public DeviceDescription Description { get; }

        /// <summary>SHA-256 of the whole file as it was read.</summary>
        internal string Hash { get; }

        /// <summary>A copy of the description as it is stored, for another file and for comparing.</summary>
        public byte[] DescriptionBytes => (byte[])_descriptionBytes.Clone();

        /// <summary>Ordered by number, which is the order in which they were saved.</summary>
        public IReadOnlyList<ValueVersion> Versions { get; }

        /// <summary>Reads and checks the whole file. Problems of the content never cause an exception.</summary>
        /// <exception cref="IOException">The file cannot be accessed.</exception>
        /// <exception cref="UnauthorizedAccessException">The file cannot be accessed.</exception>
        public static ReadResult<ParameterArchive> Open(string path) => Open(path, FileReplacer.Instance);

        /// <summary>Creates an archive with its first version.</summary>
        /// <param name="descriptionBytes">Stored byte for byte.</param>
        /// <param name="includeSecrets">Only with the user's consent for this save.</param>
        /// <returns>The new archive, or the problems that prevented saving.</returns>
        /// <exception cref="IOException">See also <see cref="ArchiveSaveException"/>.</exception>
        /// <exception cref="UnauthorizedAccessException">The folder cannot be written.</exception>
        public static ReadResult<ParameterArchive> Create(string path, byte[] descriptionBytes, ValueVersion version,
            bool includeSecrets = false) => Create(path, descriptionBytes, version, includeSecrets, FileReplacer.Instance);

        /// <summary>
        /// Adds a version to the file as it is now on the disk, so that versions added meanwhile by another
        /// program are kept. The new version is the last one of the returned archive.
        /// </summary>
        /// <param name="includeSecrets">Only with the user's consent for this save.</param>
        /// <returns>The new state of the archive, or the problems that prevented saving.</returns>
        /// <exception cref="IOException">See also <see cref="ArchiveSaveException"/>.</exception>
        /// <exception cref="UnauthorizedAccessException">The file cannot be written.</exception>
        public ReadResult<ParameterArchive> AddVersion(ValueVersion version, bool includeSecrets = false) => Add(version, null, includeSecrets);

        /// <summary>
        /// Adds a version with the next number and leaves out the last one, in one save. It is refused with
        /// <see cref="SaveFailure.LastVersionChanged"/> if the last version on the disk is not the expected one.
        /// </summary>
        /// <param name="expected">The version to be replaced, as it was shown to the user: the last one of this archive.</param>
        /// <param name="includeSecrets">Only with the user's consent for this save.</param>
        /// <returns>The new state of the archive, or the problems that prevented saving.</returns>
        /// <exception cref="IOException">See also <see cref="ArchiveSaveException"/>.</exception>
        /// <exception cref="UnauthorizedAccessException">The file cannot be written.</exception>
        public ReadResult<ParameterArchive> ReplaceLast(ValueVersion expected, ValueVersion version, bool includeSecrets = false)
        {
            if (expected != Versions.Last())
                throw new ArgumentException("Only the last version can be replaced.", nameof(expected));
            return Add(version, expected, includeSecrets);
        }

        /// <summary>As <see cref="AddVersion"/>, but refused with <see cref="SaveFailure.FileChanged"/> if the file on the disk is not exactly this one.</summary>
        internal ReadResult<ParameterArchive> AddVersionToSame(ValueVersion version) => Save(Path, true, _files, problems =>
        {
            var entries = ReadSame();
            var entry = CreateEntry(version, entries.Max(e => e.Number) + 1, Description, false, problems);
            return entry == null ? null : entries.Concat(new[] { entry }).ToList();
        });

        /// <summary>
        /// Replaces the description and leaves every version as it is, byte for byte. Refused with <see cref="SaveFailure.FileChanged"/> if the file on
        /// the disk is not exactly this one, and with problems if the description or a version with it cannot be read.
        /// </summary>
        /// <returns>The new state of the archive, or the problems that prevented saving.</returns>
        internal ReadResult<ParameterArchive> ReplaceDescription(byte[] descriptionBytes, DateTimeOffset now) =>
            Save(Path, true, _files, problems => Replace(ReadSame(), descriptionBytes, now));

        /// <summary>What <see cref="ReplaceDescription"/> would give, without writing anything.</summary>
        internal ReadResult<ParameterArchive> TryDescription(byte[] descriptionBytes, DateTimeOffset now) =>
            Read(Pack(Replace(ReadSame(), descriptionBytes, now)), Path, _files, out _);

        /// <summary>The whole file as it is now on the disk, if it is still this one.</summary>
        internal byte[] ReadBytes()
        {
            var bytes = _files.Read(Path, ReadLimits.MaxArchiveBytes + 1);
            return GetHash(bytes) == Hash ? bytes : throw new ArchiveSaveException(SaveFailure.FileChanged, Path);
        }

        /// <summary>Copies the whole file under a new name with the time, and compares the copy.</summary>
        /// <param name="folder">Made if it does not exist.</param>
        /// <returns>The path of the copy.</returns>
        internal string CopyTo(string folder, DateTimeOffset now)
        {
            var content = ReadBytes();
            Directory.CreateDirectory(folder);
            var name = System.IO.Path.GetFileNameWithoutExtension(Path) + now.ToString(" yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture);
            var path = System.IO.Path.Combine(folder, name + FileExtension);
            for (var i = 2; _files.Exists(path); i++)
                path = System.IO.Path.Combine(folder, name + " (" + i.ToString(CultureInfo.InvariantCulture) + ")" + FileExtension);
            var isWritten = false;
            var stream = _files.CreateNew(path);
            try
            {
                using (stream)
                    _files.Write(stream, content);
                if (!_files.Read(path, ReadLimits.MaxArchiveBytes + 1).SequenceEqual(content))
                    throw new ArchiveSaveException(SaveFailure.WrittenFileDiffers, path);
                isWritten = true;
                return path;
            }
            finally
            {
                if (!isWritten)
                    TryDelete(path, _files);
            }
        }

        private IReadOnlyList<ArchiveEntry> ReadSame()
        {
            var current = Read(ReadBytes(), Path, _files, out var entries);
            return current.Value != null ? entries : throw new ArchiveSaveException(SaveFailure.FileChanged, Path);
        }

        private static List<ArchiveEntry> Replace(IReadOnlyList<ArchiveEntry> entries, byte[] descriptionBytes, DateTimeOffset now) =>
            new[] { new ArchiveEntry(entries[0].Name, 0, descriptionBytes, now) }.Concat(entries.Skip(1)).ToList();

        private static string GetHash(byte[] bytes)
        {
            using (var sha = SHA256.Create())
                return string.Concat(sha.ComputeHash(bytes).Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));
        }

        private ReadResult<ParameterArchive> Add(ValueVersion version, ValueVersion replaced, bool includeSecrets)
        {
            return Save(Path, true, _files, AddToCurrent);

            List<ArchiveEntry> AddToCurrent(List<Problem> problems)
            {
                var current = Read(_files.Read(Path, ReadLimits.MaxArchiveBytes + 1), Path, _files, out var entries);
                if (current.Value == null)
                {
                    problems.AddRange(current.Problems);
                    return null;
                }

                if (replaced != null)
                {
                    // The number alone would also fit another file that was put in this place.
                    var last = current.Value.Versions.Last();
                    if (last.Number != replaced.Number || last.Created != replaced.Created || !current.Value._descriptionBytes.SequenceEqual(_descriptionBytes))
                        throw new ArchiveSaveException(SaveFailure.LastVersionChanged, Path);
                }

                // Also the number of a replaced version is not used again (research R-7 of feature 003).
                var entry = CreateEntry(version, entries.Max(e => e.Number) + 1, current.Value.Description, includeSecrets, problems);
                return entry == null ? null : entries.Where(e => replaced == null || e.Number != replaced.Number).Concat(new[] { entry }).ToList();
            }
        }

        internal static ReadResult<ParameterArchive> Open(string path, IArchiveFiles files) =>
            Read(files.Read(path, ReadLimits.MaxArchiveBytes + 1), path, files, out _);

        internal static ReadResult<ParameterArchive> Create(string path, byte[] descriptionBytes, ValueVersion version,
            bool includeSecrets, IArchiveFiles files)
        {
            if (files.Exists(path))
                throw new ArchiveSaveException(SaveFailure.FileExists, path);
            return Save(path, false, files, problems =>
            {
                var description = DescriptionReader.Read(descriptionBytes, SafeZipReader.DescriptionName);
                if (description.Value == null)
                {
                    problems.AddRange(description.Problems);
                    return null;
                }

                var entry = CreateEntry(version, 1, description.Value, includeSecrets, problems);
                return entry == null
                    ? null
                    : new List<ArchiveEntry>
                    {
                        new ArchiveEntry(SafeZipReader.DescriptionName, 0, descriptionBytes, version.Created), entry
                    };
            });
        }

        private static ArchiveEntry CreateEntry(ValueVersion version, int number, DeviceDescription description,
            bool includeSecrets, List<Problem> problems)
        {
            var name = "values/" + number.ToString("D4", CultureInfo.InvariantCulture) + ".json";
            var list = new ProblemList(name);
            var content = VersionWriter.Write(version, description, includeSecrets, list);
            problems.AddRange(list.Items);
            return content == null ? null : new ArchiveEntry(name, number, content, version.Created);
        }

        /// <summary>
        /// The steps "Saving" of contracts/archive.md. The temporary file is created first, so it also keeps a
        /// second program from saving at the same time.
        /// </summary>
        /// <param name="collect">The entries of the new archive, or null with problems.</param>
        private static ReadResult<ParameterArchive> Save(string path, bool replace, IArchiveFiles files,
            Func<List<Problem>, List<ArchiveEntry>> collect)
        {
            var temporary = path + TemporaryExtension;
            if (files.Exists(temporary))
                throw new ArchiveSaveException(SaveFailure.TemporaryFileExists, temporary);

            var stream = files.CreateNew(temporary);
            var mustDelete = true;
            try
            {
                byte[] content;
                using (stream)
                {
                    var problems = new List<Problem>();
                    var entries = collect(problems);
                    if (entries == null)
                        return new ReadResult<ParameterArchive>(null, problems);
                    content = Pack(entries);
                    files.Write(stream, content);
                }

                var written = files.Read(temporary, ReadLimits.MaxArchiveBytes + 1);
                var result = Read(written, path, files, out _);
                // An archive that would exceed a limit is found here, before the original is touched.
                if (result.Value == null && content.Length > ReadLimits.MaxArchiveBytes)
                    return result;
                if (!written.SequenceEqual(content))
                    throw new ArchiveSaveException(SaveFailure.WrittenFileDiffers, temporary);
                if (result.Value == null)
                    return result;

                try
                {
                    files.Move(temporary, path, replace);
                }
                catch (IOException e)
                {
                    mustDelete = false;
                    throw new ArchiveSaveException(SaveFailure.ReplaceFailed, temporary, e);
                }

                mustDelete = false;
                return result;
            }
            finally
            {
                if (mustDelete)
                    TryDelete(temporary, files);
            }
        }

        private static void TryDelete(string path, IArchiveFiles files)
        {
            try
            {
                files.Delete(path);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                // The first error is more important; the next save reports the remaining file.
            }
        }

        private static byte[] Pack(IEnumerable<ArchiveEntry> entries)
        {
            var result = new MemoryStream();
            using (var zip = new ZipArchive(result, ZipArchiveMode.Create, true))
            {
                foreach (var entry in entries)
                {
                    var target = zip.CreateEntry(entry.Name, CompressionLevel.Optimal);
                    // The ZIP format has no other years; the real time is in the version itself.
                    target.LastWriteTime = entry.Time.Year >= 1980 && entry.Time.Year <= 2107
                        ? entry.Time
                        : new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
                    using (var stream = target.Open())
                        stream.Write(entry.Content, 0, entry.Content.Length);
                }
            }

            return result.ToArray();
        }

        private static ReadResult<ParameterArchive> Read(byte[] file, string path, IArchiveFiles files,
            out IReadOnlyList<ArchiveEntry> entries)
        {
            var problems = new ProblemList(System.IO.Path.GetFileName(path));
            entries = SafeZipReader.Read(file, problems);
            if (entries == null)
                return new ReadResult<ParameterArchive>(null, problems.Items);

            var description = DescriptionReader.Read(entries[0].Content, entries[0].Name);
            var all = new List<Problem>(description.Problems);
            if (description.Value == null)
                return new ReadResult<ParameterArchive>(null, all);

            var versions = new List<ValueVersion>();
            var errorCount = 0;
            foreach (var entry in entries.Skip(1))
            {
                var list = new ProblemList(entry.Name);
                var version = VersionReader.Read(entry.Content, entry.Number, description.Value, list);
                errorCount += list.ErrorCount;
                // Warnings must not crowd out the error that prevents opening.
                all.AddRange(list.Items.Where(p => p.Severity == Severity.Error || all.Count < ProblemList.MaxItems));
                // A file over a limit was made to exhaust the program, so the rest is not read.
                if (errorCount >= ProblemList.MaxItems || list.Items.Any(p => p.Code == ProblemCode.LimitExceeded))
                    break;
                versions.Add(version);
            }

            return new ReadResult<ParameterArchive>(
                errorCount > 0 ? null : new ParameterArchive(path, files, entries[0].Content, description.Value, versions, GetHash(file)), all);
        }
    }
}

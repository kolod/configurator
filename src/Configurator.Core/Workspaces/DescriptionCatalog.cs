using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security;
using Configurator.Core.Descriptions;
using Configurator.Core.Problems;
using Configurator.Core.Text;

namespace Configurator.Core.Workspaces
{
    public enum DescriptionPlace
    {
        /// <summary>Within the program.</summary>
        Shipped,

        /// <summary>In the folder next to the program.</summary>
        Folder,

        /// <summary>A file that the user chose.</summary>
        File,

        /// <summary>In a parameter file.</summary>
        Archive
    }

    /// <summary>A description with the bytes it was read from, or what is wrong with it.</summary>
    public sealed class DescriptionEntry
    {
        private readonly byte[] _bytes;

        internal DescriptionEntry(DescriptionPlace place, string name, byte[] bytes, DeviceDescription description,
            IReadOnlyList<Problem> problems, Exception error = null)
        {
            Place = place;
            Name = name;
            _bytes = bytes;
            Description = description;
            Problems = problems;
            Error = error;
        }

        public DescriptionPlace Place { get; }

        /// <summary>The name of the file; the whole path unless the place is <see cref="DescriptionPlace.Shipped"/>.</summary>
        public string Name { get; }

        /// <summary>Null when it cannot be used.</summary>
        public DeviceDescription Description { get; }

        public IReadOnlyList<Problem> Problems { get; }

        /// <summary>The file could not be accessed; null otherwise.</summary>
        public Exception Error { get; }

        /// <summary>A copy, for a new file.</summary>
        internal byte[] GetBytes() => (byte[])_bytes.Clone();

        internal bool HasSameBytes(DescriptionEntry other) => other == this || other._bytes.SequenceEqual(_bytes);
    }

    /// <summary>The descriptions that can be used without a parameter file (research R-11).</summary>
    public static class DescriptionCatalog
    {
        /// <summary>Of the descriptions next to the program (research R-11).</summary>
        public const string FolderName = "devices";

        /// <summary>Embedded descriptions have this before the name of their file.</summary>
        public const string ResourcePrefix = "Configurator.Devices.";

        public const string FileExtension = ".yaml";

        /// <summary>
        /// The shipped ones, then those of the folder, each in the order of names. The same device can be there
        /// several times. Subfolders are left out. Damaged ones have problems instead of a description.
        /// </summary>
        /// <param name="folder">May be missing.</param>
        /// <param name="shipped">The program with the embedded descriptions.</param>
        public static IReadOnlyList<DescriptionEntry> GetAll(string folder, Assembly shipped)
        {
            var result = new List<DescriptionEntry>();
            foreach (var name in shipped.GetManifestResourceNames().Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal)).OrderBy(n => n, StringComparer.Ordinal))
            {
                using (var stream = shipped.GetManifestResourceStream(name))
                    result.Add(Read(stream, DescriptionPlace.Shipped, name.Substring(ResourcePrefix.Length)));
            }

            string[] files;
            try
            {
                files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*" + FileExtension) : new string[0];
            }
            catch (Exception e) when (IsAccessError(e))
            {
                result.Add(new DescriptionEntry(DescriptionPlace.Folder, folder, null, null, new Problem[0], e));
                return result;
            }

            result.AddRange(files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).Select(f => Read(f, DescriptionPlace.Folder)));
            return result;
        }

        /// <summary>One file that the user chose.</summary>
        public static DescriptionEntry Read(string path) => Read(path, DescriptionPlace.File);

        private static DescriptionEntry Read(string path, DescriptionPlace place)
        {
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    return Read(stream, place, path);
            }
            catch (Exception e) when (IsAccessError(e))
            {
                return new DescriptionEntry(place, path, null, null, new Problem[0], e);
            }
        }

        private static DescriptionEntry Read(Stream stream, DescriptionPlace place, string name)
        {
            // One byte over the limit is enough to know that the file is too large.
            var bytes = StreamReading.ReadUpTo(stream, ReadLimits.MaxFileBytes + 1);
            var read = DescriptionReader.Read(bytes, name.Split('\\', '/').Last());
            return new DescriptionEntry(place, name, bytes, read.Value, read.Problems);
        }

        private static bool IsAccessError(Exception e) =>
            e is IOException || e is UnauthorizedAccessException || e is SecurityException || e is ArgumentException || e is NotSupportedException;
    }
}

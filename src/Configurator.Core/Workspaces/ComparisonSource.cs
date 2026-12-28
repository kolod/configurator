using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Archives;

namespace Configurator.Core.Workspaces
{
    /// <summary>One side of a comparison: a version of a file, or the connected device.</summary>
    public sealed class ComparisonSource
    {
        /// <summary>The connected device.</summary>
        public static readonly ComparisonSource Device = new ComparisonSource(null, null);

        internal ComparisonSource(ParameterArchive file, ValueVersion version)
        {
            File = file;
            Version = version;
        }

        /// <summary>Null for the device.</summary>
        public ParameterArchive File { get; }

        /// <summary>Null for the device.</summary>
        public ValueVersion Version { get; }

        public bool IsDevice => Version == null;

        public bool IsSame(ComparisonSource other) => other != null && IsDevice == other.IsDevice &&
            (IsDevice || IsIn(other.File) && Version.Number == other.Version.Number);

        internal bool IsIn(ParameterArchive file) => File != null && string.Equals(File.Path, file.Path, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>What can be compared, and what is proposed.</summary>
    public sealed class ComparisonOffer
    {
        private readonly bool _hasDevice;

        internal ComparisonOffer(ParameterArchive file, ParameterArchive other, bool hasDevice, ComparisonSource first, ComparisonSource second)
        {
            File = file;
            Other = other;
            _hasDevice = hasDevice;
            First = first;
            Second = second;
        }

        /// <summary>The open file.</summary>
        public ParameterArchive File { get; }

        /// <summary>The second file that was used last, or null.</summary>
        public ParameterArchive Other { get; }

        public ComparisonSource First { get; }

        /// <summary>Null if there is nothing yet to compare with.</summary>
        public ComparisonSource Second { get; }

        /// <summary>The device, then the versions of the open and of the second file, the newest ones first.</summary>
        /// <param name="other">The second file, or null.</param>
        public IReadOnlyList<ComparisonSource> GetSources(ParameterArchive other) =>
            (_hasDevice ? new[] { ComparisonSource.Device } : new ComparisonSource[0])
            .Concat(GetVersions(File)).Concat(other == null || other == File ? new ComparisonSource[0] : GetVersions(other)).ToList();

        /// <summary>
        /// The file of the source has another description than the open one, by which the values are shown, e.g. of
        /// another revision.
        /// </summary>
        public bool HasOtherDescription(ComparisonSource source) =>
            source?.File != null && source.File != File && !source.File.DescriptionBytes.SequenceEqual(File.DescriptionBytes);

        private static IEnumerable<ComparisonSource> GetVersions(ParameterArchive file) => file.Versions.Reverse().Select(v => new ComparisonSource(file, v));
    }

    /// <summary>How opening the second file of a comparison ended.</summary>
    public sealed class OtherFile
    {
        internal OtherFile(OpenResult result, ParameterArchive file, bool isOtherDevice)
        {
            Result = result;
            File = file;
            IsOtherDevice = isOtherDevice;
        }

        public OpenResult Result { get; }

        /// <summary>Null if it cannot be compared.</summary>
        public ParameterArchive File { get; }

        /// <summary>The file is good, but belongs to another type of device, so it is refused (FR-029).</summary>
        public bool IsOtherDevice { get; }
    }
}

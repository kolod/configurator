using System;
using System.Collections.Generic;
using System.IO;
using Configurator.Core.Problems;

namespace Configurator.Core.Archives
{
    /// <summary>Where a version is going to be saved: as a further one of a file, or as the first one of a new file.</summary>
    public sealed class ArchiveTarget
    {
        private readonly ParameterArchive _archive;
        private readonly byte[] _descriptionBytes;
        private readonly Action<ParameterArchive, IReadOnlyList<Problem>, Exception> _onTried;

        public ArchiveTarget(ParameterArchive archive)
        {
            _archive = archive ?? throw new ArgumentNullException(nameof(archive));
            Path = archive.Path;
        }

        /// <summary>A new file; its folder is made if it does not exist. A file with this name is never replaced.</summary>
        /// <param name="descriptionBytes">Stored byte for byte.</param>
        public ArchiveTarget(string path, byte[] descriptionBytes)
        {
            Path = path ?? throw new ArgumentNullException(nameof(path));
            _descriptionBytes = descriptionBytes ?? throw new ArgumentNullException(nameof(descriptionBytes));
        }

        private ArchiveTarget(ArchiveTarget other, Action<ParameterArchive, IReadOnlyList<Problem>, Exception> onTried) =>
            (Path, _archive, _descriptionBytes, _onTried) = (other.Path, other._archive, other._descriptionBytes, onTried);

        public string Path { get; }
        public bool IsNewFile => _archive == null;

        public static implicit operator ArchiveTarget(ParameterArchive archive) => archive == null ? null : new ArchiveTarget(archive);

        /// <summary>The same place, for somebody who has to know the result before anything else happens.</summary>
        /// <param name="onTried">Gets the file with the version, or the problems or the error. It may throw an <see cref="IOException"/>, as if saving had failed.</param>
        internal ArchiveTarget With(Action<ParameterArchive, IReadOnlyList<Problem>, Exception> onTried) => new ArchiveTarget(this, onTried);

        /// <summary>Secret values are left out.</summary>
        /// <returns>The file with the version as its last one, or the problems that prevented saving.</returns>
        /// <exception cref="IOException">See also <see cref="ArchiveSaveException"/>.</exception>
        /// <exception cref="UnauthorizedAccessException">The file or its folder cannot be written.</exception>
        internal ReadResult<ParameterArchive> Save(ValueVersion version)
        {
            ReadResult<ParameterArchive> result;
            try
            {
                result = Write(version);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                _onTried?.Invoke(null, new Problem[0], e);
                throw;
            }

            _onTried?.Invoke(result.Value, result.Problems, null);
            return result;
        }

        private ReadResult<ParameterArchive> Write(ValueVersion version)
        {
            if (_archive != null)
                return _archive.AddVersion(version);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path));
            return ParameterArchive.Create(Path, _descriptionBytes, version);
        }
    }
}

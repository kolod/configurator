using System;
using System.IO;

namespace Configurator.Core.Archives
{
    public enum SaveFailure
    {
        /// <summary>A new archive must not replace an existing file.</summary>
        FileExists,

        /// <summary>Another program is saving, or an earlier save failed and left its file for recovery.</summary>
        TemporaryFileExists,

        /// <summary>The written file has other content than intended.</summary>
        WrittenFileDiffers,

        /// <summary>The checked new archive could not get its final name and is left in the temporary file.</summary>
        ReplaceFailed,

        /// <summary>The last version is not the one to be replaced: another program has saved meanwhile.</summary>
        LastVersionChanged,

        /// <summary>The file is not the one that was shown: somebody has changed or replaced it meanwhile.</summary>
        FileChanged
    }

    /// <summary>Saving failed because of the file, not its content. The original archive is unchanged.</summary>
    public sealed class ArchiveSaveException : IOException
    {
        internal ArchiveSaveException(SaveFailure failure, string path, Exception inner = null)
            : base($"{failure}: {path}", inner)
        {
            Failure = failure;
            FilePath = path;
        }

        public SaveFailure Failure { get; }

        /// <summary>The existing file, or the temporary file.</summary>
        public string FilePath { get; }
    }
}

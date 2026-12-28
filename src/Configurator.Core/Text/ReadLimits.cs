namespace Configurator.Core.Text
{
    /// <summary>Limits for untrusted files, see contracts/archive.md.</summary>
    public static class ReadLimits
    {
        public const int MaxFileBytes = 8 * 1024 * 1024;
        public const int MaxNesting = 32;
        public const int MaxItems = 20000;

        /// <summary>Parts and constants of a condition written in a parameter; subparameters inherit it.</summary>
        public const int MaxConditionSize = 200;

        public const int MaxInterfaces = 32;
        public const int MaxArchiveBytes = 64 * 1024 * 1024;
        public const int MaxArchiveEntries = 10001;
        public const int MaxUnpackedBytes = 64 * 1024 * 1024;
    }
}

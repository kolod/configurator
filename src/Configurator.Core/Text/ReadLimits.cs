namespace Configurator.Core.Text
{
    /// <summary>Limits for untrusted files, see contracts/archive.md.</summary>
    public static class ReadLimits
    {
        public const int MaxFileBytes = 8 * 1024 * 1024;
        public const int MaxNesting = 32;
        public const int MaxItems = 20000;
        public const int MaxInterfaces = 32;
        public const int MaxArchiveBytes = 64 * 1024 * 1024;
        public const int MaxArchiveEntries = 10001;
        public const int MaxUnpackedBytes = 256 * 1024 * 1024;
    }
}

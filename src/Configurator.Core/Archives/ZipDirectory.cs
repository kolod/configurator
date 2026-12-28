using System.Collections.Generic;
using System.Text;

namespace Configurator.Core.Archives
{
    /// <summary>
    /// The central directory of a ZIP file, read only to get what <c>ZipArchive</c> hides: checksums,
    /// encryption, and features that the contract does not allow.
    /// </summary>
    internal static class ZipDirectory
    {
        private const int EndSize = 22;
        private const int EntrySize = 46;
        private const int LocalSize = 30;
        private const uint LocalSignature = 0x04034B50;
        private const uint EndSignature = 0x06054B50;
        private const uint EntrySignature = 0x02014B50;

        /// <summary>Encryption, strong encryption, and an encrypted directory.</summary>
        private const int ForbiddenFlags = 0x0001 | 0x0040 | 0x2000;

        private const int Utf8Flag = 0x0800;

        internal struct Entry
        {
            public string Name;
            public uint Crc;
            public uint Size;

            /// <summary>The name before the data is the same. No checksum covers the names.</summary>
            public bool IsNameConfirmed;
        }

        /// <summary>Null when the file is damaged or uses encryption, ZIP64, several parts or another method.</summary>
        public static IReadOnlyList<Entry> TryRead(byte[] file)
        {
            var end = file.Length - EndSize;
            while (end >= 0 && end >= file.Length - EndSize - ushort.MaxValue && U32(file, end) != EndSignature)
                end--;
            if (end < 0 || U32(file, end) != EndSignature || end + EndSize + U16(file, end + 20) != file.Length)
                return null;

            var count = U16(file, end + 10);
            long size = U32(file, end + 12);
            long start = U32(file, end + 16);
            // Nothing may stand between the directory and its end record, e.g. a ZIP64 record.
            if (U16(file, end + 4) != 0 || U16(file, end + 6) != 0 || U16(file, end + 8) != count || start + size != end)
                return null;

            var result = new List<Entry>();
            var position = (int)start;
            for (var i = 0; i < count; i++)
            {
                if (position + EntrySize > end || U32(file, position) != EntrySignature)
                    return null;
                var flags = U16(file, position + 8);
                var method = U16(file, position + 10);
                var nameLength = U16(file, position + 28);
                var next = position + EntrySize + nameLength + U16(file, position + 30) + U16(file, position + 32);
                if ((flags & ForbiddenFlags) != 0 || (method != 0 && method != 8) || U16(file, position + 34) != 0 ||
                    next > end || U32(file, position + 20) == uint.MaxValue || U32(file, position + 24) == uint.MaxValue ||
                    U32(file, position + 42) == uint.MaxValue)
                    return null;
                // Allowed names are ASCII, so the encoding matters only for messages.
                var encoding = (flags & Utf8Flag) != 0 ? Encoding.UTF8 : Encoding.GetEncoding(437);
                result.Add(new Entry
                {
                    Name = encoding.GetString(file, position + EntrySize, nameLength),
                    Crc = U32(file, position + 16),
                    Size = U32(file, position + 24),
                    IsNameConfirmed = HasLocalName(file, U32(file, position + 42), start, position + EntrySize, nameLength)
                });
                position = next;
            }

            return position == end ? result : null;
        }

        private static bool HasLocalName(byte[] file, long local, long limit, int name, int nameLength)
        {
            if (local + LocalSize + nameLength > limit || U32(file, (int)local) != LocalSignature ||
                U16(file, (int)local + 26) != nameLength)
                return false;
            for (var i = 0; i < nameLength; i++)
            {
                if (file[local + LocalSize + i] != file[name + i])
                    return false;
            }

            return true;
        }

        private static int U16(byte[] data, int offset) => data[offset] | data[offset + 1] << 8;

        private static uint U32(byte[] data, int offset) => (uint)(U16(data, offset) | U16(data, offset + 2) << 16);
    }
}

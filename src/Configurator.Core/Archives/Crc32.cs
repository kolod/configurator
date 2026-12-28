using System.Linq;

namespace Configurator.Core.Archives
{
    /// <summary>The checksum of the ZIP format, which .NET Framework 4.8 does not check (research R-3).</summary>
    internal static class Crc32
    {
        private static readonly uint[] Table = Enumerable.Range(0, 256).Select(i =>
        {
            var value = (uint)i;
            for (var bit = 0; bit < 8; bit++)
                value = (value & 1) != 0 ? (value >> 1) ^ 0xEDB88320 : value >> 1;
            return value;
        }).ToArray();

        public static uint Compute(byte[] data)
        {
            var crc = 0xFFFFFFFF;
            foreach (var b in data)
                crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
            return ~crc;
        }
    }
}

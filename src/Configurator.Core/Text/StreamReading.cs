using System;
using System.IO;

namespace Configurator.Core.Text
{
    internal static class StreamReading
    {
        /// <summary>The content of a stream, but not more than the given number of bytes.</summary>
        public static byte[] ReadUpTo(Stream stream, int limit)
        {
            var result = new MemoryStream();
            var chunk = new byte[81920];
            int count;
            while (result.Length < limit && (count = stream.Read(chunk, 0, (int)Math.Min(chunk.Length, limit - result.Length))) > 0)
                result.Write(chunk, 0, count);
            return result.ToArray();
        }
    }
}

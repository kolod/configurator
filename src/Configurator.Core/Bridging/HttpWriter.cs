using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Configurator.Core.Bridging
{
    /// <summary>The side of an HTTP/1.1 connection to which answers go. Every method throws an <see cref="IOException"/> if the connection has ended.</summary>
    internal sealed class HttpWriter
    {
        private static readonly IReadOnlyDictionary<int, string> Reasons = new Dictionary<int, string>
        {
            [200] = "OK", [202] = "Accepted", [204] = "No Content", [400] = "Bad Request", [401] = "Unauthorized", [403] = "Forbidden", [404] = "Not Found",
            [405] = "Method Not Allowed", [406] = "Not Acceptable", [408] = "Request Timeout", [413] = "Content Too Large", [415] = "Unsupported Media Type",
            [421] = "Misdirected Request", [431] = "Request Header Fields Too Large", [500] = "Internal Server Error", [502] = "Bad Gateway", [503] = "Service Unavailable"
        };

        private static readonly byte[] LineEnd = { (byte)'\r', (byte)'\n' };

        private readonly Stream _stream;

        public HttpWriter(Stream stream) => _stream = stream;

        /// <summary>The agent may send the body now.</summary>
        public void Continue()
        {
            var bytes = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");
            _stream.Write(bytes, 0, bytes.Length);
        }

        /// <param name="isLast">The connection ends afterwards.</param>
        public void Write(int status, IReadOnlyList<KeyValuePair<string, string>> fields, byte[] body, bool isLast)
        {
            // These never have a body, and so no length.
            var head = CreateHead(status, fields, HasBody(status) ? "Content-Length: " + body.Length.ToString(CultureInfo.InvariantCulture) : null, isLast);
            var all = new byte[head.Length + body.Length];
            head.CopyTo(all, 0);
            body.CopyTo(all, head.Length);
            _stream.Write(all, 0, all.Length);
        }

        /// <summary>The answer follows in parts of unknown number.</summary>
        public void Begin(int status, IReadOnlyList<KeyValuePair<string, string>> fields, bool isLast)
        {
            var head = CreateHead(status, fields, "Transfer-Encoding: chunked", isLast);
            _stream.Write(head, 0, head.Length);
        }

        public void WritePart(byte[] part)
        {
            // An empty one would be the end.
            if (part.Length > 0)
                WriteChunk(part);
        }

        public void End() => WriteChunk(new byte[0]);

        public static bool HasBody(int status) => status != 204 && status != 304;

        private void WriteChunk(byte[] part)
        {
            var bytes = new MemoryStream();
            var length = Encoding.ASCII.GetBytes(part.Length.ToString("X", CultureInfo.InvariantCulture) + "\r\n");
            bytes.Write(length, 0, length.Length);
            bytes.Write(part, 0, part.Length);
            bytes.Write(LineEnd, 0, LineEnd.Length);
            _stream.Write(bytes.GetBuffer(), 0, (int)bytes.Length);
        }

        private static byte[] CreateHead(int status, IReadOnlyList<KeyValuePair<string, string>> fields, string length, bool isLast)
        {
            var text = new StringBuilder("HTTP/1.1 ").Append(status.ToString(CultureInfo.InvariantCulture)).Append(' ')
                .Append(Reasons.TryGetValue(status, out var reason) ? reason : "").Append("\r\n");
            foreach (var field in fields)
                text.Append(field.Key).Append(": ").Append(field.Value).Append("\r\n");
            if (length != null)
                text.Append(length).Append("\r\n");
            if (isLast)
                text.Append("Connection: close\r\n");
            return HttpReader.Latin.GetBytes(text.Append("\r\n").ToString());
        }
    }
}

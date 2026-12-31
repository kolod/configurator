using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Configurator.Core.Bridging
{
    /// <summary>A request that the bridge answers itself with this status, because it cannot be read. The connection ends then.</summary>
    internal sealed class HttpException : Exception
    {
        public HttpException(int status) : base("HTTP " + status.ToString(CultureInfo.InvariantCulture)) => Status = status;

        public int Status { get; }
    }

    /// <summary>The head of a request, as far as it is sure what it means.</summary>
    internal sealed class HttpRequest
    {
        private const string NameSigns = "!#$%&'*+-.^_`|~";

        /// <summary>Two of them could be understood in two ways.</summary>
        private static readonly string[] SingleFields =
            { "Host", "Authorization", "Content-Type", "Content-Length", "Transfer-Encoding", "Expect", "Last-Event-ID", "Mcp-Session-Id", "Mcp-Protocol-Version" };

        /// <param name="lines">Without the line ends.</param>
        /// <exception cref="HttpException"/>
        public HttpRequest(IReadOnlyList<string> lines)
        {
            var parts = lines[0].Split(' ');
            if (parts.Length != 3 || !IsName(parts[0]) || parts[1].Length == 0 || !IsValue(parts[1]) || parts[2] != "HTTP/1.1")
                throw new HttpException(400);
            (Method, Target) = (parts[0], parts[1]);
            var fields = new List<KeyValuePair<string, string>>();
            foreach (var line in lines.Skip(1))
            {
                // A line that begins with a space, which once continued the one before, has no name.
                var colon = line.IndexOf(':');
                if (colon < 1 || !IsName(line.Substring(0, colon)) || !IsValue(line))
                    throw new HttpException(400);
                fields.Add(new KeyValuePair<string, string>(line.Substring(0, colon), line.Substring(colon + 1).Trim(' ', '\t')));
            }

            Fields = fields;
            if (SingleFields.Any(n => fields.Count(f => IsSame(f.Key, n)) > 1) || Get("Host") == null)
                throw new HttpException(400);
            var (length, encoding, expected) = (Get("Content-Length"), Get("Transfer-Encoding"), Get("Expect"));
            if (length != null && encoding != null || encoding != null && !IsSame(encoding, "chunked") || expected != null && !IsSame(expected, "100-continue"))
                throw new HttpException(400);
            if (length != null)
            {
                if (length.Length == 0 || length.Any(c => c < '0' || c > '9'))
                    throw new HttpException(400);
                // One that is too long for a number is too long for everything.
                Length = long.TryParse(length, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : long.MaxValue;
            }

            IsChunked = encoding != null;
            IsAwaitingContinue = expected != null;
            IsLast = fields.Where(f => IsSame(f.Key, "Connection")).SelectMany(f => f.Value.Split(',')).Any(v => IsSame(v.Trim(), "close"));
        }

        public string Method { get; }
        public string Target { get; }
        public IReadOnlyList<KeyValuePair<string, string>> Fields { get; }

        /// <summary>Of the body; 0 also if it comes in chunks.</summary>
        public long Length { get; }

        public bool IsChunked { get; }

        /// <summary>The body comes only after a word of the server.</summary>
        public bool IsAwaitingContinue { get; }

        /// <summary>The agent wants no further request on this connection.</summary>
        public bool IsLast { get; }

        /// <summary>The first value, or null. Letter case does not matter.</summary>
        public string Get(string name) => Fields.Where(f => IsSame(f.Key, name)).Select(f => f.Value).FirstOrDefault();

        public static bool IsName(string text) => text.Length > 0 && text.All(c => c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || NameSigns.IndexOf(c) >= 0);

        /// <summary>No line breaks and other control characters, and nothing that needs more than one byte.</summary>
        public static bool IsValue(string text) => text.All(c => c == '\t' || c >= ' ' && c < '\x7F' || c >= '\xA0' && c <= '\xFF');

        private static bool IsSame(string first, string second) => first.Equals(second, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The side of an HTTP/1.1 connection from which requests come, one after the other (research R-3). It refuses everything that two programs
    /// could understand differently.
    /// </summary>
    internal sealed class HttpReader
    {
        public const int MaxHead = 32 * 1024;
        public const int MaxBody = 4 * 1024 * 1024;

        private const int MaxChunkLine = 1024;

        /// <summary>One byte is one character, so nothing gets lost.</summary>
        internal static readonly Encoding Latin = Encoding.GetEncoding(28591);

        private readonly Stream _stream;
        private readonly byte[] _chunk = new byte[16 * 1024];

        /// <summary>What has come and is not used yet.</summary>
        private byte[] _data = new byte[0];

        private int _start;

        /// <summary>Reads into <see cref="_chunk"/>, or null. One can stay under way while an answer is written.</summary>
        private Task<int> _pending;

        public HttpReader(Stream stream) => _stream = stream;

        private int Count => _data.Length - _start;

        /// <summary>Waits until something comes.</summary>
        /// <returns>False if the connection has ended.</returns>
        /// <exception cref="TimeoutException"/>
        /// <exception cref="IOException"/>
        public bool Wait(TimeSpan limit) => Count > 0 || Fill(limit);

        /// <returns>Null if the connection has ended before a request.</returns>
        /// <exception cref="HttpException">It is not one, or takes too long.</exception>
        /// <exception cref="IOException"/>
        public HttpRequest ReadHead(TimeSpan limit)
        {
            var watch = Stopwatch.StartNew();
            var isFirst = true;
            while (true)
            {
                var lines = new List<string>();
                for (var rest = MaxHead;;)
                {
                    var line = ReadLine(rest, 431, () => limit - watch.Elapsed, lines.Count == 0);
                    if (line == null)
                        return null;
                    if (line.Length == 0)
                        break;
                    lines.Add(line);
                    rest -= line.Length + 2;
                }

                if (lines.Count > 0)
                    return new HttpRequest(lines);
                // One empty line before a request is allowed; some clients send it after a body.
                if (!isFirst)
                    throw new HttpException(400);
                isFirst = false;
            }
        }

        /// <param name="limit">From one part to the next.</param>
        /// <exception cref="HttpException"/>
        /// <exception cref="IOException"/>
        public byte[] ReadBody(HttpRequest request, TimeSpan limit)
        {
            var body = new MemoryStream();
            if (!request.IsChunked)
            {
                if (request.Length > MaxBody)
                    throw new HttpException(413);
                Take((int)request.Length, body, limit);
                return body.ToArray();
            }

            while (true)
            {
                var size = ReadLine(MaxChunkLine, 400, () => limit, false).Split(';')[0].TrimEnd(' ', '\t');
                if (size.Length == 0 || size.Length > 16 || !size.All(Uri.IsHexDigit))
                    throw new HttpException(400);
                var length = ulong.Parse(size, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
                if (length > (ulong)(MaxBody - body.Length))
                    throw new HttpException(413);
                if (length == 0)
                    break;
                Take((int)length, body, limit);
                if (ReadLine(2, 400, () => limit, false).Length > 0)
                    throw new HttpException(400);
            }

            // Fields behind the body mean nothing here.
            for (var rest = MaxHead;;)
            {
                var line = ReadLine(rest, 431, () => limit, false);
                if (line.Length == 0)
                    return body.ToArray();
                rest -= line.Length + 2;
            }
        }

        /// <summary>Looks for the end of the connection while the answer is being made.</summary>
        /// <param name="onGone">Called at most once, on any thread.</param>
        public void Watch(Action onGone)
        {
            Begin();
            _pending.ContinueWith(t =>
            {
                if (t.IsFaulted || t.Result == 0)
                    onGone();
            }, TaskContinuationOptions.ExecuteSynchronously);
        }

        private void Begin()
        {
            if (_pending != null)
                return;
            try
            {
                _pending = _stream.ReadAsync(_chunk, 0, _chunk.Length);
            }
            catch (InvalidOperationException e)
            {
                throw new IOException(e.Message, e);
            }
        }

        private bool Fill(TimeSpan limit)
        {
            Begin();
            try
            {
                if (limit <= TimeSpan.Zero && !_pending.IsCompleted || !_pending.Wait(limit > TimeSpan.Zero ? limit : TimeSpan.Zero))
                    throw new TimeoutException();
            }
            catch (AggregateException e)
            {
                throw new IOException("The connection has ended.", e.InnerException);
            }

            var count = _pending.Result;
            _pending = null;
            if (count == 0)
                return false;
            var data = new byte[Count + count];
            Buffer.BlockCopy(_data, _start, data, 0, Count);
            Buffer.BlockCopy(_chunk, 0, data, data.Length - count, count);
            (_data, _start) = (data, 0);
            return true;
        }

        private void Demand(TimeSpan limit)
        {
            try
            {
                if (!Fill(limit))
                    throw new EndOfStreamException();
            }
            catch (TimeoutException)
            {
                throw new HttpException(408);
            }
        }

        /// <summary>Without its end, CR LF; anything else as an end is a mistake.</summary>
        /// <param name="status">If the line is too long.</param>
        /// <param name="canEnd">The connection may end here, then the result is null.</param>
        private string ReadLine(int maxLength, int status, Func<TimeSpan> getLimit, bool canEnd)
        {
            for (var searched = 0;;)
            {
                var end = Array.IndexOf(_data, (byte)'\n', _start + searched);
                var length = end < 0 ? Count : end - _start + 1;
                if (length > maxLength)
                    throw new HttpException(status);
                if (end >= 0)
                {
                    if (length < 2 || _data[end - 1] != '\r')
                        throw new HttpException(400);
                    var line = Latin.GetString(_data, _start, length - 2);
                    _start = end + 1;
                    return line;
                }

                searched = Count;
                if (canEnd && Count == 0)
                {
                    try
                    {
                        if (!Fill(getLimit()))
                            return null;
                    }
                    catch (TimeoutException)
                    {
                        throw new HttpException(408);
                    }
                }
                else
                    Demand(getLimit());
            }
        }

        private void Take(int length, Stream target, TimeSpan limit)
        {
            while (length > 0)
            {
                if (Count == 0)
                    Demand(limit);
                var count = Math.Min(length, Count);
                target.Write(_data, _start, count);
                _start += count;
                length -= count;
            }
        }
    }
}

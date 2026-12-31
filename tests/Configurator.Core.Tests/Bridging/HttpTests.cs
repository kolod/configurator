using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Bridging;
using Xunit;

namespace Configurator.Core.Tests.Bridging
{
    /// <summary>Which bytes are a request, and what is written as an answer (research R-3).</summary>
    public class HttpTests
    {
        private const string Host = "Host: 127.0.0.1:1\r\n";
        private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

        /// <summary>Gives everything in pieces, and then silence or the end.</summary>
        private sealed class PieceStream : MemoryStream
        {
            private readonly int _piece;
            private readonly bool _isSilent;

            public PieceStream(string text, int piece, bool isSilent) : base(HttpReader.Latin.GetBytes(text)) => (_piece, _isSilent) = (piece, isSilent);

            public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, _piece));

            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token) =>
                _isSilent && Position == Length ? new TaskCompletionSource<int>().Task : Task.FromResult(Read(buffer, offset, count));
        }

        private static HttpReader Open(string text, int piece = int.MaxValue, bool isSilent = false) => new HttpReader(new PieceStream(text, piece, isSilent));

        private static (HttpRequest Request, string Body) Read(HttpReader reader)
        {
            var request = reader.ReadHead(Limit);
            return (request, request == null ? null : HttpReader.Latin.GetString(reader.ReadBody(request, Limit)));
        }

        private static int Fails(string text, int piece = int.MaxValue) => Assert.Throws<HttpException>(() => Read(Open(text, piece))).Status;

        [Theory]
        [InlineData(1)]
        [InlineData(7)]
        [InlineData(100000)]
        public void ReadsSeveralRequestsFromOneConnection(int piece)
        {
            var reader = Open("POST /mcp HTTP/1.1\r\n" + Host + "Content-Length: 5\r\nX-Text:  \t a:b \xE4 \t\r\n\r\nh\r\nlo" +
                              "\r\nPOST /mcp HTTP/1.1\r\nhost: x\r\ntransfer-encoding: Chunked\r\n\r\n3\r\nabc\r\n00A;name=\"v\"\r\n0123456789\r\n0\r\nTrailer: x\r\n\r\n" +
                              "GET /mcp HTTP/1.1\r\n" + Host + "Connection: keep-alive, Close\r\nExpect: 100-Continue\r\n\r\n", piece);
            var (request, body) = Read(reader);
            Assert.Equal(("POST", "/mcp", "a:b \xE4", "h\r\nlo"), (request.Method, request.Target, request.Get("x-text"), body));
            Assert.False(request.IsLast || request.IsAwaitingContinue || request.IsChunked);
            (request, body) = Read(reader);
            Assert.Equal(("x", "abc0123456789"), (request.Get("Host"), body));
            (request, body) = Read(reader);
            Assert.Equal(("GET", ""), (request.Method, body));
            Assert.True(request.IsLast && request.IsAwaitingContinue);
            Assert.Null(reader.ReadHead(Limit));
        }

        /// <summary>Everything that two programs could understand in different ways.</summary>
        [Theory]
        [InlineData("GET /mcp HTTP/1.0\r\nHost: x\r\n\r\n")]
        [InlineData("GET /mcp HTTP/2\r\nHost: x\r\n\r\n")]
        [InlineData("GET /mcp\r\nHost: x\r\n\r\n")]
        [InlineData("GET  /mcp HTTP/1.1\r\nHost: x\r\n\r\n")]
        [InlineData("G(T /mcp HTTP/1.1\r\nHost: x\r\n\r\n")]
        [InlineData("\r\n\r\nGET /mcp HTTP/1.1\r\nHost: x\r\n\r\n")]
        [InlineData("GET /mcp HTTP/1.1\nHost: x\n\n")]
        [InlineData("GET /mcp HTTP/1.1\r\nHost: x\n\r\n")]
        [InlineData("GET /mcp HTTP/1.1\r\n\r\n")]
        [InlineData("GET /mcp HTTP/1.1\r\nHost: x\r\nHost: x\r\n\r\n")]
        [InlineData("GET /mcp HTTP/1.1\r\nHost : x\r\n\r\n")]
        [InlineData("GET /mcp HTTP/1.1\r\nHost: x\r\n folded\r\n\r\n")]
        [InlineData("GET /mcp HTTP/1.1\r\nHost: x\r\nA: b\rc\r\n\r\n")]
        [InlineData("GET /mcp HTTP/1.1\r\nHost: x\r\nA: b\0c\r\n\r\n")]
        [InlineData("GET /mcp HTTP/1.1\r\nHost: x\r\nA: b\u0085c\r\n\r\n")]
        [InlineData("GET /mcp HTTP/1.1\r\nHost: x\r\n: b\r\n\r\n")]
        [InlineData("GET /mcp HTTP/1.1\r\nHost: x\r\nnothing\r\n\r\n")]
        [InlineData("GET /mcp HTTP/1.1\r\nHost: x\r\nAuthorization: a\r\nauthorization: b\r\n\r\n")]
        [InlineData("GET /mcp HTTP/1.1\r\nHost: x\r\nExpect: something\r\n\r\n")]
        [InlineData("POST /mcp HTTP/1.1\r\nHost: x\r\nContent-Length: 1\r\nContent-Length: 1\r\n\r\na")]
        [InlineData("POST /mcp HTTP/1.1\r\nHost: x\r\nContent-Length: 1, 1\r\n\r\na")]
        [InlineData("POST /mcp HTTP/1.1\r\nHost: x\r\nContent-Length: +1\r\n\r\na")]
        [InlineData("POST /mcp HTTP/1.1\r\nHost: x\r\nContent-Length: 0x1\r\n\r\na")]
        [InlineData("POST /mcp HTTP/1.1\r\nHost: x\r\nContent-Length:\r\n\r\na")]
        [InlineData("POST /mcp HTTP/1.1\r\nHost: x\r\nContent-Length: 1\r\nTransfer-Encoding: chunked\r\n\r\n0\r\n\r\n")]
        [InlineData("POST /mcp HTTP/1.1\r\nHost: x\r\nTransfer-Encoding: gzip, chunked\r\n\r\n0\r\n\r\n")]
        [InlineData("POST /mcp HTTP/1.1\r\nHost: x\r\nTransfer-Encoding: identity\r\n\r\n")]
        [InlineData("POST /mcp HTTP/1.1\r\nHost: x\r\nTransfer-Encoding: chunked\r\n\r\n-1\r\n\r\n")]
        [InlineData("POST /mcp HTTP/1.1\r\nHost: x\r\nTransfer-Encoding: chunked\r\n\r\n0x1\r\na\r\n0\r\n\r\n")]
        [InlineData("POST /mcp HTTP/1.1\r\nHost: x\r\nTransfer-Encoding: chunked\r\n\r\n\r\n0\r\n\r\n")]
        [InlineData("POST /mcp HTTP/1.1\r\nHost: x\r\nTransfer-Encoding: chunked\r\n\r\n1\r\nab\r\n0\r\n\r\n")]
        [InlineData("POST /mcp HTTP/1.1\r\nHost: x\r\nTransfer-Encoding: chunked\r\n\r\n1\na\r\n0\r\n\r\n")]
        [InlineData("\x16\x03\x01\x02\n")]
        public void WhatIsNotClearIsRefused(string text)
        {
            Assert.Equal(400, Fails(text));
            Assert.Equal(400, Fails(text, 1));
        }

        [Fact]
        public void LengthsAreLimited()
        {
            const string start = "POST /mcp HTTP/1.1\r\n" + Host;
            var rest = HttpReader.MaxHead - start.Length - "A: \r\n\r\n".Length;
            Assert.NotNull(Read(Open(start + "A: " + new string('x', rest) + "\r\n\r\n")).Request);
            Assert.Equal(431, Fails(start + "A: " + new string('x', rest + 1) + "\r\n\r\n"));
            Assert.Equal(431, Fails(start + string.Concat(Enumerable.Repeat("A: b\r\n", 10000))));
            Assert.Equal(431, Fails(new string('x', 100000)));

            var body = new string('b', HttpReader.MaxBody);
            Assert.Equal(body, Read(Open(start + "Content-Length: " + body.Length + "\r\n\r\n" + body)).Body);
            Assert.Equal(413, Fails(start + "Content-Length: " + (body.Length + 1) + "\r\n\r\n"));
            Assert.Equal(413, Fails(start + "Content-Length: 99999999999999999999999999\r\n\r\n"));
            Assert.Equal(body, Read(Open(start + "Transfer-Encoding: chunked\r\n\r\n400000\r\n" + body + "\r\n0\r\n\r\n")).Body);
            Assert.Equal(413, Fails(start + "Transfer-Encoding: chunked\r\n\r\n400000\r\n" + body + "\r\n1\r\nb\r\n0\r\n\r\n"));
            Assert.Equal(413, Fails(start + "Transfer-Encoding: chunked\r\n\r\nFFFFFFFFFFFFFFFF\r\n"));
            Assert.Equal(400, Fails(start + "Transfer-Encoding: chunked\r\n\r\n1;" + new string('x', 2000) + "\r\n"));
            Assert.Equal(431, Fails(start + "Transfer-Encoding: chunked\r\n\r\n0\r\n" + string.Concat(Enumerable.Repeat("A: b\r\n", 10000))));
        }

        [Theory]
        [InlineData("GET /mcp HTTP/1.1\r\nHo")]
        [InlineData("POST /mcp HTTP/1.1\r\nHost: x\r\nContent-Length: 5\r\n\r\nabc")]
        [InlineData("POST /mcp HTTP/1.1\r\nHost: x\r\nTransfer-Encoding: chunked\r\n\r\n5\r\nabc")]
        [InlineData("POST /mcp HTTP/1.1\r\nHost: x\r\nTransfer-Encoding: chunked\r\n\r\n3\r\nabc\r\n")]
        public void AnEndInsideARequestIsNoRequest(string text)
        {
            Assert.Throws<EndOfStreamException>(() => Read(Open(text)));
            var reader = Open(text, isSilent: true);
            var time = TimeSpan.FromMilliseconds(50);
            Assert.Equal(408, Assert.Throws<HttpException>(() => reader.ReadBody(reader.ReadHead(time), time)).Status);
        }

        [Fact]
        public void TheEndOfTheConnectionIsNoticedDuringAnAnswer()
        {
            var isGone = 0;
            var reader = Open("GET /mcp HTTP/1.1\r\n" + Host + "\r\n");
            reader.ReadHead(Limit);
            reader.Watch(() => Interlocked.Increment(ref isGone));
            Assert.Equal(1, isGone);

            // The next request is no end, and does not get lost.
            reader = Open("GET /mcp HTTP/1.1\r\n" + Host + "\r\nGET /second HTTP/1.1\r\n" + Host + "\r\n", 20);
            reader.ReadHead(Limit);
            reader.Watch(() => Interlocked.Increment(ref isGone));
            Assert.Equal("/second", reader.ReadHead(Limit).Target);
            Assert.Equal(1, isGone);
        }

        [Fact]
        public void WritesAnswers()
        {
            var field = new[] { new KeyValuePair<string, string>("Mcp-Session-Id", "\xE4") };
            Assert.Equal("HTTP/1.1 404 Not Found\r\nMcp-Session-Id: \xE4\r\nContent-Length: 2\r\n\r\nab", Write(w => w.Write(404, field, new[] { (byte)'a', (byte)'b' }, false)));
            Assert.Equal("HTTP/1.1 202 Accepted\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", Write(w => w.Write(202, new KeyValuePair<string, string>[0], new byte[0], true)));
            Assert.Equal("HTTP/1.1 204 No Content\r\n\r\n", Write(w => w.Write(204, new KeyValuePair<string, string>[0], new byte[0], false)));
            Assert.Equal("HTTP/1.1 299 \r\nTransfer-Encoding: chunked\r\n\r\n12\r\n012345678901234567\r\n0\r\n\r\n", Write(w =>
            {
                w.Begin(299, new KeyValuePair<string, string>[0], false);
                w.WritePart(new byte[0]);
                w.WritePart(Encoding.ASCII.GetBytes("012345678901234567"));
                w.End();
            }));
            Assert.Equal("HTTP/1.1 100 Continue\r\n\r\n", Write(w => w.Continue()));

            string Write(Action<HttpWriter> action)
            {
                var stream = new MemoryStream();
                action(new HttpWriter(stream));
                return HttpReader.Latin.GetString(stream.ToArray());
            }
        }

        /// <summary>However the parts are cut, only whole events go on, and no byte gets lost or changed.</summary>
        [Theory]
        [InlineData("data: a\n\ndata: b\ndata: c\n\n: remark\n\nda", "data: a\n\ndata: b\ndata: c\n\n: remark\n\n")]
        [InlineData("data: a\r\n\r\ndata: b\r\ndata: c\r\n\r\nid: 1\r\n", "data: a\r\n\r\ndata: b\r\ndata: c\r\n\r\n")]
        [InlineData("data: a\r\rdata: b\r", "data: a\r\r")]
        [InlineData("data: a\n\r\ndata: b\r\n\ndata: c\r\n", "data: a\n\r\ndata: b\r\n\n")]
        [InlineData("data: a\n", "")]
        [InlineData("\n\n", "\n\n")]
        public void EventsStayWhole(string text, string whole)
        {
            var bytes = Encoding.ASCII.GetBytes(text);
            for (var piece = 1; piece <= bytes.Length; piece++)
            {
                var events = new EventParts();
                var result = new List<byte>();
                for (var start = 0; start < bytes.Length; start += piece)
                    result.AddRange(events.Add(bytes.Skip(start).Take(piece).ToArray()));
                Assert.Equal(whole, Encoding.ASCII.GetString(result.ToArray()));
                Assert.Equal(text.Substring(whole.Length), Encoding.ASCII.GetString(events.Rest));
            }
        }

        [Theory]
        [InlineData("{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"x\"}", "7")]
        [InlineData("{\"method\":\"x\",\"params\":{\"id\":1,\"a\":[{\"id\":2}]},\"id\":\"a\\\"\\u00e4\\n\"}", "\"a\\\"ä\\u000a\"")]
        [InlineData("{\"id\":null}", null)]
        [InlineData("{\"id\":{\"a\":1}}", null)]
        [InlineData("{\"method\":\"x\"}", null)]
        [InlineData("{}", null)]
        [InlineData("[{\"id\":1}]", null)]
        [InlineData("\"id\"", null)]
        [InlineData("{\"id\":", null)]
        [InlineData("nothing", null)]
        [InlineData("", null)]
        public void FindsTheIdOfARequest(string body, string id)
        {
            Assert.Equal(id, AgentExchange.FindId(Encoding.UTF8.GetBytes(body)));
            if (id != null)
                Assert.Equal("lost", SimulatedAgent.ReadError(Encoding.UTF8.GetString(AgentExchange.CreateError("lost", id)), out _));
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;
using Configurator.Core.Text;

namespace Configurator.Core.Bridging
{
    /// <summary>
    /// One request that was let in, and its answer: from the MCP server, or a failure of the bridge (research R-4, R-5). The bridge asks only
    /// once, and an agent always learns when the result is unknown.
    /// </summary>
    internal sealed class AgentExchange
    {
        private const string EventStream = "text/event-stream";
        private const string Unknown = " The result of the request is unknown.";
        private static readonly KeyValuePair<string, string>[] JsonFields = { new KeyValuePair<string, string>("Content-Type", "application/json") };

        private readonly HttpRequest _request;
        private readonly byte[] _body;
        private readonly HttpReader _reader;
        private readonly HttpWriter _writer;
        private readonly Action<Func<BridgeStatus, BridgeStatus>> _report;

        public AgentExchange(HttpRequest request, byte[] body, HttpReader reader, HttpWriter writer, Action<Func<BridgeStatus, BridgeStatus>> report) =>
            (_request, _body, _reader, _writer, _report) = (request, body, reader, writer, report);

        /// <summary>The standing stream for unasked messages has no result, and the end of a session none that matters.</summary>
        private bool IsCounted => _request.Method == "POST";

        /// <param name="server">Null if none is connected.</param>
        /// <param name="time">When the request came.</param>
        /// <returns>False if the agent has gone.</returns>
        /// <exception cref="IOException">The agent has gone.</exception>
        public bool Run(ServerConnection server, DateTimeOffset time)
        {
            var refusal = CallRefusal.NoServer;
            var call = server?.Begin(_request.Method, _request.Fields.Where(f => ServerCall.IsForServer(f.Key)).ToList(), _body, out refusal);
            if (call == null)
            {
                Count(s => s.WithRefusedRequest(time));
                if (refusal == CallRefusal.TooLong)
                    Fail(431, "The header fields of the request are too long.");
                else
                    Fail(503, refusal == CallRefusal.TooMany ? "Too many requests are running at the MCP server." : "No MCP server is connected to the bridge.");
                return true;
            }

            Count(s => s.WithRequest(time));
            _reader.Watch(() => call.Cancel(CallEnd.Abandoned));
            try
            {
                if (call.WaitForAnswer() && IsEventStream(call))
                    PassStream(call);
                else
                    PassWhole(call);
            }
            finally
            {
                // Without an effect if the call has ended.
                call.Cancel(CallEnd.Abandoned);
                if (call.End == CallEnd.Complete)
                    Count(s => s.WithAnswer());
                else if (call.End != CallEnd.Abandoned)
                    Count(s => s.WithFailedRequest());
            }

            return call.End != CallEnd.Abandoned;
        }

        /// <summary>An error of the bridge as JSON-RPC, always in English.</summary>
        /// <param name="id">Of the request as JSON, or null to leave it out.</param>
        internal static byte[] CreateError(string text, string id = null) => Encoding.UTF8.GetBytes(
            "{\"jsonrpc\":\"2.0\"," + (id == null ? "" : "\"id\":" + id + ",") + "\"error\":{\"code\":-32000,\"message\":" + JsonWriter.Quote(text) + "}}");

        private static bool IsEventStream(ServerCall call)
        {
            var type = call.Fields.Where(f => f.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)).Select(f => f.Value).FirstOrDefault() ?? "";
            return HttpWriter.HasBody(call.Status) && type.Split(';')[0].Trim().Equals(EventStream, StringComparison.OrdinalIgnoreCase);
        }

        private void Count(Func<BridgeStatus, BridgeStatus> change)
        {
            if (IsCounted)
                _report(change);
        }

        private void Fail(int status, string text) => _writer.Write(status, JsonFields, CreateError(text), _request.IsLast);

        /// <summary>Only complete, so that a failure can still be told instead.</summary>
        private void PassWhole(ServerCall call)
        {
            var body = new MemoryStream();
            for (var part = call.Take(); part != null; part = call.Take())
            {
                body.Write(part, 0, part.Length);
                if (body.Length > ServerCall.MaxWaiting || !HttpWriter.HasBody(call.Status))
                    call.Reject();
            }

            if (call.End == CallEnd.Complete)
                _writer.Write(call.Status, call.Fields, body.ToArray(), _request.IsLast);
            else if (call.End != CallEnd.Abandoned)
                Fail(502, Describe(call.End));
        }

        private void PassStream(ServerCall call)
        {
            _writer.Begin(call.Status, call.Fields, _request.IsLast);
            var events = new EventParts();
            for (var part = call.Take(); part != null; part = call.Take())
            {
                _writer.WritePart(events.Add(part));
                if (events.Rest.Length > ServerCall.MaxWaiting)
                    call.Reject();
            }

            if (call.End == CallEnd.Abandoned)
                return;
            if (call.End == CallEnd.Complete)
                _writer.WritePart(events.Rest);
            else if (IsCounted && FindId(_body) is string id)
                _writer.WritePart(Encoding.ASCII.GetBytes("event: message\ndata: ").Concat(CreateError(Describe(call.End), id)).Concat(Encoding.ASCII.GetBytes("\n\n")).ToArray());
            _writer.End();
        }

        private static string Describe(CallEnd end)
        {
            switch (end)
            {
                case CallEnd.Lost: return "The connection to the MCP server was lost." + Unknown;
                case CallEnd.Cancelled: return "The MCP server could not finish its answer." + Unknown;
                default: return "The answer of the MCP server cannot be used." + Unknown;
            }
        }

        /// <summary>The "id" of a request of JSON-RPC as JSON, or null if there is none, as in a notification. The only thing that the bridge ever reads.</summary>
        internal static string FindId(byte[] body)
        {
            try
            {
                using (var reader = JsonReaderWriterFactory.CreateJsonReader(body, XmlDictionaryReaderQuotas.Max))
                {
                    if (!reader.Read() || reader.GetAttribute("type") != "object")
                        return null;
                    reader.Read();
                    while (reader.NodeType == XmlNodeType.Element)
                    {
                        if (reader.LocalName != "id")
                        {
                            reader.Skip();
                            continue;
                        }

                        var type = reader.GetAttribute("type");
                        var text = reader.ReadElementContentAsString();
                        return type == "string" ? JsonWriter.Quote(text) : type == "number" ? text : null;
                    }

                    return null;
                }
            }
            catch (Exception e) when (e is XmlException || e is FormatException || e is InvalidOperationException)
            {
                return null;
            }
        }
    }
}

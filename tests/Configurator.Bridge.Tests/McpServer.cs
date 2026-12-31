using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Threading;
using System.Web.Script.Serialization;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Bridging;

namespace Configurator.Bridge.Tests
{
    /// <summary>
    /// A small MCP server for a real agent (specs/007-mcp-bridge/quickstart.md), with sessions as up to version 2025-11-25 of MCP. Its only tool
    /// waits and gives a text back, so nothing can happen.
    /// </summary>
    internal static class McpServer
    {
        private const string Version = "2025-11-25";

        /// <summary>Calls the bridge again and again until the process is ended.</summary>
        /// <param name="address">The computer of the bridge; null for this one.</param>
        /// <param name="log">Gets the method and the beginning of each request.</param>
        public static void Run(IPAddress address, int port, RouterKey key, Action<string> log)
        {
            while (true)
            {
                var session = Guid.NewGuid().ToString("N");
                try
                {
                    using (var server = new SimulatedServer(port, key, c => Answer(c, session, log), "Test server", alive: 2000, to: address))
                    {
                        log("connected");
                        server.Ended.Wait();
                        log("ended " + server.Farewell + " " + server.Mistake?.Message);
                    }
                }
                catch (Exception e) when (e is System.IO.IOException || e is SocketException || e is RefusedException || e is AuthenticationException || e is ObjectDisposedException)
                {
                    log(e.Message);
                }

                Thread.Sleep(1000);
            }
        }

        internal static void Answer(SimulatedCall call, string session, Action<string> log)
        {
            log(call.Method + " " + call.Text);
            if (call.Method == "GET")
            {
                // Stays open; there is never anything to tell.
                call.Begin(200, "Content-Type", "text/event-stream");
                return;
            }

            var request = call.Method == "POST" ? new JavaScriptSerializer().DeserializeObject(call.Text) as Dictionary<string, object> : null;
            var method = request != null && request.TryGetValue("method", out var name) ? name as string : null;
            if (method != "initialize" && call["Mcp-Session-Id"] != session)
                call.Answer(404, "{\"jsonrpc\":\"2.0\",\"error\":{\"code\":-32001,\"message\":\"Session not found\"}}");
            else if (method == null)
                call.Answer(200, "");
            else if (!request.TryGetValue("id", out var id))
                call.Answer(202, "");
            else if (method == "initialize")
                call.Answer(200, Result(id, new { protocolVersion = Version, capabilities = new { tools = new { } }, serverInfo = new { name = "test", version = "1" } }),
                    "Content-Type", "application/json", "Mcp-Session-Id", session);
            else if (method == "tools/list")
                call.Answer(200, Result(id, new { tools = new[] { DescribeTool() } }));
            else if (method == "tools/call")
                Work(call, id, (Dictionary<string, object>)((Dictionary<string, object>)request["params"])["arguments"]);
            else if (method == "ping")
                call.Answer(200, Result(id, new { }));
            else
                call.Answer(200, "{\"jsonrpc\":\"2.0\",\"id\":" + ToJson(id) + ",\"error\":{\"code\":-32601,\"message\":\"Method not found\"}}");
        }

        private static object DescribeTool() => new
        {
            name = "wait_and_echo",
            description = "A harmless test tool: waits for some seconds and gives the text back. Changes nothing.",
            inputSchema = new
            {
                type = "object",
                properties = new { text = new { type = "string" }, seconds = new { type = "integer", minimum = 0, maximum = 300 }, whole = new { type = "boolean", description = "Answer without a stream." } },
                required = new[] { "text" }
            },
            annotations = new { readOnlyHint = true }
        };

        /// <summary>As an event stream, which begins at once, or whole at the end; a loss is told in different ways then.</summary>
        private static void Work(SimulatedCall call, object id, IDictionary<string, object> arguments)
        {
            var seconds = arguments.TryGetValue("seconds", out var value) ? Convert.ToInt32(value, CultureInfo.InvariantCulture) : 0;
            var isWhole = arguments.TryGetValue("whole", out var whole) && whole is true;
            if (!isWhole)
            {
                call.Begin(200, "Content-Type", "text/event-stream");
                call.Send(": working\n\n");
            }

            if (call.Cancelled.Wait(TimeSpan.FromSeconds(Math.Min(Math.Max(seconds, 0), 300))))
                return;
            var result = Result(id, new { content = new[] { new { type = "text", text = "Echo: " + arguments["text"] } } });
            if (isWhole)
            {
                call.Answer(200, result);
                return;
            }

            call.Send("event: message\ndata: " + result + "\n\n");
            call.End();
        }

        private static string Result(object id, object result) => "{\"jsonrpc\":\"2.0\",\"id\":" + ToJson(id) + ",\"result\":" + ToJson(result) + "}";
        private static string ToJson(object value) => new JavaScriptSerializer().Serialize(value);
    }
}

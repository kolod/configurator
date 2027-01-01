using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;
using Configurator.Core.Bridging;
using Configurator.Core.Tests.Bridging;
using Xunit;

namespace Configurator.Core.Tests.Agents
{
    /// <summary>The result of one tool.</summary>
    internal sealed class ToolAnswer
    {
        public ToolAnswer(Dictionary<string, object> result)
        {
            var content = (Dictionary<string, object>)Assert.Single((IList)result["content"]);
            Assert.Equal("text", content["type"]);
            Text = (string)content["text"];
            IsError = (bool)result["isError"];
            Value = SimulatedAgent.Read(Text);
            Assert.Equal(IsError, Value.ContainsKey("error"));
        }

        public bool IsError { get; }

        /// <summary>One JSON object.</summary>
        public string Text { get; }

        public Dictionary<string, object> Value { get; }
        public object this[string name] => Value.TryGetValue(name, out var value) ? value : null;

        /// <summary>The code of the mistake, or null.</summary>
        public string Error => (string)this["error"];

        public IReadOnlyList<Dictionary<string, object>> List(string name) => ((IList)Value[name]).Cast<Dictionary<string, object>>().ToList();
        public IReadOnlyList<string> Texts(string name) => ((IList)Value[name]).Cast<string>().ToList();
    }

    /// <summary>An agent that speaks MCP over HTTPS, written from contracts/mcp-tools.md and the specification of MCP, without the code under test.</summary>
    internal sealed class SimulatedMcpAgent : IDisposable
    {
        private readonly Func<SimulatedAgent> _connect;
        private int _id;

        public SimulatedMcpAgent(Func<SimulatedAgent> connect)
        {
            _connect = connect;
            Http = connect();
        }

        /// <summary>With a session at a bridge whose port is fixed.</summary>
        public static SimulatedMcpAgent Create(BridgeSettings bridge, string name)
        {
            var agent = new SimulatedMcpAgent(() => new SimulatedAgent(new Uri("https://127.0.0.1:" + bridge.AgentPort + "/mcp"), bridge.Token.Text, bridge.Identity.Certificate));
            agent.Initialize(name);
            return agent;
        }

        /// <summary>The present connection.</summary>
        public SimulatedAgent Http { get; private set; }

        /// <summary>Null before <see cref="Initialize"/>.</summary>
        public string Session { get; set; }

        public string Version { get; private set; }

        /// <summary>The messages before the answer to the last request, and the comments between them.</summary>
        public List<Dictionary<string, object>> Notifications { get; } = new List<Dictionary<string, object>>();

        public int Comments { get; private set; }

        /// <summary>Whether the last answer came as an event stream.</summary>
        public bool WasStream { get; private set; }

        public int LastId => _id;

        public string Fields => (Session == null ? "" : "Mcp-Session-Id: " + Session + "\r\n") + (Version == null ? "" : "MCP-Protocol-Version: " + Version + "\r\n");

        public Dictionary<string, object> Initialize(string name = "Test agent", string version = "2025-11-25")
        {
            (Session, Version) = (null, null);
            var answer = Http.Ask("POST", CreateRequest("initialize", "{\"protocolVersion\":\"" + version + "\",\"capabilities\":{},\"clientInfo\":{\"name\":" + Quote(name) + ",\"version\":\"9.9\"}}"));
            Assert.Equal(200, answer.Status);
            Session = answer["Mcp-Session-Id"];
            Assert.Matches("^[!-~]{40,}$", Session);
            var result = ReadResult(answer.Text);
            Version = (string)result["protocolVersion"];
            Assert.Equal(202, Http.Ask("POST", "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}", Fields).Status);
            return result;
        }

        public string CreateRequest(string method, string parameters = null) =>
            "{\"jsonrpc\":\"2.0\",\"id\":" + ++_id + ",\"method\":" + Quote(method) + (parameters == null ? "" : ",\"params\":" + parameters) + "}";

        public Dictionary<string, object> Request(string method, string parameters = null)
        {
            Http.Send("POST", CreateRequest(method, parameters), Fields);
            return ReadResult(ReceiveMessage());
        }

        /// <param name="arguments">JSON.</param>
        public ToolAnswer Call(string tool, string arguments = "{}", string progressToken = null)
        {
            Begin(tool, arguments, progressToken);
            return End();
        }

        /// <summary>Without waiting for the answer; <see cref="End"/> gets it.</summary>
        /// <returns>The number of the request.</returns>
        public int Begin(string tool, string arguments = "{}", string progressToken = null)
        {
            Http.Send("POST", CreateRequest("tools/call", "{\"name\":" + Quote(tool) + ",\"arguments\":" + arguments +
                (progressToken == null ? "" : ",\"_meta\":{\"progressToken\":" + progressToken + "}") + "}"), Fields);
            return _id;
        }

        public ToolAnswer End() => new ToolAnswer(ReadResult(ReceiveMessage()));

        /// <summary>From another connection, as agents do it.</summary>
        public void Cancel(int id)
        {
            using (var other = _connect())
                Assert.Equal(202, other.Ask("POST", "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/cancelled\",\"params\":{\"requestId\":" + id + ",\"reason\":\"x\"}}", Fields).Status);
        }

        /// <summary>The same session goes on with a new connection.</summary>
        public void Reconnect()
        {
            Http.Dispose();
            Http = _connect();
        }

        public void Dispose() => Http.Dispose();

        private string ReceiveMessage()
        {
            Notifications.Clear();
            Comments = 0;
            var head = Http.Receive();
            Assert.Equal(200, head.Status);
            WasStream = head["Content-Type"] == "text/event-stream";
            if (!WasStream)
            {
                Assert.Equal("application/json", head["Content-Type"]);
                return head.Text;
            }

            Assert.EndsWith("\n\n", head.Text);
            string message = null;
            foreach (var part in head.Text.Substring(0, head.Text.Length - 2).Split(new[] { "\n\n" }, StringSplitOptions.None))
            {
                Assert.Null(message);
                if (part.StartsWith(":"))
                {
                    Comments++;
                    continue;
                }

                var lines = part.Split('\n');
                Assert.Equal((2, "event: message"), (lines.Length, lines[0]));
                Assert.StartsWith("data: ", lines[1]);
                var data = SimulatedAgent.Read(lines[1].Substring(6));
                if (data.ContainsKey("method"))
                    Notifications.Add(data);
                else
                    message = lines[1].Substring(6);
            }

            return message;
        }

        private Dictionary<string, object> ReadResult(string json)
        {
            var message = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, object>>(json);
            Assert.Equal(("2.0", (object)_id), (message["jsonrpc"], message["id"]));
            Assert.False(message.ContainsKey("error"), json);
            return (Dictionary<string, object>)message["result"];
        }

        public static string Quote(string text) => new JavaScriptSerializer().Serialize(text);
    }
}

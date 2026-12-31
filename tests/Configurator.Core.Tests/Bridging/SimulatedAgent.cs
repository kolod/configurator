using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Web.Script.Serialization;
using Xunit;

namespace Configurator.Core.Tests.Bridging
{
    internal sealed class SimulatedAnswer
    {
        public int Status { get; set; }
        public List<KeyValuePair<string, string>> Fields { get; } = new List<KeyValuePair<string, string>>();
        public byte[] Body { get; set; } = new byte[0];
        public string Text => Encoding.UTF8.GetString(Body);
        public string this[string name] => Fields.Where(f => f.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(f => f.Value).SingleOrDefault();

        /// <summary>The text of the error in the body, which has to be one of JSON-RPC.</summary>
        public string Error => SimulatedAgent.ReadError(Text, out _);
    }

    /// <summary>An agent with one connection, written from specs/007-mcp-bridge/contracts/agent-port.md, with its own code for HTTP.</summary>
    internal sealed class SimulatedAgent : IDisposable
    {
        private readonly TcpClient _client = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true, ReceiveTimeout = 30000 };
        private readonly SslStream _stream;
        private readonly string _host;
        private readonly string _token;

        /// <param name="address">As in the settings.</param>
        /// <param name="certificate">The only one that is accepted.</param>
        /// <param name="port">Another one where the way begins, for a network in between.</param>
        public SimulatedAgent(Uri address, string token, byte[] certificate, int port = 0, SslProtocols protocols = SslProtocols.Tls12)
        {
            _host = address.Host + ":" + address.Port;
            _token = token;
            try
            {
                _client.Connect(IPAddress.Parse(address.Host), port == 0 ? address.Port : port);
                _stream = new SslStream(_client.GetStream(), false, (sender, given, chain, errors) =>
                    given.GetRawCertData().SequenceEqual(certificate) && new X509Certificate2(given).Extensions["2.5.29.17"].Format(false).Contains(address.Host));
                _stream.AuthenticateAsClient(address.Host, null, protocols, false);
            }
            catch
            {
                _client.Close();
                throw;
            }
        }

        /// <summary>From nothing but the two generated parts of the settings for Claude Code.</summary>
        public static SimulatedAgent Create(string serverSettings, string environmentSettings)
        {
            var server = Get(Read(serverSettings), "mcpServers", "configurator");
            Assert.Equal("http", server["type"]);
            var access = (string)Get(server, "headers")["Authorization"];
            Assert.StartsWith("Bearer ", access);
            var pem = File.ReadAllText((string)Get(Read(environmentSettings), "env")["NODE_EXTRA_CA_CERTS"]);
            return new SimulatedAgent(new Uri((string)server["url"]), access.Substring(7), FromPem(pem));
        }

        public static Dictionary<string, object> Read(string json) => (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(json);

        private static Dictionary<string, object> Get(Dictionary<string, object> value, params string[] names) =>
            names.Aggregate(value, (v, n) => (Dictionary<string, object>)v[n]);

        public static byte[] FromPem(string pem)
        {
            var lines = pem.Split('\n');
            Assert.Equal(("-----BEGIN CERTIFICATE-----", "-----END CERTIFICATE-----", ""), (lines[0], lines[lines.Length - 2], lines.Last()));
            return Convert.FromBase64String(string.Concat(lines.Skip(1).Take(lines.Length - 3)));
        }

        /// <returns>The text of an error of JSON-RPC.</returns>
        public static string ReadError(string json, out object id)
        {
            var message = Read(json);
            Assert.Equal("2.0", message["jsonrpc"]);
            message.TryGetValue("id", out id);
            var error = Get(message, "error");
            Assert.Equal(-32000, error["code"]);
            return (string)error["message"];
        }

        public void SendRaw(string text) => SendRaw(Encoding.GetEncoding(28591).GetBytes(text));

        public void SendRaw(byte[] bytes) => _stream.Write(bytes, 0, bytes.Length);

        /// <summary>The usual head without the empty line behind it.</summary>
        public string Head(string method, string fields = "", string target = "/mcp") =>
            $"{method} {target} HTTP/1.1\r\nHost: {_host}\r\nAuthorization: Bearer {_token}\r\nAccept: application/json, text/event-stream\r\n{fields}";

        public void Send(string method, string body = null, string fields = "")
        {
            var bytes = Encoding.UTF8.GetBytes(body ?? "");
            SendRaw(Encoding.ASCII.GetBytes(Head(method, fields) + (body == null ? "" : "Content-Type: application/json\r\nContent-Length: " + bytes.Length + "\r\n") + "\r\n").Concat(bytes).ToArray());
        }

        public SimulatedAnswer Ask(string method, string body = null, string fields = "")
        {
            Send(method, body, fields);
            return Receive();
        }

        /// <summary>The next answer with its whole body.</summary>
        public SimulatedAnswer Receive()
        {
            var answer = ReceiveHead();
            if (answer["Transfer-Encoding"] == "chunked")
            {
                Assert.Null(answer["Content-Length"]);
                var body = new MemoryStream();
                for (var part = ReceivePart(); part != null; part = ReceivePart())
                    body.Write(part, 0, part.Length);
                answer.Body = body.ToArray();
            }
            else if (answer["Content-Length"] != null)
                answer.Body = Take(int.Parse(answer["Content-Length"], NumberStyles.None, CultureInfo.InvariantCulture));

            return answer;
        }

        public SimulatedAnswer ReceiveHead()
        {
            var parts = ReadLine().Split(new[] { ' ' }, 3);
            Assert.Equal(("HTTP/1.1", 3), (parts[0], parts.Length));
            var answer = new SimulatedAnswer { Status = int.Parse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture) };
            for (var line = ReadLine(); line.Length > 0; line = ReadLine())
            {
                var colon = line.IndexOf(": ", StringComparison.Ordinal);
                answer.Fields.Add(new KeyValuePair<string, string>(line.Substring(0, colon), line.Substring(colon + 2)));
            }

            return answer;
        }

        /// <summary>One chunk of an answer in parts, or null at its end.</summary>
        public byte[] ReceivePart()
        {
            var length = int.Parse(ReadLine(), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            var part = Take(length);
            Assert.Equal("", ReadLine());
            return length == 0 ? null : part;
        }

        /// <summary>The bridge has ended the connection, without anything more.</summary>
        public bool HasEnded()
        {
            try
            {
                return _stream.ReadByte() < 0;
            }
            catch (IOException e)
            {
                return (e.InnerException as SocketException)?.SocketErrorCode != SocketError.TimedOut;
            }
        }

        public void Dispose() => _client.Close();

        private string ReadLine()
        {
            var line = new List<byte>();
            while (true)
            {
                line.Add(Take(1)[0]);
                if (line.Count > 1 && line[line.Count - 1] == '\n')
                {
                    Assert.Equal((byte)'\r', line[line.Count - 2]);
                    return Encoding.GetEncoding(28591).GetString(line.ToArray(), 0, line.Count - 2);
                }
            }
        }

        private byte[] Take(int length)
        {
            var bytes = new byte[length];
            for (var count = 0; count < length;)
            {
                var added = _stream.Read(bytes, count, length - count);
                if (added == 0)
                    throw new EndOfStreamException();
                count += added;
            }

            return bytes;
        }
    }
}

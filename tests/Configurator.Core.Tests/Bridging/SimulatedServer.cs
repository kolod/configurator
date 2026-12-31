using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Configurator.Core.Routing;

namespace Configurator.Core.Tests.Bridging
{
    /// <summary>One request that has reached the simulated MCP server.</summary>
    internal sealed class SimulatedCall
    {
        private readonly SimulatedServer _server;
        private readonly MemoryStream _body = new MemoryStream();

        public SimulatedCall(SimulatedServer server, uint number, string method, IReadOnlyList<KeyValuePair<string, string>> fields) =>
            (_server, Number, Method, Fields) = (server, number, method, fields);

        public uint Number { get; }
        public string Method { get; }
        public IReadOnlyList<KeyValuePair<string, string>> Fields { get; }
        public byte[] Body => _body.ToArray();
        public string Text => Encoding.UTF8.GetString(Body);
        public string this[string name] => Fields.Where(f => f.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(f => f.Value).SingleOrDefault();

        /// <summary>The bridge has cancelled it.</summary>
        public ManualResetEventSlim Cancelled { get; } = new ManualResetEventSlim();

        internal void Add(byte[] part) => _body.Write(part, 0, part.Length);

        public void Begin(int status, params string[] fields)
        {
            var bytes = new List<byte> { (byte)(status >> 8), (byte)status, (byte)(fields.Length / 2) };
            foreach (var field in fields)
                bytes.AddRange(SimulatedServer.ToText(field));
            _server.Send(0x13, Number, bytes.ToArray());
        }

        public void Send(string text) => Send(Encoding.UTF8.GetBytes(text));

        public void Send(byte[] part)
        {
            for (var start = 0; start < part.Length; start += 16384)
                _server.Send(0x11, Number, part.Skip(start).Take(16384).ToArray());
        }

        public void End() => _server.Send(0x12, Number);
        public void Cancel() => _server.Send(0x14, Number);

        public void Answer(int status, string text, params string[] fields)
        {
            Begin(status, fields.Length > 0 ? fields : new[] { "Content-Type", "application/json" });
            Send(text);
            End();
        }
    }

    /// <summary>
    /// The calling side, written from specs/007-mcp-bridge/contracts/bridge-exchange.md alone, with its own code for the messages (FR-006).
    /// Only the calculations of the proof are those of the library, whose contract is that of the router.
    /// </summary>
    internal sealed class SimulatedServer : IDisposable
    {
        private readonly TcpClient _client;
        private readonly object _writing = new object();
        private readonly ConcurrentDictionary<uint, SimulatedCall> _calls = new ConcurrentDictionary<uint, SimulatedCall>();
        private readonly Timer _living;
        private SslStream _stream;
        private long _lastSent = Environment.TickCount;

        /// <summary>Everything up to "accepted".</summary>
        /// <param name="handle">Works on a call, on a thread of its own.</param>
        /// <param name="version">In "hello".</param>
        /// <param name="from">The own address, to be somebody else on this computer.</param>
        /// <param name="to">The computer of the bridge, if it is not this one.</param>
        /// <exception cref="RefusedException">The bridge does not want it.</exception>
        public SimulatedServer(int port, RouterKey key, Action<SimulatedCall> handle = null, string name = "Hall 3", byte version = 1, string from = "127.0.0.1", int alive = 200, IPAddress to = null)
        {
            Handle = handle ?? (c => c.Answer(200, "{}"));
            _client = new TcpClient(new IPEndPoint(to == null ? IPAddress.Parse(from) : IPAddress.Any, 0)) { NoDelay = true };
            try
            {
                _client.Connect(to ?? IPAddress.Loopback, port);
                Open(key, name, version);
            }
            catch
            {
                _client.Close();
                throw;
            }

            if (alive > 0)
                _living = new Timer(state =>
                {
                    if (!IsSilent && Environment.TickCount - Interlocked.Read(ref _lastSent) >= alive)
                        TrySend(0x20);
                }, null, alive, alive);
            new Thread(Read) { IsBackground = true, Name = nameof(SimulatedServer) }.Start();
        }

        public Action<SimulatedCall> Handle { get; set; }

        /// <summary>What the bridge has told about itself.</summary>
        public string BridgeName { get; private set; }

        public string BridgeVersion { get; private set; }

        /// <summary>It does nothing any more, although the connection stays.</summary>
        public bool IsSilent { get; set; }

        /// <summary>It does not even take what comes, so that the bridge cannot write any more.</summary>
        public bool IsDeaf { get; set; }

        /// <summary>All calls, also those that were cancelled.</summary>
        public ConcurrentQueue<SimulatedCall> Calls { get; } = new ConcurrentQueue<SimulatedCall>();

        /// <summary>How many messages of each kind have come.</summary>
        public ConcurrentDictionary<byte, int> Received { get; } = new ConcurrentDictionary<byte, int>();

        /// <summary>The reason of the farewell, or null.</summary>
        public byte? Farewell { get; private set; }

        /// <summary>The connection has ended.</summary>
        public ManualResetEventSlim Ended { get; } = new ManualResetEventSlim();

        /// <summary>What went wrong here, because the bridge has broken the contract.</summary>
        public Exception Mistake { get; private set; }

        public static byte[] ToText(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            return new[] { (byte)(bytes.Length >> 8), (byte)bytes.Length }.Concat(bytes).ToArray();
        }

        public void Send(byte kind, uint number = 0, params byte[] data)
        {
            var bytes = ToMessage(kind, number, data);
            lock (_writing)
                _stream.Write(bytes, 0, bytes.Length);
            Interlocked.Exchange(ref _lastSent, Environment.TickCount);
        }

        public static byte[] ToMessage(byte kind, uint number, byte[] data) => ToNumber((uint)data.Length + 5).Concat(new[] { kind }).Concat(ToNumber(number)).Concat(data).ToArray();

        /// <summary>Any bytes behind the protection.</summary>
        public void SendRaw(byte[] bytes)
        {
            lock (_writing)
                _stream.Write(bytes, 0, bytes.Length);
        }

        public void Dispose()
        {
            _living?.Dispose();
            _client.Close();
        }

        private static byte[] ToNumber(uint value) => new[] { (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value };

        private void TrySend(byte kind)
        {
            try
            {
                Send(kind);
            }
            catch (Exception e) when (IsEnd(e))
            {
            }
        }

        private static bool IsEnd(Exception e) => e is IOException || e is ObjectDisposedException || e is InvalidOperationException;

        private void Open(RouterKey key, string name, byte version)
        {
            _stream = new SslStream(_client.GetStream(), false, (sender, certificate, chain, errors) => true);
            _stream.AuthenticateAsClient(Guid.NewGuid().ToString("N"), null, SslProtocols.Tls12, false);
            Send(0x01, 0, Encoding.ASCII.GetBytes("configurator-mcp").Concat(new[] { version }).ToArray());
            var welcome = Expect(0x02);
            if (welcome[0] != 0)
                throw new RefusedException("version " + welcome[1]);

            byte[] binding;
            using (var hash = SHA256.Create())
                binding = hash.ComputeHash(_stream.RemoteCertificate.GetRawCertData());
            var proof = new ScramClient(key, binding, "configurator-mcp");
            Send(0x03, 0, ToText(proof.Start()));
            Send(0x03, 0, ToText(proof.Prove(FromText(Expect(0x03), 0, out _))));
            var last = Expect(0x03);
            if (last[0] != 0 || !proof.IsRight(FromText(last, 1, out _)))
                throw new RefusedException("key");
            Send(0x04, 0, ToText(name).Concat(ToText("1.2.3")).ToArray());
            var (kind, _, data) = ReadMessage() ?? throw new EndOfStreamException();
            if (kind == 0x06)
                throw new RefusedException("in use " + data[0]);
            BridgeName = FromText(data, 0, out var next);
            BridgeVersion = FromText(data, next, out _);
        }

        private byte[] Expect(byte expected)
        {
            var (kind, number, data) = ReadMessage() ?? throw new EndOfStreamException();
            return kind == expected && number == 0 ? data : throw new InvalidDataException("Not expected: " + kind);
        }

        private static string FromText(byte[] data, int start, out int next)
        {
            var length = data[start] << 8 | data[start + 1];
            next = start + 2 + length;
            return new UTF8Encoding(false, true).GetString(data, start + 2, length);
        }

        private (byte Kind, uint Number, byte[] Data)? ReadMessage()
        {
            var start = Take(4, true);
            if (start == null)
                return null;
            var length = start[0] << 24 | start[1] << 16 | start[2] << 8 | start[3];
            if (length < 5 || length > 16389)
                throw new InvalidDataException("Wrong length.");
            var rest = Take(length, false);
            return (rest[0], (uint)(rest[1] << 24 | rest[2] << 16 | rest[3] << 8 | rest[4]), rest.Skip(5).ToArray());
        }

        private byte[] Take(int length, bool canEnd)
        {
            var bytes = new byte[length];
            for (var count = 0; count < length;)
            {
                var added = _stream.Read(bytes, count, length - count);
                if (added == 0)
                    return canEnd && count == 0 ? (byte[])null : throw new EndOfStreamException();
                count += added;
            }

            return bytes;
        }

        private void Read()
        {
            try
            {
                for (var message = ReadMessage(); message != null; message = ReadMessage())
                {
                    if (Farewell != null)
                        throw new InvalidDataException("Something came after the farewell.");
                    if (!IsSilent)
                        Receive(message.Value.Kind, message.Value.Number, message.Value.Data);
                    while (IsDeaf)
                        Thread.Sleep(10);
                }
            }
            catch (Exception e)
            {
                if (!IsEnd(e))
                    Mistake = e;
            }

            Dispose();
            Ended.Set();
        }

        private void Receive(byte kind, uint number, byte[] data)
        {
            Received.AddOrUpdate(kind, 1, (k, count) => count + 1);
            switch (kind)
            {
                case 0x10:
                    var method = FromText(data, 0, out var next);
                    var fields = new List<KeyValuePair<string, string>>();
                    for (var count = data[next++]; count > 0; count--)
                    {
                        var name = FromText(data, next, out next);
                        fields.Add(new KeyValuePair<string, string>(name, FromText(data, next, out next)));
                    }

                    if (next != data.Length || number == 0 || !_calls.TryAdd(number, new SimulatedCall(this, number, method, fields)))
                        throw new InvalidDataException("Not a call.");
                    return;
                case 0x11:
                    _calls[number].Add(data);
                    return;
                case 0x12:
                    var call = _calls[number];
                    Calls.Enqueue(call);
                    new Thread(() =>
                    {
                        try
                        {
                            Handle(call);
                        }
                        catch (Exception e) when (IsEnd(e))
                        {
                        }
                    }) { IsBackground = true, Name = "Simulated call" }.Start();
                    return;
                case 0x14:
                    _calls[number].Cancelled.Set();
                    return;
                case 0x20:
                    Send(0x21);
                    return;
                case 0x21:
                    return;
                case 0x22:
                    Farewell = data.Single();
                    // A moment later than possible, to notice whatever still comes.
                    ThreadPool.QueueUserWorkItem(state =>
                    {
                        Thread.Sleep(100);
                        Dispose();
                    });
                    return;
                default:
                    if (kind < 0x80)
                        throw new InvalidDataException("Unknown message.");
                    return;
            }
        }
    }

    internal sealed class RefusedException : Exception
    {
        public RefusedException(string reason) : base(reason)
        {
        }
    }
}

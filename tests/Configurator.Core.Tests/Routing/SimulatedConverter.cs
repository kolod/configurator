using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Modbus;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Communication;

namespace Configurator.Core.Tests.Routing
{
    /// <summary>What a converter does with one answer.</summary>
    public enum Delivery
    {
        Normal,
        Missing,

        /// <summary>Translating: with the next answer. Transparent: when there is a new connection, or after some time.</summary>
        Late
    }

    /// <summary>
    /// A converter of another manufacturer on this computer, with the properties of specs/004-modbus-router/converters.md. It makes its
    /// messages itself, so that a mistake in the code under test cannot hide.
    /// </summary>
    internal sealed class SimulatedConverter : IDisposable
    {
        private readonly RouteKind _kind;
        private readonly RouteDirection _direction;
        private readonly ILine _line;
        private readonly TcpListener _listener;
        private readonly int _port;
        private readonly object _lock = new object();
        private readonly List<TcpClient> _clients = new List<TcpClient>();
        private readonly Dictionary<string, byte[]> _memory = new Dictionary<string, byte[]>();
        private readonly List<byte[]> _late = new List<byte[]>();
        private readonly List<byte[]> _received = new List<byte[]>();
        private int _requests;
        private volatile bool _isDisposed;

        /// <param name="openLine">The line behind the converter.</param>
        /// <param name="settings">Those of the converter.</param>
        /// <param name="direction">Seen from the main program; the converter does the opposite.</param>
        public SimulatedConverter(RouteKind kind, Func<AdapterInfo, ModbusRtuConnection, ILine> openLine, AdapterInfo adapter = null, ModbusRtuConnection settings = null,
            RouteDirection direction = RouteDirection.Calls)
        {
            _kind = kind;
            _direction = direction;
            _line = openLine(adapter ?? DriveFixtures.Adapter, settings ?? DriveFixtures.Settings);
            if (direction == RouteDirection.Calls)
            {
                _listener = new TcpListener(IPAddress.Loopback, 0);
                _listener.Start();
                _port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            }
            else
            {
                _port = TestRouter.GetFreePort();
            }

            Route = new Route(direction, direction == RouteDirection.Calls ? "127.0.0.1" : null, _port, RouteKind.Unknown);
        }

        /// <summary>Of the main program.</summary>
        public Route Route { get; }

        /// <summary>Sent once at the beginning of each connection.</summary>
        public byte[] Greeting { get; set; }

        /// <summary>Sent before and after every third answer.</summary>
        public byte[] SignOfLife { get; set; } = new byte[0];

        /// <summary>Also sends what another program asks: before every third answer.</summary>
        public bool HasOtherProgram { get; set; }

        /// <summary>What it tells about itself, or null.</summary>
        public string[] Statement { get; set; }

        /// <summary>Translating: whatever was read once is told again without asking the device, and a write changes only the memory of it.</summary>
        public bool HasMemory { get; set; }

        /// <summary>Translating: the exception for a missing answer; null for none at all.</summary>
        public byte? NoAnswer { get; set; } = 0x0B;

        /// <summary>For each request that a device could have answered, by its number from 1.</summary>
        public Func<int, byte[], Delivery> Deliver { get; set; } = (number, frame) => Delivery.Normal;

        public int LateMs { get; set; }

        /// <summary>Where the calls come from.</summary>
        public string LocalAddress { get; set; } = "127.0.0.1";

        /// <summary>It does not call at the moment.</summary>
        public volatile bool IsResting;

        /// <summary>Network connections since the beginning.</summary>
        public int Connections { get; private set; }

        /// <summary>Everything that came through the network, as it arrived.</summary>
        public IReadOnlyList<byte[]> Received
        {
            get
            {
                lock (_lock)
                    return _received.ToList();
            }
        }

        public bool IsConnected
        {
            get
            {
                lock (_lock)
                    return _clients.Count > 0;
            }
        }

        public SimulatedConverter Start()
        {
            new Thread(_direction == RouteDirection.Calls ? (ThreadStart)Accept : Call) { IsBackground = true }.Start();
            return this;
        }

        /// <summary>Sends something that nobody has asked for.</summary>
        public void Say(byte[] bytes)
        {
            lock (_lock)
                SendToAll(bytes);
        }

        /// <summary>Ends all network connections.</summary>
        public void Cut()
        {
            lock (_lock)
                _clients.ForEach(c => c.Close());
        }

        public void Dispose()
        {
            _isDisposed = true;
            _listener?.Stop();
            Cut();
            lock (_lock)
                _line.Dispose();
        }

        private void Accept()
        {
            try
            {
                while (true)
                {
                    var client = _listener.AcceptTcpClient();
                    new Thread(() => Serve(client)) { IsBackground = true }.Start();
                }
            }
            catch (Exception e) when (e is SocketException || e is ObjectDisposedException || e is InvalidOperationException)
            {
            }
        }

        private void Call()
        {
            while (!_isDisposed)
            {
                Thread.Sleep(20);
                if (IsResting)
                    continue;
                try
                {
                    var client = new TcpClient(new IPEndPoint(IPAddress.Parse(LocalAddress), 0));
                    client.Connect(IPAddress.Loopback, _port);
                    Serve(client);
                }
                catch (SocketException)
                {
                }
            }
        }

        private void Serve(TcpClient client)
        {
            try
            {
                client.NoDelay = true;
                var stream = client.GetStream();
                lock (_lock)
                {
                    if (_isDisposed)
                        return;
                    Connections++;
                    _clients.Add(client);
                    if (Greeting != null)
                        stream.Write(Greeting, 0, Greeting.Length);
                    if (_kind == RouteKind.Transparent)
                        SendLate();
                }

                var buffer = new List<byte>();
                var chunk = new byte[1024];
                for (var count = stream.Read(chunk, 0, chunk.Length); count > 0; count = stream.Read(chunk, 0, chunk.Length))
                    lock (_lock)
                    {
                        _received.Add(chunk.Take(count).ToArray());
                        buffer.AddRange(chunk.Take(count));
                        if (_kind == RouteKind.Transparent)
                            PassOn(buffer);
                        else
                            Translate(buffer, stream);
                    }
            }
            catch (Exception e) when (e is IOException || e is SocketException || e is ObjectDisposedException || e is InvalidOperationException)
            {
            }
            finally
            {
                lock (_lock)
                    _clients.Remove(client);
                client.Close();
            }
        }

        private void SendToAll(byte[] bytes)
        {
            foreach (var client in _clients)
            {
                try
                {
                    client.GetStream().Write(bytes, 0, bytes.Length);
                }
                catch (Exception e) when (e is IOException || e is ObjectDisposedException || e is InvalidOperationException)
                {
                }
            }
        }

        private void SendLate()
        {
            foreach (var answer in _late)
                SendToAll(answer);
            _late.Clear();
        }

        private byte[] Ask(byte[] frame) =>
            _line.Exchange(new Configurator.Core.Communication.LineRequest(frame, EchoMode.None, TimeSpan.FromSeconds(1), TimeSpan.Zero, 5), CancellationToken.None).Received;

        /// <summary>Every packet goes on the line as it is. Whatever comes back goes to everybody.</summary>
        private void PassOn(List<byte> buffer)
        {
            var frame = buffer.ToArray();
            buffer.Clear();
            // A device answers nothing that is not a frame.
            if (frame.Length < 4 || !SimulatedDevice.Seal(frame.Take(frame.Length - 2)).SequenceEqual(frame))
                return;
            var answer = Ask(frame);
            var delivery = answer.Length == 0 ? Delivery.Missing : Deliver(++_requests, frame);
            var isTalking = _requests % 3 == 0;
            if (isTalking)
                SendToAll(SignOfLife);
            // Of the devices 200 and 1; the second one answers something else than was asked.
            if (HasOtherProgram && isTalking)
                SendToAll(SimulatedDevice.Seal(new byte[] { 200, 3, 2, 0x12, 0x34 }).Concat(SimulatedDevice.Seal(new byte[] { 1, 4, 2, 0x12, 0x34 })).ToArray());
            if (delivery == Delivery.Normal)
            {
                // A network may split it anywhere.
                SendToAll(answer.Take(3).ToArray());
                SendToAll(answer.Skip(3).ToArray());
                if (isTalking)
                    SendToAll(SignOfLife);
            }
            else if (delivery == Delivery.Late)
            {
                _late.Add(answer);
                if (LateMs > 0)
                    new Thread(() =>
                    {
                        Thread.Sleep(LateMs);
                        lock (_lock)
                            SendLate();
                    }) { IsBackground = true }.Start();
            }
        }

        private void Translate(List<byte> buffer, NetworkStream stream)
        {
            // Something else than a header makes it wait for the rest, which never comes.
            while (buffer.Count >= 6 && buffer[2] == 0 && buffer[3] == 0 && buffer.Count >= 6 + buffer[5])
            {
                var head = buffer.Take(4).ToArray();
                var content = buffer.Skip(6).Take(buffer[5]).ToArray();
                buffer.RemoveRange(0, 6 + content.Length);
                var delivery = Delivery.Normal;
                var answer = content[1] == 0x2B ? State(content[0]) : Read(content, ref delivery);
                if (answer == null)
                    continue;
                var message = ToMessage(head, answer);
                var isTalking = _requests > 0 && _requests % 3 == 0;
                if (isTalking)
                    Write(SignOfLife);
                if (delivery == Delivery.Late)
                {
                    _late.Add(message);
                    continue;
                }

                SendLate();
                // The number belongs to another program, or to nobody.
                if (HasOtherProgram && isTalking)
                    Write(ToMessage(new byte[] { 0x12, 0x34, 0, 0 }, answer.Take(answer.Length - 1).Concat(new[] { (byte)(answer.Last() ^ 0x55) }).ToArray()));
                Write(message.Take(4).ToArray());
                Write(message.Skip(4).ToArray());
                if (isTalking)
                    Write(SignOfLife);
            }

            void Write(byte[] bytes) => stream.Write(bytes, 0, bytes.Length);
        }

        private static byte[] ToMessage(byte[] head, byte[] content) => head.Concat(new[] { (byte)0, (byte)content.Length }).Concat(content).ToArray();

        /// <summary>The answer without its checksum, or null for silence.</summary>
        private byte[] Read(byte[] content, ref Delivery delivery)
        {
            // Unit 0 is device 1 (converters.md).
            if (content[0] == 0)
                content[0] = 1;
            var key = BitConverter.ToString(content);
            var isRead = content[1] == 3;
            if (HasMemory && isRead && _memory.TryGetValue(key, out var remembered))
                return remembered;
            var frame = SimulatedDevice.Seal(content);
            var answer = Ask(frame);
            delivery = answer.Length == 0 ? Delivery.Missing : Deliver(++_requests, frame);
            if (delivery == Delivery.Missing)
                return NoAnswer == null ? null : new[] { content[0], (byte)(content[1] | 0x80), NoAnswer.Value };
            answer = answer.Take(answer.Length - 2).ToArray();
            if (isRead)
                _memory[key] = answer;
            else if (content[1] == 6)
                _memory[BitConverter.ToString(new byte[] { content[0], 3, content[2], content[3], 0, 1 })] = new byte[] { content[0], 3, 2, content[4], content[5] };
            return answer;
        }

        private byte[] State(byte unit)
        {
            if (Statement == null)
                return NoAnswer == null ? null : new byte[] { unit, 0xAB, NoAnswer.Value };
            var answer = new List<byte> { unit, 0x2B, 0x0E, 1, 1, 0, 0, (byte)Statement.Length };
            for (var i = 0; i < Statement.Length; i++)
            {
                answer.AddRange(new[] { (byte)i, (byte)Statement[i].Length });
                answer.AddRange(Encoding.ASCII.GetBytes(Statement[i]));
            }

            return answer.ToArray();
        }
    }
}

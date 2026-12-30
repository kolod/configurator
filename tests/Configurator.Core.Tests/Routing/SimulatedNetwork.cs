using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace Configurator.Core.Tests.Routing
{
    /// <summary>One message on its way through the <see cref="SimulatedNetwork"/>.</summary>
    internal sealed class Passage
    {
        public Passage(int number, bool isFromCaller, byte[] bytes)
        {
            Number = number;
            IsFromCaller = isFromCaller;
            Bytes = bytes;
        }

        /// <summary>From 1, in both directions together.</summary>
        public int Number { get; }

        public bool IsFromCaller { get; }

        /// <summary>A message of Modbus TCP or a record of TLS. The rule may change them.</summary>
        public byte[] Bytes { get; set; }

        /// <summary>The network connection ends before this message, or after it.</summary>
        public bool CutsBefore { get; set; }

        public bool CutsAfter { get; set; }

        /// <summary>The message gets lost although the connection stays.</summary>
        public bool IsLost { get; set; }
    }

    /// <summary>
    /// A network between two real connections of this computer (FR-028): callers connect to <see cref="Port"/>, and everything is
    /// passed on to the target. It delays, splits, holds back, cuts, damages and records whole messages.
    /// </summary>
    internal sealed class SimulatedNetwork : IDisposable
    {
        private readonly TcpListener _listener = new TcpListener(IPAddress.Loopback, 0);
        private readonly int _target;
        private readonly List<TcpClient> _clients = new List<TcpClient>();
        private readonly List<byte> _record = new List<byte>();
        private readonly ManualResetEventSlim _isPassing = new ManualResetEventSlim(true);
        private readonly object _lock = new object();
        private int _count;
        private bool _isDisposed;

        /// <param name="target">The port on this computer where the waiting side is.</param>
        public SimulatedNetwork(int target)
        {
            _target = target;
            _listener.Start();
            new Thread(Accept) { IsBackground = true, Name = nameof(SimulatedNetwork) }.Start();
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        /// <summary>For each message in each direction.</summary>
        public TimeSpan Delay { get; set; }

        /// <summary>Every message comes in pieces of this many bytes; 0 does not split.</summary>
        public int PieceLength { get; set; }

        /// <summary>Called for each message, one at a time.</summary>
        public Action<Passage> Rule { get; set; } = passage => { };

        /// <summary>How many messages have come.</summary>
        public int Count => Volatile.Read(ref _count);

        /// <summary>Everything that went over the network, as somebody who listens would see it.</summary>
        public byte[] GetRecord()
        {
            lock (_lock)
                return _record.ToArray();
        }

        /// <summary>Messages wait until <see cref="Release"/>; the connection stays.</summary>
        public void Hold() => _isPassing.Reset();

        public void Release() => _isPassing.Set();

        /// <summary>Ends all present connections; new ones are possible.</summary>
        public void Cut()
        {
            lock (_lock)
            {
                _clients.ForEach(Close);
                _clients.Clear();
            }
        }

        /// <summary>The main program waits, and the router calls.</summary>
        public bool IsMainTarget { get; set; }

        /// <summary>Only the main program notices that the connection has ended; what it has sent is still under way.</summary>
        public void CutMain()
        {
            lock (_lock)
                // Each caller stands before its target.
                _clients.Where((c, i) => i % 2 == (IsMainTarget ? 1 : 0)).ToList().ForEach(Close);
        }

        public void Dispose()
        {
            _isDisposed = true;
            _listener.Stop();
            Cut();
            _isPassing.Set();
        }

        // At once and with an error for the other side, as after a pulled cable is noticed.
        private static void Close(TcpClient client)
        {
            try
            {
                client.LingerState = new LingerOption(true, 0);
            }
            catch (SocketException)
            {
            }
            catch (ObjectDisposedException)
            {
            }

            client.Close();
        }

        private void Accept()
        {
            while (!_isDisposed)
            {
                try
                {
                    var caller = _listener.AcceptTcpClient();
                    var target = new TcpClient(AddressFamily.InterNetwork);
                    try
                    {
                        target.Connect(IPAddress.Loopback, _target);
                    }
                    catch (SocketException)
                    {
                        Close(caller);
                        continue;
                    }

                    caller.NoDelay = target.NoDelay = true;
                    lock (_lock)
                        _clients.AddRange(new[] { caller, target });
                    Start(caller, target, true);
                    Start(target, caller, false);
                }
                catch (Exception e) when (e is SocketException || e is ObjectDisposedException || e is InvalidOperationException)
                {
                }
            }
        }

        private void Start(TcpClient from, TcpClient to, bool isFromCaller)
        {
            var (source, target) = (from.GetStream(), to.GetStream());
            new Thread(() =>
            {
                try
                {
                    byte[] bytes;
                    while ((bytes = ReadMessage(source)) != null)
                        if (!Pass(bytes, target, isFromCaller))
                            break;
                }
                catch (Exception e) when (e is IOException || e is ObjectDisposedException)
                {
                }

                Close(from);
                Close(to);
            }) { IsBackground = true, Name = nameof(SimulatedNetwork) }.Start();
        }

        private bool Pass(byte[] bytes, NetworkStream target, bool isFromCaller)
        {
            Passage passage;
            lock (_lock)
            {
                _record.AddRange(bytes);
                passage = new Passage(++_count, isFromCaller, bytes);
                Rule(passage);
            }

            if (Delay > TimeSpan.Zero)
                Thread.Sleep(Delay);
            _isPassing.Wait();
            if (passage.CutsBefore)
                return false;
            if (!passage.IsLost)
            {
                var piece = PieceLength == 0 ? passage.Bytes.Length : PieceLength;
                for (var start = 0; start < passage.Bytes.Length; start += piece)
                {
                    target.Write(passage.Bytes, start, Math.Min(piece, passage.Bytes.Length - start));
                    if (PieceLength > 0)
                        Thread.Yield();
                }
            }

            if (!passage.CutsAfter)
                return true;
            // What was sent has to arrive before the connection is reset.
            Thread.Sleep(20);
            return false;
        }

        /// <summary>A record of TLS, or a message of Modbus TCP, or whatever has come if it is neither. Null at the end.</summary>
        private static byte[] ReadMessage(Stream stream)
        {
            var start = new byte[6];
            var count = 0;
            while (count < start.Length)
            {
                var added = stream.Read(start, count, start.Length - count);
                if (added == 0)
                    return count == 0 ? null : start.Take(count).ToArray();
                count += added;
            }

            var isTls = start[0] >= 20 && start[0] <= 23 && start[1] == 3;
            var rest = isTls ? (start[3] << 8 | start[4]) - 1 : start[2] == 0 && start[3] == 0 ? start[4] << 8 | start[5] : 0;
            var bytes = start.Concat(new byte[Math.Max(rest, 0)]).ToArray();
            while (count < bytes.Length)
            {
                var added = stream.Read(bytes, count, bytes.Length - count);
                if (added == 0)
                    return bytes.Take(count).ToArray();
                count += added;
            }

            return bytes;
        }
    }
}

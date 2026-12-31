using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Configurator.Core.Communication;

namespace Configurator.Core.Bridging
{
    /// <summary>Why a request of an agent cannot become a call; nothing of it has been sent then.</summary>
    internal enum CallRefusal { None, NoServer, TooMany, TooLong }

    /// <summary>
    /// The one MCP server that was let in, with its calls ("Calls" and "Signs of life" in contracts/bridge-exchange.md). One thread reads and
    /// never waits for anything else; another one sends what is not part of a call.
    /// </summary>
    internal sealed class ServerConnection
    {
        /// <summary>At the same time.</summary>
        internal const int MaxCalls = 32;

        private readonly BridgeStream _stream;
        private readonly BridgeTimes _times;
        private readonly IClock _clock;
        private readonly object _lock = new object();
        private readonly Dictionary<uint, ServerCall> _calls = new Dictionary<uint, ServerCall>();

        /// <summary>To be sent by the second thread.</summary>
        private readonly Queue<BridgeMessage> _outbox = new Queue<BridgeMessage>();

        private uint _lastNumber;
        private long _received;
        private TimeSpan _receivedAt;
        private TimeSpan _sentAt;
        private bool _isOver;

        /// <summary>Nothing more is read.</summary>
        private bool _isRead;

        public ServerConnection(BridgeStream stream, BridgeTimes times, IClock clock)
        {
            (_stream, _times, _clock) = (stream, times, clock);
            _receivedAt = _sentAt = clock.Elapsed;
            Since = clock.Now;
            // Otherwise a server that takes nothing could hold up everything.
            stream.LimitWriting(times.Loss);
        }

        public string Name => _stream.Name;
        public string Version => _stream.Version;
        public string Address => _stream.Address;
        public DateTimeOffset Since { get; }

        /// <summary>Works until the connection has ended, and ends all calls then.</summary>
        public void Run()
        {
            var sending = new Thread(SendRest) { IsBackground = true, Name = "Bridge signs of life" };
            sending.Start();
            var period = TimeSpan.FromTicks(Math.Min(_times.Loss.Ticks / 8, TimeSpan.FromMilliseconds(500).Ticks));
            using (_stream)
            using (new Timer(state => CheckLoss(), null, period, period))
            {
                try
                {
                    for (var message = _stream.Read(); message != null; message = _stream.Read())
                    {
                        lock (_lock)
                        {
                            _received++;
                            _receivedAt = _clock.Elapsed;
                            Monitor.PulseAll(_lock);
                        }

                        if (message.Kind == BridgeMessage.Farewell)
                            break;
                        Receive(message);
                    }
                }
                catch (Exception e) when (IsEnd(e))
                {
                }

                lock (_lock)
                    _isRead = true;
                End();
            }

            sending.Join();
        }

        /// <summary>Passes a request on, once. A loss at this moment ends the call as unknown.</summary>
        /// <param name="refusal">Why there is no call.</param>
        public ServerCall Begin(string method, IReadOnlyList<KeyValuePair<string, string>> fields, byte[] body, out CallRefusal refusal)
        {
            ServerCall call;
            BridgeMessage beginning;
            lock (_lock)
            {
                beginning = BridgeMessage.Begin(_lastNumber + 1, method, fields);
                refusal = _isOver ? CallRefusal.NoServer : _calls.Count >= MaxCalls ? CallRefusal.TooMany : beginning == null ? CallRefusal.TooLong : CallRefusal.None;
                if (refusal != CallRefusal.None)
                    return null;
                call = new ServerCall(++_lastNumber, Forget);
                _calls.Add(call.Number, call);
            }

            try
            {
                Write(beginning);
                foreach (var message in BridgeMessage.Send(call.Number, body))
                {
                    if (call.End != CallEnd.None)
                        break;
                    Write(message);
                }
            }
            catch (Exception e) when (IsEnd(e))
            {
                // The reading thread notices it and ends the call.
                Break();
            }

            return call;
        }

        /// <summary>Whether the MCP server still answers. Not from <see cref="Run"/>.</summary>
        public bool IsAlive(TimeSpan limit)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            lock (_lock)
            {
                var before = _received;
                Post(BridgeMessage.Simple(BridgeMessage.Alive));
                while (!_isOver && _received == before)
                {
                    var rest = limit - watch.Elapsed;
                    if (rest <= TimeSpan.Zero || !Monitor.Wait(_lock, rest))
                        break;
                }

                return !_isOver && _received != before;
            }
        }

        /// <summary>Tells the reason and ends the connection; nothing is passed on afterwards.</summary>
        public void Stop(byte reason)
        {
            lock (_lock)
            {
                if (_isOver)
                    return;
                End();
            }

            try
            {
                // Somebody may just be writing to a server that takes nothing.
                using (new Timer(state => _stream.Dispose(), null, _times.LastMessage, Timeout.InfiniteTimeSpan))
                    _stream.Write(BridgeMessage.SayFarewell(reason), true);
            }
            catch (Exception e) when (IsEnd(e))
            {
                _stream.Dispose();
                return;
            }

            // Closing while something unread is there would lose the farewell. The reading thread takes it until the other side has closed.
            var watch = System.Diagnostics.Stopwatch.StartNew();
            lock (_lock)
                for (var rest = _times.Farewell; !_isRead && rest > TimeSpan.Zero; rest = _times.Farewell - watch.Elapsed)
                    Monitor.Wait(_lock, rest);
            _stream.Dispose();
        }

        /// <summary>Without a word, because the other side does not answer any more.</summary>
        public void Close() => _stream.Dispose();

        private static bool IsEnd(Exception e) => e is IOException || e is ObjectDisposedException || e is FormatException || e is InvalidOperationException;

        /// <summary>After a failed write. While the farewell is under way, whoever says it closes the connection.</summary>
        private void Break()
        {
            lock (_lock)
                if (_isOver)
                    return;
            _stream.Dispose();
        }

        private void Receive(BridgeMessage message)
        {
            switch (message.Kind)
            {
                case BridgeMessage.Alive:
                    lock (_lock)
                        Post(BridgeMessage.Simple(BridgeMessage.AliveToo));
                    return;
                case BridgeMessage.AliveToo:
                    return;
                case BridgeMessage.Answer:
                case BridgeMessage.Body:
                case BridgeMessage.End:
                case BridgeMessage.Cancel:
                    ServerCall call;
                    lock (_lock)
                    {
                        if (message.Number == 0 || message.Number > _lastNumber)
                            throw new FormatException("There was no such call.");
                        // Of a call that has ended, something may still have been under way.
                        if (!_calls.TryGetValue(message.Number, out call))
                            return;
                    }

                    call.Receive(message);
                    if (call.End != CallEnd.None)
                        lock (_lock)
                            _calls.Remove(call.Number);
                    return;
                default:
                    if (message.Kind < BridgeMessage.FirstOptional)
                        throw new FormatException("Not a message of an MCP server.");
                    return;
            }
        }

        /// <summary>The bridge has ended the call.</summary>
        private void Forget(ServerCall call)
        {
            lock (_lock)
                if (_calls.Remove(call.Number))
                    Post(BridgeMessage.Simple(BridgeMessage.Cancel, call.Number));
        }

        private void CheckLoss()
        {
            bool isLost;
            lock (_lock)
                isLost = !_isOver && _clock.Elapsed - _receivedAt >= _times.Loss;
            if (isLost)
                _stream.Dispose();
        }

        private void End()
        {
            List<ServerCall> calls;
            lock (_lock)
            {
                _isOver = true;
                calls = _calls.Values.ToList();
                _calls.Clear();
                Monitor.PulseAll(_lock);
            }

            calls.ForEach(c => c.Finish(CallEnd.Lost));
        }

        /// <summary>Only with the lock.</summary>
        private void Post(BridgeMessage message)
        {
            _outbox.Enqueue(message);
            Monitor.PulseAll(_lock);
        }

        private void Write(BridgeMessage message)
        {
            _stream.Write(message);
            lock (_lock)
                _sentAt = _clock.Elapsed;
        }

        private void SendRest()
        {
            try
            {
                while (true)
                {
                    BridgeMessage message = null;
                    lock (_lock)
                    {
                        while (message == null)
                        {
                            if (_isOver)
                                return;
                            var pause = _times.Alive - (_clock.Elapsed - _sentAt);
                            if (_outbox.Count > 0)
                                message = _outbox.Dequeue();
                            else if (pause <= TimeSpan.Zero)
                                message = BridgeMessage.Simple(BridgeMessage.Alive);
                            else
                                Monitor.Wait(_lock, pause + TimeSpan.FromMilliseconds(1));
                        }
                    }

                    Write(message);
                }
            }
            catch (Exception e) when (IsEnd(e))
            {
                Break();
            }
        }
    }
}

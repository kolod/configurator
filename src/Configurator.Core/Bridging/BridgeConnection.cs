using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Configurator.Core.Communication;

namespace Configurator.Core.Bridging
{
    /// <summary>
    /// What both ends of a proved connection between the MCP server and the bridge do: signs of life, noticing a loss, and the farewell ("Signs of
    /// life" in contracts/bridge-exchange.md). One thread reads and never waits for anything else; another one sends what is not part of a call.
    /// </summary>
    internal abstract class BridgeConnection
    {
        /// <summary>At the same time.</summary>
        internal const int MaxCalls = 32;

        private readonly BridgeStream _stream;
        private readonly BridgeTimes _times;
        private readonly IClock _clock;

        /// <summary>To be sent by the second thread.</summary>
        private readonly Queue<BridgeMessage> _outbox = new Queue<BridgeMessage>();

        private long _received;
        private TimeSpan _receivedAt;
        private TimeSpan _sentAt;

        /// <summary>Nothing more is read.</summary>
        private bool _isRead;

        protected BridgeConnection(BridgeStream stream, BridgeTimes times, IClock clock)
        {
            (_stream, _times, _clock) = (stream, times, clock);
            _receivedAt = _sentAt = clock.Elapsed;
            Since = clock.Now;
            // Otherwise the other side could hold up everything by taking nothing.
            stream.LimitWriting(times.Loss);
        }

        // What the other side tells about itself.
        public string Name => _stream.Name;
        public string Version => _stream.Version;
        public string Address => _stream.Address;
        public DateTimeOffset Since { get; }

        /// <summary>The reason that the other side has given for its end, or null.</summary>
        public byte? Farewell { get; private set; }

        protected object Lock { get; } = new object();

        /// <summary>No call begins any more. Only with the lock.</summary>
        protected bool IsOver { get; private set; }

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
                        lock (Lock)
                        {
                            _received++;
                            _receivedAt = _clock.Elapsed;
                            Monitor.PulseAll(Lock);
                        }

                        if (message.Kind == BridgeMessage.Farewell)
                        {
                            Farewell = message.ReadFarewell();
                            break;
                        }

                        Receive(message);
                    }
                }
                catch (Exception e) when (IsEnd(e))
                {
                }

                lock (Lock)
                    _isRead = true;
                End();
            }

            sending.Join();
        }

        /// <summary>Whether the other side still answers. Not from <see cref="Run"/>.</summary>
        public bool IsAlive(TimeSpan limit)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            lock (Lock)
            {
                var before = _received;
                Post(BridgeMessage.Simple(BridgeMessage.Alive));
                while (!IsOver && _received == before)
                {
                    var rest = limit - watch.Elapsed;
                    if (rest <= TimeSpan.Zero || !Monitor.Wait(Lock, rest))
                        break;
                }

                return !IsOver && _received != before;
            }
        }

        /// <summary>Tells the reason and ends the connection; nothing is passed on afterwards.</summary>
        public void Stop(byte reason)
        {
            lock (Lock)
            {
                if (IsOver)
                    return;
                IsOver = true;
                Monitor.PulseAll(Lock);
            }

            EndCalls();
            try
            {
                // Somebody may just be writing to a side that takes nothing.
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
            lock (Lock)
                for (var rest = _times.Farewell; !_isRead && rest > TimeSpan.Zero; rest = _times.Farewell - watch.Elapsed)
                    Monitor.Wait(Lock, rest);
            _stream.Dispose();
        }

        /// <summary>Without a word, because the other side does not answer any more.</summary>
        public void Close() => _stream.Dispose();

        protected static bool IsEnd(Exception e) => e is IOException || e is ObjectDisposedException || e is FormatException || e is InvalidOperationException;

        /// <summary>A message that belongs to a call, on the reading thread.</summary>
        /// <returns>False if this side does not know the kind.</returns>
        /// <exception cref="FormatException">It does not follow the contract; the connection ends.</exception>
        protected abstract bool ReceiveOfCall(BridgeMessage message);

        /// <summary>The connection has ended: so do all calls, and no other one begins. Called once.</summary>
        protected abstract void EndCalls();

        /// <summary>After a failed write. While the farewell is under way, whoever says it closes the connection.</summary>
        protected void Break()
        {
            lock (Lock)
                if (IsOver)
                    return;
            _stream.Dispose();
        }

        /// <summary>Only with the lock.</summary>
        protected void Post(BridgeMessage message)
        {
            _outbox.Enqueue(message);
            Monitor.PulseAll(Lock);
        }

        protected void Write(BridgeMessage message)
        {
            _stream.Write(message);
            lock (Lock)
                _sentAt = _clock.Elapsed;
        }

        private void Receive(BridgeMessage message)
        {
            switch (message.Kind)
            {
                case BridgeMessage.Alive:
                    lock (Lock)
                        Post(BridgeMessage.Simple(BridgeMessage.AliveToo));
                    return;
                case BridgeMessage.AliveToo:
                    return;
                default:
                    if (!ReceiveOfCall(message) && message.Kind < BridgeMessage.FirstOptional)
                        throw new FormatException("Not a message of the other side.");
                    return;
            }
        }

        private void CheckLoss()
        {
            bool isLost;
            lock (Lock)
                isLost = !IsOver && _clock.Elapsed - _receivedAt >= _times.Loss;
            if (isLost)
                _stream.Dispose();
        }

        private void End()
        {
            lock (Lock)
            {
                Monitor.PulseAll(Lock);
                if (IsOver)
                    return;
                IsOver = true;
            }

            EndCalls();
        }

        private void SendRest()
        {
            try
            {
                while (true)
                {
                    BridgeMessage message = null;
                    lock (Lock)
                    {
                        while (message == null)
                        {
                            if (IsOver)
                                return;
                            var pause = _times.Alive - (_clock.Elapsed - _sentAt);
                            if (_outbox.Count > 0)
                                message = _outbox.Dequeue();
                            else if (pause <= TimeSpan.Zero)
                                message = BridgeMessage.Simple(BridgeMessage.Alive);
                            else
                                Monitor.Wait(Lock, pause + TimeSpan.FromMilliseconds(1));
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

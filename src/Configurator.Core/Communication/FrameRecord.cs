using System;
using System.Collections.Generic;
using System.Linq;

namespace Configurator.Core.Communication
{
    /// <summary>Bytes that were sent or received at once.</summary>
    public sealed class ExchangedFrame
    {
        internal ExchangedFrame(DateTimeOffset time, bool isSent, IReadOnlyList<byte?> bytes)
        {
            Time = time;
            IsSent = isSent;
            Bytes = bytes;
        }

        public DateTimeOffset Time { get; }
        public bool IsSent { get; }

        /// <summary>Null for a hidden byte: secret data, or the checksum that would reveal it.</summary>
        public IReadOnlyList<byte?> Bytes { get; }

        public override string ToString() =>
            (IsSent ? "> " : "< ") + string.Join(" ", Bytes.Select(b => b?.ToString("X2") ?? "**"));
    }

    /// <summary>The newest frames of a session, for finding the cause of connection problems (FR-038).</summary>
    public sealed class FrameRecord
    {
        public const int MaxFrames = 10000;

        private readonly Queue<ExchangedFrame> _frames = new Queue<ExchangedFrame>();

        /// <summary>Raised on the thread that communicates.</summary>
        public event EventHandler<ExchangedFrame> Added;

        /// <summary>A copy, the oldest first; can be called from any thread.</summary>
        public IReadOnlyList<ExchangedFrame> GetFrames()
        {
            lock (_frames)
                return _frames.ToArray();
        }

        /// <param name="visible">How many bytes from the start are not secret.</param>
        internal void Add(DateTimeOffset time, bool isSent, byte[] bytes, int count, int visible)
        {
            var frame = new ExchangedFrame(time, isSent, Enumerable.Range(0, count).Select(i => i < visible ? bytes[i] : (byte?)null).ToArray());
            lock (_frames)
            {
                _frames.Enqueue(frame);
                if (_frames.Count > MaxFrames)
                    _frames.Dequeue();
            }

            Added?.Invoke(this, frame);
        }
    }
}

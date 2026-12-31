using System;

namespace Configurator.Core.Bridging
{
    /// <summary>
    /// Cuts an event stream only between events: what an agent has got is always whole, so that after a loss a last event can follow (research
    /// R-5). The bytes and their order stay as they are.
    /// </summary>
    internal sealed class EventParts
    {
        private byte[] _rest = new byte[0];

        /// <summary>Bytes of an event that is not complete yet.</summary>
        public byte[] Rest => _rest;

        /// <summary>Everything up to the last complete event; perhaps empty.</summary>
        public byte[] Add(byte[] part)
        {
            var all = new byte[_rest.Length + part.Length];
            _rest.CopyTo(all, 0);
            part.CopyTo(all, _rest.Length);
            var end = FindEnd(all, Math.Max(0, _rest.Length - 3));
            var complete = new byte[end];
            Buffer.BlockCopy(all, 0, complete, 0, end);
            _rest = new byte[all.Length - end];
            Buffer.BlockCopy(all, end, _rest, 0, _rest.Length);
            return complete;
        }

        /// <summary>Behind the last empty line. A line may end with CR LF, LF or CR; the first two may be mixed.</summary>
        /// <param name="from">Before it there is none.</param>
        private static int FindEnd(byte[] data, int from)
        {
            for (var i = data.Length - 1; i > from; i--)
            {
                if (data[i] == '\n' && (data[i - 1] == '\n' || i > from + 1 && data[i - 1] == '\r' && (data[i - 2] == '\n' || data[i - 2] == '\r')))
                    return i + 1;
                if (data[i] == '\r' && data[i - 1] == '\r')
                    return i + 1;
            }

            return 0;
        }
    }
}

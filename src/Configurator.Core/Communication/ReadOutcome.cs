using System;
using System.Collections.Generic;
using Configurator.Core.Archives;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Values;

namespace Configurator.Core.Communication
{
    public enum ReadEnd
    {
        Finished,
        Cancelled,

        /// <summary>Several requests in a row stayed without any answer.</summary>
        DeviceLost,
        PortError
    }

    /// <summary>The state of a long operation.</summary>
    public sealed class OperationProgress
    {
        internal OperationProgress(int done, int total, Item item, ConnectionAttempt attempt = null, TimeSpan? longestRest = null)
        {
            Done = done;
            Total = total;
            Item = item;
            Attempt = attempt;
            LongestRest = longestRest;
        }

        public int Done { get; }
        public int Total { get; }

        /// <summary>The item that was finished last; null during a search.</summary>
        public Item Item { get; }

        /// <summary>The settings that are being tried; only during a search.</summary>
        public ConnectionAttempt Attempt { get; }

        /// <summary>How long it may still take at most; only during a search, where every answer shortens it.</summary>
        public TimeSpan? LongestRest { get; }
    }

    /// <summary>The values of some items; every item that was asked for has a value or a reason.</summary>
    public sealed class ItemValues : IValueLookup
    {
        internal ItemValues(IReadOnlyDictionary<ItemKey, RawValue> values, IReadOnlyDictionary<ItemKey, UnreadReason> unread,
            ReadEnd end, PortFailure portFailure)
        {
            Values = values;
            Unread = unread;
            End = end;
            PortFailure = portFailure;
        }

        public IReadOnlyDictionary<ItemKey, RawValue> Values { get; }
        public IReadOnlyDictionary<ItemKey, UnreadReason> Unread { get; }
        public ReadEnd End { get; }

        /// <summary>Only for <see cref="ReadEnd.PortError"/>.</summary>
        public PortFailure PortFailure { get; }

        public RawValue Find(ItemKey key) => Values.TryGetValue(key, out var value) ? value : null;
    }

    /// <summary>The result of reading a whole device.</summary>
    public sealed class ReadOutcome
    {
        internal ReadOutcome(ValueVersion version, ReadEnd end, PortFailure portFailure, int unsupportedCount)
        {
            Version = version;
            End = end;
            PortFailure = portFailure;
            UnsupportedCount = unsupportedCount;
        }

        /// <summary>A draft that can be saved or compared, also after an early end.</summary>
        public ValueVersion Version { get; }

        public ReadEnd End { get; }

        /// <summary>Only for <see cref="ReadEnd.PortError"/>.</summary>
        public PortFailure PortFailure { get; }

        /// <summary>How many items functions 03 and 06 cannot reach.</summary>
        public int UnsupportedCount { get; }
    }
}

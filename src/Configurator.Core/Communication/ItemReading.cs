using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Configurator.Core.Archives;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Values;

namespace Configurator.Core.Communication
{
    /// <summary>What the readings of a session have in common.</summary>
    internal sealed class ReadingMemory
    {
        /// <summary>The last request that was answered, except for secret values; null before the first one.</summary>
        public IReadRequest LastAnswered { get; set; }
    }

    /// <summary>One reading of items, in one or more steps ("Reading" in data-model.md). It cannot write.</summary>
    internal sealed class ItemReading
    {
        private const int MaxSilentRequests = 3;

        private readonly IProtocolDriver _driver;
        private readonly ReadingMemory _memory;
        private readonly CancellationToken _token;
        private readonly IProgress<OperationProgress> _progress;
        private readonly int _total;
        private readonly Dictionary<ItemKey, RawValue> _values = new Dictionary<ItemKey, RawValue>();
        private readonly Dictionary<ItemKey, UnreadReason> _unread = new Dictionary<ItemKey, UnreadReason>();

        private int _silentRequests;
        private bool _isJointIgnored;

        public ItemReading(IProtocolDriver driver, ReadingMemory memory, CancellationToken token,
            IProgress<OperationProgress> progress = null, int total = 0)
        {
            _driver = driver;
            _memory = memory;
            _token = token;
            _progress = progress;
            _total = total;
        }

        public ReadEnd End { get; private set; }

        /// <summary>The device answered at least one request, be it with a refusal.</summary>
        public bool IsAnswered { get; private set; }

        /// <summary>The last request that was not answered, or null.</summary>
        public ExchangeResult LastFailure { get; private set; }

        public IReadOnlyDictionary<ItemKey, RawValue> Values => _values;
        public IReadOnlyDictionary<ItemKey, UnreadReason> Unread => _unread;

        public ItemValues GetResult() => new ItemValues(_values, _unread, End, End == ReadEnd.PortError ? LastFailure.PortFailure : null);

        /// <summary>The item has a value or a reason.</summary>
        public bool IsKnown(ItemKey key) => _values.ContainsKey(key) || _unread.ContainsKey(key);

        /// <summary>The items can be read again. What is known about the device itself stays.</summary>
        public void Forget(IEnumerable<ItemKey> keys)
        {
            foreach (var key in keys)
            {
                _values.Remove(key);
                _unread.Remove(key);
            }
        }

        /// <summary>
        /// Gives every item a value or a reason; items of an earlier step are not read again. Measured values come last and
        /// in blocks of their own, so that nothing else is lost when the device does not answer them (research R-24 of
        /// feature 003).
        /// </summary>
        public void Read(IEnumerable<Item> items)
        {
            var missing = items.Where(i => !IsKnown(i.Key)).Distinct()
                .ToLookup(i => i.Flags.HasFlag(ItemFlags.Volatile));
            Read(missing[false].ToList(), false);
            Read(missing[true].ToList(), true);
        }

        private void Read(IReadOnlyList<Item> items, bool isMeasured)
        {
            foreach (var item in items.Where(i => i.Access == Access.Write))
                Fail(item, UnreadReason.WriteOnly);
            var requests = _driver.CreateRequests(items.Where(i => i.Access != Access.Write), out var unsupported);
            foreach (var item in unsupported)
                Fail(item, UnreadReason.Unsupported);
            foreach (var request in requests)
            {
                if (request.Parts.Count > 1 && !_isJointIgnored)
                    ReadJoint(request, isMeasured);
                else
                    ReadSingly(request.Parts, isMeasured);
            }
        }

        private void ReadJoint(IReadRequest joint, bool isMeasured)
        {
            var result = Request(joint, isMeasured);
            if (result?.Kind == ExchangeKind.Success)
            {
                Store(joint, result);
                return;
            }

            // A device may read each item, but refuse them together, or answer such a request in a way of its own.
            if (result?.Kind != ExchangeKind.NoAnswer)
            {
                ReadSingly(joint.Parts, isMeasured);
                return;
            }

            // Either the device ignores joint requests, or it is gone: one item tells.
            var first = joint.Parts[0];
            var single = Request(first, isMeasured);
            Store(first, single);
            _isJointIgnored = single != null && single.IsAnswered;
            // The device may only have no answer to this one item, and the others can be read all the same.
            var isOnlyFirst = isMeasured && single?.Kind == ExchangeKind.NoAnswer && End == ReadEnd.Finished &&
                              // Without silent requests the check has just been made; without an earlier answer nothing can be checked.
                              (_silentRequests == 0 || _memory.LastAnswered != null && IsStillThere());
            if (single?.Kind != ExchangeKind.NoAnswer || isOnlyFirst)
                ReadSingly(joint.Parts.Skip(1), isMeasured);
            else
                Fail(joint.Parts.Skip(1).SelectMany(p => p.Items), UnreadReason.Timeout);
        }

        private void ReadSingly(IEnumerable<IReadRequest> requests, bool isMeasured)
        {
            foreach (var request in requests)
                Store(request, Request(request, isMeasured));
        }

        /// <summary>Null when the reading has ended before the request.</summary>
        private ExchangeResult Request(IReadRequest request, bool isMeasured)
        {
            if (End != ReadEnd.Finished)
                return null;
            var result = Send(request);
            if (result.IsAnswered && !request.IsSecret)
                _memory.LastAnswered = request;
            if (result.Kind == ExchangeKind.NoAnswer && _silentRequests == MaxSilentRequests && !(isMeasured && IsStillThere()) && End == ReadEnd.Finished)
                End = ReadEnd.DeviceLost;
            return result;
        }

        /// <summary>
        /// A device may never answer some measured values. Before it counts as lost, the request that it answered last is
        /// repeated once.
        /// </summary>
        private bool IsStillThere()
        {
            if (_memory.LastAnswered == null)
                return false;
            var result = Send(_memory.LastAnswered);
            if (result.Kind == ExchangeKind.NoAnswer)
                End = ReadEnd.DeviceLost;
            return result.IsAnswered;
        }

        private ExchangeResult Send(IReadRequest request)
        {
            var result = _driver.Read(request, _token);
            IsAnswered |= result.IsAnswered;
            if (!result.IsAnswered)
                LastFailure = result;
            if (result.IsAnswered)
                _silentRequests = 0;
            else if (result.Kind == ExchangeKind.NoAnswer)
                _silentRequests++;
            else if (result.Kind == ExchangeKind.PortError)
                End = ReadEnd.PortError;
            else if (result.Kind == ExchangeKind.Cancelled)
                End = ReadEnd.Cancelled;
            return result;
        }

        private void Store(IReadRequest request, ExchangeResult result)
        {
            if (result?.Kind != ExchangeKind.Success)
            {
                Fail(request.Items, GetReason(result));
                return;
            }

            foreach (var item in request.Items)
            {
                var value = _driver.Decode(item, request, result, out var reason);
                if (value == null)
                {
                    Fail(item, reason);
                    continue;
                }

                _values.Add(item.Key, value);
                Report(item);
            }
        }

        private UnreadReason GetReason(ExchangeResult result)
        {
            switch (result?.Kind)
            {
                case ExchangeKind.Refused:
                    return UnreadReason.Rejected;
                case ExchangeKind.InvalidAnswer:
                    return UnreadReason.InvalidResponse;
                case ExchangeKind.NoAnswer:
                    return UnreadReason.Timeout;
                default:
                    return End == ReadEnd.Cancelled ? UnreadReason.Cancelled : UnreadReason.Timeout;
            }
        }

        private void Fail(IEnumerable<Item> items, UnreadReason reason)
        {
            foreach (var item in items)
                Fail(item, reason);
        }

        private void Fail(Item item, UnreadReason reason)
        {
            _unread.Add(item.Key, reason);
            Report(item);
        }

        private void Report(Item item) =>
            _progress?.Report(new OperationProgress(_values.Count + _unread.Count, _total, item));
    }
}

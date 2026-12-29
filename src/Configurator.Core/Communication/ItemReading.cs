using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Configurator.Core.Archives;
using Configurator.Core.Communication.Modbus;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Values;

namespace Configurator.Core.Communication
{
    /// <summary>What the readings of a session have in common.</summary>
    internal sealed class ReadingMemory
    {
        public ReadingMemory(ICollection<int> secretRegisters) => SecretRegisters = secretRegisters;

        public ICollection<int> SecretRegisters { get; }

        /// <summary>The last request that was answered, except for secret values; null before the first one.</summary>
        public (int Register, int Count)? LastAnswered { get; set; }
    }

    /// <summary>One reading of items, in one or more steps ("Reading" in data-model.md). It cannot write.</summary>
    internal sealed class ItemReading
    {
        private const int MaxSilentRequests = 3;

        private readonly ModbusMaster _master;
        private readonly InterfaceDefinition _interface;
        private readonly ReadingMemory _memory;
        private readonly CancellationToken _token;
        private readonly IProgress<OperationProgress> _progress;
        private readonly int _total;
        private readonly Dictionary<ItemKey, RawValue> _values = new Dictionary<ItemKey, RawValue>();
        private readonly Dictionary<ItemKey, UnreadReason> _unread = new Dictionary<ItemKey, UnreadReason>();

        private int _silentRequests;
        private bool _isJointIgnored;

        public ItemReading(ModbusMaster master, InterfaceDefinition definition, ReadingMemory memory, CancellationToken token,
            IProgress<OperationProgress> progress = null, int total = 0)
        {
            _master = master;
            _interface = definition;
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
            var maxRegisters = ((ModbusRtuSettings)_interface.Settings).MaxRegisters;
            var blocks = ReadBlocks.Create(items.Where(i => i.Access != Access.Write), _interface, maxRegisters, _memory.SecretRegisters, out var unsupported);
            foreach (var item in unsupported)
                Fail(item, UnreadReason.Unsupported);
            foreach (var block in blocks)
            {
                if (block.IsJoint && !_isJointIgnored)
                    ReadJoint(block, isMeasured);
                else
                    ReadSingly(block.Units, isMeasured);
            }
        }

        private void ReadJoint(ReadBlock block, bool isMeasured)
        {
            var result = Request(block.Register, block.Count, block.Units[0].IsSecret, isMeasured);
            if (result?.Kind == ExchangeKind.Success)
            {
                foreach (var unit in block.Units)
                    Store(unit, result.Registers, unit.Register - block.Register);
                return;
            }

            // A device may read each item, but refuse them together, or answer such a request in a way of its own.
            if (result?.Kind != ExchangeKind.NoAnswer)
            {
                ReadSingly(block.Units, isMeasured);
                return;
            }

            // Either the device ignores joint requests, or it is gone: one item tells.
            var first = block.Units[0];
            var single = Request(first.Register, first.Count, first.IsSecret, isMeasured);
            Store(first, single);
            _isJointIgnored = single != null && single.IsAnswered;
            // The device may only have no answer to this one item, and the others can be read all the same.
            var isOnlyFirst = isMeasured && single?.Kind == ExchangeKind.NoAnswer && End == ReadEnd.Finished &&
                              // Without silent requests the check has just been made; without an earlier answer nothing can be checked.
                              (_silentRequests == 0 || _memory.LastAnswered != null && IsStillThere());
            if (single?.Kind != ExchangeKind.NoAnswer || isOnlyFirst)
                ReadSingly(block.Units.Skip(1), isMeasured);
            else
                Fail(block.Units.Skip(1).SelectMany(u => u.Items), UnreadReason.Timeout);
        }

        private void ReadSingly(IEnumerable<ReadUnit> units, bool isMeasured)
        {
            foreach (var unit in units)
                Store(unit, Request(unit.Register, unit.Count, unit.IsSecret, isMeasured));
        }

        /// <summary>Null when the reading has ended before the request.</summary>
        private ExchangeResult Request(int register, int count, bool isSecret, bool isMeasured)
        {
            if (End != ReadEnd.Finished)
                return null;
            var result = Send(register, count, isSecret);
            if (result.IsAnswered && !isSecret)
                _memory.LastAnswered = (register, count);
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
            if (!(_memory.LastAnswered is ValueTuple<int, int> last))
                return false;
            var result = Send(last.Item1, last.Item2, false);
            if (result.Kind == ExchangeKind.NoAnswer)
                End = ReadEnd.DeviceLost;
            return result.IsAnswered;
        }

        private ExchangeResult Send(int register, int count, bool isSecret)
        {
            var result = _master.Read(register, count, isSecret, _token);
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

        private void Store(ReadUnit unit, ExchangeResult result)
        {
            if (result?.Kind == ExchangeKind.Success)
                Store(unit, result.Registers, 0);
            else
                Fail(unit.Items, GetReason(result));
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

        private void Store(ReadUnit unit, IReadOnlyList<ushort> registers, int offset)
        {
            foreach (var item in unit.Items)
            {
                _values.Add(item.Key, RegisterCodec.Decode(registers, offset, (ModbusAddress)item.GetAddress(_interface), item.Representation));
                Report(item);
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

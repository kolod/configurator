using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Communication.Modbus
{
    /// <summary>Items that occupy the same registers, so that one request reads all of them.</summary>
    internal sealed class ReadUnit
    {
        public ReadUnit(int register, int count, bool isSecret, IReadOnlyList<Item> items)
        {
            Register = register;
            Count = count;
            IsSecret = isSecret;
            Items = items;
        }

        public int Register { get; }
        public int Count { get; }
        public bool IsSecret { get; }
        public IReadOnlyList<Item> Items { get; }
        public int End => Register + Count;
    }

    /// <summary>Units that are read together.</summary>
    internal sealed class ReadBlock
    {
        public ReadBlock(IReadOnlyList<ReadUnit> units)
        {
            Units = units;
            Register = units[0].Register;
            Count = units.Max(u => u.End) - Register;
        }

        public int Register { get; }
        public int Count { get; }
        public IReadOnlyList<ReadUnit> Units { get; }
        public bool IsJoint => Units.Count > 1;
        public IEnumerable<Item> Items => Units.SelectMany(u => u.Items);
    }

    /// <summary>Joins neighbouring items into few requests (research R-6).</summary>
    internal static class ReadBlocks
    {
        /// <param name="secret">The registers from <see cref="FindSecret"/>.</param>
        /// <param name="unsupported">Items that function 03 cannot read on this interface.</param>
        public static IReadOnlyList<ReadBlock> Create(IEnumerable<Item> items, InterfaceDefinition definition, int maxRegisters,
            ICollection<int> secret, out IReadOnlyList<Item> unsupported)
        {
            var isReadable = items.ToLookup(i => IsHolding(i, definition) && RegisterCodec.CountRegisters(i.Representation) <= maxRegisters);
            unsupported = isReadable[false].ToList();
            return Join(CreateUnits(isReadable[true], definition, secret), maxRegisters);
        }

        /// <summary>
        /// The registers of secret values. They stay secret when another item covers them too, also if the secret one is
        /// not read at the same time; so these are to be taken from the whole description.
        /// </summary>
        public static ICollection<int> FindSecret(DeviceDescription description, InterfaceDefinition definition) =>
            new HashSet<int>(description.Items.Where(i => i.Flags.HasFlag(ItemFlags.Secret) && IsHolding(i, definition))
                .SelectMany(i => Enumerable.Range(((ModbusAddress)i.GetAddress(definition)).Register, RegisterCodec.CountRegisters(i.Representation))));

        private static bool IsHolding(Item item, InterfaceDefinition definition) =>
            item.GetAddress(definition) is ModbusAddress address && address.Area == ModbusArea.Holding;

        private static IReadOnlyList<ReadUnit> CreateUnits(IEnumerable<Item> items, InterfaceDefinition definition, ICollection<int> secret)
        {
            var groups = items.GroupBy(i => (Start: ((ModbusAddress)i.GetAddress(definition)).Register,
                Count: RegisterCodec.CountRegisters(i.Representation))).ToList();
            return groups.OrderBy(g => g.Key.Start).ThenBy(g => g.Key.Count)
                .Select(g => new ReadUnit(g.Key.Start, g.Key.Count,
                    Enumerable.Range(g.Key.Start, g.Key.Count).Any(secret.Contains), g.ToList()))
                .ToList();
        }

        private static IReadOnlyList<ReadBlock> Join(IReadOnlyList<ReadUnit> units, int maxRegisters)
        {
            var result = new List<ReadBlock>();
            var open = new List<ReadUnit>();
            var end = 0;
            foreach (var unit in units)
            {
                var fits = open.Count > 0 && !unit.IsSecret && !open[0].IsSecret && unit.Register <= end &&
                           unit.End - open[0].Register <= maxRegisters;
                if (!fits && open.Count > 0)
                {
                    result.Add(new ReadBlock(open));
                    open = new List<ReadUnit>();
                }

                end = open.Count == 0 ? unit.End : System.Math.Max(end, unit.End);
                open.Add(unit);
            }

            if (open.Count > 0)
                result.Add(new ReadBlock(open));
            return result;
        }
    }
}

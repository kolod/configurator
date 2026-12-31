using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Communication.Modbus
{
    internal interface IRegisterRange
    {
        /// <summary>The function that reads the area; the same number means something else in another area.</summary>
        int Function { get; }

        int Register { get; }
        int Count { get; }
    }

    /// <summary>Items that occupy the same registers, so that one request reads all of them.</summary>
    internal sealed class ReadUnit : IReadRequest, IRegisterRange
    {
        public ReadUnit(int function, int register, int count, bool isSecret, IReadOnlyList<Item> items)
        {
            Function = function;
            Register = register;
            Count = count;
            IsSecret = isSecret;
            Items = items;
            Parts = new[] { this };
        }

        public int Function { get; }
        public int Register { get; }
        public int Count { get; }
        public bool IsSecret { get; }
        public IReadOnlyList<Item> Items { get; }
        public IReadOnlyList<IReadRequest> Parts { get; }
        public int End => Register + Count;
    }

    /// <summary>Units that are read together.</summary>
    internal sealed class ReadBlock : IReadRequest, IRegisterRange
    {
        public ReadBlock(IReadOnlyList<ReadUnit> units)
        {
            Units = units;
            Function = units[0].Function;
            Register = units[0].Register;
            Count = units.Max(u => u.End) - Register;
            Items = units.SelectMany(u => u.Items).ToList();
        }

        public int Function { get; }
        public int Register { get; }
        public int Count { get; }
        public IReadOnlyList<ReadUnit> Units { get; }
        public IReadOnlyList<Item> Items { get; }

        /// <summary>A secret unit is never joined with others.</summary>
        public bool IsSecret => Units[0].IsSecret;

        IReadOnlyList<IReadRequest> IReadRequest.Parts => Units;
    }

    /// <summary>Joins neighbouring items into few requests (research R-6).</summary>
    internal static class ReadBlocks
    {
        /// <summary>
        /// Coils in one request. The answer about 17 to 24 of them is as long as the request, so an echo of the adapter could be a valid answer.
        /// </summary>
        public const int MaxCoils = 16;

        /// <param name="secret">The registers from <see cref="FindSecret"/>.</param>
        /// <param name="unsupported">Items that this program cannot read on this interface.</param>
        public static IReadOnlyList<ReadBlock> Create(IEnumerable<Item> items, InterfaceDefinition definition, int maxRegisters,
            ICollection<(ModbusArea, int)> secret, out IReadOnlyList<Item> unsupported)
        {
            var isReadable = items.ToLookup(i => CanRead(i, definition, maxRegisters));
            unsupported = isReadable[false].ToList();
            return isReadable[true].GroupBy(i => GetAddress(i, definition).Area).OrderBy(g => g.Key)
                .SelectMany(g => Join(CreateUnits(g, g.Key, definition, secret), g.Key == ModbusArea.Coil ? MaxCoils : maxRegisters)).ToList();
        }

        /// <summary>
        /// The registers of secret values. They stay secret when another item covers them too, also if the secret one is
        /// not read at the same time; so these are to be taken from the whole description.
        /// </summary>
        public static ICollection<(ModbusArea, int)> FindSecret(DeviceDescription description, InterfaceDefinition definition) =>
            new HashSet<(ModbusArea, int)>(description.Items.Where(i => i.Flags.HasFlag(ItemFlags.Secret) && GetAddress(i, definition) != null)
                .SelectMany(i => Enumerable.Range(GetAddress(i, definition).Register, RegisterCodec.CountRegisters(i.Representation))
                    .Select(r => (GetAddress(i, definition).Area, r))));

        /// <summary>One of the functions 01, 03 and 04 can read the item on this interface.</summary>
        public static bool CanRead(Item item, InterfaceDefinition definition, int maxRegisters) =>
            GetAddress(item, definition) is ModbusAddress address && GetFunction(address.Area) != null &&
            RegisterCodec.CountRegisters(item.Representation) <= maxRegisters;

        /// <summary>Null for an area that this program does not read.</summary>
        private static int? GetFunction(ModbusArea area)
        {
            switch (area)
            {
                case ModbusArea.Holding:
                    return ModbusFrame.ReadFunction;
                case ModbusArea.Input:
                    return ModbusFrame.ReadInputsFunction;
                case ModbusArea.Coil:
                    return ModbusFrame.ReadCoilsFunction;
                default:
                    return null;
            }
        }

        private static ModbusAddress GetAddress(Item item, InterfaceDefinition definition) => item.GetAddress(definition) as ModbusAddress;

        private static IReadOnlyList<ReadUnit> CreateUnits(IEnumerable<Item> items, ModbusArea area, InterfaceDefinition definition,
            ICollection<(ModbusArea, int)> secret)
        {
            var function = GetFunction(area).GetValueOrDefault();
            var groups = items.GroupBy(i => (Start: GetAddress(i, definition).Register,
                Count: RegisterCodec.CountRegisters(i.Representation))).ToList();
            return groups.OrderBy(g => g.Key.Start).ThenBy(g => g.Key.Count)
                .Select(g => new ReadUnit(function, g.Key.Start, g.Key.Count,
                    Enumerable.Range(g.Key.Start, g.Key.Count).Any(r => secret.Contains((area, r))), g.ToList()))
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

using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Values;

namespace Configurator.Core.Communication.Oven
{
    /// <summary>Every item has a name and is read and written alone.</summary>
    internal sealed class OvenDriver : IProtocolDriver
    {
        private readonly InterfaceDefinition _interface;
        private readonly OvenMaster _master;

        public OvenDriver(InterfaceDefinition definition, OvenMaster master)
        {
            _interface = definition;
            _master = master;
        }

        public EchoMode Echo => _master.Echo;

        /// <summary>A TPM138 damages the acknowledgement of every write that changes something (research R-4 of feature 005).</summary>
        public bool IsProvedByReading => true;

        public IReadOnlyList<IReadRequest> CreateRequests(IEnumerable<Item> items, out IReadOnlyList<Item> unsupported)
        {
            var byAddress = items.ToLookup(i => i.GetAddress(_interface) as OvenAddress);
            unsupported = byAddress[null].ToList();
            return byAddress.Where(g => g.Key != null).Select(g => new Request(g.Key, g.ToList())).ToList();
        }

        public ExchangeResult Read(IReadRequest request, CancellationToken token) => _master.Read(((Request)request).Address, request.IsSecret, token);

        public RawValue Decode(Item item, IReadRequest request, ExchangeResult result, out UnreadReason reason) =>
            OvenCodec.Decode(result.Data, item.Representation.Type, item.Representation.Length, out reason);

        public bool CanWrite(DeviceAddress address, DataType type) => address is OvenAddress && OvenCodec.CanWrite(type);

        public ExchangeResult Write(DeviceAddress address, DataType type, ByteOrder byteOrder, RawValue value, bool isSecret, CancellationToken token) =>
            _master.Write((OvenAddress)address, OvenCodec.Encode(value, type), isSecret, token);

        public void Dispose() => _master.Dispose();

        private sealed class Request : IReadRequest
        {
            public Request(OvenAddress address, IReadOnlyList<Item> items)
            {
                Address = address;
                Items = items;
                IsSecret = items.Any(i => i.Flags.HasFlag(ItemFlags.Secret));
                Parts = new[] { this };
            }

            public OvenAddress Address { get; }
            public IReadOnlyList<Item> Items { get; }
            public bool IsSecret { get; }
            public IReadOnlyList<IReadRequest> Parts { get; }
        }
    }
}

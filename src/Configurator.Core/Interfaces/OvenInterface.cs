using System;
using Configurator.Core.Descriptions;
using Configurator.Core.Problems;
using Configurator.Core.Routing;
using Configurator.Core.Text;
using Configurator.Core.Values;

namespace Configurator.Core.Interfaces
{
    public sealed class OvenConnection : SerialConnection
    {
        public OvenConnection(int baudRate, SerialFrame frame, int address) : base(baudRate, frame, address)
        {
        }

        public override SerialConnection With(int? baudRate = null, SerialFrame? frame = null, int? address = null) =>
            new OvenConnection(baudRate ?? BaudRate, frame ?? Frame, address ?? Address);
    }

    public sealed class OvenSettings : SerialSettings
    {
    }

    /// <summary>The protocol of OVEN (AQTECK) with addresses of 8 bits.</summary>
    internal sealed class OvenInterface : SerialInterface
    {
        public override string Name => "oven";
        public override string AddressFamily => OvenAddress.Family;

        /// <summary>Converters of other manufacturers are not checked for this protocol, and translating ones cannot carry it.</summary>
        public override bool CanUseRoute(RouteKind kind) => kind == RouteKind.Router;

        protected override int MinAddress => 0;
        protected override int MaxAddress => 255;

        protected override SerialSettings ReadOwnSettings(NodeFields fields) => new OvenSettings();
        protected override SerialConnection Create(int baudRate, SerialFrame frame, int address) => new OvenConnection(baudRate, frame, address);

        public override DeviceAddress ReadAddress(TextNode node, NodeFields owner) => OvenAddress.Read(node, owner);
        public override DeviceAddress MoveAddress(DeviceAddress address, int offset) => ((OvenAddress)address).Move(offset);

        public override void CheckAddress(DeviceAddress address, DataType type, int length, Access access, Action<ProblemCode, object[]> report) =>
            OvenAddress.Check(type, length, access, report);

        public override void CheckInDevice(InterfaceSettings settings, DeviceAddress address, Action<ProblemCode, object[]> report)
        {
            var (index, last) = (((OvenAddress)address).Index, ((OvenSettings)settings).AddressStep - 1);
            if (index > last)
                report(ProblemCode.OutOfRange, new object[] { "index", index.ToString(), last == 0 ? "0 (addresses: step)" : "0 … " + last });
        }

        public override bool IsReserved(InterfaceSettings settings, DeviceAddress address) => false;
    }
}

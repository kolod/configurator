using System;
using System.Collections.Generic;
using Configurator.Core.Descriptions;
using Configurator.Core.Problems;
using Configurator.Core.Routing;
using Configurator.Core.Text;
using Configurator.Core.Values;

namespace Configurator.Core.Interfaces
{
    public sealed class ModbusTcpSettings : InterfaceSettings
    {
        public int Port { get; internal set; }
        public int UnitId { get; internal set; }
        public int TimeoutMs { get; internal set; }
        public int MaxRegisters { get; internal set; }
    }

    /// <summary>The host is entered by the user, so it is null in a search attempt.</summary>
    public sealed class ModbusTcpConnection : ConnectionSettings, IEquatable<ModbusTcpConnection>
    {
        public ModbusTcpConnection(string host, int port, int unitId)
        {
            Host = host;
            Port = port;
            UnitId = unitId;
        }

        public string Host { get; }
        public int Port { get; }
        public int UnitId { get; }

        public bool Equals(ModbusTcpConnection other) =>
            other != null && string.Equals(Host, other.Host, StringComparison.OrdinalIgnoreCase) && Port == other.Port &&
            UnitId == other.UnitId;

        public override bool Equals(object obj) => Equals(obj as ModbusTcpConnection);
        public override int GetHashCode() => (Port * 397) ^ UnitId;
        public override string ToString() => $"{Host}:{Port} {UnitId}";
    }

    internal sealed class ModbusTcpInterface : IInterfaceType
    {
        public string Name => "modbus-tcp";
        public string AddressFamily => ModbusAddress.Family;
        public bool UsesAdapter => false;
        public bool CanUseRoute(RouteKind kind) => false;

        public InterfaceSettings ReadSettings(NodeFields fields) => new ModbusTcpSettings
        {
            Port = fields.Integer("port", 1, 65535) ?? 502,
            UnitId = fields.Integer("unitId", 0, 255) ?? 1,
            TimeoutMs = fields.Integer("timeoutMs", 1, 60000) ?? 1000,
            MaxRegisters = fields.Integer("maxRegisters", 1, 125) ?? 125
        };

        public DeviceAddress ReadAddress(TextNode node, NodeFields owner) => ModbusAddress.Read(node, owner);

        public DeviceAddress MoveAddress(DeviceAddress address, int offset) => ((ModbusAddress)address).Move(offset);

        public void CheckAddress(DeviceAddress address, DataType type, int length, Access access,
            Action<ProblemCode, object[]> report) => ((ModbusAddress)address).Check(type, length, access, report);

        public ConnectionSettings ReadConnection(NodeFields fields)
        {
            var host = fields.Text("host", true);
            var port = fields.Integer("port", 1, 65535, true);
            var unitId = fields.Integer("unitId", 0, 255, true);
            return host == null || port == null || unitId == null
                ? null
                : new ModbusTcpConnection(host, port.Value, unitId.Value);
        }

        public void WriteConnection(ConnectionSettings settings, JsonWriter json)
        {
            var s = (ModbusTcpConnection)settings;
            json.Write("host", s.Host);
            json.Write("port", s.Port);
            json.Write("unitId", s.UnitId);
        }

        public bool Accepts(InterfaceSettings definition, ConnectionSettings settings) =>
            settings is ModbusTcpConnection s && !string.IsNullOrWhiteSpace(s.Host) && s.Port >= 1 && s.Port <= 65535 &&
            s.UnitId >= 0 && s.UnitId <= 255;

        public void CheckInDevice(InterfaceSettings settings, DeviceAddress address, Action<ProblemCode, object[]> report)
        {
        }

        public bool IsReserved(InterfaceSettings settings, DeviceAddress address) => false;
    }
}

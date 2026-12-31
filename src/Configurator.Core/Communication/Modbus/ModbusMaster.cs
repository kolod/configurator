using System;
using System.Threading;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Communication.Modbus
{
    /// <summary>Requests with functions 01, 03, 04 and 06 (contracts/modbus-exchange.md).</summary>
    internal sealed class ModbusMaster : LineMaster
    {
        private readonly int _address;
        private readonly int? _errorRegister;

        public ModbusMaster(ILine line, IClock clock, FrameRecord frames, SerialConnection connection, ModbusRtuSettings settings, SessionOptions options)
            : base(line, clock, frames, LineProtocol.Modbus, settings, options)
        {
            _address = connection.Address;
            _errorRegister = settings.ErrorAnswer?.Register;
        }

        protected override int WriteStartLength => 4; // address, function, register
        protected override int ReadStartLength => 3; // address, function, count

        /// <summary>Reads registers or coils; an attempt without a valid answer is repeated.</summary>
        /// <param name="function">One for which <see cref="ModbusFrame.IsReading"/> is true.</param>
        /// <param name="isSecret">The values must not appear in the record of frames.</param>
        public ExchangeResult Read(int function, int register, int count, bool isSecret, CancellationToken token) =>
            Read(ModbusFrame.Read(_address, function, register, count), isSecret, token);

        /// <summary>Writes one holding register and is never repeated.</summary>
        /// <exception cref="InvalidOperationException">Nothing was read successfully yet, see <see cref="LineMaster.Write"/>.</exception>
        internal ExchangeResult Write(int register, ushort value, bool isSecret, CancellationToken token) =>
            Write(ModbusFrame.Write(_address, register, value), isSecret, token);

        protected override int GetAnswerLength(byte[] request) => ModbusFrame.GetAnswerLength(request);

        protected override ExchangeResult FindAnswer(byte[] request, byte[] received, int start, int count, out int position) =>
            ModbusFrame.FindAnswer(request, received, start, count, _errorRegister, out position);
    }
}

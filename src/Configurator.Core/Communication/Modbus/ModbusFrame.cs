namespace Configurator.Core.Communication.Modbus
{
    /// <summary>Builds requests and recognizes answers (contracts/modbus-exchange.md).</summary>
    internal static class ModbusFrame
    {
        public const int ReadCoilsFunction = 1;
        public const int ReadFunction = 3;
        public const int ReadInputsFunction = 4;
        public const int WriteFunction = 6;
        public const int RequestLength = 8;

        private const int ExceptionLength = 5;

        /// <summary>One of the functions by which this program reads. They change nothing in a device.</summary>
        public static bool IsReading(int function) =>
            function == ReadCoilsFunction || function == ReadFunction || function == ReadInputsFunction;

        /// <param name="function">One for which <see cref="IsReading"/> is true.</param>
        /// <param name="count">Registers, or coils with function 01.</param>
        public static byte[] Read(int address, int function, int register, int count) => Build(address, function, register, count);

        public static byte[] Write(int address, int register, ushort value) => Build(address, WriteFunction, register, value);

        private static byte[] Build(int address, int function, int register, int value)
        {
            var frame = new byte[RequestLength];
            frame[0] = (byte)address;
            frame[1] = (byte)function;
            frame[2] = (byte)(register >> 8);
            frame[3] = (byte)register;
            frame[4] = (byte)(value >> 8);
            frame[5] = (byte)value;
            var crc = GetCrc(frame, 0, RequestLength - 2);
            frame[6] = (byte)crc;
            frame[7] = (byte)(crc >> 8);
            return frame;
        }

        public static ushort GetCrc(byte[] data, int offset, int count)
        {
            var crc = 0xFFFF;
            for (var i = offset; i < offset + count; i++)
            {
                crc ^= data[i];
                for (var bit = 0; bit < 8; bit++)
                    crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xA001 : crc >> 1;
            }

            return (ushort)crc;
        }

        /// <summary>The length of the correct answer to a request.</summary>
        public static int GetAnswerLength(byte[] request) =>
            request[1] == ReadCoilsFunction ? 5 + (GetWord(request, 4) + 7) / 8 :
            IsReading(request[1]) ? 5 + 2 * GetWord(request, 4) : RequestLength;

        /// <summary>
        /// The first complete answer to the request, or null. Bytes before it are skipped, because switching the
        /// direction of the line often creates some.
        /// </summary>
        /// <param name="errorRegister">The register by which the device reports an error with function 06, or null.</param>
        /// <param name="position">Where the answer starts.</param>
        public static ExchangeResult FindAnswer(byte[] request, byte[] received, int start, int count, int? errorRegister, out int position)
        {
            for (position = start; position < count; position++)
            {
                var result = ReadAnswer(request, received, position, count - position, errorRegister);
                if (result != null)
                    return result;
            }

            return null;
        }

        /// <summary>
        /// Whether a complete answer of the asked device begins here. For the line, which does not know what a request
        /// is about: other functions than those of this program, and answers that <see cref="FindAnswer"/> does not accept, count too.
        /// </summary>
        /// <param name="usualLength">The length of the correct answer, or 0 if it is not known.</param>
        public static bool IsAnswer(byte[] request, byte[] data, int start, int count, int usualLength)
        {
            if (count < ExceptionLength || data[start] != request[0])
                return false;
            var function = data[start + 1];
            if (function == (request[1] | 0x80))
                return IsIntact(data, start, count, ExceptionLength);
            // Reads of coils, inputs and registers: a count and as many bytes.
            if (function >= 1 && function <= 4 && function == request[1])
                return (usualLength == 0 || usualLength == 5 + data[start + 2]) && IsIntact(data, start, count, 5 + data[start + 2]);
            // Writes; some devices refuse other requests with function 06.
            return (function == 5 || function == 6 || function == 15 || function == 16) && IsIntact(data, start, count, RequestLength);
        }

        private static ExchangeResult ReadAnswer(byte[] request, byte[] data, int start, int count, int? errorRegister)
        {
            if (count < ExceptionLength || data[start] != request[0])
                return null;
            var function = data[start + 1];
            if (function == (request[1] | 0x80))
                return IsIntact(data, start, count, ExceptionLength) ? ExchangeResult.Refused(data[start + 2], false) : null;

            if (function == request[1] && IsReading(function))
            {
                var length = GetAnswerLength(request);
                if (data[start + 2] != length - 5 || !IsIntact(data, start, count, length))
                    return null;
                var registers = new ushort[GetWord(request, 4)];
                for (var i = 0; i < registers.Length; i++)
                    registers[i] = function == ReadCoilsFunction ? (ushort)((data[start + 3 + i / 8] >> (i % 8)) & 1) : GetWord(data, start + 3 + 2 * i);
                return ExchangeResult.Success(registers);
            }

            if (function != WriteFunction || !IsIntact(data, start, count, RequestLength))
                return null;
            var register = GetWord(data, start + 2);
            if (request[1] == WriteFunction && register == GetWord(request, 2) && GetWord(data, start + 4) == GetWord(request, 4))
                return ExchangeResult.Success(null);
            return register == errorRegister ? ExchangeResult.Refused(GetWord(data, start + 4), true) : null;
        }

        internal static bool IsIntact(byte[] data, int start, int count, int length) =>
            count >= length && GetCrc(data, start, length - 2) == (data[start + length - 2] | (data[start + length - 1] << 8));

        private static ushort GetWord(byte[] data, int offset) => (ushort)((data[offset] << 8) | data[offset + 1]);
    }
}

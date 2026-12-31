using Configurator.Core.Communication.Modbus;
using Configurator.Core.Communication.Oven;

namespace Configurator.Core.Communication
{
    /// <summary>What a line has to know about frames: where one ends, and which device it is for. It does not know what they mean.</summary>
    internal abstract class LineProtocol
    {
        public static readonly LineProtocol Modbus = new ModbusLineProtocol();
        public static readonly LineProtocol Oven = new OvenLineProtocol();

        /// <summary>A complete request to exactly one device.</summary>
        public abstract bool IsRequest(byte[] frame);

        /// <summary>The address in a request.</summary>
        public abstract byte GetAddress(byte[] request);

        /// <summary>The request changes nothing, so that a late answer to an equal one is right too.</summary>
        public abstract bool IsRead(byte[] request);

        /// <summary>
        /// Whether a complete answer of the asked device begins here. Answers that the main program does not accept count too.
        /// </summary>
        /// <param name="usualLength">The length of the correct answer, or 0 if it is not known.</param>
        public abstract bool IsAnswer(byte[] request, byte[] data, int start, int count, int usualLength);

        /// <summary>The position after the request that the adapter has returned, or -1.</summary>
        public static int FindEcho(byte[] request, byte[] received, int count)
        {
            for (var start = 0; start + request.Length <= count; start++)
            {
                var length = 0;
                while (length < request.Length && received[start + length] == request[length])
                    length++;
                if (length == request.Length)
                    return start + length;
            }

            return -1;
        }

        private sealed class ModbusLineProtocol : LineProtocol
        {
            public override bool IsRequest(byte[] frame) =>
                frame.Length >= LineRequest.MinLength && frame[0] >= 1 && frame[0] <= 247 && ModbusFrame.IsIntact(frame, 0, frame.Length, frame.Length);

            public override byte GetAddress(byte[] request) => request[0];
            public override bool IsRead(byte[] request) => request[1] == ModbusFrame.ReadFunction;

            public override bool IsAnswer(byte[] request, byte[] data, int start, int count, int usualLength) =>
                ModbusFrame.IsAnswer(request, data, start, count, usualLength);
        }
    }
}

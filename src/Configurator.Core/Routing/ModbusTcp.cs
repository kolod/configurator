using System;
using System.Linq;
using Configurator.Core.Communication.Modbus;

namespace Configurator.Core.Routing
{
    /// <summary>The messages of Modbus TCP as converters of other manufacturers use them: a header, a unit and the request without its checksum.</summary>
    internal static class ModbusTcp
    {
        /// <summary>
        /// A transparent converter puts a message on its line as it is. These numbers begin with an address that Modbus reserves, so
        /// that no device feels asked (research R-8). The one of the recognition is not among them.
        /// </summary>
        private const int FirstTransaction = 0xF800;

        private const int LastTransaction = 0xFDFF;
        private const int HeaderLength = 6;
        private const int MinContent = 3;
        private const int MaxContent = 254;

        public static ushort GetNext(ushort transaction) => transaction < FirstTransaction || transaction >= LastTransaction ? (ushort)FirstTransaction : (ushort)(transaction + 1);

        /// <param name="transaction">The last number that was used; afterwards that of the message.</param>
        /// <param name="frame">A serial frame with address and checksum.</param>
        public static byte[] FromFrame(ref ushort transaction, byte[] frame)
        {
            while (true)
            {
                transaction = GetNext(transaction);
                var length = frame.Length - 2;
                var message = new[] { (byte)(transaction >> 8), (byte)transaction, (byte)0, (byte)0, (byte)(length >> 8), (byte)length }.Concat(frame.Take(length)).ToArray();
                // Nor may it be a valid frame by chance.
                if (!ModbusFrame.IsIntact(message, 0, message.Length, message.Length))
                    return message;
            }
        }

        /// <summary>The serial frame that the content of a message stands for.</summary>
        public static byte[] ToFrame(byte[] content)
        {
            var frame = content.Concat(new byte[2]).ToArray();
            var crc = ModbusFrame.GetCrc(frame, 0, content.Length);
            frame[content.Length] = (byte)crc;
            frame[content.Length + 1] = (byte)(crc >> 8);
            return frame;
        }

        /// <summary>
        /// The first complete message with this number. Greetings and signs of life between the messages are skipped, and so are
        /// complete messages with other numbers.
        /// </summary>
        /// <param name="position">Where to begin; afterwards the end of the message.</param>
        /// <param name="start">Where it begins.</param>
        /// <returns>Unit, function and data, or null.</returns>
        public static byte[] Find(byte[] received, int count, ushort transaction, ref int position, out int start)
        {
            for (start = position; start + HeaderLength + MinContent <= count; start++)
            {
                var length = received[start + 4] << 8 | received[start + 5];
                if (received[start + 2] != 0 || received[start + 3] != 0 || length < MinContent || length > MaxContent || start + HeaderLength + length > count)
                    continue;
                if ((received[start] << 8 | received[start + 1]) == transaction)
                {
                    position = start + HeaderLength + length;
                    return received.Skip(start + HeaderLength).Take(length).ToArray();
                }

                start += HeaderLength + length - 1;
            }

            return null;
        }
    }
}

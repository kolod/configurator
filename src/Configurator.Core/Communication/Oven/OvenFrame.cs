using System;
using System.Linq;

namespace Configurator.Core.Communication.Oven
{
    /// <summary>One frame of the OVEN protocol (specs/005-oven-protocol/contracts/oven-exchange.md).</summary>
    internal sealed class OvenFrame
    {
        public const int MaxData = 15;

        /// <summary>The code of "n.Err", by which a device tells that it refuses a request.</summary>
        public static readonly ushort ErrorCode = GetCode("n.Err").GetValueOrDefault();

        /// <summary>Characters before the data: the start, address, length and code.</summary>
        public const int StartLength = 1 + 2 * HeaderLength;

        private const byte Start = (byte)'#';
        private const byte End = (byte)'\r';
        private const byte Zero = (byte)'G';
        private const int RequestBit = 0x10;
        private const int HeaderLength = 4;
        private const int ChecksumLength = 2;
        private const int MaxNameLength = 4;
        private const string NameCharacters = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-_/ ";

        public OvenFrame(byte address, ushort code, bool isRead, byte[] data)
        {
            if (data.Length > MaxData)
                throw new ArgumentException("Too much data for one frame.", nameof(data));
            Address = address;
            Code = code;
            IsRead = isRead;
            Data = data;
        }

        public byte Address { get; }

        /// <summary>The name of the parameter, see <see cref="GetCode"/>.</summary>
        public ushort Code { get; }

        /// <summary>A request to read; everything else is a write, its acknowledgement or a value.</summary>
        public bool IsRead { get; }

        public byte[] Data { get; }

        /// <summary>
        /// The code of a name of one to four characters, each with or without a dot after it; null for another text. Upper and lower case
        /// are the same.
        /// </summary>
        public static ushort? GetCode(string name)
        {
            var values = Enumerable.Repeat((byte)(2 * NameCharacters.IndexOf(' ')), MaxNameLength).ToArray();
            var (count, hasDot) = (0, true);
            foreach (var character in name.ToUpperInvariant())
            {
                if (character == '.')
                {
                    if (hasDot)
                        return null;
                    values[count - 1]++;
                    hasDot = true;
                    continue;
                }

                var index = NameCharacters.IndexOf(character);
                if (index < 0 || count == MaxNameLength)
                    return null;
                values[count++] = (byte)(2 * index);
                hasDot = false;
            }

            return count == 0 ? (ushort?)null : values.Aggregate((ushort)0, (sum, v) => Add(sum, (byte)(v << 1), 7));
        }

        /// <summary>As it is sent: every half of a byte is a character.</summary>
        public byte[] ToBytes()
        {
            var bytes = new[] { Address, (byte)((IsRead ? RequestBit : 0) | Data.Length), (byte)(Code >> 8), (byte)Code }.Concat(Data).ToList();
            var checksum = GetChecksum(bytes.ToArray(), bytes.Count);
            bytes.Add((byte)(checksum >> 8));
            bytes.Add((byte)checksum);
            return new[] { Start }.Concat(bytes.SelectMany(b => new[] { (byte)(Zero + (b >> 4)), (byte)(Zero + (b & 0xF)) })).Concat(new[] { End }).ToArray();
        }

        /// <summary>How many characters a frame has.</summary>
        public static int GetLength(int dataLength) => 2 + 2 * (HeaderLength + dataLength + ChecksumLength);

        /// <summary>The intact frame that begins at a position; null if there is none, or it is not complete.</summary>
        public static OvenFrame TryRead(byte[] data, int start, int count)
        {
            if (count < GetLength(0) || data[start] != Start)
                return null;
            var bytes = new byte[HeaderLength + MaxData + ChecksumLength];
            var length = 0;
            var position = start + 1;
            for (; position < start + count && data[position] != End; position += 2)
            {
                if (length == bytes.Length || position + 1 >= start + count || !IsHalf(data[position]) || !IsHalf(data[position + 1]))
                    return null;
                bytes[length++] = (byte)((data[position] - Zero) << 4 | (data[position + 1] - Zero));
            }

            var dataLength = length - HeaderLength - ChecksumLength;
            // The upper bits belong to addresses of 11 bits, which this program does not use.
            if (position >= start + count || dataLength < 0 || bytes[1] >> 5 != 0 || (bytes[1] & 0xF) != dataLength ||
                GetChecksum(bytes, length - ChecksumLength) != (bytes[length - 2] << 8 | bytes[length - 1]))
                return null;
            return new OvenFrame(bytes[0], (ushort)(bytes[2] << 8 | bytes[3]), (bytes[1] & RequestBit) != 0, bytes.Skip(HeaderLength).Take(dataLength).ToArray());
        }

        private static bool IsHalf(byte character) => character >= Zero && character < Zero + 16;

        private static ushort GetChecksum(byte[] bytes, int count) => bytes.Take(count).Aggregate((ushort)0, (sum, b) => Add(sum, b, 8));

        /// <summary>The checksum with the upper bits of one more byte, the most significant one first.</summary>
        private static ushort Add(ushort sum, byte value, int bits)
        {
            for (var i = 0; i < bits; i++, value <<= 1)
                sum = (ushort)(((value ^ (sum >> 8)) & 0x80) != 0 ? (sum << 1) ^ 0x8F57 : sum << 1);
            return sum;
        }
    }

    /// <summary>See <see cref="LineProtocol"/>.</summary>
    internal sealed class OvenLineProtocol : LineProtocol
    {
        public override bool IsRequest(byte[] frame) => Read(frame) != null;
        public override byte GetAddress(byte[] request) => Read(request).Address;
        public override bool IsRead(byte[] request) => Read(request).IsRead;

        public override bool IsAnswer(byte[] request, byte[] data, int start, int count, int usualLength)
        {
            var answer = OvenFrame.TryRead(data, start, count);
            return answer != null && IsAnswer(Read(request), answer);
        }

        /// <summary>The frame is about the request, be it a refusal.</summary>
        public static bool IsAnswer(OvenFrame request, OvenFrame answer) =>
            !answer.IsRead && answer.Address == request.Address && (answer.Code == request.Code || answer.Code == OvenFrame.ErrorCode);

        /// <summary>The frame if it fills the array.</summary>
        private static OvenFrame Read(byte[] frame)
        {
            var result = OvenFrame.TryRead(frame, 0, frame.Length);
            return result != null && OvenFrame.GetLength(result.Data.Length) == frame.Length ? result : null;
        }
    }
}

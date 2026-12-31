using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Tests.Communication
{
    /// <summary>One request of the OVEN protocol as the device received it.</summary>
    internal sealed class OvenRequest : ReceivedRequest
    {
        public OvenRequest(byte[] frame, TimeSpan time) : base(frame, time)
        {
            var text = Encoding.ASCII.GetString(frame);
            if (text[0] != '#' || text[text.Length - 1] != '\r')
                throw new ArgumentException(text);
            // "G" to "V" stand for the hexadecimal digits.
            var digits = string.Concat(text.Substring(1, text.Length - 2).Select(c => "0123456789ABCDEF"[c - 'G']));
            var bytes = Enumerable.Range(0, digits.Length / 2).Select(i => byte.Parse(digits.Substring(2 * i, 2), NumberStyles.HexNumber)).ToArray();
            if (!frame.SequenceEqual(SimulatedOvenDevice.Encode(bytes.Take(bytes.Length - 2))) || bytes[1] % 16 != bytes.Length - 6 || bytes[1] >= 32)
                throw new ArgumentException(text);
            Address = bytes[0];
            IsWrite = bytes[1] < 16;
            Code = bytes[2] * 256 + bytes[3];
            Data = bytes.Skip(4).Take(bytes.Length - 6).ToArray();
        }

        public int Address { get; }
        public int Code { get; }
        public byte[] Data { get; }
        public override bool IsWrite { get; }
    }

    /// <summary>
    /// A device with the OVEN protocol that occupies one address for each channel. Like a real TPM138 it damages the acknowledgement of
    /// every write that changes something. It builds its frames in another way than the code under test.
    /// </summary>
    internal sealed class SimulatedOvenDevice : SimulatedDevice
    {
        private readonly HashSet<int> _numbers = new HashSet<int>();

        public SimulatedOvenDevice(SerialConnection connection, VirtualClock clock = null) : base(connection, clock)
        {
        }

        public int ChannelCount { get; set; } = 8;
        public bool DamagesAnswers { get; set; } = true;

        /// <summary>The data by channel and code of the name. What is not here gets no answer.</summary>
        public Dictionary<(int Channel, int Code), byte[]> Values { get; } = new Dictionary<(int, int), byte[]>();

        /// <summary>Requests for these names are refused with the code 0x26.</summary>
        public HashSet<int> Refused { get; } = new HashSet<int>();

        /// <summary>What the device holds after a write.</summary>
        public Func<byte[], byte[]> OnOvenWrite { get; set; } = data => data;

        /// <param name="isNumber">With its own decimal point; the device leaves out empty bytes of its digits.</param>
        public void Set(string name, int channel, bool isNumber, params byte[] data)
        {
            var code = GetCode(name);
            if (isNumber)
                _numbers.Add(code);
            Values[(channel, code)] = data;
        }

        public byte[] Get(string name, int channel = 0) => Values[(channel, GetCode(name))];

        protected override ReceivedRequest Understand(byte[] frame, TimeSpan time) => new OvenRequest(frame, time);
        protected override bool IsAsked(ReceivedRequest request) => IsMine(((OvenRequest)request).Address);
        public override bool Has(SerialConnection settings) => IsMine(settings.Address) && Connection.Equals(settings.With(address: Connection.Address));
        private bool IsMine(int address) => address >= Connection.Address && address < Connection.Address + ChannelCount;

        protected override byte[] Answer(ReceivedRequest received)
        {
            var request = (OvenRequest)received;
            var key = (request.Address - Connection.Address, request.Code);
            if (Refused.Contains(request.Code))
                return Frame(request.Address, 0x0233, 0x26, (byte)(request.Code / 256), (byte)request.Code);
            if (!Values.TryGetValue(key, out var stored))
                return null;
            if (!request.IsWrite)
                return Frame(request.Address, request.Code, stored);
            var data = OnOvenWrite(request.Data);
            if (_numbers.Contains(request.Code) && data.Length > 1 && data[0] % 16 == 0 && data[1] < 16)
                data = new[] { (byte)(data[0] + data[1]) }.Concat(data.Skip(2)).ToArray();
            Values[key] = data;
            return stored.SequenceEqual(data) || !DamagesAnswers ? request.Frame.ToArray() : request.Frame.Take(6).Concat(new byte[] { 0xFD }).ToArray();
        }

        /// <summary>A value or acknowledgement.</summary>
        public static byte[] Frame(int address, int code, params byte[] data) =>
            Encode(new[] { (byte)address, (byte)data.Length, (byte)(code / 256), (byte)(code % 256) }.Concat(data));

        /// <summary>The characters of the bytes with their checksum.</summary>
        public static byte[] Encode(IEnumerable<byte> content)
        {
            var bytes = content.ToList();
            var checksum = Divide(bytes.SelectMany(b => Bits(b, 8)));
            bytes.Add((byte)(checksum / 256));
            bytes.Add((byte)(checksum % 256));
            return Encoding.ASCII.GetBytes("#" + string.Concat(bytes.Select(b => $"{(char)('G' + b / 16)}{(char)('G' + b % 16)}")) + "\r");
        }

        /// <summary>The code of a name in upper or lower case.</summary>
        public static int GetCode(string name)
        {
            var values = new List<int>();
            foreach (var character in name.ToUpperInvariant())
            {
                if (character == '.')
                    values[values.Count - 1] += 1;
                else
                    values.Add(character >= '0' && character <= '9' ? 2 * (character - '0') : character >= 'A' && character <= 'Z' ? 20 + 2 * (character - 'A') :
                        character == '-' ? 72 : character == '_' ? 74 : character == '/' ? 76 : 78);
            }

            while (values.Count < 4)
                values.Add(78);
            return Divide(values.SelectMany(v => Bits(v, 7)));
        }

        private static IEnumerable<bool> Bits(int value, int count) => Enumerable.Range(1, count).Select(i => (value >> (count - i)) % 2 == 1);

        /// <summary>The remainder of the bits, followed by sixteen zeros, after the division by the polynomial.</summary>
        private static int Divide(IEnumerable<bool> bits)
        {
            var rest = bits.Concat(new bool[16]).ToArray();
            var divisor = Bits(0x18F57, 17).ToArray();
            for (var i = 0; i + 16 < rest.Length; i++)
            {
                if (!rest[i])
                    continue;
                for (var k = 0; k < divisor.Length; k++)
                    rest[i + k] ^= divisor[k];
            }

            return rest.Skip(rest.Length - 16).Aggregate(0, (sum, bit) => 2 * sum + (bit ? 1 : 0));
        }
    }
}

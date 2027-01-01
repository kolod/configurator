using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Configurator.Core.Bridging
{
    /// <summary>
    /// One message between the MCP server and the bridge. The only class that knows the bytes; they are described in
    /// specs/007-mcp-bridge/contracts/bridge-exchange.md. Every method that reads throws a <see cref="FormatException"/> for wrong data.
    /// </summary>
    internal sealed class BridgeMessage
    {
        /// <summary>The name in the proof, and the first bytes that a caller sends.</summary>
        public const string User = "configurator-mcp";

        /// <summary>The version of the exchange.</summary>
        public const byte Version = 1;

        public const int MaxData = 16384;

        // The greatest number of bytes after the length.
        public const int MaxLength = HeaderLength + MaxData;
        public const int MaxLengthBeforeProof = 2048;

        public const byte Hello = 0x01;
        public const byte Welcome = 0x02;
        public const byte Proof = 0x03;
        public const byte Identity = 0x04;
        public const byte Accepted = 0x05;
        public const byte Refused = 0x06;
        public const byte Call = 0x10;
        public const byte Body = 0x11;
        public const byte End = 0x12;
        public const byte Answer = 0x13;
        public const byte Cancel = 0x14;
        public const byte Alive = 0x20;
        public const byte AliveToo = 0x21;
        public const byte Farewell = 0x22;

        /// <summary>Unknown kinds from here on are ignored, so that later versions can add some.</summary>
        public const byte FirstOptional = 0x80;

        // Reasons of a farewell.
        public const byte Stopped = 1;
        public const byte KeyReplaced = 2;

        /// <summary>Kind and number of the call.</summary>
        private const int HeaderLength = 5;

        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        public BridgeMessage(byte kind, uint number, byte[] data)
        {
            if (data.Length > MaxData)
                throw new ArgumentException("The message is too long.", nameof(data));
            (Kind, Number, Data) = (kind, number, data);
        }

        public byte Kind { get; }

        /// <summary>Of the call, or 0.</summary>
        public uint Number { get; }

        public byte[] Data { get; }

        public byte[] ToBytes()
        {
            var bytes = new byte[4 + HeaderLength + Data.Length];
            WriteNumber(bytes, 0, (uint)(HeaderLength + Data.Length));
            bytes[4] = Kind;
            WriteNumber(bytes, 5, Number);
            Data.CopyTo(bytes, 4 + HeaderLength);
            return bytes;
        }

        /// <summary>The next message, or null if the other side has ended the connection after the last one.</summary>
        /// <param name="maxLength"><see cref="MaxLength"/> or <see cref="MaxLengthBeforeProof"/>.</param>
        /// <exception cref="FormatException">Something else than a message.</exception>
        /// <exception cref="IOException">The connection has ended.</exception>
        public static BridgeMessage Read(Stream stream, int maxLength)
        {
            var header = new byte[4 + HeaderLength];
            // The length alone first: nothing is waited for that cannot come.
            if (!Fill(stream, header, 0, 4, true))
                return null;
            var length = ReadNumber(header, 0);
            if (length < HeaderLength || length > maxLength)
                throw new FormatException("Not a message.");
            Fill(stream, header, 4, HeaderLength, false);
            var data = new byte[length - HeaderLength];
            Fill(stream, data, 0, data.Length, false);
            return new BridgeMessage(header[4], ReadNumber(header, 5), data);
        }

        private static bool Fill(Stream stream, byte[] buffer, int start, int count, bool canEnd)
        {
            for (var done = 0; done < count;)
            {
                var added = stream.Read(buffer, start + done, count - done);
                if (added == 0)
                    return canEnd && done == 0 ? false : throw new EndOfStreamException();
                done += added;
            }

            return true;
        }

        private static void WriteNumber(byte[] bytes, int start, uint value)
        {
            for (var i = 0; i < 4; i++)
                bytes[start + i] = (byte)(value >> 24 - 8 * i);
        }

        private static uint ReadNumber(byte[] bytes, int start) => (uint)(bytes[start] << 24 | bytes[start + 1] << 16 | bytes[start + 2] << 8 | bytes[start + 3]);

        // Before the proof.

        /// <summary>The version that the caller wants to speak.</summary>
        public byte ReadHello()
        {
            var name = Encoding.ASCII.GetBytes(User);
            if (Kind != Hello || Data.Length != name.Length + 1 || !Data.Take(name.Length).SequenceEqual(name))
                throw new FormatException("Not an MCP server.");
            return Data[name.Length];
        }

        public static BridgeMessage AnswerHello(bool isSupported) => new BridgeMessage(Welcome, 0, isSupported ? new byte[] { 0 } : new byte[] { 1, Version });

        public string ReadProof()
        {
            Expect(Proof);
            var reader = new Reader(Data);
            var text = reader.Text();
            reader.End();
            return text;
        }

        public static BridgeMessage AnswerProof(string text) => new BridgeMessage(Proof, 0, new Writer().Text(text).ToArray());

        /// <param name="text">Null if the key is wrong.</param>
        public static BridgeMessage AnswerLastProof(string text) =>
            new BridgeMessage(Proof, 0, text == null ? new byte[] { 1 } : new Writer().Byte(0).Text(text).ToArray());

        /// <summary>Name and version of the program; both as the other side wants.</summary>
        public (string Name, string Version) ReadIdentity()
        {
            Expect(Identity);
            var reader = new Reader(Data);
            var result = (reader.Text(), reader.Text());
            reader.End();
            return result;
        }

        public static BridgeMessage Accept(string name, string version) => new BridgeMessage(Accepted, 0, new Writer().Text(name ?? "").Text(version ?? "").ToArray());

        // The same from the side of the MCP server.

        public static BridgeMessage SayHello(byte version = Version) => new BridgeMessage(Hello, 0, Encoding.ASCII.GetBytes(User).Concat(new[] { version }).ToArray());

        /// <summary>Whether the bridge speaks the version of the hello.</summary>
        public bool ReadWelcome()
        {
            Expect(Welcome);
            if (Data.Length == 1 && Data[0] == 0)
                return true;
            // Behind it is the highest version that the bridge knows.
            return Data.Length == 2 && Data[0] == 1 ? false : throw new FormatException("Not a welcome.");
        }

        /// <summary>The last text of the bridge; null if the key is wrong.</summary>
        public string ReadLastProof()
        {
            Expect(Proof);
            if (Data.Length == 1 && Data[0] == 1)
                return null;
            var reader = new Reader(Data);
            if (reader.Byte() != 0)
                throw new FormatException("Not a proof.");
            var text = reader.Text();
            reader.End();
            return text;
        }

        public static BridgeMessage SayIdentity(string name, string version) => new BridgeMessage(Identity, 0, new Writer().Text(name ?? "").Text(version ?? "").ToArray());

        /// <summary>Name and version of the bridge; both null if it has another MCP server.</summary>
        public (string Name, string Version) ReadAcceptance()
        {
            if (Kind == Refused && Data.Length == 1 && Data[0] == 1)
                return (null, null);
            Expect(Accepted);
            var reader = new Reader(Data);
            var result = (reader.Text(), reader.Text());
            reader.End();
            return result;
        }

        public static BridgeMessage RefuseSecond() => new BridgeMessage(Refused, 0, new byte[] { 1 });

        // Afterwards.

        /// <summary>Null if it does not fit into one message.</summary>
        public static BridgeMessage Begin(uint number, string method, IReadOnlyList<KeyValuePair<string, string>> fields)
        {
            if (fields.Count > byte.MaxValue)
                return null;
            var writer = new Writer().Text(method).Byte((byte)fields.Count);
            foreach (var field in fields)
                writer.Text(field.Key).Text(field.Value);
            return writer.Length > MaxData ? null : new BridgeMessage(Call, number, writer.ToArray());
        }

        /// <summary>The messages for a whole body, and the end behind it.</summary>
        public static IEnumerable<BridgeMessage> Send(uint number, byte[] body)
        {
            for (var start = 0; start < body.Length; start += MaxData)
            {
                var part = new byte[Math.Min(MaxData, body.Length - start)];
                Buffer.BlockCopy(body, start, part, 0, part.Length);
                yield return new BridgeMessage(Body, number, part);
            }

            yield return new BridgeMessage(End, number, new byte[0]);
        }

        /// <summary>The status and the fields as the MCP server wants them; whether they are possible is not checked.</summary>
        public (int Status, IReadOnlyList<KeyValuePair<string, string>> Fields) ReadAnswer()
        {
            Expect(Answer);
            var reader = new Reader(Data);
            var status = reader.Byte() << 8 | reader.Byte();
            return (status, reader.Fields());
        }

        /// <summary>A call from the bridge.</summary>
        public (string Method, IReadOnlyList<KeyValuePair<string, string>> Fields) ReadCall()
        {
            Expect(Call);
            var reader = new Reader(Data);
            return (reader.Text(), reader.Fields());
        }

        /// <summary>The beginning of the answer to a call.</summary>
        public static BridgeMessage BeginAnswer(uint number, int status, IReadOnlyList<KeyValuePair<string, string>> fields)
        {
            var writer = new Writer().Byte((byte)(status >> 8)).Byte((byte)status).Byte(checked((byte)fields.Count));
            foreach (var field in fields)
                writer.Text(field.Key).Text(field.Value);
            return writer.Length > MaxData ? throw new ArgumentException("The fields are too long.", nameof(fields)) : new BridgeMessage(Answer, number, writer.ToArray());
        }

        /// <summary>The reason, which can also be one that is not known here.</summary>
        public byte ReadFarewell()
        {
            Expect(Farewell);
            return Data.Length == 1 ? Data[0] : throw new FormatException("Not a farewell.");
        }

        public static BridgeMessage Simple(byte kind, uint number = 0) => new BridgeMessage(kind, number, new byte[0]);

        public static BridgeMessage SayFarewell(byte reason) => new BridgeMessage(Farewell, 0, new[] { reason });

        private void Expect(byte kind)
        {
            if (Kind != kind)
                throw new FormatException("Not the expected message.");
        }

        private sealed class Writer
        {
            private readonly MemoryStream _bytes = new MemoryStream();

            public long Length => _bytes.Length;
            public byte[] ToArray() => _bytes.ToArray();

            public Writer Byte(byte value)
            {
                _bytes.WriteByte(value);
                return this;
            }

            public Writer Text(string text)
            {
                // Half of a surrogate pair is no character; it is replaced instead of ending the program.
                var bytes = Encoding.UTF8.GetBytes(text);
                if (bytes.Length > ushort.MaxValue)
                    throw new ArgumentException("The text is too long.", nameof(text));
                Byte((byte)(bytes.Length >> 8)).Byte((byte)bytes.Length);
                _bytes.Write(bytes, 0, bytes.Length);
                return this;
            }
        }

        private sealed class Reader
        {
            private readonly byte[] _data;
            private int _position;

            public Reader(byte[] data) => _data = data;

            public byte Byte() => _position < _data.Length ? _data[_position++] : throw new FormatException("The message is too short.");

            public string Text()
            {
                var length = Byte() << 8 | Byte();
                if (_position + length > _data.Length)
                    throw new FormatException("The message is too short.");
                _position += length;
                try
                {
                    return Utf8.GetString(_data, _position - length, length);
                }
                catch (DecoderFallbackException e)
                {
                    throw new FormatException("Not a text.", e);
                }
            }

            /// <summary>Their number and they themselves, with which the message ends.</summary>
            public IReadOnlyList<KeyValuePair<string, string>> Fields()
            {
                var fields = new List<KeyValuePair<string, string>>();
                for (var count = Byte(); count > 0; count--)
                    fields.Add(new KeyValuePair<string, string>(Text(), Text()));
                End();
                return fields;
            }

            public void End()
            {
                if (_position != _data.Length)
                    throw new FormatException("The message is too long.");
            }
        }
    }
}

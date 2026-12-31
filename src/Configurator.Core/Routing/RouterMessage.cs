using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Modbus;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Routing
{
    /// <summary>
    /// One message between the main program and the router. The only class that knows the bytes; they are described in
    /// specs/004-modbus-router/contracts/router-exchange.md. Every method that reads throws a <see cref="FormatException"/> for wrong data.
    /// </summary>
    internal sealed class RouterMessage
    {
        // What a router tells as its identity.
        public const string Maker = Scram.User;
        public const string Product = "router";

        /// <summary>The version of the exchange.</summary>
        public const int Version = 1;

        // The greatest number of bytes after the length.
        public const int MaxPlain = 254;
        public const int MaxProtected = 1200;

        public const byte Identification = 43;
        public const byte Beginning = 100;
        public const byte Proof = 101;
        public const byte Information = 102;
        public const byte Opening = 103;
        public const byte Passing = 104;
        public const byte Releasing = 105;
        public const byte Living = 106;
        public const byte Withdrawing = 107;
        public const byte Notice = 108;

        /// <summary>As <see cref="Passing"/>, but with a frame of the OVEN protocol.</summary>
        public const byte PassingOven = 109;

        // Codes of a refusal.
        public const byte UnknownFunction = 1;
        public const byte InUse = 2;
        public const byte WrongData = 3;

        private const byte Unit = 0xFF;
        private const byte RefusalBit = 0x80;
        private const int HeaderLength = 6;
        private const ushort RecognitionTransaction = 0xFE01;
        private const int MaxLate = 160;
        private const int MaxText = 100;
        private static readonly byte[] RecognitionData = { 0x0E, 1, 0 };

        private static readonly PortFailureKind[] PortFailures =
            { PortFailureKind.NotFound, PortFailureKind.InUse, PortFailureKind.AccessDenied, PortFailureKind.Removed, PortFailureKind.Other };

        public RouterMessage(int transaction, byte function, byte[] data)
        {
            if (data.Length + 2 > MaxProtected)
                throw new ArgumentException("The message is too long.", nameof(data));
            Transaction = (ushort)transaction;
            Function = function;
            Data = data;
        }

        public ushort Transaction { get; }
        public byte Function { get; }
        public byte[] Data { get; }
        public bool IsRefusal => (Function & RefusalBit) != 0;

        /// <summary>The question who is there, which is harmless for every device (research R-8).</summary>
        public bool IsRecognition => Function == Identification && Data.SequenceEqual(RecognitionData);

        public bool IsStopping => Function == Notice && Transaction == 0;

        public byte[] ToBytes() => new Writer().Word(Transaction).Word(0).Word(Data.Length + 2).Byte(Unit).Byte(Function).Bytes(Data).ToArray();

        /// <summary>The next message, or null if the other side has ended the connection after the last one.</summary>
        /// <param name="maxLength"><see cref="MaxPlain"/> or <see cref="MaxProtected"/>.</param>
        /// <exception cref="FormatException">Something else than a message.</exception>
        /// <exception cref="IOException">The connection has ended.</exception>
        public static RouterMessage Read(Stream stream, int maxLength)
        {
            var header = new byte[HeaderLength];
            if (!Fill(stream, header, true))
                return null;
            var length = header[4] << 8 | header[5];
            if (header[2] != 0 || header[3] != 0 || length < 2 || length > maxLength)
                throw new FormatException("Not a message.");
            var content = new byte[length];
            Fill(stream, content, false);
            if (content[0] != Unit)
                throw new FormatException("Not a message of this exchange.");
            return new RouterMessage(header[0] << 8 | header[1], content[1], content.Skip(2).ToArray());
        }

        private static bool Fill(Stream stream, byte[] buffer, bool canEnd)
        {
            for (var count = 0; count < buffer.Length;)
            {
                var added = stream.Read(buffer, count, buffer.Length - count);
                if (added == 0)
                    return canEnd && count == 0 ? false : throw new EndOfStreamException();
                count += added;
            }

            return true;
        }

        // Before the protection.

        public static RouterMessage Identify() => new RouterMessage(RecognitionTransaction, Identification, RecognitionData);

        public RouterMessage AnswerIdentity() => Answer(new Writer().Byte(0x0E).Byte(1).Byte(1).Byte(0).Byte(0).Byte(3)
            .Byte(0).Text(Maker).Byte(1).Text(Product).Byte(2).Text(Version.ToString(System.Globalization.CultureInfo.InvariantCulture)));

        /// <summary>The objects of an answer to "Read Device Identification" by their numbers.</summary>
        public IReadOnlyDictionary<int, string> ReadIdentity()
        {
            var reader = new Reader(Data);
            if (reader.Byte() != 0x0E || reader.Byte() != 1)
                throw new FormatException("Not an identification.");
            reader.Bytes(3); // conformity, more follows, next object
            var objects = new Dictionary<int, string>();
            for (var count = reader.Byte(); count > 0; count--)
                objects[reader.Byte()] = reader.Text();
            return objects;
        }

        public static RouterMessage Begin(int transaction, int version) => new RouterMessage(transaction, Beginning, new[] { (byte)version });

        public int ReadVersion() => new Reader(Data).Byte();

        public RouterMessage AnswerBegin(bool isSupported) => Answer(isSupported ? new Writer().Byte(0) : new Writer().Byte(1).Byte(Version));

        /// <summary>Null if the wanted version is spoken, otherwise the highest that is.</summary>
        public int? ReadSupportedVersion()
        {
            var reader = new Reader(Data);
            return reader.Flag() ? reader.Byte() : (int?)null;
        }

        /// <summary>A refusal before the protection.</summary>
        public RouterMessage Refuse(byte code) => new RouterMessage(Transaction, (byte)(Function | RefusalBit), new[] { code });

        // The proof of the key.

        public static RouterMessage Prove(int transaction, string text) => new RouterMessage(transaction, Proof, new Writer().LongText(text).ToArray());

        public RouterMessage AnswerProof(string text) => Answer(new Writer().LongText(text));

        public string ReadProof() => new Reader(Data).LongText();

        /// <param name="text">Null if the key is wrong.</param>
        public RouterMessage AnswerLastProof(string text) => Answer(text == null ? new Writer().Byte(1) : new Writer().Byte(0).LongText(text));

        /// <summary>Null if the key is wrong.</summary>
        public string ReadLastProof()
        {
            var reader = new Reader(Data);
            return reader.Flag() ? null : reader.LongText();
        }

        // After the proof; every answer begins with the clock of the router.

        public uint ReadClock() => new Reader(Data).Number();

        public RouterMessage Refuse(byte code, uint clock) =>
            new RouterMessage(Transaction, (byte)(Function | RefusalBit), new Writer().Number(clock).Byte(code).ToArray());

        public int ReadRefusal(bool isProtected) => isProtected ? ReadAnswer().Byte() : new Reader(Data).Byte();

        public static RouterMessage AskInformation(int transaction) => new RouterMessage(transaction, Information, new byte[0]);

        /// <summary>Long texts are cut, and lines that find no place are left out.</summary>
        public RouterMessage AnswerInformation(uint clock, string name, string version, IReadOnlyList<RemoteLine> lines)
        {
            var writer = new Writer();
            var count = 0;
            var start = new Writer().Number(clock).Text(name).Text(version).ToArray();
            foreach (var line in lines)
            {
                var content = new Writer().Byte(line.Number).Text(line.Port).Text(line.Name).Text(line.Serial).Text(line.Vid).Text(line.Pid).ToArray();
                if (start.Length + 1 + writer.Length + content.Length + 2 > MaxProtected)
                    break;
                writer.Bytes(content);
                count++;
            }

            return Answer(new Writer().Bytes(start).Byte(count).Bytes(writer.ToArray()));
        }

        public (string Name, string Version, IReadOnlyList<RemoteLine> Lines) ReadInformation()
        {
            var reader = ReadAnswer();
            var (name, version) = (reader.Text(), reader.Text());
            var lines = new List<RemoteLine>();
            for (var count = reader.Byte(); count > 0; count--)
                lines.Add(new RemoteLine(reader.Byte(), reader.Text(), reader.OptionalText(), reader.OptionalText(), reader.OptionalText(), reader.OptionalText()));
            return (name, version, lines);
        }

        public static RouterMessage OpenLine(int transaction, int line, SerialConnection settings) => new RouterMessage(transaction, Opening,
            new Writer().Byte(line).Number((uint)settings.BaudRate).Byte(settings.Frame.Parity).Byte(settings.Frame.StopBits).ToArray());

        /// <summary>The settings have the address 1, which means nothing.</summary>
        public (int Line, SerialConnection Settings) ReadOpenLine()
        {
            var reader = new Reader(Data);
            var line = reader.Byte();
            var baudRate = reader.Number();
            var parity = (char)reader.Byte();
            var stopBits = reader.Byte();
            if (baudRate < 1 || baudRate > 100000000 || "NEO".IndexOf(parity) < 0 || stopBits < 1 || stopBits > 2)
                throw new FormatException("Not possible settings of a line.");
            return (line, new ModbusRtuConnection((int)baudRate, new SerialFrame(parity, stopBits), 1));
        }

        public RouterMessage AnswerOpenLine(uint clock, PortFailure failure) =>
            Answer(WriteStatus(clock, failure == null ? LineStatus.Done : LineStatus.PortFailed, failure));

        /// <summary>Null if the line is open.</summary>
        public PortFailure ReadOpened() => ReadStatus(ReadAnswer()).Failure;

        /// <param name="validUntil">By the clock of the router.</param>
        public static RouterMessage PassOn(int transaction, int line, LineRequest request, uint validUntil) => new RouterMessage(transaction,
            request.Protocol == LineProtocol.Oven ? PassingOven : Passing,
            new Writer().Byte(line).Byte((byte)request.Echo).Word(ToWord(request.Timeout)).Word(ToWord(request.Pause)).Word(request.AnswerLength).Number(validUntil)
                .Bytes(request.Frame).ToArray());

        /// <summary>The function tells the protocol. The request has no time of its own; the router has to add it.</summary>
        public (int Line, LineRequest Request, uint ValidUntil) ReadPassOn()
        {
            var reader = new Reader(Data);
            var line = reader.Byte();
            var echo = reader.Byte();
            var (timeout, pause, answerLength, validUntil) = (reader.Word(), reader.Word(), reader.Word(), reader.Number());
            if (echo > (int)EchoMode.Echo)
                throw new FormatException("Not a mode of echo.");
            try
            {
                return (line, new LineRequest(reader.Rest(), (EchoMode)echo, Milliseconds.ToTime(timeout), Milliseconds.ToTime(pause), answerLength,
                    protocol: Function == PassingOven ? LineProtocol.Oven : LineProtocol.Modbus), validUntil);
            }
            catch (ArgumentException e)
            {
                throw new FormatException(e.Message, e);
            }
        }

        public RouterMessage AnswerPassOn(uint clock, LineResult result)
        {
            var late = result.Late.Skip(Math.Max(0, result.Late.Length - MaxLate)).ToArray();
            return Answer(WriteStatus(clock, result.Status, result.Failure).Word(late.Length).Bytes(late).Bytes(result.Received));
        }

        /// <summary>Without times, which only the receiver knows by its own clock.</summary>
        public LineResult ReadPassed()
        {
            var reader = ReadAnswer();
            var (status, failure) = ReadStatus(reader);
            var late = reader.Bytes(reader.Word());
            return new LineResult(status, reader.Rest(), late: late, failure: failure);
        }

        public static RouterMessage Release(int transaction) => new RouterMessage(transaction, Releasing, new byte[0]);

        public static RouterMessage Alive(int transaction) => new RouterMessage(transaction, Living, new byte[0]);

        public static RouterMessage Withdraw(int transaction, int withdrawn) => new RouterMessage(transaction, Withdrawing, new Writer().Word(withdrawn).ToArray());

        public int ReadWithdrawn() => new Reader(Data).Word();

        /// <summary>An answer without content.</summary>
        public RouterMessage AnswerDone(uint clock) => Answer(new Writer().Number(clock));

        /// <summary>The router is being stopped.</summary>
        public static RouterMessage Stopping() => new RouterMessage(0, Notice, new byte[] { 1 });

        private RouterMessage Answer(Writer writer) => new RouterMessage(Transaction, Function, writer.ToArray());

        /// <summary>Behind the clock.</summary>
        private Reader ReadAnswer()
        {
            var reader = new Reader(Data);
            reader.Number();
            return reader;
        }

        private static Writer WriteStatus(uint clock, LineStatus status, PortFailure failure)
        {
            var writer = new Writer().Number(clock).Byte((byte)status);
            if (status != LineStatus.PortFailed)
                return writer;
            var kind = Array.IndexOf(PortFailures, failure.Kind);
            return writer.Byte(1 + (kind < 0 ? Array.IndexOf(PortFailures, PortFailureKind.Other) : kind)).Number((uint)failure.SystemCode);
        }

        private static (LineStatus Status, PortFailure Failure) ReadStatus(Reader reader)
        {
            var status = reader.Byte();
            if (status > (int)LineStatus.PortFailed)
                throw new FormatException("Not a status.");
            if (status != (int)LineStatus.PortFailed)
                return ((LineStatus)status, null);
            var kind = reader.Byte();
            if (kind < 1 || kind > PortFailures.Length)
                throw new FormatException("Not a failure of a port.");
            return (LineStatus.PortFailed, new PortFailure(PortFailures[kind - 1], (int)reader.Number()));
        }

        /// <summary>Rounded up: a time may be longer than asked for, never shorter.</summary>
        private static int ToWord(TimeSpan time) => (int)Math.Min(Math.Ceiling(time.TotalMilliseconds), ushort.MaxValue);

        /// <summary>Numbers with the high byte first, texts in UTF-8 with their length in front.</summary>
        private sealed class Writer
        {
            private readonly List<byte> _bytes = new List<byte>();

            public int Length => _bytes.Count;
            public byte[] ToArray() => _bytes.ToArray();

            public Writer Byte(int value) => Bytes(new[] { (byte)value });
            public Writer Word(int value) => Byte(value >> 8).Byte(value);
            public Writer Number(uint value) => Word((int)(value >> 16)).Word((int)(value & 0xFFFF));

            public Writer Bytes(byte[] bytes)
            {
                _bytes.AddRange(bytes);
                return this;
            }

            /// <summary>Null is written as an empty text; a long one is cut between two characters.</summary>
            public Writer Text(string text)
            {
                text = text ?? "";
                while (Encoding.UTF8.GetByteCount(text) > MaxText)
                    text = text.Substring(0, text.Length - (char.IsLowSurrogate(text[text.Length - 1]) && text.Length > 1 ? 2 : 1));
                var bytes = Encoding.UTF8.GetBytes(text);
                return Byte(bytes.Length).Bytes(bytes);
            }

            public Writer LongText(string text)
            {
                var bytes = Encoding.UTF8.GetBytes(text);
                return Word(bytes.Length).Bytes(bytes);
            }
        }

        private sealed class Reader
        {
            private readonly byte[] _data;
            private int _position;

            public Reader(byte[] data) => _data = data;

            public byte Byte() => Bytes(1)[0];

            public int Word()
            {
                var bytes = Bytes(2);
                return bytes[0] << 8 | bytes[1];
            }

            public uint Number() => (uint)Word() << 16 | (uint)Word();

            /// <summary>0 or 1.</summary>
            public bool Flag()
            {
                var value = Byte();
                return value <= 1 ? value == 1 : throw new FormatException("Not a possible value.");
            }

            public byte[] Bytes(int count)
            {
                if (_position + count > _data.Length)
                    throw new FormatException("The message is too short.");
                _position += count;
                return _data.Skip(_position - count).Take(count).ToArray();
            }

            public byte[] Rest() => Bytes(_data.Length - _position);

            public string Text() => Encoding.UTF8.GetString(Bytes(Byte()));

            public string OptionalText()
            {
                var text = Text();
                return text.Length == 0 ? null : text;
            }

            public string LongText() => Encoding.UTF8.GetString(Bytes(Word()));
        }
    }
}

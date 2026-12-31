using System;
using System.IO;
using System.Linq;
using System.Text;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Modbus;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Communication;
using Xunit;
using LineRequest = Configurator.Core.Communication.LineRequest;

namespace Configurator.Core.Tests.Routing
{
    /// <summary>The bytes are written out here as in contracts/router-exchange.md, not made by the code under test.</summary>
    public class RouterMessageTests
    {
        private const uint Clock = 0x01020304;
        private static readonly byte[] Frame = SimulatedDevice.Seal(new byte[] { 1, 3, 0, 10, 0, 1 });

        private static string Hex(byte[] bytes) => BitConverter.ToString(bytes).Replace('-', ' ');
        private static string Hex(RouterMessage message) => Hex(message.ToBytes());
        private static byte[] Bytes(string text) => text.Split(' ').Select(b => Convert.ToByte(b, 16)).ToArray();

        /// <summary>As after the way through the network.</summary>
        private static RouterMessage Pass(RouterMessage message) => RouterMessage.Read(new MemoryStream(message.ToBytes()), RouterMessage.MaxProtected);

        [Fact]
        public void Recognition()
        {
            Assert.Equal("FE 01 00 00 00 05 FF 2B 0E 01 00", Hex(RouterMessage.Identify()));
            var answer = RouterMessage.Identify().AnswerIdentity();
            Assert.Equal("FE 01 00 00 00 21 FF 2B 0E 01 01 00 00 03 00 0C " + Hex(Encoding.ASCII.GetBytes("configurator")) + " 01 06 " +
                         Hex(Encoding.ASCII.GetBytes("router")) + " 02 01 31", Hex(answer));
            Assert.Equal(new[] { "configurator", "router", "1" }, Pass(answer).ReadIdentity().OrderBy(o => o.Key).Select(o => o.Value));
            Assert.True(Pass(RouterMessage.Identify()).IsRecognition);
            Assert.False(new RouterMessage(1, RouterMessage.Identification, new byte[] { 0x0E, 1, 1 }).IsRecognition);
        }

        /// <summary>A transparent converter puts the request on the line as it is (FR-020a).</summary>
        [Fact]
        public void TheRecognitionIsNoFrameOfALine()
        {
            var bytes = RouterMessage.Identify().ToBytes();
            Assert.True(bytes[0] > 247);
            for (var start = 0; start < bytes.Length; start++)
                for (var length = 4; start + length <= bytes.Length; length++)
                {
                    var content = bytes.Skip(start).Take(length).ToArray();
                    Assert.NotEqual(SimulatedDevice.Seal(content.Take(length - 2)), content);
                }
        }

        [Fact]
        public void BeginningOfTheProtection()
        {
            var begin = RouterMessage.Begin(2, 1);
            Assert.Equal("00 02 00 00 00 03 FF 64 01", Hex(begin));
            Assert.Equal(1, Pass(begin).ReadVersion());
            Assert.Equal("00 02 00 00 00 03 FF 64 00", Hex(begin.AnswerBegin(true)));
            Assert.Equal("00 02 00 00 00 04 FF 64 01 01", Hex(begin.AnswerBegin(false)));
            Assert.Null(Pass(begin.AnswerBegin(true)).ReadSupportedVersion());
            Assert.Equal(1, Pass(begin.AnswerBegin(false)).ReadSupportedVersion());
            Assert.Equal("00 02 00 00 00 03 FF E4 01", Hex(begin.Refuse(RouterMessage.UnknownFunction)));
        }

        [Fact]
        public void Proof()
        {
            var proof = RouterMessage.Prove(3, "n,,");
            Assert.Equal("00 03 00 00 00 07 FF 65 00 03 6E 2C 2C", Hex(proof));
            Assert.Equal("n,,", Pass(proof).ReadProof());
            Assert.Equal("00 03 00 00 00 08 FF 65 00 00 03 76 3D 41", Hex(proof.AnswerLastProof("v=A")));
            Assert.Equal("00 03 00 00 00 03 FF 65 01", Hex(proof.AnswerLastProof(null)));
            Assert.Equal("v=A", Pass(proof.AnswerLastProof("v=A")).ReadLastProof());
            Assert.Null(Pass(proof.AnswerLastProof(null)).ReadLastProof());
        }

        [Fact]
        public void Information()
        {
            var request = RouterMessage.AskInformation(4);
            Assert.Equal("00 04 00 00 00 02 FF 66", Hex(request));
            var answer = request.AnswerInformation(Clock, "Halle ä", "1.0", new[] { new RemoteLine(1, "COM5", "USB", "S1", "0403", "6001"), new RemoteLine(2, "COM7", null, null, null, null) });
            Assert.Equal("00 04 00 00 00 35 FF 66 01 02 03 04 08 48 61 6C 6C 65 20 C3 A4 03 31 2E 30 02 " +
                         "01 04 43 4F 4D 35 03 55 53 42 02 53 31 04 30 34 30 33 04 36 30 30 31 02 04 43 4F 4D 37 00 00 00 00", Hex(answer));
            var information = Pass(answer).ReadInformation();
            Assert.Equal((Clock, "Halle ä", "1.0"), (Pass(answer).ReadClock(), information.Name, information.Version));
            Assert.Equal(new[] { "1 COM5 USB S1 0403 6001", "2 COM7    " }, information.Lines.Select(l => $"{l.Number} {l.Port} {l.Name} {l.Serial} {l.Vid} {l.Pid}"));
        }

        [Fact]
        public void InformationAlwaysFitsIntoAMessage()
        {
            var name = string.Concat(Enumerable.Repeat("\U0001F600", 300));
            var answer = RouterMessage.AskInformation(1).AnswerInformation(0, name, name, Enumerable.Range(1, 50).Select(i => new RemoteLine(i, "COM" + i, name, name, "0403", "6001")).ToList());
            var information = Pass(answer).ReadInformation();
            Assert.InRange(information.Lines.Count, 3, 49);
            Assert.All(information.Lines, l => Assert.StartsWith(l.Name, name));
            Assert.DoesNotContain('\uFFFD', information.Name);
        }

        [Fact]
        public void OpeningALine()
        {
            var request = RouterMessage.OpenLine(5, 1, new ModbusRtuConnection(19200, new SerialFrame('E', 1), 1));
            Assert.Equal("00 05 00 00 00 09 FF 67 01 00 00 4B 00 45 01", Hex(request));
            var (line, settings) = Pass(request).ReadOpenLine();
            Assert.Equal((1, 19200, 'E', 1), (line, settings.BaudRate, settings.Frame.Parity, settings.Frame.StopBits));
            Assert.Equal("00 05 00 00 00 07 FF 67 01 02 03 04 00", Hex(request.AnswerOpenLine(Clock, null)));
            var failed = request.AnswerOpenLine(Clock, new PortFailure(PortFailureKind.InUse, 32));
            Assert.Equal("00 05 00 00 00 0C FF 67 01 02 03 04 03 02 00 00 00 20", Hex(failed));
            Assert.Null(Pass(request.AnswerOpenLine(Clock, null)).ReadOpened());
            Assert.Equal("InUse (32)", Pass(failed).ReadOpened().ToString());
        }

        [Fact]
        public void PassingOn()
        {
            var line = new LineRequest(Frame, EchoMode.Echo, TimeSpan.FromMilliseconds(500), TimeSpan.FromTicks(12000), 7);
            var request = RouterMessage.PassOn(6, 1, line, 0xFFFFFFFE);
            Assert.Equal("00 06 00 00 00 16 FF 68 01 02 01 F4 00 02 00 07 FF FF FF FE 01 03 00 0A 00 01 A4 08", Hex(request));
            var read = Pass(request).ReadPassOn();
            Assert.Equal((1, 0xFFFFFFFEu, EchoMode.Echo, 500.0, 2.0, 7),
                (read.Line, read.ValidUntil, read.Request.Echo, read.Request.Timeout.TotalMilliseconds, read.Request.Pause.TotalMilliseconds, read.Request.AnswerLength));
            Assert.Equal(Frame, read.Request.Frame);
        }

        /// <summary>The function tells the protocol; the fields are the same.</summary>
        [Fact]
        public void PassingOnOven()
        {
            var frame = Encoding.ASCII.GetBytes("#GGHGTMOHIHIM\r");
            var line = new LineRequest(frame, EchoMode.None, TimeSpan.FromMilliseconds(300), TimeSpan.Zero, 0, protocol: LineProtocol.Oven);
            var request = RouterMessage.PassOn(6, 1, line, 1);
            Assert.Equal("00 06 00 00 00 1C FF 6D 01 01 01 2C 00 00 00 00 00 00 00 01 23 47 47 48 47 54 4D 4F 48 49 48 49 4D 0D", Hex(request));
            var read = Pass(request).ReadPassOn();
            Assert.Equal((1, 1u, EchoMode.None, 300.0), (read.Line, read.ValidUntil, read.Request.Echo, read.Request.Timeout.TotalMilliseconds));
            Assert.Equal(frame, read.Request.Frame);
            Assert.Same(LineProtocol.Oven, read.Request.Protocol);
            Assert.Same(LineProtocol.Modbus, Pass(RouterMessage.PassOn(6, 1, TestRouter.Read(), 0)).ReadPassOn().Request.Protocol);
            Assert.StartsWith("00 06 00 00 00 09 FF 6D", Hex(request.AnswerPassOn(Clock, new LineResult(LineStatus.TooLate))));
            Assert.Equal("00 06 00 00 00 07 FF ED 01 02 03 04 01", Hex(request.Refuse(RouterMessage.UnknownFunction, Clock)));
        }

        [Fact]
        public void ResultsOfPassingOn()
        {
            var request = RouterMessage.PassOn(6, 1, new LineRequest(Frame, EchoMode.None, TimeSpan.Zero, TimeSpan.Zero, 0), 0);
            string Answer(LineResult result) => Hex(request.AnswerPassOn(Clock, result)).Substring("00 06 00 00 00 ".Length);
            Assert.Equal("0C FF 68 01 02 03 04 00 00 01 AA BB CC", Answer(new LineResult(LineStatus.Done, new byte[] { 0xBB, 0xCC }, late: new byte[] { 0xAA })));
            Assert.Equal("09 FF 68 01 02 03 04 01 00 00", Answer(new LineResult(LineStatus.TooLate)));
            Assert.Equal("09 FF 68 01 02 03 04 02 00 00", Answer(new LineResult(LineStatus.Withdrawn)));
            Assert.Equal("0E FF 68 01 02 03 04 03 04 00 00 00 16 00 00", Answer(new LineResult(LineStatus.PortFailed, failure: PortFailure.FromUse(22))));

            var late = Enumerable.Range(0, 1000).Select(i => (byte)i).ToArray();
            var read = Pass(request.AnswerPassOn(Clock, new LineResult(LineStatus.PortFailed, new byte[1024], late: late, failure: PortFailure.FromUse(22)))).ReadPassed();
            Assert.Equal((LineStatus.PortFailed, "Removed (22)", 1024), (read.Status, read.Failure.ToString(), read.Received.Length));
            Assert.Equal(late.Skip(840), read.Late);
        }

        [Theory]
        [InlineData(PortFailureKind.NotFound)]
        [InlineData(PortFailureKind.InUse)]
        [InlineData(PortFailureKind.AccessDenied)]
        [InlineData(PortFailureKind.Removed)]
        [InlineData(PortFailureKind.Other)]
        public void EveryFailureOfAPortIsTold(PortFailureKind kind)
        {
            var answer = RouterMessage.OpenLine(1, 1, DriveFixtures.Settings).AnswerOpenLine(0, new PortFailure(kind, -5));
            Assert.Equal((kind, -5), (Pass(answer).ReadOpened().Kind, Pass(answer).ReadOpened().SystemCode));
        }

        [Fact]
        public void ShortMessages()
        {
            Assert.Equal("00 07 00 00 00 02 FF 69", Hex(RouterMessage.Release(7)));
            Assert.Equal("00 07 00 00 00 06 FF 69 01 02 03 04", Hex(RouterMessage.Release(7).AnswerDone(Clock)));
            Assert.Equal("00 08 00 00 00 02 FF 6A", Hex(RouterMessage.Alive(8)));
            Assert.Equal("00 09 00 00 00 04 FF 6B 01 02", Hex(RouterMessage.Withdraw(9, 0x0102)));
            Assert.Equal(0x0102, Pass(RouterMessage.Withdraw(9, 0x0102)).ReadWithdrawn());
            Assert.Equal("00 09 00 00 00 07 FF EB 01 02 03 04 03", Hex(RouterMessage.Withdraw(9, 1).Refuse(RouterMessage.WrongData, Clock)));
            var refusal = Pass(RouterMessage.Alive(8).Refuse(RouterMessage.InUse, Clock));
            Assert.Equal((true, 2, Clock), (refusal.IsRefusal, refusal.ReadRefusal(true), refusal.ReadClock()));
            Assert.Equal("00 00 00 00 00 03 FF 6C 01", Hex(RouterMessage.Stopping()));
            Assert.True(Pass(RouterMessage.Stopping()).IsStopping);
        }

        [Fact]
        public void FurtherDataAtTheEndOfAnAnswerIsIgnored()
        {
            var answer = RouterMessage.OpenLine(5, 1, DriveFixtures.Settings).AnswerOpenLine(Clock, null);
            Assert.Null(new RouterMessage(answer.Transaction, answer.Function, answer.Data.Concat(new byte[] { 9, 9 }).ToArray()).ReadOpened());
        }

        [Theory]
        [InlineData("00 01 00 01 00 02 FF 6A")] // other protocol
        [InlineData("00 01 00 00 00 01 FF")] // too short
        [InlineData("00 01 00 00 00 00")]
        [InlineData("00 01 00 00 00 FF FF 6A")] // too long before the protection
        [InlineData("00 01 00 00 00 02 01 6A")] // other unit
        [InlineData("47 45 54 20 2F 20 48 54 54 50")] // GET / HTTP
        public void OtherMessagesAreRefused(string bytes) =>
            Assert.Throws<FormatException>(() => RouterMessage.Read(new MemoryStream(Bytes(bytes)), RouterMessage.MaxPlain));

        [Fact]
        public void TheLongestMessageIsRefusedOnlyBeforeTheProtection()
        {
            var message = new RouterMessage(1, 104, new byte[RouterMessage.MaxProtected - 2]);
            Assert.Equal(message.ToBytes(), Pass(message).ToBytes());
            Assert.Throws<FormatException>(() => RouterMessage.Read(new MemoryStream(message.ToBytes()), RouterMessage.MaxPlain));
            Assert.Throws<ArgumentException>(() => new RouterMessage(1, 104, new byte[RouterMessage.MaxProtected - 1]));
        }

        [Fact]
        public void TheEndOfTheConnection()
        {
            Assert.Null(RouterMessage.Read(new MemoryStream(), RouterMessage.MaxPlain));
            var bytes = RouterMessage.Begin(1, 1).ToBytes();
            for (var length = 1; length < bytes.Length; length++)
                Assert.Throws<EndOfStreamException>(() => RouterMessage.Read(new MemoryStream(bytes, 0, length), RouterMessage.MaxPlain));
        }

        /// <summary>Only the exceptions that end a connection may come, whatever is received.</summary>
        [Fact]
        public void RandomContentGivesNothingElseThanAnError()
        {
            var random = new Random(4);
            var readers = new Action<RouterMessage>[]
            {
                m => m.ReadIdentity(), m => m.ReadVersion(), m => m.ReadSupportedVersion(), m => m.ReadProof(), m => m.ReadLastProof(), m => m.ReadClock(),
                m => m.ReadInformation(), m => m.ReadOpenLine(), m => m.ReadOpened(), m => m.ReadPassOn(), m => m.ReadPassed(), m => m.ReadWithdrawn(), m => m.ReadRefusal(true), m => m.ReadRefusal(false)
            };
            for (var i = 0; i < 20000; i++)
            {
                var data = new byte[random.Next(40)];
                random.NextBytes(data);
                for (var j = 0; j < data.Length; j++)
                    if (random.Next(3) == 0)
                        data[j] = (byte)random.Next(5);
                try
                {
                    readers[i % readers.Length](new RouterMessage(1, 100, data));
                }
                catch (FormatException)
                {
                }
            }
        }
    }
}

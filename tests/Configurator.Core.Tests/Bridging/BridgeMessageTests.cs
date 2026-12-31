using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Configurator.Core.Bridging;
using Xunit;

namespace Configurator.Core.Tests.Bridging
{
    /// <summary>The bytes of contracts/bridge-exchange.md (FR-005).</summary>
    public class BridgeMessageTests
    {
        private const string User = "63 6F 6E 66 69 67 75 72 61 74 6F 72 2D 6D 63 70";

        private static byte[] Bytes(string hex) => hex.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(b => Convert.ToByte(b, 16)).ToArray();
        private static string Hex(BridgeMessage message) => BitConverter.ToString(message.ToBytes()).Replace('-', ' ');
        private static BridgeMessage Read(string hex, int limit = BridgeMessage.MaxLength) => Read(Bytes(hex), limit);
        private static BridgeMessage Read(byte[] bytes, int limit = BridgeMessage.MaxLength) => BridgeMessage.Read(new MemoryStream(bytes), limit);
        private static KeyValuePair<string, string> Field(string name, string value) => new KeyValuePair<string, string>(name, value);

        [Fact]
        public void WritesWhatTheContractSays()
        {
            Assert.Equal("00 00 00 06 02 00 00 00 00 00", Hex(BridgeMessage.AnswerHello(true)));
            Assert.Equal("00 00 00 07 02 00 00 00 00 01 01", Hex(BridgeMessage.AnswerHello(false)));
            Assert.Equal("00 00 00 09 03 00 00 00 00 00 02 72 3D", Hex(BridgeMessage.AnswerProof("r=")));
            Assert.Equal("00 00 00 0A 03 00 00 00 00 00 00 02 76 3D", Hex(BridgeMessage.AnswerLastProof("v=")));
            Assert.Equal("00 00 00 06 03 00 00 00 00 01", Hex(BridgeMessage.AnswerLastProof(null)));
            Assert.Equal("00 00 00 0D 05 00 00 00 00 00 03 C3 96 78 00 01 31", Hex(BridgeMessage.Accept("Öx", "1")));
            Assert.Equal("00 00 00 06 06 00 00 00 00 01", Hex(BridgeMessage.RefuseSecond()));
            Assert.Equal("00 00 00 11 10 01 02 03 04 00 03 47 45 54 01 00 01 41 00 01 62", Hex(BridgeMessage.Begin(0x01020304, "GET", new[] { Field("A", "b") })));
            Assert.Equal(new[] { "00 00 00 07 11 00 00 00 09 78 79", "00 00 00 05 12 00 00 00 09" }, BridgeMessage.Send(9, new byte[] { 0x78, 0x79 }).Select(Hex));
            Assert.Equal("00 00 00 05 14 00 00 00 09", Hex(BridgeMessage.Simple(BridgeMessage.Cancel, 9)));
            Assert.Equal("00 00 00 05 20 00 00 00 00", Hex(BridgeMessage.Simple(BridgeMessage.Alive)));
            Assert.Equal("00 00 00 05 21 00 00 00 00", Hex(BridgeMessage.Simple(BridgeMessage.AliveToo)));
            Assert.Equal("00 00 00 06 22 00 00 00 00 01", Hex(BridgeMessage.SayFarewell(BridgeMessage.Stopped)));
            Assert.Equal("00 00 00 06 22 00 00 00 00 02", Hex(BridgeMessage.SayFarewell(BridgeMessage.KeyReplaced)));
        }

        [Fact]
        public void ReadsWhatTheContractSays()
        {
            Assert.Equal(1, Read($"00 00 00 16 01 00 00 00 00 {User} 01").ReadHello());
            Assert.Equal(7, Read($"00 00 00 16 01 00 00 00 00 {User} 07").ReadHello());
            Assert.Equal("n=", Read("00 00 00 09 03 00 00 00 00 00 02 6E 3D").ReadProof());
            Assert.Equal(("Öx", ""), Read("00 00 00 0C 04 00 00 00 00 00 03 C3 96 78 00 00").ReadIdentity());
            var answer = Read("00 00 00 0E 13 00 00 01 00 01 94 01 00 01 41 00 01 62");
            Assert.Equal((BridgeMessage.Answer, 256u), (answer.Kind, answer.Number));
            Assert.Equal((404, "A", "b"), (answer.ReadAnswer().Status, answer.ReadAnswer().Fields.Single().Key, answer.ReadAnswer().Fields.Single().Value));
        }

        /// <summary>What the MCP server writes and reads; the same bytes from its side.</summary>
        [Fact]
        public void TheCallingSideSpeaksTheSame()
        {
            Assert.Equal($"00 00 00 16 01 00 00 00 00 {User} 01", Hex(BridgeMessage.SayHello()));
            Assert.Equal((true, false), (Read("00 00 00 06 02 00 00 00 00 00").ReadWelcome(), Read("00 00 00 07 02 00 00 00 00 01 01").ReadWelcome()));
            Assert.Equal("v=", Read("00 00 00 0A 03 00 00 00 00 00 00 02 76 3D").ReadLastProof());
            Assert.Null(Read("00 00 00 06 03 00 00 00 00 01").ReadLastProof());
            Assert.Equal("00 00 00 0D 04 00 00 00 00 00 03 C3 96 78 00 01 31", Hex(BridgeMessage.SayIdentity("Öx", "1")));
            Assert.Equal(("Öx", "1"), Read("00 00 00 0D 05 00 00 00 00 00 03 C3 96 78 00 01 31").ReadAcceptance());
            Assert.Equal((null, null), Read("00 00 00 06 06 00 00 00 00 01").ReadAcceptance());
            var (method, fields) = Read("00 00 00 11 10 01 02 03 04 00 03 47 45 54 01 00 01 41 00 01 62").ReadCall();
            Assert.Equal(("GET", "A", "b"), (method, fields.Single().Key, fields.Single().Value));
            Assert.Equal("00 00 00 0E 13 00 00 01 00 01 94 01 00 01 41 00 01 62", Hex(BridgeMessage.BeginAnswer(256, 404, new[] { Field("A", "b") })));
            Assert.Equal(BridgeMessage.KeyReplaced, Read("00 00 00 06 22 00 00 00 00 02").ReadFarewell());
            Assert.Throws<ArgumentException>(() => BridgeMessage.BeginAnswer(1, 200, new[] { Field("A", new string('x', 16384)) }));
        }

        [Fact]
        public void BodiesAreCutIntoMessages()
        {
            Assert.Equal(new[] { BridgeMessage.End }, BridgeMessage.Send(1, new byte[0]).Select(m => m.Kind));
            var body = Enumerable.Range(0, 40000).Select(i => (byte)i).ToArray();
            var parts = BridgeMessage.Send(1, body).ToList();
            Assert.Equal(new[] { 16384, 16384, 7232, 0 }, parts.Select(p => p.Data.Length));
            Assert.Equal(body, parts.SelectMany(p => p.Data));
            Assert.Equal(16384, Read(parts[0].ToBytes()).Data.Length);
        }

        [Theory]
        [InlineData("00 00 00 04 20 00 00 00")]
        [InlineData("00 00 40 06 20 00 00 00 00")]
        [InlineData("FF FF FF FF 20 00 00 00 00")]
        [InlineData("16 03 01 02 00 01 00 01 FC")] // TLS inside TLS
        [InlineData("47 45 54 20 2F 20 48 54 54 50")]
        public void WrongLengthsAreRefused(string bytes) => Assert.Throws<FormatException>(() => Read(bytes));

        [Fact]
        public void BeforeTheProofOnlyShortMessagesArePossible()
        {
            Assert.Equal(2043, Read(new BridgeMessage(3, 0, new byte[2043]).ToBytes(), BridgeMessage.MaxLengthBeforeProof).Data.Length);
            Assert.Throws<FormatException>(() => Read(new BridgeMessage(3, 0, new byte[2044]).ToBytes(), BridgeMessage.MaxLengthBeforeProof));
        }

        [Fact]
        public void AnEndIsOnlyPossibleBetweenMessages()
        {
            var bytes = Bytes("00 00 00 07 11 00 00 00 09 78 79");
            Assert.Null(Read(new byte[0]));
            for (var length = 1; length < bytes.Length; length++)
                Assert.Throws<EndOfStreamException>(() => Read(bytes.Take(length).ToArray()));
        }

        [Fact]
        public void ACallThatDoesNotFitIsNotMade()
        {
            Assert.Equal(16384, BridgeMessage.Begin(1, "GET", new[] { Field("A", new string('x', 16384 - 11)) }).Data.Length);
            Assert.Null(BridgeMessage.Begin(1, "GET", new[] { Field("A", new string('x', 16384 - 10)) }));
            Assert.NotNull(BridgeMessage.Begin(1, "GET", Enumerable.Repeat(Field("A", ""), 255).ToList()));
            Assert.Null(BridgeMessage.Begin(1, "GET", Enumerable.Repeat(Field("A", ""), 256).ToList()));
        }

        /// <summary>Wrong contents end as a mistake in the format and never as something else (FR-018).</summary>
        [Fact]
        public void AnythingElseIsAMistakeInTheFormat()
        {
            var random = new Random(7);
            var samples = new[]
            {
                Bytes(User + " 01"), Bytes("00 02 6E 3D"), Bytes("00 03 C3 96 78 00 00"), Bytes("01 94 01 00 01 41 00 01 62"), Encoding.ASCII.GetBytes("\0\x0A0123456789"), new byte[0]
            };
            for (var i = 0; i < 20000; i++)
            {
                var data = samples[i % samples.Length].ToArray();
                if (i % 3 == 0)
                    data = data.Take(random.Next(data.Length + 1)).ToArray();
                else if (i % 3 == 1)
                    random.NextBytes(data);
                else
                    data = data.Concat(new byte[] { 0 }).ToArray();
                foreach (var kind in new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x10, 0x13, 0x22, 0x55 })
                {
                    var message = new BridgeMessage(kind, 0, data);
                    foreach (var read in new Action[] { () => message.ReadHello(), () => message.ReadProof(), () => message.ReadIdentity(), () => message.ReadAnswer(),
                        () => message.ReadWelcome(), () => message.ReadLastProof(), () => message.ReadAcceptance(), () => message.ReadCall(), () => message.ReadFarewell() })
                    {
                        try
                        {
                            read();
                        }
                        catch (FormatException)
                        {
                        }
                    }
                }
            }

            // No replacement characters, and nothing behind the end.
            Assert.Throws<FormatException>(() => new BridgeMessage(3, 0, Bytes("00 01 FF")).ReadProof());
            Assert.Throws<FormatException>(() => new BridgeMessage(3, 0, Bytes("00 01 41 41")).ReadProof());
            Assert.Throws<FormatException>(() => new BridgeMessage(1, 0, Bytes(User)).ReadHello());
            Assert.Throws<FormatException>(() => new BridgeMessage(1, 0, Bytes(User + " 01 01")).ReadHello());
        }
    }
}

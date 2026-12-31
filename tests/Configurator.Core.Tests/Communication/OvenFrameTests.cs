using System;
using System.Linq;
using System.Text;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Oven;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    /// <summary>The frames of contracts/oven-exchange.md (feature 005), all taken from a capture.</summary>
    public class OvenFrameTests
    {
        private const string ReadName = "#GGHGTMOHIHIM";
        private const string Name = "#GGGOTMOHKTJOJJJHKTLILKIGOMHP";
        private const string Setpoint = "#GGGIIGIGHMGUQSTT";

        private static byte[] Bytes(string text) => Encoding.ASCII.GetBytes(text + "\r");

        [Theory]
        [InlineData(ReadName, "dev", true, "")]
        [InlineData(Name, "dev", false, "4D 38 33 31 4D 52 54 20")]
        [InlineData(Setpoint, "C.SP", false, "16 0E")]
        public void CapturedFramesAreReadAndBuilt(string text, string name, bool isRead, string data)
        {
            var frame = OvenFrame.TryRead(Bytes(text), 0, text.Length + 1);
            Assert.Equal((0, OvenFrame.GetCode(name), isRead, data), (frame.Address, frame.Code, frame.IsRead, BitConverter.ToString(frame.Data).Replace('-', ' ')));
            Assert.Equal(Bytes(text), new OvenFrame(0, OvenFrame.GetCode(name).Value, isRead, frame.Data).ToBytes());
        }

        /// <summary>Seen when a TPM138 was asked for rEAd: the code of the refusal, then the name that was refused.</summary>
        [Fact]
        public void ARefusalOfARealDeviceIsTheAnswer()
        {
            var (request, answer) = (Bytes("#GOHGONOKHTVU"), Bytes("#GOGJGIJJGRONOKMIOL"));
            Assert.True(LineProtocol.Oven.IsAnswer(request, answer, 0, answer.Length, 0));
            var frame = OvenFrame.TryRead(answer, 0, answer.Length);
            Assert.Equal((8, OvenFrame.ErrorCode, "0B-87-84"), (frame.Address, frame.Code, BitConverter.ToString(frame.Data)));
            Assert.Equal(0x8784, (int)OvenFrame.GetCode("rEAd"));
        }

        /// <summary>Codes of table B.1 of the manual.</summary>
        [Theory]
        [InlineData("dev", 0xD681)]
        [InlineData("n.Err", 0x0233)]
        [InlineData("Sbit", 0xB72E)]
        public void CodesOfNamesAreKnown(string name, int code) => Assert.Equal(code, (int)OvenFrame.GetCode(name));

        [Fact]
        public void EveryNameHasTheCodeOfTheIndependentCalculation()
        {
            var names = OvenFixtures.Controller.Items.Select(i => OvenFixtures.Address(i).Name).Distinct().ToList();
            Assert.True(names.Count > 50);
            foreach (var name in names.Concat(new[] { "A", "9.", "-_/ ", "Z.Z.Z.Z." }))
            {
                Assert.Equal(SimulatedOvenDevice.GetCode(name), (int)OvenFrame.GetCode(name));
                Assert.Equal(OvenFrame.GetCode(name), OvenFrame.GetCode(name.ToLowerInvariant()));
            }

            Assert.Equal(names.Count, names.Select(n => OvenFrame.GetCode(n)).Distinct().Count());
        }

        [Theory]
        [InlineData("")]
        [InlineData(".A")]
        [InlineData("A..B")]
        [InlineData("ABCDE")]
        [InlineData("A+B")]
        [InlineData("Ї")]
        public void OtherNamesHaveNoCode(string name) => Assert.Null(OvenFrame.GetCode(name));

        [Fact]
        public void EveryLengthReturns()
        {
            for (var length = 0; length <= OvenFrame.MaxData; length++)
            {
                var data = Enumerable.Range(0, length).Select(i => (byte)(i * 53 + 200)).ToArray();
                var bytes = SimulatedOvenDevice.Frame(200 + length, 0xF00D, data);
                Assert.Equal(OvenFrame.GetLength(length), bytes.Length);
                var frame = OvenFrame.TryRead(bytes, 0, bytes.Length);
                Assert.Equal((200 + length, 0xF00D, false), (frame.Address, frame.Code, frame.IsRead));
                Assert.Equal(data, frame.Data);
                Assert.Equal(bytes, frame.ToBytes());
            }

            Assert.Throws<ArgumentException>(() => new OvenFrame(0, 0, false, new byte[16]));
        }

        [Fact]
        public void EveryDamageIsNoticed()
        {
            var bytes = Bytes(Setpoint);
            for (var i = 0; i < bytes.Length; i++)
            {
                Assert.Null(OvenFrame.TryRead(bytes, 0, i));
                for (var value = 0; value < 256; value++)
                {
                    var damaged = bytes.ToArray();
                    damaged[i] = (byte)value;
                    Assert.Equal(value == bytes[i], OvenFrame.TryRead(damaged, 0, damaged.Length) != null);
                }
            }
        }

        [Fact]
        public void FramesWithAnotherLengthOrLongAddressAreRefused()
        {
            foreach (var content in new[] { new byte[] { 0, 3, 1, 2, 5 }, new byte[] { 0, 0x21, 1, 2, 5 }, new byte[] { 0, 0, 1 } })
            {
                var bytes = SimulatedOvenDevice.Encode(content);
                Assert.Null(OvenFrame.TryRead(bytes, 0, bytes.Length));
            }
        }

        [Fact]
        public void TheProtocolTellsRequestsApart()
        {
            var protocol = LineProtocol.Oven;
            Assert.True(protocol.IsRequest(Bytes(ReadName)) && protocol.IsRead(Bytes(ReadName)));
            Assert.True(protocol.IsRequest(Bytes(Setpoint)) && !protocol.IsRead(Bytes(Setpoint)));
            Assert.False(protocol.IsRequest(Bytes(Setpoint + "\r")) || protocol.IsRequest(new byte[] { 1, 3, 0, 0, 0, 1, 0x84, 0x0A }));
            var name = Bytes(Name);
            Assert.True(protocol.IsAnswer(Bytes(ReadName), name, 0, name.Length, 0));
            Assert.False(protocol.IsAnswer(Bytes(ReadName), Bytes(ReadName), 0, ReadName.Length + 1, 0));
            Assert.False(protocol.IsAnswer(Bytes(ReadName), Bytes(Setpoint), 0, Setpoint.Length + 1, 0));
        }
    }
}

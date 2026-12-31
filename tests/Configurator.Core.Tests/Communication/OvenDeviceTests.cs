using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    /// <summary>Reading over the OVEN protocol (story 1 of feature 005).</summary>
    public class OvenDeviceTests
    {
        private const string Capture = "aqutek-tpm138-read-all.pcapng";

        [Theory]
        [InlineData(0, false)]
        [InlineData(16, true)]
        [InlineData(248, false)]
        public void EveryValueIsReadFromItsChannel(int address, bool hasEcho)
        {
            var device = OvenFixtures.Create(out var values, OvenFixtures.Connection(address));
            device.HasEcho = hasEcho;
            using (var session = OvenFixtures.Open(device))
            {
                var outcome = OvenFixtures.ReadAll(session);
                Assert.Equal((ReadEnd.Finished, 0), (outcome.End, outcome.Version.Unread.Count));
                Assert.Equal(values.OrderBy(v => v.Key.ToString()), outcome.Version.Values.OrderBy(v => v.Key.ToString()));
                Assert.Equal(("TRM138M", "V0.05"), (outcome.Version.Device.Model, outcome.Version.Device.Firmware));
            }

            Assert.Empty(device.Writes);
            Assert.All(device.Requests, r => Assert.InRange(((OvenRequest)r).Address, address, address + 7));
        }

        [Theory]
        [InlineData("silent", UnreadReason.Timeout)]
        [InlineData("cut", UnreadReason.InvalidResponse)]
        [InlineData("changed", UnreadReason.InvalidResponse)]
        [InlineData("other device", UnreadReason.InvalidResponse)]
        [InlineData("other name", UnreadReason.InvalidResponse)]
        [InlineData("request", UnreadReason.InvalidResponse)]
        [InlineData("empty", UnreadReason.InvalidResponse)]
        [InlineData("too long", UnreadReason.InvalidResponse)]
        [InlineData("refused", UnreadReason.Rejected)]
        public void NoWrongValueIsReported(string fault, UnreadReason expected)
        {
            var key = ArchiveFixtures.Key("C.SP[3]");
            var code = SimulatedOvenDevice.GetCode("C.SP");
            foreach (var isLasting in new[] { true, false })
            {
                var device = OvenFixtures.Create(out var values);
                var count = 0;
                device.GetFault = (n, r) =>
                {
                    var request = (OvenRequest)r;
                    if (request.Code != code || request.Address != 2 || ++count > 1 && !isLasting)
                        return null;
                    switch (fault)
                    {
                        case "silent":
                            return Fault.Silent;
                        case "cut":
                            return new Fault { Change = a => a.Take(a.Length - 3).ToArray() };
                        case "changed":
                            return new Fault { Change = a => a.Select((b, i) => i == 9 ? (byte)(b == 'H' ? 'I' : 'H') : b).ToArray() };
                        case "other device":
                            return new Fault { Change = a => SimulatedOvenDevice.Frame(3, code, 0x12) };
                        case "other name":
                            return new Fault { Change = a => SimulatedOvenDevice.Frame(2, code + 1, 0x12) };
                        case "request":
                            return new Fault { Change = a => SimulatedOvenDevice.Encode(new byte[] { 2, 0x11, (byte)(code / 256), (byte)code, 0x12 }) };
                        case "empty":
                            return new Fault { Change = a => SimulatedOvenDevice.Frame(2, code) };
                        case "too long":
                            return new Fault { Change = a => SimulatedOvenDevice.Frame(2, code, 0x10, 0, 0, 1) };
                        default:
                            return new Fault { Change = a => SimulatedOvenDevice.Frame(2, 0x0233, 0x26) };
                    }
                };
                using (var session = OvenFixtures.Open(device))
                {
                    var version = OvenFixtures.ReadAll(session).Version;
                    // An intact answer is not asked for again, whatever is in it.
                    var isMissing = isLasting || fault == "refused" || fault == "empty" || fault == "too long";
                    Assert.Equal(isMissing ? expected : (UnreadReason?)null, version.Unread.TryGetValue(key, out var reason) ? reason : (UnreadReason?)null);
                    Assert.Equal(values.Where(v => !isMissing || !v.Key.Equals(key)).OrderBy(v => v.Key.ToString()), version.Values.OrderBy(v => v.Key.ToString()));
                }
            }
        }

        [Fact]
        public void LateAnswersAreNotTakenForOthers()
        {
            var device = OvenFixtures.Create(out var values);
            // Every fifth answer comes after the time limit and meets a later request.
            device.GetFault = (n, r) => n % 5 == 0 ? new Fault { DelayMs = 280 + n * 7 % 120 } : null;
            using (var session = OvenFixtures.Open(device))
            {
                var version = OvenFixtures.ReadAll(session).Version;
                Assert.All(version.Values, v => Assert.Equal(values[v.Key], v.Value));
                Assert.True(version.Values.Count > values.Count * 9 / 10, version.Values.Count.ToString());
            }
        }

        [Fact]
        public void ErrorCodeInsteadOfAMeasuredValueIsARefusal()
        {
            var device = OvenFixtures.Create();
            device.Set("rEAd", 4, false, 0xF6);
            using (var session = OvenFixtures.Open(device))
            {
                var version = OvenFixtures.ReadAll(session).Version;
                var unread = Assert.Single(version.Unread);
                Assert.Equal(("rEAd[5]", UnreadReason.Rejected), (unread.Key.ToString(), unread.Value));
            }
        }

        [Fact]
        public void DeviceWithAnotherProtocolDoesNotAnswer()
        {
            var device = OvenFixtures.Create();
            device.IsAbsent = true;
            var result = OvenFixtures.TryOpen(device);
            Assert.Null(result.Session);
            Assert.Equal((ExchangeKind.NoAnswer, 0), (result.Failure.Kind, device.OpenPorts));
        }

        [Fact]
        public void SecretValuesAreNotRecorded()
        {
            var description = DescriptionFixtures.ReadText(OvenFixtures.Describe("addresses: { min: 0, max: 248, step: 8 }",
                "id: CodE, name: Code, address: { oven: { name: CodE } }, type: uint16, access: read-write, flags: [secret]"));
            Assert.True(description.Problems.Count == 0, DescriptionFixtures.Describe(description));
            var device = new SimulatedOvenDevice(OvenFixtures.Settings) { DamagesAnswers = false };
            device.Set("dev", 0, false, 0x31);
            device.Set("CodE", 0, false, 0x12, 0x34);
            using (var session = OvenFixtures.Open(device, description.Value))
            {
                Assert.Equal(0x1234, OvenFixtures.ReadAll(session).Version.Find(ArchiveFixtures.Key("CodE")).Integer);
                var report = ChangeFixtures.Execute(OvenFixtures.Plan(session, ("CodE", RawValue.FromInteger(0x5678))), new Decisions { ModelConfirmed = true });
                Assert.Equal(WriteState.Written, report.Results.Single().State);
                var code = SimulatedOvenDevice.Frame(0, SimulatedOvenDevice.GetCode("CodE")).Skip(5).Take(4).Select(b => (byte?)b).ToList();
                var frames = session.Frames.GetFrames().Where(f => f.Bytes.Skip(5).Take(4).SequenceEqual(code)).ToList();
                // A request to read contains no value.
                var secret = frames.Where(f => f.Bytes[3] != 'H').ToList();
                Assert.True(secret.Count >= 4 && frames.Count > secret.Count);
                Assert.All(secret, f => Assert.All(f.Bytes.Skip(9), b => Assert.Null(b)));
                Assert.All(secret, f => Assert.All(f.Bytes.Take(9), b => Assert.NotNull(b)));
            }
        }

        [CaptureFact("tpm138", Capture)]
        public void RequestsAndAnswersAgreeWithTheCapture()
        {
            var captured = Captures.Read(Captures.Find("tpm138", Capture)).Where(c => c.Key.StartsWith("> 23 ", StringComparison.Ordinal))
                .ToDictionary(c => c.Key, c => c.Value);
            var device = new SimulatedOvenDevice(OvenFixtures.Settings) { AnswerMs = 25 };
            var names = OvenFixtures.Controller.Items.GroupBy(i => SimulatedOvenDevice.GetCode(OvenFixtures.Address(i).Name))
                .ToDictionary(g => g.Key, g => (OvenFixtures.Address(g.First()).Name, IsNumber: g.First().Representation.Type == DataType.Decimal));
            foreach (var pair in captured)
            {
                var request = new OvenRequest(Parse(pair.Key), TimeSpan.Zero);
                foreach (var answer in pair.Value.Select(a => new OvenRequest(Parse(a), TimeSpan.Zero)))
                    if (names.TryGetValue(answer.Code, out var name))
                        device.Set(name.Name, request.Address, name.IsNumber, answer.Data);
            }

            using (var session = OvenFixtures.Open(device))
            {
                var kept = OvenFixtures.Controller.Items.Where(i => !i.Flags.HasFlag(ItemFlags.Volatile)).ToList();
                var values = DeviceReader.Read(session, kept);
                Assert.Empty(values.Unread);
                Assert.Equal((ReadEnd.Finished, kept.Count), (values.End, values.Values.Count));
                Assert.InRange(device.Clock.Elapsed.TotalSeconds, 5, 30); // SC-002
                Assert.Equal(155m, values.Find(ArchiveFixtures.Key("C.SP[1]")).Decimal);

                var frames = session.Frames.GetFrames();
                Assert.True(frames.Count >= 2 * kept.Count);
                for (var i = 0; i < frames.Count; i += 2)
                {
                    Assert.True(captured.TryGetValue(frames[i].ToString(), out var answers), frames[i].ToString());
                    Assert.Contains(frames[i + 1].ToString(), answers);
                }
            }

            byte[] Parse(string text) => text.Substring(2).Split(' ').Select(b => Convert.ToByte(b, 16)).ToArray();
        }
    }
}

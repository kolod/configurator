using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Problems;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Text;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Archives
{
    public class VersionJsonTests
    {
        private static readonly DeviceDescription Relay = DescriptionFixtures.Device("relay.yaml");
        private static readonly DeviceDescription Converter = DescriptionFixtures.Device("converter.yaml");

        private static readonly DeviceDescription Types = Tests.Values.ValueFixtures.Device("F type: float32", "T type: text, length: 40",
            "I type: int32", "U type: uint32", "W type: bits32, bits: { 0: Run }", "B type: bool");

        private static string Json(string values, string more = "", string complete = "false") =>
            "{\n\"format\": 1, \"created\": \"2026-12-28T09:30:15+02:00\", \"origin\": \"device\",\n\"complete\": " + complete +
            ", \"program\": \"1.0\", \"description\": { \"id\": \"example.relay1\", \"revision\": 1 }" + more + ",\n\"values\": {" + values + "}\n}";

        private static RawValue RoundTrip(string item, RawValue value)
        {
            var version = new ValueVersion(Types, ArchiveFixtures.Time, ValueOrigin.Manual, "1", ArchiveFixtures.Values((item, value)));
            var read = ArchiveFixtures.Read(ArchiveFixtures.Write(version, Types), Types, out var problems);
            Assert.Empty(problems);
            return read.Find(ArchiveFixtures.Key(item));
        }

        [Fact]
        public void IntegersBitsAndBooleans()
        {
            foreach (var (item, number) in new[] { ("I", (long)int.MinValue), ("I", int.MaxValue), ("I", 0L), ("U", uint.MaxValue), ("W", 0x80000001L) })
                Assert.Equal(RawValue.FromInteger(number), RoundTrip(item, RawValue.FromInteger(number)));
            Assert.Equal(RawValue.FromBoolean(true), RoundTrip("B", RawValue.FromBoolean(true)));
            Assert.Equal(RawValue.FromBoolean(false), RoundTrip("B", RawValue.FromBoolean(false)));
        }

        [Theory]
        [InlineData(0x00000000u, "0")]
        [InlineData(0x40A00000u, "5")]
        [InlineData(0x3DCCCCCDu, "0.100000001")]
        [InlineData(0x7F7FFFFFu, "3.40282347E+38")]
        [InlineData(0x00000001u, "1.40129846E-45")]
        [InlineData(0x80000000u, "{ \"hex\": \"80000000\" }")]
        [InlineData(0x7FC00000u, "{ \"hex\": \"7FC00000\" }")]
        [InlineData(0x7F800001u, "{ \"hex\": \"7F800001\" }")]
        [InlineData(0xFF800000u, "{ \"hex\": \"FF800000\" }")]
        public void Floats(uint bits, string json)
        {
            var value = RawValue.FromFloatBits(bits);
            Assert.Equal(json, VersionWriter.ToJson(value));
            Assert.Equal(value, RoundTrip("F", value));
        }

        [Fact]
        public void RandomFloatsKeepEveryBit()
        {
            var random = new Random(3);
            var bytes = new byte[4];
            for (var i = 0; i < 200; i++)
            {
                random.NextBytes(bytes);
                var value = RawValue.FromFloatBits(BitConverter.ToUInt32(bytes, 0));
                Assert.Equal(value, RoundTrip("F", value));
            }
        }

        [Theory]
        [InlineData("")]
        [InlineData("010")]
        [InlineData("Дім \"1\" \\ /")]
        [InlineData("null")]
        [InlineData("a\r\n\tb\0")]
        [InlineData("\u0085\u2028\u2029\uFEFF\uFFFE\uFFFF")]
        [InlineData("\U0001F600 🏭")]
        [InlineData("  spaces # : , [ ] { } & * !  ")]
        public void Texts(string text) => Assert.Equal(text, RoundTrip("T", RawValue.FromText(text)).Text);

        [Fact]
        public void BytesThatAreNotText()
        {
            var value = RawValue.FromBytes(new byte[] { 0xFF, 0x00, 0x41 });
            Assert.Equal("{ \"hex\": \"FF0041\" }", VersionWriter.ToJson(value));
            Assert.Equal(value, RoundTrip("T", value));
        }

        [Fact]
        public void CommentKeepsLineBreaksAndIsAlwaysReadable()
        {
            // Not InlineData: the test runner itself cannot pass on half of a surrogate pair.
            var comment = "a\u0085b\u2028c\u2029d\uD83De\uDE00f\r\ng";
            var json = ArchiveFixtures.Write(ArchiveFixtures.RelayVersion(Relay, comment: comment), Relay);
            Assert.Equal("a\u0085b\u2028c\u2029d\uFFFDe\uFFFDf\r\ng", ArchiveFixtures.Read(json, Relay, out _).Comment);
        }

        [Fact]
        public void WholeVersionReturnsUnchanged()
        {
            var values = ArchiveFixtures.RelayValues();
            values.Remove(ArchiveFixtures.Key("SN"));
            var unread = new Dictionary<ItemKey, UnreadReason> { [ArchiveFixtures.Key("SN")] = UnreadReason.InvalidResponse };
            var connection = new ConnectionData(Relay.Interfaces[0],
                new ModbusRtuConnection(19200, new SerialFrame('E', 1), 3), new AdapterIdentity(null, "0403", "6001", "COM7"));
            var version = new ValueVersion(Relay, ArchiveFixtures.Time, ValueOrigin.BeforeRestore, "1.2.3", values, unread,
                "After repair", "O. K.", new DeviceIdentity("R1", null, "17"), connection);
            var json = ArchiveFixtures.Write(version, Relay);
            Assert.Equal("{\r\n  \"format\": 1,\r\n  \"created\": \"2026-12-28T09:30:15+02:00\",\r\n", json.Substring(0, json.IndexOf("  \"origin", StringComparison.Ordinal)));
            Assert.All(json.Split('\n').Take(json.Split('\n').Length - 1), l => Assert.EndsWith("\r", l));

            var read = ArchiveFixtures.Read(json, Relay, out var problems);
            Assert.Empty(problems);
            Assert.Equal(ArchiveFixtures.Time, read.Created);
            Assert.Equal(TimeSpan.FromHours(2), read.Created.Offset);
            Assert.Equal(ValueOrigin.BeforeRestore, read.Origin);
            Assert.Equal(new[] { "1.2.3", "After repair", "O. K.", "example.relay1" }, new[] { read.Program, read.Comment, read.Author, read.DescriptionId });
            Assert.Equal(1, read.DescriptionRevision);
            Assert.Equal(new[] { "R1", null, "17" }, new[] { read.Device.Model, read.Device.Firmware, read.Device.Serial });
            Assert.Equal(new[] { "rs485", "modbus-rtu" }, new[] { read.Connection.InterfaceId, read.Connection.TypeName });
            Assert.Equal(connection.Settings, read.Connection.Settings);
            Assert.Equal(new[] { null, "0403", "6001", "COM7" },
                new[] { read.Connection.Adapter.Serial, read.Connection.Adapter.Vid, read.Connection.Adapter.Pid, read.Connection.Adapter.LastPort });
            Assert.Equal(values.OrderBy(v => v.Key.ToString()), read.Values.OrderBy(v => v.Key.ToString()));
            Assert.Equal(UnreadReason.InvalidResponse, read.Unread[ArchiveFixtures.Key("SN")]);
            Assert.Equal(UnreadReason.WriteOnly, read.Unread[ArchiveFixtures.Key("1-20")]);
            Assert.False(read.IsComplete);
        }

        [Fact]
        public void NetworkConnection()
        {
            var connection = new ConnectionData(Converter.Interfaces[1], new ModbusTcpConnection("10.0.0.5", 1502, 7));
            var version = new ValueVersion(Converter, ArchiveFixtures.Time, ValueOrigin.Device, "1", ArchiveFixtures.Values(), connection: connection);
            var read = ArchiveFixtures.Read(ArchiveFixtures.Write(version, Converter), Converter, out _).Connection;
            Assert.Equal(connection.Settings, read.Settings);
            Assert.Null(read.Adapter);
        }

        [Fact]
        public void UnknownInterfaceTypeIsKeptWithAWarning()
        {
            var read = ArchiveFixtures.Read(Json("", ", \"connection\": { \"interface\": \"x\", \"type\": \"other\", \"speed\": 1 }"), Relay, out var problems);
            Assert.Equal("unknown-interface", ArchiveFixtures.Codes(problems));
            Assert.Null(read.Connection.Settings);
        }

        [Fact]
        public void CompleteWithoutWriteOnlyAndVolatileItems()
        {
            var version = ArchiveFixtures.RelayVersion(Relay);
            Assert.False(version.IsComplete); // The write-only item is recorded only on saving.
            var json = ArchiveFixtures.Write(version, Relay);
            Assert.DoesNotContain("010", json);
            var read = ArchiveFixtures.Read(json, Relay, out var problems);
            Assert.Empty(problems);
            Assert.True(read.IsComplete);
        }

        [Fact]
        public void MeasuredValuesAreSaved()
        {
            var values = ArchiveFixtures.RelayValues();
            values.Add(ArchiveFixtures.Key("010"), RawValue.FromFloat(21.5f));
            var json = ArchiveFixtures.Write(new ValueVersion(Relay, ArchiveFixtures.Time, ValueOrigin.Device, "1", values), Relay);
            Assert.Contains("\"format\": 1,", json);
            var read = ArchiveFixtures.Read(json, Relay, out var problems);
            Assert.Empty(problems);
            Assert.Equal(21.5f, read.Find(ArchiveFixtures.Key("010")).Float);
            Assert.True(read.IsComplete);
        }

        [Theory]
        [InlineData("010", UnreadReason.Timeout, true)] // measured
        [InlineData("010", UnreadReason.Unsupported, true)]
        [InlineData("SN", UnreadReason.Timeout, false)] // read-only, but not measured
        public void OnlyAMissingMeasuredValueLeavesTheVersionComplete(string key, UnreadReason reason, bool isComplete)
        {
            var values = ArchiveFixtures.RelayValues();
            values.Remove(ArchiveFixtures.Key(key));
            var version = new ValueVersion(Relay, ArchiveFixtures.Time, ValueOrigin.Device, "1", values,
                new Dictionary<ItemKey, UnreadReason> { [ArchiveFixtures.Key(key)] = reason });
            var read = ArchiveFixtures.Read(ArchiveFixtures.Write(version, Relay), Relay, out var problems);
            Assert.Empty(problems);
            Assert.Equal((reason, isComplete), (read.Unread[ArchiveFixtures.Key(key)], read.IsComplete));
        }

        [Fact]
        public void ASecretMeasuredValueNeedsConsentToo()
        {
            var text = DescriptionFixtures.DeviceText("relay.yaml");
            Assert.Contains("flags: [volatile]", text);
            var description = DescriptionFixtures.ReadText(text.Replace("flags: [volatile]", "flags: [volatile, secret]")).Value;
            var values = ArchiveFixtures.RelayValues();
            values.Add(ArchiveFixtures.Key("010"), RawValue.FromFloat(4711));
            var version = new ValueVersion(description, ArchiveFixtures.Time, ValueOrigin.Device, "1", values);
            var without = ArchiveFixtures.Write(version, description);
            Assert.DoesNotContain("4711", without);
            Assert.Equal(UnreadReason.Secret, ArchiveFixtures.Read(without, description, out _).Unread[ArchiveFixtures.Key("010")]);
            Assert.Contains("4711", ArchiveFixtures.Write(version, description, true));
        }

        [Fact]
        public void SecretsAreSavedOnlyWithConsent()
        {
            var version = new ValueVersion(Converter, ArchiveFixtures.Time, ValueOrigin.Manual, "1",
                ArchiveFixtures.Values(("P00.99", RawValue.FromInteger(41973))));
            var without = ArchiveFixtures.Write(version, Converter);
            Assert.DoesNotContain("41973", without);
            Assert.Equal(UnreadReason.Secret, ArchiveFixtures.Read(without, Converter, out _).Unread[ArchiveFixtures.Key("P00.99")]);
            var with = ArchiveFixtures.Read(ArchiveFixtures.Write(version, Converter, true), Converter, out _);
            Assert.Equal(41973, with.Find(ArchiveFixtures.Key("P00.99")).Integer);
        }

        [Fact]
        public void ValuesOutsideTheDescriptionAreNotSaved()
        {
            // The secret must not get into the message either.
            var version = new ValueVersion(Converter, ArchiveFixtures.Time, ValueOrigin.Manual, "1",
                ArchiveFixtures.Values(("NEW", RawValue.FromInteger(1)), ("P00.99", RawValue.FromInteger(700001)), ("P02.01", RawValue.FromInteger(-1))));
            var problems = new ProblemList("f");
            Assert.Null(VersionWriter.Write(version, Converter, true, problems));
            Assert.Equal("unknown-item value-mismatch value-mismatch", ArchiveFixtures.Codes(problems.Items));
            Assert.All(problems.Items, p => Assert.Equal(Severity.Error, p.Severity));
            Assert.DoesNotContain(problems.Items, p => p.ToString().Contains("700001"));
        }

        [Fact]
        public void UnknownFieldsAndItemsAreKeptWithAWarning()
        {
            var read = ArchiveFixtures.Read(Json("\"1\": 5, \"X9\": 1.5, \"X8\": \"t\", \"X7\": {\"hex\": \"0a\"}, \"X6\": 99999999999999999999, \"[\": 1", ", \"new\": 3"), Relay, out var problems);
            Assert.Equal("unknown-item unknown-item unknown-item unknown-item unknown-item unknown-field", ArchiveFixtures.Codes(problems));
            Assert.All(problems, p => Assert.Equal(Severity.Warning, p.Severity));
            Assert.Equal(1.5f, read.Find(ArchiveFixtures.Key("X9")).Float);
            Assert.Equal("t", read.Find(ArchiveFixtures.Key("X8")).Text);
            Assert.Equal(new byte[] { 10 }, read.Find(ArchiveFixtures.Key("X7")).GetBytes());
            Assert.Equal("99999999999999999999", read.Find(ArchiveFixtures.Key("X6")).Text);
        }

        [Fact]
        public void MismatchedValuesAreKeptWithAWarningAndMakeTheVersionIncomplete()
        {
            const string rest = "\"2\": 1, \"SN\": \"A\", \"T-low\": 1, \"ALM\": true";
            const string unread = ", \"unread\": { \"1-20\": \"write-only\" }";
            Assert.True(ArchiveFixtures.Read(Json("\"1\": 5, " + rest, unread, "true"), Relay, out var none).IsComplete);
            Assert.Empty(none);
            foreach (var value in new[] { "70000", "1.5", "true", "\"5\"", "{\"hex\": \"05\"}" })
            {
                var read = ArchiveFixtures.Read(Json("\"1\": " + value + ", " + rest, unread, "true"), Relay, out var problems);
                Assert.Equal("value-mismatch completeness-mismatch", ArchiveFixtures.Codes(problems));
                Assert.Equal(4, problems[0].Line);
                Assert.False(read.IsComplete);
                Assert.NotNull(read.Find(ArchiveFixtures.Key("1")));
            }
        }

        [Fact]
        public void VersionMarkedIncompleteStaysIncomplete()
        {
            var json = ArchiveFixtures.Write(ArchiveFixtures.RelayVersion(Relay), Relay).Replace("\"complete\": true", "\"complete\": false");
            Assert.False(ArchiveFixtures.Read(json, Relay, out var problems).IsComplete);
            Assert.Empty(problems);
        }

        [Theory]
        [InlineData("\"format\": 1", "\"format\": 2", "format-too-new")]
        [InlineData("\"format\": 1", "\"format\": \"1\"", "wrong-type")]
        [InlineData("\"format\": 1,", "", "missing-field")]
        [InlineData("example.relay1", "example.other", "foreign-version")]
        [InlineData("+02:00", "", "out-of-range")]
        [InlineData("12-28T", "13-28T", "out-of-range")]
        [InlineData("\"device\"", "\"other\"", "out-of-range")]
        [InlineData("\"program\": \"1.0\"", "\"program\": null", "missing-field")]
        [InlineData("\"program\": \"1.0\"", "\"program\": 1.0", "wrong-type")]
        [InlineData("\"1\": 5", "\"1\": 5, \"1\": 6", "duplicate")]
        [InlineData("\"1\": 5", "\"1\": null", "wrong-type")]
        [InlineData("\"1\": 5", "\"1\": [5]", "wrong-type")]
        [InlineData("\"1\": 5}", "\"1\": 5}, \"unread\": {\"1\": \"timeout\"}", "duplicate")]
        [InlineData("\"1\": 5}", "\"1\": 5}, \"unread\": {\"2\": \"why\"}", "out-of-range")]
        [InlineData("\"1\": 5}", "\"1\": 5", "syntax")]
        [InlineData("\"1\": 5", "\"1\": 05", "syntax")]
        [InlineData("\"1\": 5", "\"1\": 0x5", "syntax")]
        [InlineData("\"1\": 5", "\"1\": 'a'", "syntax")]
        [InlineData("\"1\": 5", "\"1\": yes", "syntax")]
        [InlineData("\"1\": 5", "1: 5", "syntax")]
        [InlineData("\"1\": 5", "\"1\": .5", "syntax")]
        [InlineData("\"1\": 5", "\"1\": &a 5", "forbidden-yaml")]
        [InlineData("\"1\": 5", "\"1\": ", "syntax")]
        public void Mistakes(string part, string replacement, string code)
        {
            var json = Json("\"1\": 5");
            Assert.NotNull(ArchiveFixtures.Read(json, Relay, out _));
            Assert.Contains(part, json);
            Assert.Null(ArchiveFixtures.Read(json.Replace(part, replacement), Relay, out var problems));
            Assert.Equal(code, ArchiveFixtures.Codes(problems));
            Assert.NotNull(problems[0].Line);
        }

        [Theory]
        [InlineData("format: 1\nvalues: {}")]
        [InlineData("[]")]
        [InlineData("\"text\"")]
        [InlineData("")]
        public void OtherFilesAreRefused(string text)
        {
            Assert.Null(ArchiveFixtures.Read(text, Relay, out var problems));
            Assert.NotEmpty(problems);
        }

        [Fact]
        public void FilesOfOtherEditorsAreRead()
        {
            var json = Json("\"1\": 5, \"2\": 1e0");
            foreach (var text in new[] { "\uFEFF" + json, json.Replace("\n", "\r\n\t"), json.Replace("\n", "").Replace(": ", ":"), json.Replace("1e0", "1,") })
            {
                var read = ArchiveFixtures.Read(text, Relay, out var problems);
                Assert.Empty(problems);
                Assert.Equal(1, read.Find(ArchiveFixtures.Key("2")).Integer);
            }
        }

        [Fact]
        public void NumberOfValuesIsLimited()
        {
            string Many(int count) => string.Join(",", Enumerable.Range(0, count).Select(i => $"\"X{i}\": 1"));
            Assert.Equal(20000, ArchiveFixtures.Read(Json(Many(20000)), Relay, out _).Values.Count);
            Assert.Null(ArchiveFixtures.Read(Json(Many(20001)), Relay, out var problems));
            Assert.Equal("limit-exceeded", ArchiveFixtures.Codes(problems));
        }

        [Fact]
        public void EscapesOfOtherEditorsAreRead()
        {
            var read = ArchiveFixtures.Read(Json("", ", \"comment\": \"\\u0414\\/\\b\\f\\n\\t\\uD83D\\uDE00\""), Relay, out var problems);
            Assert.Empty(problems);
            Assert.Equal("Д/\b\f\n\t\U0001F600", read.Comment);
        }

        [Fact]
        public void EveryCharacterReturnsUnchanged()
        {
            var text = string.Concat(Enumerable.Range(0, 0x10000).Select(c => char.IsSurrogate((char)c) ? "" : (char)c + "x"));
            var json = Encoding.UTF8.GetBytes("{\"a\": " + JsonWriter.Quote(text) + "}");
            var problems = new ProblemList("f");
            var root = JsonNodeReader.Read(json, problems);
            Assert.Empty(problems.Items);
            Assert.Equal(text, root.Entries[0].Value.Value);
        }

        [Fact]
        public void UnsupportedItemsAreKeptAndMakeTheVersionIncomplete()
        {
            var values = ArchiveFixtures.RelayValues();
            values.Remove(ArchiveFixtures.Key("2"));
            var unread = new Dictionary<ItemKey, UnreadReason> { [ArchiveFixtures.Key("2")] = UnreadReason.Unsupported };
            var text = ArchiveFixtures.Write(new ValueVersion(Relay, ArchiveFixtures.Time, ValueOrigin.Device, "1", values, unread), Relay);
            Assert.Contains("\"2\": \"unsupported\"", text);
            var read = ArchiveFixtures.Read(text, Relay, out var problems);
            Assert.Empty(problems);
            Assert.Equal(UnreadReason.Unsupported, read.Unread[ArchiveFixtures.Key("2")]);
            Assert.False(read.IsComplete);
        }
    }
}

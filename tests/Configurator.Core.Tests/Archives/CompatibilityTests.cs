using System;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Descriptions;
using Xunit;

namespace Configurator.Core.Tests.Archives
{
    /// <summary>
    /// format-1.dpar was written once by the first version of the program and must never be generated again:
    /// every later version must read it.
    /// </summary>
    public class CompatibilityTests
    {
        [Fact]
        public void ReadsTheReferenceArchiveOfFormat1()
        {
            var result = ParameterArchive.Open(DescriptionFixtures.PathOf("Archives", "format-1.dpar"));
            Assert.Empty(result.Problems);
            var archive = result.Value;
            Assert.Equal("example.reference", archive.Description.Device.Id);
            Assert.Equal(new[] { 1, 2 }, archive.Versions.Select(v => v.Number));

            var first = archive.Versions[0];
            string Value(string key) => first.Find(ArchiveFixtures.Key(key))?.ToString();
            Assert.Equal(new[] { "-40", "4000000000", "2147483649", "true", "0.100000001", "Дім \"1\"", "FF-00-41" },
                new[] { "I", "U", "W", "B", "F", "T", "X" }.Select(Value));
            Assert.Equal(0x7FC01234u, first.Find(ArchiveFixtures.Key("N")).FloatBits);
            Assert.Equal(UnreadReason.WriteOnly, first.Unread[ArchiveFixtures.Key("C")]);
            Assert.Equal(UnreadReason.Secret, first.Unread[ArchiveFixtures.Key("S")]);
            Assert.True(first.IsComplete);
            Assert.Equal(new DateTimeOffset(2026, 12, 28, 9, 30, 15, TimeSpan.FromHours(2)), first.Created);
            Assert.Equal(ValueOrigin.Device, first.Origin);
            Assert.Equal("Before\r\nthe repair", first.Comment);
            Assert.Equal("17", first.Device.Serial);
            Assert.Equal(new ModbusRtuConnection(19200, new SerialFrame('E', 1), 3), first.Connection.Settings);
            Assert.Equal("A10XYZ12", first.Connection.Adapter.Serial);

            var second = archive.Versions[1];
            Assert.False(second.IsComplete);
            Assert.Equal(ValueOrigin.BeforeRestore, second.Origin);
            Assert.Equal(new ModbusTcpConnection("10.0.0.5", 502, 1), second.Connection.Settings);
            Assert.Equal(UnreadReason.Timeout, second.Unread[ArchiveFixtures.Key("T")]);
            Assert.Equal("I Different, T UnreadInSecond",
                string.Join(", ", VersionComparer.Compare(archive.Description, first, second).Select(d => $"{d.Key} {d.Kind}")));
        }
    }
}

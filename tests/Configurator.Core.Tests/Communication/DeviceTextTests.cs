using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Problems;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    public class DeviceTextTests
    {
        public static IEnumerable<object[]> Languages => ProblemText.Languages.Select(l => new object[] { l });

        [Theory]
        [MemberData(nameof(Languages))]
        public void EveryCodeHasTextWithTheSamePlaceholders(string language)
        {
            var table = DeviceText.GetTable(language);
            var english = DeviceText.GetTable("en");
            var expected = DeviceText.CodeTypes.SelectMany(t => Enum.GetValues(t).Cast<Enum>()).Select(DeviceText.KeyOf)
                .Concat(new[] { DeviceText.RefusalCode });
            Assert.Equal(expected.OrderBy(k => k, StringComparer.Ordinal), table.Keys.OrderBy(k => k, StringComparer.Ordinal));
            foreach (var key in table.Keys)
            {
                Assert.False(string.IsNullOrWhiteSpace(table[key]), key);
                Assert.Equal(Regex.Matches(english[key], @"\{\d\}").Count, Regex.Matches(table[key], @"\{\d\}").Count);
            }
        }

        [Fact]
        public void ExplainsResults()
        {
            var rtu = DriveFixtures.Drive.Interfaces[0];
            Assert.Equal("Пристрій відмовив у запиті: Зміна не дозволена (код 6).", DeviceText.Get(ExchangeResult.Refused(6, true), rtu, "uk"));
            Assert.Equal("The device refused the request: code 5.", DeviceText.Get(ExchangeResult.Refused(5, true), rtu, "en"));
            Assert.Equal("The device refused the request: code 6.", DeviceText.Get(ExchangeResult.Refused(6, false), rtu, "en-US"));
            Assert.Contains("87", DeviceText.Get(ExchangeResult.Failed(PortFailure.FromOpening(87)), rtu, "de"));
            Assert.Equal(DeviceText.Get(ReadEnd.DeviceLost, "en"), DeviceText.Get(ReadEnd.DeviceLost, "it"));
            Assert.Throws<ArgumentException>(() => DeviceText.Get(DayOfWeek.Monday, "en"));
        }
    }
}

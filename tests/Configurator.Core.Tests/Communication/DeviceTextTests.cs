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
                .Concat(new[] { DeviceText.RefusalCode, DeviceText.RestartNeeded, DeviceText.WrittenByConverter });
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

        [Fact]
        public void ExplainsExclusions()
        {
            var device = DriveFixtures.Create();
            DriveFixtures.Set(device, "U0.00", 1);
            device.Registers.Remove(ChangeFixtures.Register("F0.06"));
            using (var session = DriveFixtures.Open(device))
            {
                var texts = ChangeFixtures.Plan(session, ("F0.00", 1), ("F0.08", 6000), ("F0.10", 1), ("F1.00", 1), ("F1.03", 1001))
                    .Exclusions.Select(e => DeviceText.Get(e, "uk"));
                Assert.Equal(new[]
                {
                    "Параметр лише для читання.",
                    "Значення недопустиме: Значення більше за максимум 50.",
                    "Значення неможливо перевірити: Масштаб залежить від параметра F0.06, значення якого невідоме.",
                    "Умову запису не виконано: Лише коли привід зупинено.",
                    "Значення недопустиме: Значення більше за максимум 10."
                }, texts.Select(t => t.Replace("50.00", "50")));
            }
        }

        [Fact]
        public void ExplainsReports()
        {
            var rtu = DriveFixtures.Drive.Interfaces[0];
            var device = DriveFixtures.Create();
            using (var session = DriveFixtures.Open(device))
            {
                var plan = ChangeFixtures.Plan(session, ("F1.01", 1));
                device.ErrorRegister = 0x8001;
                device.OnWrite = (register, value) => null;
                var refused = ChangeFixtures.Execute(plan);
                Assert.Equal("Пристрій відмовив у запиті: Зміна не дозволена (код 6).", DeviceText.Get(refused.Results[0], rtu, "uk"));
                Assert.Equal("A parameter was not written as intended, so writing was stopped.", DeviceText.Get(refused, "en"));

                plan = ChangeFixtures.Plan(session, ("F1.00", 1));
                DriveFixtures.Set(device, "U0.00", 1);
                var stopped = ChangeFixtures.Execute(plan);
                Assert.Equal("Not attempted.", DeviceText.Get(stopped.Results[0], rtu, "en"));
                Assert.Equal("Writing was stopped because a condition is not met any more: Only while the drive is stopped.", DeviceText.Get(stopped, "en"));

                plan = ChangeFixtures.Plan(session, ("F1.01", 1));
                device.RemovedAfter = device.Requests.Count + 1;
                Assert.Contains("adapter was removed", DeviceText.Get(ChangeFixtures.Execute(plan), "en"));
            }
        }
    }
}

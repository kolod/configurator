using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Descriptions;
using Xunit;

namespace Configurator.Core.Tests.Interfaces
{
    /// <summary>
    /// The order of research R-17, as lists of texts like "COM1 38400 8N1 1". The drive has the speeds 38400, 9600 and
    /// 19200, the frames 8N1 and 8E1, 247 addresses, and the factory settings 38400 8N1 1.
    /// </summary>
    public class SearchPlanTests
    {
        private const int Addresses = 247;
        private const int All = 3 * 2 * Addresses;
        private const string Factory = "38400 8N1 1";

        private static readonly DeviceDescription Drive = DriveFixtures.Drive;
        private static readonly AdapterInfo First = new AdapterInfo("COM1", null, "1A86", "7523");
        private static readonly AdapterInfo Second = new AdapterInfo("COM2", "A10XYZ12", "0403", "6001");
        private static readonly AdapterInfo Third = new AdapterInfo("COM3", "B20", "0403", "6001");

        private static ModbusRtuConnection Parse(string text)
        {
            var parts = text.Split(' ');
            return new ModbusRtuConnection(int.Parse(parts[0]), SerialFrame.TryParse(parts[1]).Value, int.Parse(parts[2]));
        }

        private static ConnectionData Saved(string settings, AdapterIdentity adapter = null) =>
            new ConnectionData(Drive.Interfaces[0], Parse(settings), adapter ?? new AdapterIdentity(null, null, null, "COM9"));

        private static SearchPlan Plan(ConnectionData saved, AdapterInfo[] adapters, int? baudRate = null, string frame = null, int? address = null) =>
            new SearchPlan(Drive, Drive.Interfaces[0], adapters, saved, baudRate, frame == null ? null : SerialFrame.TryParse(frame), address);

        private static string Show(ConnectionAttempt attempt) => attempt.Adapter.Port + " " + attempt.Settings;

        /// <summary>Everything that is asked when the given attempts are answered. Checks the number of attempts left on the way.</summary>
        private static List<string> Run(SearchPlan plan, params string[] answers)
        {
            var result = new List<string>();
            var left = plan.Left;
            foreach (var attempt in plan.GetAttempts())
            {
                Assert.Equal(left - 1, plan.Left);
                result.Add(Show(attempt));
                if (answers.Contains(result.Last()))
                    plan.Answer(attempt);
                Assert.True(plan.Left <= left - 1);
                left = plan.Left;
            }

            Assert.Equal((0, 0), (left, plan.FirstLeft));
            Assert.Equal(result.Count, result.Distinct().Count());
            return result;
        }

        private static IEnumerable<string> Line(string line, int from = 1, int to = Addresses) => Enumerable.Range(from, to - from + 1).Select(a => line + " " + a);

        [Fact]
        public void WithoutAnAnswerEverythingIsTriedOnce()
        {
            var expected = new[] { "COM1 " + Factory }.Concat(Line("COM1 38400 8N1", 2)).Concat(Line("COM1 38400 8E1"))
                .Concat(Line("COM1 19200 8N1")).Concat(Line("COM1 19200 8E1")).Concat(Line("COM1 9600 8N1")).Concat(Line("COM1 9600 8E1"));
            Assert.Equal(expected, Run(Plan(null, new[] { First })));
            Assert.Equal(All, Plan(null, new[] { First }).Left);
            Assert.Empty(Run(Plan(null, new AdapterInfo[0])));
        }

        [Fact]
        public void SavedAndFactorySettingsComeFirstOnEveryPort()
        {
            var plan = Plan(Saved("9600 8E1 17"), new[] { First, Third });
            Assert.Equal((2 * All, 4), (plan.Left, plan.FirstLeft));
            var asked = Run(plan);
            Assert.Equal(new[] { "COM1 9600 8E1 17", "COM3 9600 8E1 17", "COM1 " + Factory, "COM3 " + Factory, "COM1 38400 8N1 2" }, asked.Take(5));
            Assert.Equal(2 * All, asked.Count);
        }

        [Fact]
        public void SavedSettingsOutsideTheDescriptionAreAnAdditionalAttempt()
        {
            var plan = Plan(Saved("57600 8O2 17"), new[] { First });
            Assert.Equal(All + 1, plan.Left);
            Assert.Equal("COM1 57600 8O2 17", Run(plan)[0]);
            // The line of the answer counts, also if the description does not have it.
            Assert.Equal(new[] { "COM1 57600 8O2 17" }.Concat(Line("COM1 57600 8O2", 1, 16)).Concat(Line("COM1 57600 8O2", 18)),
                Run(Plan(Saved("57600 8O2 17"), new[] { First }), "COM1 57600 8O2 17"));
        }

        [Fact]
        public void SavedSettingsThatAreTheFactoryOnesAreTriedOnce()
        {
            var plan = Plan(Saved(Factory), new[] { First, Third });
            Assert.Equal(2, plan.FirstLeft);
            Assert.Equal(new[] { "COM1 " + Factory, "COM3 " + Factory, "COM1 38400 8N1 2" }, Run(plan).Take(3));
        }

        [Fact]
        public void TheRecognisedAdapterIsFirstThenTheLastPort()
        {
            var saved = Saved("9600 8E1 17", new AdapterIdentity("A10XYZ12", "0403", "6001", "COM3"));
            var asked = Run(Plan(saved, new[] { First, Third, Second }));
            Assert.Equal(new[] { "COM2", "COM3", "COM1", "COM2", "COM3", "COM1" }, asked.Take(6).Select(a => a.Substring(0, 4)));
            // Without a serial number only the name of the port is left.
            asked = Run(Plan(Saved("9600 8E1 17", new AdapterIdentity(null, "1A86", "7523", "COM3")), new[] { First, Second, Third }));
            Assert.Equal(new[] { "COM3", "COM1", "COM2" }, asked.Take(3).Select(a => a.Substring(0, 4)));
            var attempts = Plan(saved, new[] { First, Second }).GetAttempts().Take(2).ToList();
            Assert.Equal(new[] { true, false }, attempts.Select(a => a.IsSaved));
        }

        [Fact]
        public void AfterAnAnswerToTheSavedSettingsOnlyOtherAddressesFollow()
        {
            var asked = Run(Plan(Saved("9600 8E1 17"), new[] { First, Third }), "COM3 9600 8E1 17");
            // The port that has answered needs no factory settings, and its other addresses come before the silent port.
            Assert.Equal(new[] { "COM1 9600 8E1 17", "COM3 9600 8E1 17", "COM1 " + Factory }.Concat(Line("COM3 9600 8E1", 1, 16)).Concat(Line("COM3 9600 8E1", 18)),
                asked.Take(3 + Addresses - 1));
            Assert.Equal(3 + Addresses - 1 + All - 2, asked.Count);
            Assert.All(asked.Skip(3 + Addresses - 1), a => Assert.StartsWith("COM1", a));
        }

        [Fact]
        public void AfterAnAnswerToTheFactorySettingsOnlyOtherAddressesFollow() =>
            Assert.Equal(new[] { "COM1 9600 8E1 17", "COM1 " + Factory }.Concat(Line("COM1 38400 8N1", 2)),
                Run(Plan(Saved("9600 8E1 17"), new[] { First }), "COM1 " + Factory));

        [Fact]
        public void AfterAnAnswerInTheFullSearchTheLineIsFinishedAndTheNextPortFollows()
        {
            var asked = Run(Plan(null, new[] { First, Third }), "COM1 19200 8N1 3", "COM1 19200 8N1 200");
            Assert.Equal(new[] { "COM1 " + Factory, "COM3 " + Factory }.Concat(Line("COM1 38400 8N1", 2)).Concat(Line("COM1 38400 8E1"))
                .Concat(Line("COM1 19200 8N1")).Concat(Line("COM3 38400 8N1", 2)), asked.Take(2 + 246 + 247 + 247 + 246));
        }

        [Fact]
        public void AnAnswerThatWasTheLastAddressEndsThePort() =>
            Assert.Equal("COM1 19200 8E1 247", Run(Plan(null, new[] { First }), "COM1 19200 8E1 247").Last());

        [Theory]
        [InlineData(19200, null, null, "19200 8N1 1", 2 * Addresses)]
        [InlineData(null, "8E1", null, "38400 8E1 1", 3 * Addresses)]
        [InlineData(null, null, 5, "38400 8N1 5", 3 * 2)]
        [InlineData(19200, "8E1", 5, "19200 8E1 5", 1)]
        [InlineData(1200, "8O2", null, "1200 8O2 1", Addresses)]
        [InlineData(115200, null, null, "115200 8N1 1", 2 * Addresses)]
        public void AGivenValueIsTheOnlyOne(int? baudRate, string frame, int? address, string first, int count)
        {
            var asked = Run(Plan(null, new[] { First }, baudRate, frame, address));
            Assert.Equal(("COM1 " + first, count), (asked[0], asked.Count));
            Check(asked);

            // It is used instead of the saved one too.
            asked = Run(Plan(Saved("9600 8E1 17"), new[] { First }, baudRate, frame, address));
            Assert.Equal($"COM1 {baudRate ?? 9600} {frame ?? "8E1"} {address ?? 17}", asked[0]);
            Assert.Equal(count, asked.Count);
            Check(asked);

            void Check(IEnumerable<string> attempts) => Assert.All(attempts, a =>
            {
                var settings = Parse(a.Substring(5));
                Assert.Equal((baudRate ?? settings.BaudRate, frame ?? settings.Frame.ToString(), address ?? settings.Address),
                    (settings.BaudRate, settings.Frame.ToString(), settings.Address));
            });
        }

        [Fact]
        public void AnotherInterfaceOfThePreviousSessionIsNotUsed()
        {
            var saved = new ConnectionData("other", "modbus-rtu", Parse("9600 8E1 17"), new AdapterIdentity(null, null, null, "COM3"));
            Assert.Equal("COM1 " + Factory, Run(Plan(saved, new[] { First, Third }))[0]);
        }

        [Fact]
        public void ARefusedSpeedAndAPortWithAnErrorAreLeftOut()
        {
            var plan = Plan(Saved("9600 8N1 17"), new[] { First, Third });
            var asked = new List<string>();
            foreach (var attempt in plan.GetAttempts())
            {
                var left = plan.Left;
                asked.Add(Show(attempt));
                if (asked.Last().StartsWith("COM1 38400"))
                {
                    plan.LeaveOut(attempt);
                    Assert.True(plan.Left < left);
                }

                if (asked.Last().StartsWith("COM3 19200"))
                {
                    plan.Skip(attempt);
                    Assert.Equal(0, plan.Left);
                }
            }

            Assert.Equal(new[] { "COM1 " + Factory, "COM1 38400 8E1 1" }, asked.Where(a => a.StartsWith("COM1 38400")));
            Assert.Equal(4 * Addresses, asked.Count(a => a.StartsWith("COM1") && !a.StartsWith("COM1 38400")));
            Assert.Equal("COM3 19200 8N1 1", asked.Last());
        }

        [Fact]
        public void AddressesAreThoseOfTheDescription()
        {
            var device = ChangeFixtures.Changed(("    factory: {", "    addresses: { min: 1, max: 9 }\n    factory: {"));
            Assert.Equal(3 * 2 * 9, new SearchPlan(device, device.Interfaces[0], new[] { First }, null).GetAttempts().Count());
            // A given one may be another.
            Assert.All(new SearchPlan(device, device.Interfaces[0], new[] { First }, null, address: 100).GetAttempts(),
                a => Assert.Equal(100, ((ModbusRtuConnection)a.Settings).Address));
        }

        [Fact]
        public void AttemptsAreProducedOneByOne()
        {
            var bauds = string.Join(", ", Enumerable.Range(9600, 200000));
            var device = DescriptionFixtures.ReadText(DescriptionFixtures.DeviceText("relay.yaml").Replace("[9600]", "[" + bauds + "]")).Value;
            var watch = Stopwatch.StartNew();
            Assert.Equal(3, new SearchPlan(device, device.Interfaces[0], new[] { First }, null).GetAttempts().Take(3).Count());
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1));
        }
    }
}

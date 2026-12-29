using System;
using System.Linq;
using System.Threading;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Descriptions;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    public class ReadingRobustnessTests
    {
        private static ReadOutcome ReadAll(SimulatedDevice device, CancellationToken token = default(CancellationToken))
        {
            using (var session = DriveFixtures.Open(device))
                return DeviceReader.ReadAll(session, ArchiveFixtures.Time, "1", null, token);
        }

        private static Fault Random(Random random)
        {
            switch (random.Next(9))
            {
                case 0:
                    return Fault.Silent;
                case 1:
                    return new Fault { DelayMs = random.Next(400, 980) }; // up to two timeouts, see modbus-exchange.md
                case 2:
                    return new Fault { Change = a => a.Take(random.Next(a.Length)).ToArray() };
                case 3:
                    return new Fault { Change = a => a.Select(b => random.Next(4) == 0 ? (byte)(b ^ (1 << random.Next(8))) : b).ToArray() };
                case 4: // another device
                    return new Fault { Change = a => SimulatedDevice.Seal(new[] { (byte)2 }.Concat(a.Skip(1).Take(a.Length - 3))) };
                case 5: // another function
                    return new Fault { Change = a => SimulatedDevice.Seal(new[] { a[0], (byte)4 }.Concat(a.Skip(2).Take(a.Length - 4))) };
                case 6:
                    return new Fault { Before = Enumerable.Range(0, random.Next(1, 12)).Select(i => (byte)random.Next(256)).ToArray() };
                case 7: // two answers at once
                    return new Fault { Change = a => a.Zip(a.Reverse(), (x, y) => (byte)(x & y)).ToArray() };
                default: // a value of another number of registers
                    return new Fault { Change = a => SimulatedDevice.Seal(new byte[] { 1, 3, 6, 1, 2, 3, 4, 5, 6 }) };
            }
        }

        [Theory]
        [InlineData(1, false)]
        [InlineData(2, false)]
        [InlineData(3, true)]
        [InlineData(4, true)]
        public void RandomFaultsNeverGiveAWrongValue(int seed, bool hasEcho)
        {
            var random = new Random(seed);
            var faults = 0;
            var values = 0;
            for (var run = 0; run < 20; run++)
            {
                var device = DriveFixtures.Create();
                device.HasEcho = hasEcho;
                device.RefusesJointReads = run % 4 == 3;
                var share = run % 5 + 1;
                device.GetFault = (n, r) =>
                {
                    if (n < 6 || random.Next(10) >= share)
                        return null;
                    faults++;
                    return Random(random);
                };
                var version = ReadAll(device).Version;
                foreach (var value in version.Values)
                    Assert.Equal(DriveFixtures.Expected(device, DriveFixtures.Drive.Find(value.Key)), value.Value);
                values += version.Values.Count;
                Assert.Equal(DriveFixtures.Drive.Items.Count, version.Values.Count + version.Unread.Count);
                Assert.Empty(device.Writes);
                Assert.Equal(0, device.OpenPorts);
            }

            Assert.True(faults > 300, faults.ToString());
            Assert.True(values > 2000, values.ToString());
        }

        /// <summary>A device can stop at any moment (SC-005) and the user can cancel at any moment (SC-006).</summary>
        [Fact]
        public void EndIsReportedInTimeAtEveryMoment()
        {
            var total = 0;
            var full = DriveFixtures.Create();
            ReadAll(full);
            total = full.Requests.Count;
            for (var moment = 5; moment <= total; moment++)
            {
                var silent = DriveFixtures.Create();
                var start = TimeSpan.Zero;
                silent.GetFault = (n, r) =>
                {
                    if (n == moment)
                        start = silent.Clock.Elapsed;
                    return n >= moment ? Fault.Silent : null;
                };
                ReadAll(silent);
                Assert.InRange((silent.Clock.Elapsed - start).TotalSeconds, 0, 10);

                using (var source = new CancellationTokenSource())
                {
                    // The worst case: the cancelled request itself stays without an answer.
                    var cancelled = DriveFixtures.Create();
                    cancelled.GetFault = (n, r) =>
                    {
                        if (n != moment)
                            return null;
                        start = cancelled.Clock.Elapsed;
                        source.Cancel();
                        return Fault.Silent;
                    };
                    ReadAll(cancelled, source.Token);
                    Assert.Equal(moment, cancelled.Requests.Count);
                    Assert.InRange((cancelled.Clock.Elapsed - start).TotalSeconds, 0, 2);
                }
            }
        }

        /// <summary>
        /// The measured values are read last, and some of them are never answered. Whenever the device is gone, that is
        /// noticed after three requests and the check, and whatever was read before is kept (research R-24).
        /// </summary>
        [Fact]
        public void EndAmongTheMeasuredValuesKeepsEverythingElse()
        {
            SimulatedDevice Prepare(out DeviceDescription description)
            {
                var device = DriveFixtures.Create();
                description = DescriptionFixtures.ReadText(DriveFixtures.AddMeasured(device, 12, 16)).Value;
                device.IgnoredRegisters.UnionWith(new[] { 3, 4, 5, 6 }.Select(i => DriveFixtures.MeasuredRegister + i * 16));
                return device;
            }

            ReadOutcome Read(SimulatedDevice device, DeviceDescription description, CancellationToken token = default(CancellationToken))
            {
                using (var session = DriveFixtures.Open(device, description: description))
                    return DeviceReader.ReadAll(session, ArchiveFixtures.Time, "1", null, token);
            }

            var full = Prepare(out var all);
            Assert.Equal(ReadEnd.Finished, Read(full, all).End);
            var first = full.Requests.FindIndex(r => r.Register == 0x3000) + 1;
            Assert.InRange(first, 10, full.Requests.Count - 20);
            for (var moment = first - 4; moment <= full.Requests.Count; moment++)
            {
                var lost = Prepare(out var description);
                lost.GetFault = (n, r) => n >= moment ? Fault.Silent : null;
                var outcome = Read(lost, description);
                // At the very end there are not enough requests left to notice it.
                Assert.True(outcome.End == ReadEnd.DeviceLost || moment > full.Requests.Count - 12, moment.ToString());
                Assert.InRange(lost.Requests.Count - moment + 1, 1, 6 + 4 * 3);
                Assert.Equal(moment >= first, outcome.Version.IsComplete);

                using (var source = new CancellationTokenSource())
                {
                    var cancelled = Prepare(out description);
                    cancelled.BeforeAnswer = n =>
                    {
                        if (n == moment)
                            source.Cancel();
                    };
                    outcome = Read(cancelled, description, source.Token);
                    if (moment >= first && moment < full.Requests.Count)
                        Assert.Equal((ReadEnd.Cancelled, true, true), (outcome.End, outcome.Version.IsComplete, outcome.Version.Unread.Values.Contains(UnreadReason.Cancelled)));
                }
            }
        }

        /// <summary>In the captures every answer came within one 15.6 ms tick of Windows and the pause was 50 ms.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void WholeConverterIsReadWithin40Seconds(bool refusesJointReads)
        {
            var device = DriveFixtures.Create();
            device.AnswerMs = 15.6;
            device.RefusesJointReads = refusesJointReads;
            ReadAll(device);
            Assert.InRange(device.Clock.Elapsed.TotalSeconds, 1, 40);
        }
    }
}

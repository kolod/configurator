using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Descriptions;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    public class DeviceReaderTests : TemporaryFolder
    {
        private readonly SimulatedDevice _device = DriveFixtures.Create();

        private static string Text(IEnumerable<ItemKey> keys) => string.Join(" ", keys.Select(k => k.ToString()).OrderBy(k => k, StringComparer.Ordinal));

        private ReadOutcome ReadAll(CancellationToken token = default(CancellationToken), IProgress<OperationProgress> progress = null)
        {
            using (var session = DriveFixtures.Open(_device))
                return DeviceReader.ReadAll(session, ArchiveFixtures.Time, "1.0", progress, token);
        }

        private void AssertValuesAreRight(ValueVersion version)
        {
            foreach (var value in version.Values)
                Assert.Equal(DriveFixtures.Expected(_device, DriveFixtures.Drive.Find(value.Key)), value.Value);
            Assert.Equal(DriveFixtures.Kept.Count, version.Values.Count + version.Unread.Count);
            Assert.Empty(_device.Writes);
        }

        /// <summary>The drive without the items that function 03 cannot reach.</summary>
        private static DeviceDescription Reachable()
        {
            var lines = DescriptionFixtures.DeviceText("drive.yaml").Split('\n').Where(l => !l.Contains("\"U0.02\"") && !l.Contains("\"F0.24\""));
            return DescriptionFixtures.ReadText(string.Join("\n", lines)).Value;
        }

        [Fact]
        public void ReadsEveryValueExactly()
        {
            var outcome = ReadAll();
            var version = outcome.Version;
            Assert.Equal(ReadEnd.Finished, outcome.End);
            AssertValuesAreRight(version);
            Assert.Equal(new Dictionary<string, UnreadReason>
            {
                ["U0.02"] = UnreadReason.Unsupported, ["F0.24"] = UnreadReason.Unsupported, ["F0.99"] = UnreadReason.WriteOnly
            }, version.Unread.ToDictionary(u => u.Key.ToString(), u => u.Value));
            Assert.Equal((2, false), (outcome.UnsupportedCount, version.IsComplete));
            Assert.Equal((ArchiveFixtures.Time, ValueOrigin.Device, "1.0"), (version.Created, version.Origin, version.Program));
            Assert.Equal(("22", "3.31", "SN-0042"), (version.Device.Model, version.Device.Firmware, version.Device.Serial));
            Assert.Equal(DriveFixtures.Settings, version.Connection.Settings);
            Assert.Equal(("rs485", "COM7", "7523"), (version.Connection.InterfaceId, version.Connection.Adapter.LastPort, version.Connection.Adapter.Pid));
            Assert.Null(version.Find(ArchiveFixtures.Key("U0.00"))); // volatile

            // A write-only item is never asked for.
            Assert.DoesNotContain(_device.Requests, r => r.Register <= 0xF063 && r.Register + r.Value > 0xF063);
        }

        [Fact]
        public void VersionIsCompleteWhenEverythingWasRead()
        {
            using (var session = DriveFixtures.Open(_device, description: Reachable()))
                Assert.True(DeviceReader.ReadAll(session, ArchiveFixtures.Time, "1").Version.IsComplete);
        }

        [Fact]
        public void ResultIsSavedAndOpenedAgain()
        {
            var version = ReadAll().Version;
            var saved = ParameterArchive.Create(ArchivePath, Encoding.UTF8.GetBytes(DescriptionFixtures.DeviceText("drive.yaml")), version, true);
            Assert.Empty(saved.Problems);
            var opened = ParameterArchive.Open(ArchivePath).Value.Versions.Single();
            Assert.Equal(version.Values, opened.Values);
            Assert.Equal(version.Unread, opened.Unread);
            Assert.False(opened.IsComplete);

            File.Delete(ArchivePath);
            ParameterArchive.Create(ArchivePath, Encoding.UTF8.GetBytes(DescriptionFixtures.DeviceText("drive.yaml")), version);
            Assert.Equal(UnreadReason.Secret, ParameterArchive.Open(ArchivePath).Value.Versions.Single().Unread[ArchiveFixtures.Key("F0.21")]);
        }

        [Theory]
        [InlineData(null)]
        [InlineData(0x8001)]
        public void OnlyTheRefusedItemIsMissing(int? errorRegister)
        {
            _device.ErrorRegister = errorRegister;
            _device.Registers.Remove(DriveFixtures.Address(DriveFixtures.Drive.Find("F3.04")).Register);
            var outcome = ReadAll();
            Assert.Equal("F3.04", Text(outcome.Version.Unread.Where(u => u.Value == UnreadReason.Rejected).Select(u => u.Key)));
            Assert.Equal((ReadEnd.Finished, 4, false), (outcome.End, outcome.Version.Unread.Count, outcome.Version.IsComplete));
            AssertValuesAreRight(outcome.Version);
        }

        [Fact]
        public void DeviceThatRefusesJointReadsIsReadOneByOne()
        {
            _device.RefusesJointReads = true;
            var outcome = ReadAll();
            Assert.Equal("F0.02 F0.13 F0.14", Text(outcome.Version.Unread.Where(u => u.Value == UnreadReason.Rejected).Select(u => u.Key))); // two registers and more
            AssertValuesAreRight(outcome.Version);
        }

        [Fact]
        public void DeviceThatIgnoresJointReadsIsReadOneByOne()
        {
            _device.IgnoresJointReads = true;
            var outcome = ReadAll();
            Assert.Equal(ReadEnd.Finished, outcome.End);
            Assert.Equal("F0.02 F0.13 F0.14", Text(outcome.Version.Unread.Where(u => u.Value == UnreadReason.Timeout).Select(u => u.Key)));
            AssertValuesAreRight(outcome.Version);
            // Three attempts each: one block and F0.02 when opening and again when reading, then F0.13 and F0.14.
            Assert.Equal(3 * 6, _device.Requests.Count(r => r.Value > 1));
        }

        [Fact]
        public void UnexplainedAnswerToAJointReadLeadsToSingleReads()
        {
            _device.GetFault = (n, r) => r.Value > 1 && r.Register > 0xF100 ? new Fault { Change = a => SimulatedDevice.Seal(new byte[] { 1, 6, 0x90, 1, 0, 6 }) } : null;
            var outcome = ReadAll();
            Assert.Equal(3, outcome.Version.Unread.Count);
            AssertValuesAreRight(outcome.Version);
        }

        [Fact]
        public void DamagedAnswersAreRecorded()
        {
            var bad = DriveFixtures.Address(DriveFixtures.Drive.Find("F2.03")).Register;
            _device.GetFault = (n, r) => r.Register <= bad && r.Register + r.Value > bad ? new Fault { Change = a => a.Reverse().ToArray() } : null;
            var outcome = ReadAll();
            Assert.Equal("F2.03", Text(outcome.Version.Unread.Where(u => u.Value == UnreadReason.InvalidResponse).Select(u => u.Key)));
            AssertValuesAreRight(outcome.Version);
        }

        [Fact]
        public void SingleSilentItemsDoNotEndTheReading()
        {
            foreach (var key in new[] { "F1.03", "F2.05", "F3.00", "F3.01" })
                _device.IgnoredRegisters.Add(DriveFixtures.Address(DriveFixtures.Drive.Find(key)).Register);
            var outcome = ReadAll();
            Assert.Equal(ReadEnd.Finished, outcome.End);
            Assert.Equal("F1.03 F2.05 F3.00 F3.01", Text(outcome.Version.Unread.Where(u => u.Value == UnreadReason.Timeout).Select(u => u.Key)));
            AssertValuesAreRight(outcome.Version);
        }

        [Fact]
        public void CancellationStopsBeforeTheNextRequest()
        {
            using (var source = new CancellationTokenSource())
            {
                var last = 0;
                _device.BeforeAnswer = n =>
                {
                    if (n == 10)
                        source.Cancel();
                    last = n;
                };
                var outcome = ReadAll(source.Token);
                Assert.Equal((ReadEnd.Cancelled, 10), (outcome.End, last));
                Assert.NotEmpty(outcome.Version.Values);
                Assert.All(outcome.Version.Unread.Where(u => u.Value != UnreadReason.Cancelled),
                    u => Assert.Contains(u.Key.ToString(), new[] { "U0.02", "F0.24", "F0.99" }));
                AssertValuesAreRight(outcome.Version);
            }
        }

        [Fact]
        public void LostDeviceEndsTheReadingAfterThreeRequests()
        {
            var lostAt = TimeSpan.Zero;
            _device.GetFault = (n, r) =>
            {
                if (n < 12)
                    return null;
                lostAt = lostAt == TimeSpan.Zero ? _device.Clock.Elapsed : lostAt;
                return Fault.Silent;
            };
            var outcome = ReadAll();
            Assert.Equal(ReadEnd.DeviceLost, outcome.End);
            Assert.Equal(11 + 3 * 3, _device.Requests.Count);
            Assert.InRange((_device.Clock.Elapsed - lostAt).TotalSeconds, 4.5, 10);
            Assert.Contains(UnreadReason.Timeout, outcome.Version.Unread.Values);
            AssertValuesAreRight(outcome.Version);
        }

        [Fact]
        public void RemovedAdapterEndsTheReadingAtOnce()
        {
            _device.RemovedAfter = 12;
            var outcome = ReadAll();
            Assert.Equal(ReadEnd.PortError, outcome.End);
            Assert.NotNull(outcome.PortFailure);
            Assert.Equal(12, _device.Requests.Count);
            AssertValuesAreRight(outcome.Version);
        }

        [Fact]
        public void ReportsProgress()
        {
            var steps = new List<OperationProgress>();
            ReadAll(progress: new Steps(steps));
            Assert.Equal(Enumerable.Range(1, DriveFixtures.Kept.Count), steps.Select(s => s.Done));
            Assert.All(steps, s => Assert.Equal(DriveFixtures.Kept.Count, s.Total));
            Assert.All(steps, s => Assert.NotNull(s.Item));
        }

        /// <summary>System.Progress reports on other threads.</summary>
        private sealed class Steps : IProgress<OperationProgress>
        {
            private readonly List<OperationProgress> _steps;
            public Steps(List<OperationProgress> steps) => _steps = steps;
            public void Report(OperationProgress value) => _steps.Add(value);
        }

        [Fact]
        public void ExchangedDeviceIsNoticed()
        {
            using (var session = DriveFixtures.Open(_device))
            {
                DriveFixtures.Set(_device, "F0.01", 340);
                Assert.Equal("3.40", DeviceReader.ReadAll(session, ArchiveFixtures.Time, "1").Version.Device.Firmware);
                Assert.Equal("3.40", session.Identity.Firmware);
            }
        }

        [Fact]
        public void ReadsChosenItemsIncludingVolatileOnes()
        {
            using (var session = DriveFixtures.Open(_device))
            {
                DriveFixtures.Set(_device, "U0.00", 1);
                var before = _device.Requests.Count;
                var values = DeviceReader.Read(session, new[] { "U0.00", "F0.99", "F0.05" }.Select(DriveFixtures.Drive.Find));
                Assert.Equal(1, values.Find(ArchiveFixtures.Key("U0.00")).Integer);
                Assert.Equal(UnreadReason.WriteOnly, values.Unread[ArchiveFixtures.Key("F0.99")]);
                Assert.Null(values.Find(ArchiveFixtures.Key("F0.99")));
                Assert.Equal(before + 2, _device.Requests.Count);
            }
        }

        [Fact]
        public void EchoOfTheAdapterDoesNotMatter()
        {
            _device.HasEcho = true;
            AssertValuesAreRight(ReadAll().Version);
        }
    }
}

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
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Values;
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
            Assert.Equal(DriveFixtures.Drive.Items.Count, version.Values.Count + version.Unread.Count);
            Assert.Empty(_device.Writes);
        }

        /// <summary>The drive without the items that the program cannot reach.</summary>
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
            Assert.NotNull(version.Find(ArchiveFixtures.Key("U0.01"))); // measured

            // A write-only item is never asked for.
            Assert.DoesNotContain(_device.Requests, r => r.Register <= 0xF063 && r.Register + r.Value > 0xF063);
        }

        /// <summary>
        /// All three functions with the description of the TPM138. The device of 2011 does not have the registers of C.dr and DAC and refuses them.
        /// </summary>
        [Fact]
        public void ReadsCoilsAndInputRegistersOfTheTpm138()
        {
            var relay = DescriptionFixtures.ReadText(DescriptionFixtures.FileText("aqteck.tpm138-modbus.yaml")).Value;
            var settings = new ModbusRtuConnection(9600, new SerialFrame('N', 1), 8);
            var device = new SimulatedDevice(settings);
            for (var i = 0; i < 65; i++)
                device.Registers[i] = 0;
            for (var i = 0; i < 104; i++)
                if (i < 40 || i >= 64)
                    device.Inputs[i] = (ushort)i;
            for (var i = 0; i < 8; i++)
                device.Coils[i] = i == 2 || i == 7;
            (device.Inputs[8], device.Inputs[9]) = (0x41BC, 0x0000); // 23.5 at sensor 2, high word first
            ValueVersion version;
            using (var session = DriveFixtures.TryOpen(device, description: relay, attempt: DriveFixtures.Attempt(relay, settings)).Session)
                version = DeviceReader.ReadAll(session, ArchiveFixtures.Time, "1").Version;

            Assert.Equal(new[] { "C.dr", "DAC" }, version.Unread.Keys.Select(k => k.Number).Distinct().OrderBy(k => k, StringComparer.Ordinal));
            Assert.All(version.Unread.Values, r => Assert.Equal(UnreadReason.Rejected, r));
            Assert.Equal(RawValue.FromFloatBits(0x41BC0000), version.Find(relay.Items.Single(i => i.Key.ToString() == "rEAd[2]").Key));
            Assert.Equal("7 12 37", string.Join(" ", new[] { 2, 3, 8 }.Select(n => version.Find(Key($"rEAd.Err[{n}]")).Integer)));
            Assert.Equal("66 101", string.Join(" ", new[] { 1, 8 }.Select(n => version.Find(Key($"rCAL.Err[{n}]")).Integer)));
            Assert.Equal(new[] { 3, 8 }, Enumerable.Range(1, 8).Where(n => version.Find(Key($"dr.dG[{n}]")).Equals(RawValue.FromBoolean(true))));
            Assert.Equal(new[] { 1, 3, 4 }, device.Requests.Select(r => r.Function).Distinct().OrderBy(f => f));
            Assert.Empty(device.Writes);

            ItemKey Key(string text) => relay.Items.Single(i => i.Key.ToString() == text).Key;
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

        private ReadOutcome ReadMeasured(string yaml, CancellationToken token = default(CancellationToken))
        {
            using (var session = DriveFixtures.Open(_device, description: DescriptionFixtures.ReadText(yaml).Value))
                return DeviceReader.ReadAll(session, ArchiveFixtures.Time, "1.0", null, token);
        }

        private static bool IsMeasured(ReceivedRequest request) => request.Register == 0x3000 || request.Register == 0x3001 ||
            request.Register >= DriveFixtures.MeasuredRegister && request.Register < 0x6000;

        /// <summary>For example "1 2 - 4": the values of the measured parameters, "-" for a reason, "." for nothing at all.</summary>
        private static string Measured(ValueVersion version, int count) => string.Join(" ", Enumerable.Range(0, count).Select(i => ArchiveFixtures.Key($"U9.{i:D2}"))
            .Select(k => version.Find(k)?.ToString() ?? (version.Unread.ContainsKey(k) ? "-" : ".")));

        private void AssertSettingsAreThere(ValueVersion version)
        {
            foreach (var item in DriveFixtures.Kept.Where(i => i.Access != Access.Write && i.Key.ToString() != "U0.02" && i.Key.ToString() != "F0.24"))
                Assert.Equal(DriveFixtures.Expected(_device, item), version.Find(item.Key));
        }

        [Theory]
        [InlineData(1, false)]
        [InlineData(16, false)]
        [InlineData(1, true)]
        public void MeasuredValuesAreReadLast(int distance, bool refusesJointReads)
        {
            _device.RefusesJointReads = refusesJointReads;
            var outcome = ReadMeasured(DriveFixtures.AddMeasured(_device, 6, distance));
            // Such a device also refuses the settings of several registers.
            Assert.Equal((ReadEnd.Finished, !refusesJointReads, "1 2 3 4 5 6"), (outcome.End, outcome.Version.IsComplete, Measured(outcome.Version, 6)));
            if (!refusesJointReads)
                AssertSettingsAreThere(outcome.Version);
            Assert.Equal(new[] { false, true }, _device.Requests.Select(IsMeasured).Where((m, i) => i == 0 || m != IsMeasured(_device.Requests[i - 1])));
        }

        [Theory]
        [InlineData(1, "1", "2", "1 - - 4 5 6")]
        [InlineData(16, "1", "2", "1 - - 4 5 6")]
        [InlineData(1, "", "0", "- 2 3 4 5 6")] // the first register of a block
        [InlineData(16, "", "0 1 2 4 5", "- - - 4 - -")]
        [InlineData(1, "", "0 1 2 3 4 5", "- - - - - -")]
        [InlineData(16, "", "0 1 2 3 4 5", "- - - - - -")]
        public void SilentMeasuredValuesCostNothingElse(int distance, string refused, string ignored, string expected)
        {
            int[] Registers(string text) => text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(t => DriveFixtures.MeasuredRegister + int.Parse(t) * distance).ToArray();
            var yaml = DriveFixtures.AddMeasured(_device, 6, distance);
            foreach (var register in Registers(refused))
                _device.Registers.Remove(register);
            _device.IgnoredRegisters.UnionWith(Registers(ignored));
            var outcome = ReadMeasured(yaml);
            var version = outcome.Version;
            Assert.Equal((ReadEnd.Finished, true, expected), (outcome.End, version.IsComplete, Measured(version, 6)));
            AssertSettingsAreThere(version);
            Assert.All(Registers(refused), r => Assert.Equal(UnreadReason.Rejected, version.Unread[ArchiveFixtures.Key($"U9.{(r - DriveFixtures.MeasuredRegister) / distance:D2}")]));
            Assert.All(Registers(ignored), r => Assert.Equal(UnreadReason.Timeout, version.Unread[ArchiveFixtures.Key($"U9.{(r - DriveFixtures.MeasuredRegister) / distance:D2}")]));
        }

        [Fact]
        public void ASecretRegisterIsNotAskedAgain()
        {
            var yaml = DriveFixtures.AddMeasured(_device, 5, 16).Replace("name: Measured 0, address: { modbus: { area: holding, register: 20480 } }, type: uint16, access: read, flags: [volatile]",
                "name: Measured 0, address: { modbus: { area: holding, register: 20480 } }, type: uint16, access: read, flags: [volatile, secret]");
            Assert.Contains("secret]", yaml.Split('\n').First(l => l.Contains("U9.00")));
            _device.IgnoredRegisters.UnionWith(Enumerable.Range(1, 4).Select(i => DriveFixtures.MeasuredRegister + i * 16));
            var outcome = ReadMeasured(yaml);
            Assert.Equal((ReadEnd.Finished, "1 - - - -"), (outcome.End, Measured(outcome.Version, 5)));
            Assert.Single(_device.Requests, r => r.Register == DriveFixtures.MeasuredRegister);
        }

        /// <summary>The device answers only a secret register, so nothing tells that it is still there.</summary>
        [Fact]
        public void WithoutARegisterToAskAgainTheDeviceIsLost()
        {
            string Parameter(int register, string access, string flag) => $"  - {{ id: \"P{register}\", name: P, address: {{ modbus: {{ area: holding, register: {register} }} }}, type: uint16, access: {access}, flags: [{flag}] }}\n";
            var yaml = WorkspaceFixtures.Yaml.Substring(0, WorkspaceFixtures.Yaml.IndexOf("groups:", StringComparison.Ordinal)).Replace("\r\n", "\n").Replace("\"B1\"", "\"P1\"") +
                       "parameters:\n" + Parameter(1, "read-write", "secret") + string.Concat(Enumerable.Range(2, 5).Select(i => Parameter(i * 16, "read", "volatile")));
            var read = DescriptionFixtures.ReadText(yaml);
            Assert.True(read.Value != null, DescriptionFixtures.Describe(read));
            var settings = new ModbusRtuConnection(9600, new SerialFrame('N', 1), 1);
            var device = new SimulatedDevice(settings) { Registers = { [1] = 7 } };
            device.IgnoredRegisters.UnionWith(Enumerable.Range(2, 5).Select(i => i * 16));
            using (var session = DriveFixtures.TryOpen(device, description: read.Value, attempt: ConnectionAttempt.Manual(read.Value.Interfaces[0], settings, DriveFixtures.Adapter)).Session)
            {
                var opened = device.Requests.Count;
                var outcome = DeviceReader.ReadAll(session, ArchiveFixtures.Time, "1");
                Assert.Equal((ReadEnd.DeviceLost, true), (outcome.End, outcome.Version.IsComplete));
                Assert.Equal(1 + 3 * 3, device.Requests.Count - opened);
            }
        }

        /// <summary>The check is only made for measured values: a device that is silent to three settings is lost.</summary>
        [Fact]
        public void ThreeSilentSettingsStillMeanALostDevice()
        {
            _device.IgnoresJointReads = true;
            _device.IgnoredRegisters.UnionWith(new[] { "F1.01", "F1.02", "F1.03" }.Select(k => ChangeFixtures.Register(k)));
            Assert.Equal(ReadEnd.DeviceLost, ReadAll().End);
            Assert.Equal(ChangeFixtures.Register("F1.03"), _device.Requests.Last().Register);
        }

        /// <summary>A measured parameter in the register of a password is not read with the password, but its register is just as secret.</summary>
        [Fact]
        public void ARegisterSharedWithASecretSettingStaysSecret()
        {
            var yaml = DriveFixtures.AddMeasured(_device, 1).Replace("register: 20480", "register: 0xF01B"); // F0.21
            using (var session = DriveFixtures.Open(_device, description: DescriptionFixtures.ReadText(yaml).Value))
            {
                Assert.Equal(0xABCD, DeviceReader.ReadAll(session, ArchiveFixtures.Time, "1.0").Version.Find(ArchiveFixtures.Key("U9.00")).Integer);
                Assert.DoesNotContain("AB CD", string.Join("\n", session.Frames.GetFrames().Select(e => e.ToString())));
            }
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
            Assert.Equal(Enumerable.Range(1, DriveFixtures.Drive.Items.Count), steps.Select(s => s.Done));
            Assert.All(steps, s => Assert.Equal(DriveFixtures.Drive.Items.Count, s.Total));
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

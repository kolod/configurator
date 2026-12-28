using System;
using System.IO;
using System.Linq;
using System.Text;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Problems;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    public class RestoreTests : TemporaryFolder
    {
        private readonly SimulatedDevice _device = ChangeFixtures.CreateLockable();
        private readonly ParameterArchive _archive;

        public RestoreTests()
        {
            using (var session = DriveFixtures.Open(_device))
                _archive = ParameterArchive.Create(ArchivePath, Encoding.UTF8.GetBytes(DescriptionFixtures.DeviceText("drive.yaml")),
                    ChangeFixtures.Backup(session)).Value;
        }

        private ChangeReport Restore(Action between = null, Decisions decisions = null, ParameterArchive archive = null,
            DeviceDescription description = null, params string[] include)
        {
            using (var session = DriveFixtures.Open(_device, description: description))
            {
                var plan = ChangeFixtures.PlanRestore(session, _archive.Versions[0], include);
                between?.Invoke();
                return ChangeExecutor.Execute(ChangeFixtures.Confirm(plan, decisions ?? ChangeFixtures.Decide()), archive ?? _archive);
            }
        }

        private void SetSome(params string[] keys)
        {
            foreach (var key in keys)
                DriveFixtures.Set(_device, key, 1);
        }

        [Fact]
        public void SavesACopyThenUnlocksWritesAndCommits()
        {
            SetSome("F1.01", "F1.02");
            var versionsAtUnlock = 0;
            var report = Restore(() => _device.OnWrite = (register, value) =>
            {
                if (register == 0xF063)
                    versionsAtUnlock = ParameterArchive.Open(ArchivePath).Value.Versions.Count;
                return value;
            });
            Assert.Equal((ChangeEnd.Finished, "F1.01=Written F1.02=Written"), (report.End, ChangeFixtures.Text(report)));
            Assert.Equal("F063 F101 F102 2000", ChangeFixtures.WrittenRegisters(_device));
            Assert.Equal((2, 2, true), (versionsAtUnlock, report.CopyNumber, report.IsRestartNeeded));
            Assert.Equal((StepsState.Done, StepsState.Done), (report.Unlock, report.Commit));
            Assert.Empty(report.Differences);
            Assert.Equal("All changes were carried out. Restart the device so that all changes take effect.", DeviceText.Get(report, "en"));

            var copy = ParameterArchive.Open(ArchivePath).Value.Versions.Last();
            Assert.Equal((ValueOrigin.BeforeRestore, ArchiveFixtures.Time.AddHours(1)), (copy.Origin, copy.Created));
            Assert.Equal(1, copy.Find(ArchiveFixtures.Key("F1.01")).Integer);
            Assert.Equal(2, report.Archive.Versions.Count);
        }

        [Fact]
        public void ScaleAndLimitsComeFirst()
        {
            DriveFixtures.Set(_device, "F0.06", 2);
            DriveFixtures.Set(_device, "F0.07", 6000);
            DriveFixtures.Set(_device, "F0.08", 5500);
            SetSome("F0.09", "F0.10");
            Assert.Equal(ChangeEnd.Finished, Restore().End);
            Assert.Equal("F063 F008 F009 F00A F00B F00C 2000", ChangeFixtures.WrittenRegisters(_device));
        }

        [Fact]
        public void WithoutACopyNothingIsWritten()
        {
            SetSome("F1.01");
            File.WriteAllText(ArchivePath + ".tmp", "another program is saving");
            var report = Restore();
            Assert.Equal((ChangeEnd.CopyFailed, null, StepsState.NotSent), (report.End, report.CopyNumber, report.Unlock));
            Assert.Equal(SaveFailure.TemporaryFileExists, ((ArchiveSaveException)report.CopyError).Failure);
            Assert.Empty(_device.Writes);
            Assert.Equal("F1.01=NotAttempted", ChangeFixtures.Text(report));
            Assert.Equal("Поточні значення не вдалося зберегти, тому нічого не записано. Інша програма саме зберігає архів, або від " +
                         $"попереднього збереження залишився файл {ArchivePath}.tmp.", DeviceText.Get(report, "uk"));
        }

        [Fact]
        public void ArchiveOfAnotherDeviceIsACopyThatFails()
        {
            SetSome("F1.01");
            var relay = DescriptionFixtures.Device("relay.yaml");
            var other = ParameterArchive.Create(Path.Combine(Folder, "relay.dpar"), ArchiveFixtures.RelayBytes, ArchiveFixtures.RelayVersion(relay)).Value;
            var report = Restore(archive: other);
            Assert.Equal((ChangeEnd.CopyFailed, ProblemCode.ForeignVersion), (report.End, report.CopyProblems.Single().Code));
            Assert.Contains("example.drive22", DeviceText.Get(report, "en"));
            Assert.Empty(_device.Writes);
        }

        [Fact]
        public void CopyMayBeDeclinedOnlyExplicitly()
        {
            SetSome("F1.01");
            using (var session = DriveFixtures.Open(_device))
            {
                var plan = ChangeFixtures.PlanRestore(session, _archive.Versions[0]);
                Assert.Equal(new[] { Decision.IncompleteCopyAccepted }, plan.Confirm(new Decisions { Passwords = ChangeFixtures.Decide().Passwords }).Missing);
                var requests = _device.Requests.Count;
                Assert.Throws<ArgumentException>(() => ChangeExecutor.Execute(ChangeFixtures.Confirm(plan, ChangeFixtures.Decide())));
                Assert.Equal(requests, _device.Requests.Count);

                var report = ChangeExecutor.Execute(ChangeFixtures.Confirm(plan, ChangeFixtures.Decide(true)));
                Assert.Equal((ChangeEnd.Finished, null), (report.End, report.CopyNumber));
            }

            Assert.Single(ParameterArchive.Open(ArchivePath).Value.Versions);
        }

        [Fact]
        public void ArchiveIsNotForSingleChanges()
        {
            using (var session = DriveFixtures.Open(_device))
            {
                var confirmation = ChangeFixtures.Confirm(ChangeFixtures.Plan(session, ("F1.01", 1)));
                Assert.Throws<ArgumentException>(() => ChangeExecutor.Execute(confirmation, _archive));
                var report = ChangeExecutor.Execute(confirmation);
                Assert.Equal((StepsState.NotNeeded, StepsState.NotNeeded, false), (report.Unlock, report.Commit, report.IsRestartNeeded));
            }

            Assert.Equal("F101", ChangeFixtures.WrittenRegisters(_device));
        }

        [Fact]
        public void ReplacementDeviceContinuesTheArchive()
        {
            SetSome("F1.01");
            _device.Registers[0xF002] = 0x5858;
            using (var session = DriveFixtures.Open(_device))
            {
                var plan = ChangeFixtures.PlanRestore(session, _archive.Versions[0]);
                var decisions = ChangeFixtures.Decide();
                Assert.Equal(new[] { Decision.OtherDeviceAccepted }, plan.Confirm(decisions).Missing);
                decisions.OtherDeviceAccepted = true;
                Assert.Equal(ChangeEnd.Finished, ChangeExecutor.Execute(ChangeFixtures.Confirm(plan, decisions), _archive).End);
            }

            Assert.Equal(new[] { "SN-0042", "XX-0042" }, ParameterArchive.Open(ArchivePath).Value.Versions.Select(v => v.Device.Serial));
        }

        [Fact]
        public void FailedUnlockingStopsBeforeTheFirstValue()
        {
            SetSome("F1.01");
            _device.ErrorRegister = 0x8001;
            _device.ErrorCode = 1;
            var report = Restore(() => _device.OnWrite = (register, value) => null);
            Assert.Equal((ChangeEnd.UnlockFailed, StepsState.Refused, StepsState.NotSent), (report.End, report.Unlock, report.Commit));
            Assert.Equal((1, 2), (report.StepAnswer.Code, report.CopyNumber));
            Assert.Equal("The device was not unlocked, so no parameter was written. The device refused the request: Wrong password (code 1).",
                DeviceText.Get(report, "en"));
            Assert.Equal("F063", ChangeFixtures.WrittenRegisters(_device));
            Assert.Equal("F1.01=NotAttempted", ChangeFixtures.Text(report));
            Assert.False(report.IsRestartNeeded);
        }

        [Fact]
        public void StopsAtTheTenthValueAndCanBeContinued()
        {
            var keys = new[] { "F1.01", "F1.02", "F1.03", "F1.05", "F1.06", "F1.07", "F1.10", "F1.11", "F1.13", "F1.14", "F1.15" };
            SetSome(keys);
            var report = Restore(() => _device.OnWrite = (register, value) => register == ChangeFixtures.Register("F1.14") ? (ushort?)null : value);
            Assert.Equal((ChangeEnd.WriteFailed, 9, "F1.14"), (report.End, report.Results.Count(r => r.State == WriteState.Written), report.StoppedAt.Key.ToString()));
            Assert.Equal(new[] { WriteState.Refused, WriteState.NotAttempted }, report.Results.Skip(9).Select(r => r.State));
            Assert.Equal((StepsState.NotSent, true), (report.Commit, report.IsRestartNeeded));
            Assert.DoesNotContain(_device.Writes, w => w.Register == 0x2000);

            using (var session = DriveFixtures.Open(_device))
                Assert.Equal("F1.14 F1.15", ChangeFixtures.Keys(ChangeFixtures.PlanRestore(session, _archive.Versions[0]).Writes));
        }

        [Fact]
        public void FinalComparisonFindsSideEffects()
        {
            DriveFixtures.Set(_device, "F0.06", 2);
            SetSome("F1.01");
            var report = Restore(() => _device.OnWrite = (register, value) =>
            {
                // The new unit changes a time that was right before, and later one that was just written.
                if (register == 0xF008)
                    DriveFixtures.Set(_device, "F0.11", 17);
                if (register == 0x2000)
                    DriveFixtures.Set(_device, "F1.01", 880);
                return value;
            });
            Assert.Equal((ChangeEnd.DifferencesFound, StepsState.Done), (report.End, report.Commit));
            Assert.Equal("F0.06=Written F1.01=Written", ChangeFixtures.Text(report));
            Assert.Equal("F0.11 171 17, F1.01 879 880", string.Join(", ", report.Differences.Select(d => $"{d.Key} {d.First} {d.Second}")));
        }

        [Fact]
        public void CommitThatIsNotAnsweredIsUnknown()
        {
            SetSome("F1.01");
            var report = Restore(() => _device.GetFault = (n, r) => r.Function == 6 && r.Register == 0x2000 ? Fault.Silent : null);
            Assert.Equal((ChangeEnd.CommitFailed, StepsState.Unknown), (report.End, report.Commit));
            Assert.Single(_device.Writes, w => w.Register == 0x2000);
        }

        [Fact]
        public void CommunicationSettingsFollowTheComparison()
        {
            SetSome("F1.01");
            DriveFixtures.Set(_device, "F0.23", 4);
            var report = Restore(include: new[] { "F0.23" });
            Assert.Equal((ChangeEnd.Finished, StepsState.Done, Reconnection.Later), (report.End, report.Commit, report.Reconnection));
            Assert.Equal("F063 F101 2000 F01D 2000", ChangeFixtures.WrittenRegisters(_device));
            var requests = _device.Requests;
            var first = requests.FindIndex(r => r.Function == 6 && r.Register == 0x2000);
            var speed = requests.FindIndex(r => r.Function == 6 && r.Register == 0xF01D);
            Assert.Contains(requests.Skip(first).Take(speed - first), r => r.Function == 3 && r.Register <= 0xF101 && r.Register + r.Value > 0xF101);
        }

        [Fact]
        public void LostConnectionLeavesTheLastCommitOut()
        {
            SetSome("F1.01");
            DriveFixtures.Set(_device, "F0.23", 4);
            Fault Lose(int number, ReceivedRequest request)
            {
                if (request.Function == 6 && request.Register == 0xF01D)
                    _device.Connection = new ModbusRtuConnection(9600, new SerialFrame('N', 1), 1);
                return null;
            }

            var report = Restore(() => _device.GetFault = Lose, include: new[] { "F0.23" });
            Assert.Equal("F1.01=Written F0.23=NotVerified", ChangeFixtures.Text(report));
            Assert.Equal((ChangeEnd.Finished, StepsState.OnlyBeforeCommunication, Reconnection.Now), (report.End, report.Commit, report.Reconnection));
        }

        [Fact]
        public void StepUsesTheByteOrderOfTheDescription()
        {
            SetSome("F1.01");
            var description = ChangeFixtures.Changed(("\ndevice:\n", "\nencoding: { byteOrder: little }\n\ndevice:\n"));
            using (var session = DriveFixtures.Open(_device, description: description))
                Assert.True(session.WriteStep(description.Restore.Commit[0], description.Restore.Commit[0].Value, default(System.Threading.CancellationToken)).IsAnswered);
            Assert.Equal(0x0100, _device.Registers[0x2000]);
        }
    }
}

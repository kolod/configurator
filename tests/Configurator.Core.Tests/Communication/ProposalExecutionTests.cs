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
    /// <summary>A confirmed proposal of an agent: first the copy, then the writes (FR-028, FR-032 and FR-033, SC-005 and SC-010 of feature 008).</summary>
    public class ProposalExecutionTests : TemporaryFolder
    {
        private static readonly (string Key, long Value)[] Changes = { ("F1.01", 100), ("F1.02", -5), ("F0.23", 4) };
        private static readonly byte[] Description = Encoding.UTF8.GetBytes(DescriptionFixtures.DeviceText("drive.yaml"));
        private readonly SimulatedDevice _device = ChangeFixtures.CreateLockable();

        private string NewPath => Path.Combine(Folder, "agent", "new.dpar");
        private ArchiveTarget NewFile => new ArchiveTarget(NewPath, Description);

        private ChangeReport Execute(ArchiveTarget target, Action between = null, CancellationToken token = default(CancellationToken),
            params (string Key, long Value)[] changes)
        {
            using (var session = DriveFixtures.Open(_device))
            {
                var plan = ChangeFixtures.PlanProposal(session, new[] { "F0.23" }, changes.Length == 0 ? Changes : changes);
                between?.Invoke();
                return ChangeExecutor.Execute(ChangeFixtures.Confirm(plan, new Decisions { IncompleteCopyAccepted = true }), target, token: token);
            }
        }

        [Fact]
        public void TheCopyIsInTheOpenFileBeforeTheFirstWrite()
        {
            ParameterArchive archive;
            using (var session = DriveFixtures.Open(_device))
                archive = ParameterArchive.Create(ArchivePath, Description, ChangeFixtures.Backup(session)).Value;
            var versions = new List<int>();
            var report = Execute(archive, () => _device.OnWrite = (register, value) =>
            {
                versions.Add(ParameterArchive.Open(ArchivePath).Value.Versions.Count);
                return value;
            });
            // Neither unlocked nor told to keep the values: that belongs to a restore.
            Assert.Equal((ChangeEnd.Finished, "F1.01=Written F1.02=Written F0.23=Written", "F101 F102 F01D"),
                (report.End, ChangeFixtures.Text(report), ChangeFixtures.WrittenRegisters(_device)));
            Assert.Equal(new[] { 2, 2, 2 }, versions);
            Assert.Equal((2, ArchivePath, true), (report.CopyNumber, report.Archive.Path, report.IsRestartNeeded));
            Assert.Equal("Claude Code", ParameterArchive.Open(ArchivePath).Value.Versions.Last().Agent);
        }

        [Fact]
        public void ANewFileIsMadeWithItsFolder()
        {
            var wasThere = false;
            var report = Execute(NewFile, () => _device.OnWrite = (register, value) =>
            {
                wasThere = File.Exists(NewPath);
                return value;
            });
            Assert.Equal((ChangeEnd.Finished, true, 1, NewPath), (report.End, wasThere, report.CopyNumber, report.Archive.Path));
            var saved = ParameterArchive.Open(NewPath).Value;
            Assert.Equal(Description, saved.DescriptionBytes);
            Assert.Equal((879, UnreadReason.Secret), (saved.Versions[0].Find(ArchiveFixtures.Key("F1.01")).Integer, saved.Versions[0].Unread[ArchiveFixtures.Key("F0.21")]));
        }

        /// <summary>A file is never replaced, and without a copy nothing is written.</summary>
        [Fact]
        public void WithoutACopyNothingIsWritten()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(NewPath));
            File.WriteAllText(NewPath, "of somebody");
            var report = Execute(NewFile);
            Assert.Equal((ChangeEnd.CopyFailed, SaveFailure.FileExists), (report.End, ((ArchiveSaveException)report.CopyError).Failure));
            Assert.Equal("of somebody", File.ReadAllText(NewPath));
            Assert.Equal((null, null, false), (report.CopyNumber, report.Archive, report.IsRestartNeeded));
            AssertNothingWritten(report);

            // The folder is a file.
            report = Execute(new ArchiveTarget(Path.Combine(NewPath, "x.dpar"), Description));
            Assert.Equal(ChangeEnd.CopyFailed, report.End);
            AssertNothingWritten(report);

            // The description of the file is another one.
            report = Execute(new ArchiveTarget(ArchivePath, ArchiveFixtures.RelayBytes));
            Assert.Equal((ChangeEnd.CopyFailed, false), (report.End, File.Exists(ArchivePath)));
            Assert.NotEmpty(report.CopyProblems);
            AssertNothingWritten(report);
        }

        [Theory]
        [InlineData("F1.01", ChangeEnd.ValuesChanged)] // a present value
        [InlineData("F0.02", ChangeEnd.DeviceChanged)] // the serial number
        public void AnotherValueOrDeviceStopsBeforeTheCopy(string key, ChangeEnd end)
        {
            var report = Execute(NewFile, () => _device.Registers[ChangeFixtures.Register(key)] = 0x5858);
            Assert.Equal(end, report.End);
            Assert.False(File.Exists(NewPath));
            AssertNothingWritten(report);
        }

        /// <summary>FR-016 to FR-034 of feature 002: the state is read again just before the write.</summary>
        [Fact]
        public void AStartedMotorStopsTheWrite()
        {
            var report = Execute(NewFile, () => DriveFixtures.Set(_device, "U0.00", 1), changes: ("F1.04", 5));
            Assert.Equal(ChangeEnd.ConditionFalse, report.End);
            AssertNothingWritten(report);
        }

        [Fact]
        public void TheFormerStateReturnsFromTheCopy()
        {
            var before = new Dictionary<int, ushort>(_device.Registers);
            Execute(NewFile);
            Assert.NotEqual(before[ChangeFixtures.Register("F1.01")], _device.Registers[ChangeFixtures.Register("F1.01")]);
            var archive = ParameterArchive.Open(NewPath).Value;
            using (var session = DriveFixtures.Open(_device))
                Assert.Equal(ChangeEnd.Finished,
                    ChangeExecutor.Execute(ChangeFixtures.Confirm(ChangeFixtures.PlanRestore(session, archive.Versions[0], "F0.23"), ChangeFixtures.Decide()), archive).End);
            before[0xF063] = _device.Registers[0xF063]; // the steps of the restore
            before[0x2000] = _device.Registers[0x2000];
            Assert.Equal(before.OrderBy(r => r.Key), _device.Registers.OrderBy(r => r.Key));
        }

        /// <summary>At each request: the line ends before it arrives, its answer is lost, or the person cancels.</summary>
        [Theory]
        [InlineData("removed")]
        [InlineData("silent")]
        [InlineData("cancelled")]
        public void NothingIsWrittenTwiceAndTheReportIsTrue(string way)
        {
            var atEnd = 0;
            for (var point = 1; ; point++)
            {
                var device = ChangeFixtures.CreateLockable();
                var before = new Dictionary<int, ushort>(device.Registers);
                var path = Path.Combine(Folder, way + point + ".dpar");
                using (var source = new CancellationTokenSource())
                using (var session = DriveFixtures.Open(device))
                {
                    var plan = ChangeFixtures.PlanProposal(session, new[] { "F0.23" }, Changes);
                    var first = device.Requests.Count;
                    if (way == "removed")
                        device.RemovedAfter = first + point;
                    else if (way == "silent")
                        device.GetFault = (n, r) => device.Requests.Count == first + point ? Fault.Silent : null;
                    else
                        device.OnRequest = number =>
                        {
                            if (number == first + point)
                                source.Cancel();
                        };
                    var report = ChangeExecutor.Execute(ChangeFixtures.Confirm(plan, new Decisions { IncompleteCopyAccepted = true }), new ArchiveTarget(path, Description),
                        token: source.Token);

                    Assert.All(device.Writes.GroupBy(w => w.Register), g => Assert.Single(g));
                    foreach (var result in report.Results)
                    {
                        var register = ChangeFixtures.Register(result.Write.Item.Key.ToString());
                        var isNew = device.Registers[register] == unchecked((ushort)result.Write.New.Integer);
                        if (result.State == WriteState.Written)
                            Assert.True(isNew, $"{way} {point}: {result.Write.Item.Key}");
                        if (result.State == WriteState.NotAttempted || result.State == WriteState.Refused)
                            Assert.Equal(before[register], device.Registers[register]);
                    }

                    // Whatever has been written, the values from before are in a file.
                    if (device.Writes.Any())
                        Assert.Equal(879, ParameterArchive.Open(path).Value.Versions.Single().Find(ArchiveFixtures.Key("F1.01")).Integer);
                    if (device.Requests.Count < first + point)
                        break;
                    atEnd = point;
                }
            }

            Assert.InRange(atEnd, 8, 200);
        }

        private void AssertNothingWritten(ChangeReport report)
        {
            Assert.Empty(_device.Writes);
            Assert.All(report.Results, r => Assert.Equal(WriteState.NotAttempted, r.State));
        }
    }
}

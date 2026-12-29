using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    public class RestoreRoundTripTests
    {
        private static bool IsRestorable(Item item) => item.Access == Access.ReadWrite && item.Flags == ItemFlags.None &&
            (item.Representation.Type == DataType.UInt16 || item.Representation.Type == DataType.Int16 || item.Representation.Type == DataType.Bits16);

        [Fact]
        public void EveryRestorableValueReturns()
        {
            var device = ChangeFixtures.CreateLockable();
            using (var session = DriveFixtures.Open(device))
            {
                var backup = ChangeFixtures.Backup(session);
                var restorable = DriveFixtures.Drive.Items.Where(IsRestorable).ToList();
                foreach (var item in restorable)
                    device.Registers[DriveFixtures.Address(item).Register] ^= 1;
                DriveFixtures.Set(device, "U0.01", 4711);

                var plan = ChangeFixtures.PlanRestore(session, backup);
                Assert.Equal(restorable.Count, plan.Writes.Count);
                Assert.True(restorable.Count > 300);
                var report = ChangeExecutor.Execute(ChangeFixtures.Confirm(plan, ChangeFixtures.Decide(true)));
                Assert.Equal((ChangeEnd.Finished, true), (report.End, report.Results.All(r => r.State == WriteState.Written)));
                var after = ChangeFixtures.Backup(session);
                Assert.Empty(VersionComparer.Compare(DriveFixtures.Drive, backup, after, ComparisonMode.Settings));
                Assert.Equal("U0.01", Assert.Single(VersionComparer.Compare(DriveFixtures.Drive, backup, after, ComparisonMode.Everything)).Key.ToString());
                // The output frequency is only measured, so it stays as it is.
                Assert.NotEqual(4711, backup.Find(ArchiveFixtures.Key("U0.01")).Integer);
                Assert.Equal(4711, after.Find(ArchiveFixtures.Key("U0.01")).Integer);
            }
        }

        [Theory]
        [InlineData("cancelled")]
        [InlineData("silent")]
        [InlineData("removed")]
        public void ReportAgreesWithTheDeviceWhereverItStops(string cause)
        {
            var changed = new[] { "F0.06", "F1.00", "F1.01", "F0.23" };
            var version = Backup();
            var total = int.MaxValue;
            for (var stop = 0; stop < total; stop++)
            {
                var device = ChangeFixtures.CreateLockable();
                foreach (var key in changed)
                    DriveFixtures.Set(device, key, 2);
                var before = new Dictionary<int, ushort>(device.Registers);
                using (var session = DriveFixtures.Open(device))
                using (var source = new CancellationTokenSource())
                {
                    var plan = ChangeFixtures.PlanRestore(session, version, "F0.23");
                    Assert.Equal("F0.06 F1.00 F1.01 F0.23", ChangeFixtures.Keys(plan.Writes));
                    var last = device.Requests.Count + stop;
                    if (stop > 0 && cause == "cancelled")
                        device.BeforeAnswer = n =>
                        {
                            if (n == last)
                                source.Cancel();
                        };
                    if (stop > 0 && cause == "silent")
                        device.GetFault = (n, r) => n >= last ? Fault.Silent : null;
                    if (stop > 0 && cause == "removed")
                        device.RemovedAfter = last;

                    var start = device.Requests.Count;
                    var report = ChangeExecutor.Execute(ChangeFixtures.Confirm(plan, ChangeFixtures.Decide(true)), token: source.Token);
                    if (stop == 0)
                    {
                        Assert.Equal(ChangeEnd.Finished, report.End);
                        total = device.Requests.Count - start;
                        Assert.True(total > 20);
                        continue;
                    }

                    // A device that falls silent at its last setting looks like one that has changed its connection.
                    if (report.End == ChangeEnd.Finished)
                        Assert.Equal(Reconnection.Now, report.Reconnection);
                    if (cause == "cancelled")
                        Assert.Equal((ChangeEnd.Cancelled, last), (report.End, device.Requests.Count));
                    Check(report, device, before);
                }
            }
        }

        private static ValueVersion Backup()
        {
            using (var session = DriveFixtures.Open(ChangeFixtures.CreateLockable()))
                return ChangeFixtures.Backup(session);
        }

        /// <param name="mayBeLost">A request may never have reached the device, although it was sent.</param>
        internal static void Check(ChangeReport report, SimulatedDevice device, Dictionary<int, ushort> before, bool mayBeLost = false)
        {
            foreach (var result in report.Results)
            {
                var register = DriveFixtures.Address(result.Write.Item).Register;
                CheckCount(result.State == WriteState.NotAttempted, result.State == WriteState.Unknown, register);
                if (result.State == WriteState.Written || result.State == WriteState.NotVerified)
                    Assert.Equal(result.Write.New.Integer, device.Registers[register]);
                if (result.State == WriteState.NotAttempted || result.State == WriteState.Refused)
                    Assert.Equal(before[register], device.Registers[register]);
            }

            var commits = device.Writes.Count(w => w.Register == 0x2000);
            if (report.Commit == StepsState.NotSent)
                Assert.Equal(0, commits);
            if (report.Commit == StepsState.Done || report.Commit == StepsState.OnlyBeforeCommunication)
                Assert.True(commits > 0 && device.Registers[0x2000] == 1);
            CheckCount(report.Unlock == StepsState.NotSent, report.Unlock != StepsState.Done, 0xF063);

            void CheckCount(bool isNotSent, bool isUnknown, int register)
            {
                var count = device.Writes.Count(w => w.Register == register);
                Assert.InRange(count, isNotSent || mayBeLost && isUnknown ? 0 : 1, isNotSent ? 0 : 1);
            }
        }
    }
}

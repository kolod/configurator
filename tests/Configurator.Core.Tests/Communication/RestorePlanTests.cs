using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    public class RestorePlanTests
    {
        private readonly SimulatedDevice _device = ChangeFixtures.CreateLockable();

        private static RawValue Raw(long value) => RawValue.FromInteger(value);

        private ValueVersion Backup()
        {
            using (var session = DriveFixtures.Open(_device))
                return ChangeFixtures.Backup(session);
        }

        private ChangePlan Plan(ValueVersion version, params string[] include) => Plan(version, null, include);

        private ChangePlan Plan(ValueVersion version, DeviceDescription description, params string[] include)
        {
            using (var session = DriveFixtures.Open(_device, description: description))
            {
                var plan = ChangeFixtures.PlanRestore(session, version, include);
                Assert.Empty(_device.Writes);
                return plan;
            }
        }

        private static string Reasons(ChangePlan plan) => string.Join(" ", plan.Exclusions.Select(e => $"{e.Key}={e.Reason}"));

        [Fact]
        public void ListsOnlyTheDifferences()
        {
            var version = Backup();
            DriveFixtures.Set(_device, "F1.01", 1);
            DriveFixtures.Set(_device, "F0.07", 6000);
            var plan = Plan(version);
            Assert.Equal("F0.07 F1.01", ChangeFixtures.Keys(plan.Writes));
            Assert.Equal(new long[] { 6000, 1 }, plan.Writes.Select(w => w.Present.Integer));
            Assert.Equal(new long[] { 5000, 879 }, plan.Writes.Select(w => w.New.Integer));
            Assert.Equal((ChangeKind.Restore, version.Values.Count - 2, version), (plan.Kind, plan.EqualCount, plan.Version));
            Assert.Equal("U0.02=ReadOnly F0.24=ReadOnly F0.99=Secret", Reasons(plan));
            Assert.Empty(plan.Blocks);
            // Both steps are shown before the confirmation.
            Assert.Equal(("Password", 1L), (plan.Unlock.Single().Ask.Get("en"), plan.Commit.Single().Value.Integer));
            Assert.Equal(new[] { Decision.IncompleteCopyAccepted, Decision.Passwords }, plan.NeededDecisions);
        }

        [Fact]
        public void EqualDeviceNeedsNoRestore() => Assert.Equal(new[] { BlockReason.NothingToWrite }, Plan(Backup()).Blocks);

        [Fact]
        public void EveryExclusionHasItsReason()
        {
            var description = ChangeFixtures.Changed(("name: \"Motor setting 6\"", "flags: [device-specific], name: \"Motor setting 6\""));
            var version = ChangeFixtures.With(Backup(), ("U0.01", Raw(77)), ("F0.00", Raw(23)), ("F0.13", Raw(5)), ("F0.20", Raw(1)),
                ("F0.21", Raw(5)), ("F0.22", Raw(2)), ("F1.01", null), ("F1.02", Raw(1)), ("F1.03", Raw(2000)), ("F1.06", Raw(3)),
                ("F1.07", Raw(4)), ("F7.77", Raw(1)));
            _device.Registers.Remove(ChangeFixtures.Register("F1.07"));
            var plan = Plan(version, description);
            Assert.Equal("F7.77=UnknownItem U0.01=Volatile U0.02=ReadOnly F0.00=ReadOnly F0.13=NotWritableByFunction06 F0.20=Dangerous " +
                         "F0.21=Secret F0.22=Communication F0.24=ReadOnly F0.99=Secret F1.01=NoValueInVersion F1.03=InvalidValue " +
                         "F1.06=DeviceSpecific F1.07=PresentValueUnknown", Reasons(plan));
            Assert.Equal("F1.02", ChangeFixtures.Keys(plan.Writes));
        }

        /// <summary>Also if the description allows it and the user names them.</summary>
        [Fact]
        public void MeasuredValuesAreNeverWritten()
        {
            var version = Backup();
            var writable = ChangeFixtures.Changed(("access: read, flags: [volatile]", "access: read-write, flags: [volatile]"));
            DriveFixtures.Set(_device, "U0.01", 4711);
            DriveFixtures.Set(_device, "F1.01", 1);
            using (var session = DriveFixtures.Open(_device, description: writable))
            {
                var plan = ChangeFixtures.PlanRestore(session, version, "U0.00", "U0.01");
                Assert.Equal("F1.01", ChangeFixtures.Keys(plan.Writes));
                // The other one is equal and is counted.
                Assert.Equal("U0.01=Volatile U0.02=ReadOnly F0.24=ReadOnly F0.99=Secret", Reasons(plan));
                Assert.Equal(version.Values.Count - 2, plan.EqualCount);
                Assert.Equal(4711, plan.Copy.Find(ArchiveFixtures.Key("U0.01")).Integer);
                Assert.Equal(ChangeEnd.Finished, ChangeFixtures.Execute(plan, ChangeFixtures.Decide(true)).End);
                Assert.Equal("F063 F101 2000", ChangeFixtures.WrittenRegisters(_device));
            }
        }

        [Fact]
        public void SilentMeasuredValuesDoNotPreventARestore()
        {
            var description = DescriptionFixtures.ReadText(DriveFixtures.AddMeasured(_device, 5, 16)).Value;
            using (var session = DriveFixtures.Open(_device, description: description))
            {
                var version = ChangeFixtures.Backup(session);
                Assert.Equal(1, version.Find(ArchiveFixtures.Key("U9.00")).Integer);
                _device.IgnoredRegisters.UnionWith(Enumerable.Range(0, 5).Select(i => DriveFixtures.MeasuredRegister + i * 16));
                DriveFixtures.Set(_device, "F1.01", 1);
                var plan = ChangeFixtures.PlanRestore(session, version);
                Assert.Equal((ReadEnd.Finished, "F1.01"), (plan.ReadEnd, ChangeFixtures.Keys(plan.Writes)));
                Assert.Empty(plan.Blocks);
                // The copy is as complete as one without measured values.
                Assert.Equal((true, UnreadReason.Timeout), (plan.Copy.IsComplete, plan.Copy.Unread[ArchiveFixtures.Key("U9.00")]));
                Assert.DoesNotContain(Decision.IncompleteCopyAccepted, plan.NeededDecisions);
                Assert.Equal(5, plan.Exclusions.Count(e => e.Reason == ExclusionReason.Volatile));
            }
        }

        [Fact]
        public void MarkedItemsNeedAnExplicitChoice()
        {
            var version = ChangeFixtures.With(Backup(), ("F0.20", Raw(1)), ("F0.21", Raw(5)), ("F0.22", Raw(2)), ("F0.00", Raw(23)));
            var plan = Plan(version, "F0.20", "F0.21", "F0.22", "F0.00");
            Assert.Equal("F0.20 F0.22", ChangeFixtures.Keys(plan.Writes));
            // A choice cannot open what is excluded always.
            Assert.Contains("F0.00=ReadOnly", Reasons(plan));
            Assert.Contains("F0.21=Secret", Reasons(plan));
        }

        [Fact]
        public void ValuesMayBeValidOnlyTogether()
        {
            var version = ChangeFixtures.With(Backup(), ("F0.07", Raw(10000)), ("F0.08", Raw(9000)));
            Assert.Equal("F0.07 F0.08", ChangeFixtures.Keys(Plan(version).Writes));
        }

        [Fact]
        public void ConditionsAreThoseAtTheTurnOfTheItem()
        {
            var vector = ChangeFixtures.With(Backup(), ("F2.01", Raw(5)));
            var other = ChangeFixtures.With(vector, ("F0.05", Raw(0)));
            var plan = Plan(other);
            Assert.Equal("F0.05", ChangeFixtures.Keys(plan.Writes));
            Assert.Contains("F2.01=ConditionNotMet", Reasons(plan));

            DriveFixtures.Set(_device, "F0.05", 0);
            Assert.Equal(new[] { PlannedCondition.True, PlannedCondition.FalseUntilWritten }, Plan(vector).Writes.Select(w => w.Condition));
        }

        [Fact]
        public void OtherRevisionIsAllowedAndOtherDescriptionBlocks()
        {
            var version = ChangeFixtures.With(Backup(), ("F1.01", Raw(1)));
            Assert.Empty(Plan(version, ChangeFixtures.Changed(("revision: 1\n", "revision: 2\n"))).Blocks);
            var requests = _device.Requests.Count;
            var plan = Plan(version, ChangeFixtures.Changed(("id: example.drive22", "id: example.drive37")));
            Assert.Equal(new[] { BlockReason.OtherDescription }, plan.Blocks);
            Assert.Empty(plan.Writes);
        }

        [Theory]
        [InlineData("22", "3.31", "SN-0042", null, null)]
        [InlineData("23", "3.31", "SN-0042", BlockReason.IdentityMismatch, null)]
        [InlineData("22", "3.30", "SN-0042", null, Decision.OtherDeviceAccepted)]
        [InlineData("22", "3.31", "SN-0001", null, Decision.OtherDeviceAccepted)]
        [InlineData(null, null, null, null, null)] // the rules of the description still recognise the device
        public void IdentityOfTheVersionIsCompared(string model, string firmware, string serial, BlockReason? block, Decision? decision)
        {
            var version = ChangeFixtures.With(Backup(), ("F1.01", Raw(1)));
            version = new ValueVersion(DriveFixtures.Drive, version.Created, version.Origin, "1", (Dictionary<ItemKey, RawValue>)version.Values,
                version.Unread, device: new DeviceIdentity(model, firmware, serial));
            var plan = Plan(version);
            Assert.Equal(block == null ? new BlockReason[0] : new[] { block.Value }, plan.Blocks);
            Assert.Equal(decision, plan.NeededDecisions.Where(d => d == Decision.OtherDeviceAccepted || d == Decision.ModelConfirmed)
                .Select(d => (Decision?)d).SingleOrDefault());
        }

        [Theory]
        [InlineData("F0.00", true)] // model and rule
        [InlineData("F0.02", false)] // the serial number is only shown
        public void IdentityThatCannotBeRead(string key, bool isNeeded)
        {
            var version = ChangeFixtures.With(Backup(), ("F1.01", Raw(1)));
            _device.Registers.Remove(ChangeFixtures.Register(key));
            var plan = Plan(version);
            Assert.Equal(isNeeded, plan.NeededDecisions.Contains(Decision.ModelConfirmed));
            Assert.DoesNotContain(Decision.OtherDeviceAccepted, plan.NeededDecisions);
            Assert.Contains(plan.Identity.Checks, c => c.State == IdentityState.Unknown);
        }

        [Fact]
        public void StepsThatFunction06CannotDoBlock()
        {
            var version = ChangeFixtures.With(Backup(), ("F1.01", Raw(1)));
            var unlock = ChangeFixtures.Changed(("{ parameter: \"F0.99\", ask", "{ address: { modbus: { area: holding, register: 0x3100 } }, type: uint32, ask"));
            Assert.Equal(new[] { BlockReason.UnlockNotPossible }, Plan(version, unlock).Blocks);
            var commit = ChangeFixtures.Changed(("area: holding, register: 0x2000 } }, type: uint16, value: 1", "area: coil, register: 0x2000 } }, type: bool, value: true"));
            Assert.Equal(new[] { BlockReason.CommitNotPossible }, Plan(version, commit).Blocks);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(2)]
        public void PasswordsMustFitTheSteps(int count)
        {
            var plan = Plan(ChangeFixtures.With(Backup(), ("F1.01", Raw(1))));
            var decisions = ChangeFixtures.Decide();
            Assert.Empty(plan.Confirm(decisions).Missing);
            decisions.Passwords = Enumerable.Repeat(Raw(1), count).ToList();
            Assert.Equal(new[] { Decision.Passwords }, plan.Confirm(decisions).Missing);
            decisions.Passwords = new[] { Raw(70000) };
            Assert.Equal(new[] { Decision.Passwords }, plan.Confirm(decisions).Missing);
        }
    }
}

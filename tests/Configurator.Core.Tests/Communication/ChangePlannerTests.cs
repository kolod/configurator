using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    public class ChangePlannerTests
    {
        private static readonly DeviceDescription Drive = DriveFixtures.Drive;

        private readonly SimulatedDevice _device = DriveFixtures.Create();

        private ChangePlan Plan(params (string Key, long Value)[] changes) => Plan(null, changes);

        private ChangePlan Plan(DeviceDescription description, params (string Key, long Value)[] changes)
        {
            using (var session = DriveFixtures.Open(_device, description: description))
            {
                var plan = ChangeFixtures.Plan(session, changes);
                Assert.Empty(_device.Writes);
                return plan;
            }
        }

        private static string Reasons(ChangePlan plan) => string.Join(" ", plan.Exclusions.Select(e => $"{e.Key}={e.Reason}"));

        [Fact]
        public void ShowsTheDeviceAndEveryDifference()
        {
            var plan = Plan(("F1.02", 886), ("F1.01", 100), ("F0.10", 200));
            Assert.Equal("F0.10 F1.01", ChangeFixtures.Keys(plan.Writes));
            Assert.Equal(new long[] { 164, 879 }, plan.Writes.Select(w => w.Present.Integer));
            Assert.Equal(new long[] { 200, 100 }, plan.Writes.Select(w => w.New.Integer));
            Assert.All(plan.Writes, w => Assert.Equal(PlannedCondition.None, w.Condition));
            Assert.Equal(1, plan.EqualCount);
            Assert.Empty(plan.Exclusions);
            Assert.Empty(plan.Blocks);
            Assert.Empty(plan.NeededDecisions);
            Assert.Equal((ChangeKind.Change, IdentityState.Match), (plan.Kind, plan.Identity.State));
            Assert.Equal(("22", "SN-0042"), (plan.Device.Model, plan.Device.Serial));
            Assert.Equal(1, ((ModbusRtuConnection)plan.Attempt.Settings).Address);
        }

        [Fact]
        public void AMeasuredValueIsRefusedAlsoIfItCouldBeWritten()
        {
            var writable = ChangeFixtures.Changed(("access: read, flags: [volatile]", "access: read-write, flags: [volatile]"));
            var plan = Plan(writable, ("U0.01", 1), ("F1.01", 1));
            Assert.Equal(("U0.01=Volatile", "F1.01"), (Reasons(plan), ChangeFixtures.Keys(plan.Writes)));
        }

        [Theory]
        [InlineData("F0.00", 1, ExclusionReason.ReadOnly)]
        [InlineData("U0.00", 1, ExclusionReason.ReadOnly)]
        [InlineData("F0.13", 1, ExclusionReason.NotWritableByFunction06)] // 32 bits
        [InlineData("F0.17", 1, ExclusionReason.NotWritableByFunction06)] // half of a register
        [InlineData("F7.77", 1, ExclusionReason.UnknownItem)]
        [InlineData("F1.01", 1001, ExclusionReason.InvalidValue)]
        [InlineData("F1.01", -1, ExclusionReason.InvalidValue)]
        [InlineData("F0.05", 7, ExclusionReason.InvalidValue)]
        [InlineData("F0.12", 25, ExclusionReason.InvalidValue)] // between two steps
        public void ExcludesWhatMayNotBeWritten(string key, long value, ExclusionReason reason)
        {
            var plan = Plan((key, value));
            Assert.Equal($"{key}={reason}", Reasons(plan));
            Assert.Empty(plan.Writes);
            Assert.Equal(new[] { BlockReason.NothingToWrite }, plan.Blocks);
        }

        [Fact]
        public void BitsAndFloatsAreExcluded()
        {
            using (var session = DriveFixtures.Open(_device))
            {
                var plan = ChangePlanner.PlanChanges(session, new Dictionary<ItemKey, RawValue>
                {
                    [ArchiveFixtures.Key("F0.14")] = RawValue.FromFloat(1), [ArchiveFixtures.Key("F0.15")] = RawValue.FromBoolean(true)
                });
                Assert.Equal("F0.14=NotWritableByFunction06 F0.15=NotWritableByFunction06", Reasons(plan));
            }
        }

        [Fact]
        public void InvalidValueKeepsItsReason()
        {
            var input = Plan(("F0.08", 6000)).Exclusions.Single().Input;
            Assert.Equal((ValueReason.AboveMaximum, 50m, "F0.07"), (input.Reason, input.Limit, input.RelatedItem.Key.ToString()));
        }

        [Fact]
        public void ItemWithoutPresentValueIsExcluded()
        {
            _device.Registers.Remove(ChangeFixtures.Register("F1.01"));
            var plan = Plan(("F1.01", 100), ("F1.02", 1));
            Assert.Equal("F1.01=PresentValueUnknown", Reasons(plan));
            Assert.Equal("F1.02", ChangeFixtures.Keys(plan.Writes));
        }

        [Fact]
        public void ValueWithUnknownLimitIsExcluded()
        {
            _device.Registers.Remove(ChangeFixtures.Register("F0.07"));
            var plan = Plan(("F0.08", 4000));
            Assert.Equal("F0.08=UndeterminedValue", Reasons(plan));
            Assert.Equal("F0.07", plan.Exclusions[0].Input.RelatedItem.Key.ToString());
        }

        [Fact]
        public void LimitsAreCheckedOverThePlannedValues()
        {
            Assert.Equal("F0.08=InvalidValue", Reasons(Plan(("F0.08", 9000))));
            var plan = Plan(("F0.08", 9000), ("F0.07", 10000));
            Assert.Empty(plan.Exclusions);
            Assert.Equal("F0.07 F0.08", ChangeFixtures.Keys(plan.Writes));
        }

        [Fact]
        public void ExcludedValueDoesNotServeAsALimit()
        {
            Assert.Equal("F0.07=InvalidValue F0.08=InvalidValue", Reasons(Plan(("F0.08", 9000), ("F0.07", 40000))));
        }

        [Fact]
        public void NewValuesAreShownWithTheScaleTheyWillHave()
        {
            var plan = Plan(("F0.06", 2), ("F0.10", 200));
            var converter = new ValueConverter(Drive);
            var write = plan.Writes.Single(w => w.Item.Key.ToString() == "F0.10");
            Assert.Equal(16.4m, converter.ToDisplay(write.Item, write.Present, plan.PresentValues).Number);
            Assert.Equal(2.00m, converter.ToDisplay(write.Item, write.New, plan.PlannedValues).Number);
        }

        [Fact]
        public void FalseConditionExcludesWithItsText()
        {
            DriveFixtures.Set(_device, "U0.00", 1);
            var plan = Plan(("F1.00", 10), ("F1.01", 100));
            Assert.Equal("F1.00=ConditionNotMet", Reasons(plan));
            Assert.Equal("Only while the drive is stopped", plan.Exclusions[0].Condition.Get("en"));
            Assert.Equal("F1.01", ChangeFixtures.Keys(plan.Writes));
        }

        [Fact]
        public void ConditionMayBecomeTrueByAnotherPlannedValue()
        {
            DriveFixtures.Set(_device, "F0.05", 0);
            Assert.Equal("F2.01=ConditionNotMet", Reasons(Plan(("F2.01", 5))));
            var plan = Plan(("F2.01", 5), ("F0.05", 1));
            Assert.Empty(plan.Exclusions);
            Assert.Equal(new[] { PlannedCondition.True, PlannedCondition.FalseUntilWritten }, plan.Writes.Select(w => w.Condition));
        }

        [Fact]
        public void ConditionMayBecomeFalseByAnotherPlannedValue()
        {
            // F0.05 is written first, and then F2.01 could not be written any more.
            var plan = Plan(("F2.01", 5), ("F0.05", 0));
            Assert.Equal("F2.01=ConditionNotMet", Reasons(plan));
            Assert.Equal("F0.05", ChangeFixtures.Keys(plan.Writes));
        }

        [Fact]
        public void UnknownConditionNeedsADecision()
        {
            _device.Registers.Remove(ChangeFixtures.Register("U0.00"));
            var plan = Plan(("F1.00", 10), ("F1.01", 100));
            Assert.Equal(new[] { PlannedCondition.Unknown, PlannedCondition.None }, plan.Writes.Select(w => w.Condition));
            Assert.Equal(new[] { Decision.UnknownConditionsAccepted }, plan.NeededDecisions);
            Assert.Equal("Only while the drive is stopped", plan.Writes[0].ConditionText.Get("en"));
        }

        [Theory]
        [InlineData("F0.00", 23)]
        [InlineData("F0.01", 500)] // above the firmware range
        public void KnownMismatchBlocks(string key, ushort value)
        {
            DriveFixtures.Set(_device, key, value);
            Assert.Equal(new[] { BlockReason.IdentityMismatch }, Plan(("F1.01", 100)).Blocks);
        }

        [Theory]
        [InlineData("F0.00", true)]
        [InlineData("F0.01", true)]
        [InlineData("F0.02", false)] // only the serial number
        public void UnknownIdentityNeedsADecision(string key, bool isNeeded)
        {
            _device.Registers.Remove(ChangeFixtures.Register(key));
            var plan = Plan(("F1.01", 100));
            Assert.Empty(plan.Blocks);
            Assert.Equal(isNeeded ? new[] { Decision.ModelConfirmed } : new Decision[0], plan.NeededDecisions);
        }

        [Fact]
        public void DeviceWithoutRulesNeedsADecision()
        {
            var description = ChangeFixtures.Changed(("  match: [ { parameter: \"F0.00\", equals: 22 } ]\n", "  probe: \"F0.00\"\n"));
            Assert.Equal(new[] { Decision.ModelConfirmed }, Plan(description, ("F1.01", 100)).NeededDecisions);
        }

        [Fact]
        public void BlocksWhileTheEchoModeIsUnknown()
        {
            // Nothing identifies this device and the password cannot be read, so nothing is ever answered.
            var description = ChangeFixtures.Changed(
                ("identification:\n  match: [ { parameter: \"F0.00\", equals: 22 } ]\n  model: \"F0.00\"\n  firmware: \"F0.01\"\n  serial: \"F0.02\"\n", "identification: none\n"),
                ("  firmware: { min: \"1.00\", max: \"4.99\" }\n", ""));
            var plan = Plan(description, ("F0.99", 5));
            Assert.Equal("F0.99", ChangeFixtures.Keys(plan.Writes));
            Assert.Null(plan.Writes[0].Present);
            Assert.Equal(new[] { BlockReason.EchoModeUnknown }, plan.Blocks);
        }

        [Fact]
        public void NamingAMarkedItemIsTheExplicitChoice()
        {
            var plan = Plan(("F0.20", 1), ("F0.21", 5), ("F0.22", 2), ("F1.01", 100), ("F0.19", 3));
            Assert.Empty(plan.Exclusions);
            Assert.Equal("F0.19 F0.20 F0.21 F1.01 F0.22", ChangeFixtures.Keys(plan.Writes)); // communication settings last
        }

        [Fact]
        public void InterruptedReadingBlocks()
        {
            using (var session = DriveFixtures.Open(_device))
            using (var source = new CancellationTokenSource())
            {
                var last = _device.Requests.Count;
                _device.BeforeAnswer = number =>
                {
                    if (number == last + 2)
                        source.Cancel();
                };
                var plan = ChangePlanner.PlanChanges(session, new Dictionary<ItemKey, RawValue>
                {
                    [ArchiveFixtures.Key("F1.01")] = RawValue.FromInteger(1), [ArchiveFixtures.Key("F9.01")] = RawValue.FromInteger(1)
                }, null, source.Token);
                Assert.Equal(last + 2, _device.Requests.Count);
                Assert.Equal((ReadEnd.Cancelled, true), (plan.ReadEnd, plan.Blocks.Contains(BlockReason.ReadingInterrupted)));
            }

            using (var session = DriveFixtures.Open(_device))
            {
                _device.RemovedAfter = _device.Requests.Count + 1;
                var plan = ChangeFixtures.Plan(session, ("F1.01", 1));
                Assert.Equal((ReadEnd.PortError, true), (plan.ReadEnd, plan.PortFailure != null));
                Assert.Contains(BlockReason.ReadingInterrupted, plan.Blocks);
            }
        }

        [Fact]
        public void MissingValueIsWrongUse()
        {
            using (var session = DriveFixtures.Open(_device))
                Assert.Throws<ArgumentException>(() => ChangePlanner.PlanChanges(session,
                    new Dictionary<ItemKey, RawValue> { [ArchiveFixtures.Key("F1.01")] = null }));
        }
    }
}

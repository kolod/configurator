using System;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    /// <summary>Changes that an agent proposes: what refuses them before a person is asked, and what the person sees (FR-026, FR-032 and FR-034 of feature 008).</summary>
    public class ProposalPlanTests
    {
        private readonly SimulatedDevice _device = ChangeFixtures.CreateLockable();

        private ProposalCheck Check(params (string Key, long Value)[] changes) => Check(null, changes);

        private ProposalCheck Check(DeviceDescription description, params (string Key, long Value)[] changes)
        {
            using (var session = DriveFixtures.Open(_device, description: description))
            {
                var check = ChangePlanner.CheckProposal(session, ChangeFixtures.Values(changes));
                Assert.Empty(_device.Writes);
                return check;
            }
        }

        private ChangePlan Plan(string[] include, params (string Key, long Value)[] changes) => Plan(null, include, changes);

        private ChangePlan Plan(DeviceDescription description, string[] include, params (string Key, long Value)[] changes)
        {
            using (var session = DriveFixtures.Open(_device, description: description))
            {
                var plan = ChangeFixtures.PlanProposal(session, include, changes);
                Assert.Empty(_device.Writes);
                return plan;
            }
        }

        [Fact]
        public void ValidChangesAreAcceptable()
        {
            var check = Check(("F1.01", 100), ("F1.02", -5));
            Assert.True(check.IsAcceptable);
            Assert.Equal((2, 0, ReadEnd.Finished), (check.WriteCount, check.Marked.Count, check.ReadEnd));
        }

        /// <summary>Nobody looks at a proposal at once, so it should not take a minute of the line.</summary>
        [Fact]
        public void TheCheckReadsOnlyWhatDecidesIt()
        {
            Check(("F1.01", 100));
            var requests = _device.Requests.Count;
            _device.Requests.Clear();
            Plan(new string[0], ("F1.01", 100));
            Assert.True(requests * 2 < _device.Requests.Count, requests + " of " + _device.Requests.Count);
        }

        [Fact]
        public void EveryReasonIsTold()
        {
            _device.Registers.Remove(ChangeFixtures.Register("F1.07"));
            DriveFixtures.Set(_device, "U0.00", 1); // running
            var writable = ChangeFixtures.Changed(("access: read, flags: [volatile]", "access: read-write, flags: [volatile]"));
            var check = Check(writable, ("F7.77", 1), ("U0.01", 1), ("F0.00", 23), ("F0.13", 5), ("F0.21", 5), ("F0.99", 5), ("F1.01", 100), ("F1.03", 2000),
                ("F1.04", 5), ("F1.07", 4));
            Assert.False(check.IsAcceptable);
            Assert.Equal("F7.77=UnknownItem U0.01=Volatile F0.00=ReadOnly F0.13=NotWritableByFunction06 F0.21=Secret F0.99=Secret F1.03=InvalidValue " +
                         "F1.04=ConditionNotMet F1.07=PresentValueUnknown", ChangeFixtures.Reasons(check.Exclusions));
        }

        [Fact]
        public void AnUnknownLimitMakesAValueUndetermined()
        {
            _device.Registers.Remove(ChangeFixtures.Register("F0.07"));
            Assert.Equal("F0.08=UndeterminedValue", ChangeFixtures.Reasons(Check(("F0.08", 4000)).Exclusions));
        }

        /// <summary>For a single change of the person, naming an item is choosing it. An agent chooses nothing.</summary>
        [Fact]
        public void NamingAMarkedItemIsNotChoosingIt()
        {
            var changes = new[] { ("F0.20", 1L), ("F0.22", 2L), ("F1.01", 100L) };
            var check = Check(changes);
            Assert.True(check.IsAcceptable);
            Assert.Equal("F0.20 F0.22", string.Join(" ", check.Marked.Select(i => i.Key)));

            var plan = Plan(new string[0], changes);
            Assert.Equal("F1.01", ChangeFixtures.Keys(plan.Writes));
            Assert.Equal("F0.20=Dangerous F0.22=Communication", ChangeFixtures.Reasons(plan.Exclusions));
            Assert.Equal(new long[] { 1, 2 }, plan.Exclusions.Select(e => plan.RequestedValues.Find(e.Key).Integer));

            var requests = _device.Requests.Count;
            var some = ChangePlanner.WithIncluded(plan, new[] { ArchiveFixtures.Key("F0.22") });
            Assert.Equal(("F1.01 F0.22", "F0.20=Dangerous", ChangeKind.Proposal), (ChangeFixtures.Keys(some.Writes), ChangeFixtures.Reasons(some.Exclusions), some.Kind));
            Assert.Same(plan.Copy, some.Copy);
            Assert.Equal(requests, _device.Requests.Count);
        }

        /// <summary>The value of a marked item is checked on arrival, although it is not chosen.</summary>
        [Fact]
        public void AWrongValueOfAMarkedItemRefusesToo() => Assert.Equal("F0.22=InvalidValue", ChangeFixtures.Reasons(Check(("F0.22", 999)).Exclusions));

        [Fact]
        public void ASecretItemIsRefusedOnArrivalAndNeverPlanned()
        {
            var secret = ChangeFixtures.Changed(("flags: [secret] }\n  - { id: \"F0.22\"", "flags: [secret, dangerous] }\n  - { id: \"F0.22\""));
            foreach (var description in new[] { null, secret })
            {
                Assert.Equal("F0.21=Secret", ChangeFixtures.Reasons(Check(description, ("F0.21", 5)).Exclusions));
                var plan = Plan(description, new[] { "F0.21", "F0.99" }, ("F0.21", 5), ("F0.99", 7), ("F1.01", 100));
                Assert.Equal(("F1.01", "F0.21=Secret F0.99=Secret"), (ChangeFixtures.Keys(plan.Writes), ChangeFixtures.Reasons(plan.Exclusions)));
            }

            // Also if it has this value already, because that would tell the value.
            Assert.Equal("F0.21=Secret", ChangeFixtures.Reasons(Check(("F0.21", 0xABCD)).Exclusions));
        }

        /// <summary>What is not in the copy cannot be restored (FR-034). For a single change of the person it is allowed.</summary>
        [Fact]
        public void AnItemThatCannotBeReadIsNotChanged()
        {
            var description = ChangeFixtures.Changed(("name: \"Motor setting 6\"", "name: \"Motor setting 6\", visibleIf: running"),
                ("type: uint16, unit: \"%\", min: 0, max: 1000, access: read-write }\n  - { id: \"F1.07\"", "type: uint16, unit: \"%\", min: 0, max: 1000, access: write }\n  - { id: \"F1.07\""));
            Assert.Equal(Access.Write, description.Find(ArchiveFixtures.Key("F1.06")).Access);
            Assert.Equal("F1.06=PresentValueUnknown", ChangeFixtures.Reasons(Check(description, ("F1.06", 5)).Exclusions));
            var plan = Plan(description, new[] { "F1.06" }, ("F1.06", 5));
            Assert.Equal(("", "F1.06=PresentValueUnknown"), (ChangeFixtures.Keys(plan.Writes), ChangeFixtures.Reasons(plan.Exclusions)));
            Assert.Equal(new[] { BlockReason.NothingToWrite }, plan.Blocks);
        }

        [Fact]
        public void NothingToChangeIsRefused()
        {
            var check = Check(("F0.07", 5000), ("F0.22", 1));
            Assert.Equal((false, 0), (check.IsAcceptable, check.Exclusions.Count));
            Assert.Equal(new[] { BlockReason.NothingToWrite }, check.Blocks);
            // One of them is enough.
            Assert.True(Check(("F0.07", 5000), ("F1.01", 100)).IsAcceptable);
            var plan = Plan(new string[0], ("F0.07", 5000), ("F0.22", 1), ("F1.01", 100));
            Assert.Equal((2, 0), (plan.EqualCount, plan.Exclusions.Count));
        }

        [Fact]
        public void AnotherModelIsRefused()
        {
            DriveFixtures.Set(_device, "F0.00", 23);
            var check = Check(("F1.01", 100));
            Assert.False(check.IsAcceptable);
            Assert.Equal(new[] { BlockReason.IdentityMismatch }, check.Blocks);
        }

        [Fact]
        public void AnInterruptedReadingIsRefused()
        {
            using (var session = DriveFixtures.Open(_device))
            {
                _device.GetFault = (n, r) => Fault.Silent;
                var check = ChangePlanner.CheckProposal(session, ChangeFixtures.Values(("F1.01", 100)));
                Assert.False(check.IsAcceptable);
                Assert.Contains(BlockReason.ReadingInterrupted, check.Blocks);
                Assert.Contains(BlockReason.ReadingInterrupted, ChangeFixtures.PlanProposal(session, ("F1.01", 100)).Blocks);
            }
        }

        [Fact]
        public void TheCopyHasEverythingAndTheNameOfTheAgent()
        {
            var plan = Plan(new string[0], ("F1.01", 100));
            Assert.Equal((ChangeKind.Proposal, ValueOrigin.BeforeRestore, "Claude Code", "1.0", ArchiveFixtures.Time.AddHours(1)),
                (plan.Kind, plan.Copy.Origin, plan.Copy.Agent, plan.Copy.Program, plan.Copy.Created));
            Assert.All(DriveFixtures.Drive.Items, i => Assert.True(plan.Copy.Find(i.Key) != null || plan.Copy.Unread.ContainsKey(i.Key), i.Key.ToString()));
            Assert.Equal(plan.Writes.Single().Present, plan.Copy.Find(ArchiveFixtures.Key("F1.01")));
            Assert.Null(plan.Version);
            // The unlocking steps belong to a restore only.
            Assert.Equal((0, 0, 0), (plan.Unlock.Count, plan.Commit.Count, plan.Compared.Count));
        }

        [Fact]
        public void TheCopyCannotBeDeclined()
        {
            var changes = ("F1.01", 100L);
            using (var session = DriveFixtures.Open(_device))
            {
                var plan = ChangeFixtures.PlanProposal(session, changes);
                Assert.Equal(new[] { Decision.IncompleteCopyAccepted }, plan.NeededDecisions);
                // To decline it does not answer the question about what is missing.
                Assert.Equal(new[] { Decision.IncompleteCopyAccepted }, plan.Confirm(new Decisions { CopyDeclined = true }).Missing);
                var confirmation = plan.Confirm(new Decisions { CopyDeclined = true, IncompleteCopyAccepted = true }).Confirmation;
                Assert.False(confirmation.IsCopyDeclined);
                var requests = _device.Requests.Count;
                Assert.Throws<ArgumentException>(() => ChangeExecutor.Execute(confirmation));
                Assert.Equal(requests, _device.Requests.Count);
            }

            using (var session = DriveFixtures.Open(_device, description: ChangeFixtures.Readable))
                Assert.Empty(ChangeFixtures.PlanProposal(session, changes).NeededDecisions);
        }

        [Fact]
        public void LaterChangeOfTheListHasNoEffect()
        {
            using (var session = DriveFixtures.Open(_device))
            {
                var values = ChangeFixtures.Values(("F1.01", 100));
                var plan = ChangePlanner.PlanProposal(session, values, null, ArchiveFixtures.Time, "1.0");
                values.Add(ArchiveFixtures.Key("F1.02"), RawValue.FromInteger(1));
                Assert.Equal("F1.01", ChangeFixtures.Keys(ChangePlanner.WithIncluded(plan, null).Writes));
                Assert.Null(plan.Copy.Agent);
            }
        }
    }
}

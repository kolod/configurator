using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    /// <summary>Short ways to plan and carry out changes of the fictional converter.</summary>
    internal static class ChangeFixtures
    {
        public static ChangePlan Plan(DeviceSession session, params (string Key, long Value)[] changes) =>
            ChangePlanner.PlanChanges(session, changes.ToDictionary(c => ArchiveFixtures.Key(c.Key), c => RawValue.FromInteger(c.Value)));

        public static Confirmation Confirm(ChangePlan plan, Decisions decisions = null)
        {
            var result = plan.Confirm(decisions);
            Assert.Empty(result.Missing);
            return result.Confirmation;
        }

        public static ChangeReport Execute(ChangePlan plan, Decisions decisions = null, CancellationToken token = default(CancellationToken)) =>
            ChangeExecutor.Execute(Confirm(plan, decisions), token: token);

        /// <summary>The whole device as a version, as if it had been saved.</summary>
        public static ValueVersion Backup(DeviceSession session) => DeviceReader.ReadAll(session, ArchiveFixtures.Time, "1.0").Version;

        /// <summary>A version with some values replaced; a null removes the value.</summary>
        public static ValueVersion With(ValueVersion version, params (string Key, RawValue Value)[] changes)
        {
            var values = version.Values.ToDictionary(v => v.Key, v => v.Value);
            foreach (var (key, value) in changes)
            {
                values.Remove(ArchiveFixtures.Key(key));
                if (value != null)
                    values.Add(ArchiveFixtures.Key(key), value);
            }

            return new ValueVersion(DriveFixtures.Drive, version.Created, version.Origin, version.Program, values,
                version.Unread.Where(u => !values.ContainsKey(u.Key)).ToDictionary(u => u.Key, u => u.Value), device: version.Device);
        }

        public static ChangePlan PlanRestore(DeviceSession session, ValueVersion version, params string[] include) =>
            ChangePlanner.PlanRestore(session, version, ArchiveFixtures.Time.AddHours(1), "1.0", include.Select(ArchiveFixtures.Key));

        public static Dictionary<ItemKey, RawValue> Values(params (string Key, long Value)[] changes) =>
            changes.ToDictionary(c => ArchiveFixtures.Key(c.Key), c => RawValue.FromInteger(c.Value));

        /// <summary>As an agent proposes it, without a choice of the person.</summary>
        public static ChangePlan PlanProposal(DeviceSession session, params (string Key, long Value)[] changes) =>
            PlanProposal(session, new string[0], changes);

        /// <param name="include">What the person has chosen.</param>
        public static ChangePlan PlanProposal(DeviceSession session, string[] include, params (string Key, long Value)[] changes) =>
            ChangePlanner.PlanProposal(session, Values(changes), "Claude Code", ArchiveFixtures.Time.AddHours(1), "1.0", include.Select(ArchiveFixtures.Key));

        public static string Reasons(IEnumerable<Exclusion> exclusions) => string.Join(" ", exclusions.Select(e => $"{e.Key}={e.Reason}"));

        /// <summary>The fictional converter without the parameters that this program cannot read, so that a copy is complete.</summary>
        public static DeviceDescription Readable { get; } = DescriptionFixtures.ReadText(DriveFixtures.AddMeasured(DriveFixtures.Create(), 0)).Value;

        /// <summary>What the fictional converter asks for.</summary>
        public static Decisions Decide(bool copyDeclined = false) => new Decisions
        {
            IncompleteCopyAccepted = !copyDeclined, CopyDeclined = copyDeclined, Passwords = new[] { RawValue.FromInteger(Password) }
        };

        public const int Password = 0x5A7E;

        /// <summary>A device that can also be unlocked and told to keep its values.</summary>
        public static SimulatedDevice CreateLockable(VirtualClock clock = null)
        {
            var device = DriveFixtures.Create(clock: clock);
            device.Registers[0xF063] = 0;
            device.Registers[0x2000] = 0;
            return device;
        }

        /// <summary>The drive with a changed text of its description.</summary>
        public static DeviceDescription Changed(params (string Old, string New)[] replacements)
        {
            var text = DescriptionFixtures.DeviceText("drive.yaml").Replace("\r\n", "\n");
            foreach (var (old, value) in replacements)
            {
                Assert.Contains(old, text);
                text = text.Replace(old, value);
            }

            var result = DescriptionFixtures.ReadText(text);
            Assert.True(result.Value != null, string.Join("; ", result.Problems.Select(p => p.Code.ToString())));
            return result.Value;
        }

        public static int Register(string key) => DriveFixtures.Address(DriveFixtures.Drive.Find(key)).Register;

        public static string Keys(IEnumerable<PlannedWrite> writes) => string.Join(" ", writes.Select(w => w.Item.Key));

        /// <summary>For example "F1.01=Written F1.02=NotAttempted".</summary>
        public static string Text(ChangeReport report) => string.Join(" ", report.Results.Select(r => $"{r.Write.Item.Key}={r.State}"));

        public static string WrittenRegisters(SimulatedDevice device) => string.Join(" ", device.Writes.Select(w => w.Register.ToString("X4")));
    }
}

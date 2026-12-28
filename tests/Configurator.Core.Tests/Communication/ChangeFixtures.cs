using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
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
            ChangeExecutor.Execute(Confirm(plan, decisions), null, token);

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

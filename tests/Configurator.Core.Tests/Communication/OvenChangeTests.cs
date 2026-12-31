using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    /// <summary>Writing over the OVEN protocol (story 2 of feature 005).</summary>
    public class OvenChangeTests
    {
        private const string Setpoint = "C.SP[1]";

        private static readonly byte[] New = { 0x16, 0x0E };

        private readonly SimulatedOvenDevice _device = OvenFixtures.Create();

        /// <summary>Plans, lets something happen, and executes. The second change shows whether the operation goes on.</summary>
        private ChangeReport Run(Action between)
        {
            using (var session = OvenFixtures.Open(_device))
            {
                var plan = OvenFixtures.Plan(session, (Setpoint, RawValue.FromDecimal(155.0m)), ("HYSt[1]", RawValue.FromDecimal(0.7m)));
                between?.Invoke();
                return ChangeFixtures.Execute(plan);
            }
        }

        private static IEnumerable<OvenRequest> Requests(SimulatedDevice device) => device.Requests.Cast<OvenRequest>();

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void WritesTheDecimalPointAndReadsBack(bool damages)
        {
            _device.DamagesAnswers = damages;
            var report = Run(null);
            Assert.Equal((ChangeEnd.Finished, "C.SP[1]=Written HYSt[1]=Written"), (report.End, ChangeFixtures.Text(report)));
            Assert.Equal("155.0", report.Results[0].ReadBack.ToString());
            Assert.Equal(new[] { New, new byte[] { 0x10, 7 } }, Requests(_device).Where(r => r.IsWrite).Select(r => r.Data));
            Assert.Equal(new[] { New, new byte[] { 0x17 } }, new[] { _device.Get("C.SP"), _device.Get("HYSt") });
            foreach (var write in Requests(_device).Where(r => r.IsWrite).ToList())
            {
                var next = Requests(_device).ElementAt(_device.Requests.IndexOf(write) + 1);
                Assert.Equal((write.Address, write.Code, false), (next.Address, next.Code, next.IsWrite));
            }
        }

        [Theory]
        [InlineData("damaged", "other", WriteState.Different)]
        [InlineData("damaged", "other point", WriteState.Different)]
        [InlineData("damaged", "no value", WriteState.Unknown)]
        [InlineData("intact", "other", WriteState.Different)]
        [InlineData("intact", "no value", WriteState.Unknown)]
        [InlineData("silent", "equal", WriteState.Written)]
        [InlineData("silent", "other", WriteState.Different)]
        [InlineData("silent", "no value", WriteState.Unknown)]
        [InlineData("wrong", "equal", WriteState.Written)]
        [InlineData("wrong", "other", WriteState.Different)]
        [InlineData("refused", "other", WriteState.Refused)]
        [InlineData("late", "equal", WriteState.Written)]
        [InlineData("late", "other", WriteState.Different)]
        [InlineData("echo", "other", WriteState.Different)]
        public void ResultFollowsWhatTheDeviceHolds(string answer, string held, WriteState expected)
        {
            var delays = answer == "late" ? new[] { 200, 280, 300, 320, 340, 400, 500, 700 } : new[] { 0 };
            foreach (var delay in delays)
            {
                var device = OvenFixtures.Create();
                device.HasEcho = answer == "echo";
                var code = SimulatedOvenDevice.GetCode("C.SP");
                var isWritten = false;
                using (var session = OvenFixtures.Open(device))
                {
                    var plan = OvenFixtures.Plan(session, (Setpoint, RawValue.FromDecimal(155.0m)), ("HYSt[1]", RawValue.FromDecimal(0.7m)));
                    device.DamagesAnswers = answer == "damaged";
                    device.OnOvenWrite = data => !data.SequenceEqual(New) ? data : held == "other" ? new byte[] { 0x15 } : held == "other point" ? new byte[] { 0x20 + 6, 0x0E } : data;
                    device.GetFault = (n, r) =>
                    {
                        var request = (OvenRequest)r;
                        if (request.Code != code || request.Address != 0)
                            return null;
                        if (!request.IsWrite)
                            return isWritten && held == "no value" ? Fault.Silent : null;
                        isWritten = true;
                        return answer == "silent" || answer == "echo" ? Fault.Silent
                            : answer == "wrong" ? new Fault { Change = a => SimulatedOvenDevice.Frame(0, code, 0x15) }
                            : answer == "refused" ? new Fault { Change = a => SimulatedOvenDevice.Frame(0, 0x0233, 0x26) }
                            : new Fault { DelayMs = delay };
                    };
                    var report = ChangeFixtures.Execute(plan);
                    var result = report.Results[0];
                    Assert.True(expected == result.State, $"{delay}: {result.State}");
                    Assert.Equal(expected == WriteState.Written ? WriteState.Written : WriteState.NotAttempted, report.Results[1].State);
                    Assert.Equal(expected == WriteState.Written ? ChangeEnd.Finished : ChangeEnd.WriteFailed, report.End);
                    Assert.Single(Requests(device), r => r.IsWrite && r.Code == code); // never repeated
                    if (answer == "refused")
                        Assert.Equal(0x26, result.Answer.Code);
                }
            }
        }

        [Fact]
        public void EveryRestorableValueReturns()
        {
            var device = OvenFixtures.Create(out var values);
            using (var session = OvenFixtures.Open(device))
            {
                var backup = OvenFixtures.ReadAll(session).Version;
                var writable = OvenFixtures.Controller.Items.Where(i => i.Access == Access.ReadWrite).ToList();
                Assert.True(writable.Count > 200);
                // The same number with another decimal point counts as a change, too.
                foreach (var item in writable)
                {
                    var address = OvenFixtures.Address(item);
                    var stored = device.Get(address.Name, address.Index);
                    var isNumber = item.Representation.Type == DataType.Decimal;
                    if (isNumber)
                        stored = stored.Select((b, i) => i == 0 ? (byte)(b ^ 0x10) : b).ToArray();
                    else
                        stored = new[] { (byte)(stored[0] ^ 1) }.Concat(stored.Skip(1)).ToArray();
                    device.Set(address.Name, address.Index, isNumber, stored);
                }

                var plan = ChangePlanner.PlanRestore(session, backup, ArchiveFixtures.Time.AddHours(1), "1.0", new ItemKey[0]);
                Assert.Equal(writable.Count, plan.Writes.Count);
                var report = ChangeExecutor.Execute(ChangeFixtures.Confirm(plan, new Decisions { CopyDeclined = true, IncompleteCopyAccepted = true }));
                Assert.True(report.Results.All(r => r.State == WriteState.Written), ChangeFixtures.Text(report));
                Assert.Equal((ChangeEnd.Finished, true), (report.End, report.IsCompared));
                Assert.Equal(writable.Count, device.Writes.Count());
                var after = OvenFixtures.ReadAll(session).Version;
                Assert.Empty(VersionComparer.Compare(OvenFixtures.Controller, backup, after, ComparisonMode.Everything));
                Assert.Equal(values.OrderBy(v => v.Key.ToString()), after.Values.OrderBy(v => v.Key.ToString()));
            }
        }
    }
}

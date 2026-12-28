using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Modbus;
using Configurator.Core.Tests.Archives;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    public class ChangeExecutorTests
    {
        private readonly SimulatedDevice _device = DriveFixtures.Create();

        /// <summary>Plans, lets something happen, and executes.</summary>
        private ChangeReport Run(Action between, params (string Key, long Value)[] changes)
        {
            using (var session = DriveFixtures.Open(_device))
            {
                var plan = ChangeFixtures.Plan(session, changes);
                between?.Invoke();
                return ChangeFixtures.Execute(plan);
            }
        }

        private static Fault SilentWrite(int number, ReceivedRequest request) => request.Function == 6 ? Fault.Silent : null;

        [Fact]
        public void WritesAndReadsBack()
        {
            var report = Run(null, ("F1.01", 100), ("F1.02", 0xFFFF - 0x10000));
            Assert.Equal("F1.01=Written F1.02=Written", ChangeFixtures.Text(report));
            Assert.Equal((ChangeEnd.Finished, null, Reconnection.NotNeeded), (report.End, report.StoppedAt, report.Reconnection));
            Assert.Equal(new long[] { 100, -1 }, report.Results.Select(r => r.ReadBack.Integer));
            Assert.Equal((100, 0xFFFF), (_device.Registers[0xF101], _device.Registers[0xF102]));
            Assert.Equal("F101 F102", ChangeFixtures.WrittenRegisters(_device));
            // Every write is followed by reading the same register.
            foreach (var write in _device.Writes)
                Assert.Equal((3, write.Register, 1), Describe(_device.Requests[_device.Requests.IndexOf(write) + 1]));
        }

        private static (int, int, int) Describe(ReceivedRequest request) => (request.Function, request.Register, request.Value);

        // Every row of research R-11 with a value that can be read. The second change shows whether the operation goes on.
        [Theory]
        [InlineData("accepted, equal", WriteState.Written)]
        [InlineData("accepted, other", WriteState.Different)]
        [InlineData("accepted, no value", WriteState.Unknown)]
        [InlineData("accepted, value refused", WriteState.Unknown)]
        [InlineData("exception", WriteState.Refused)]
        [InlineData("error answer", WriteState.Refused)]
        [InlineData("silent, equal", WriteState.Written)]
        [InlineData("silent, other", WriteState.Different)]
        [InlineData("silent, no value", WriteState.Unknown)]
        [InlineData("other answer, equal", WriteState.Unknown)]
        [InlineData("other answer, other", WriteState.Unknown)]
        public void ResultFollowsAnswerAndReadBack(string behaviour, WriteState expected)
        {
            var (answer, value) = (behaviour.Split(',')[0], behaviour.Split(',').Last().Trim());
            var report = Run(() =>
            {
                if (answer == "error answer")
                    _device.ErrorRegister = 0x8001;
                if (answer == "silent")
                    _device.GetFault = SilentWrite;
                if (answer == "other answer")
                    _device.GetFault = (n, r) => r.Function != 6 ? null : new Fault { Change = a => SimulatedDevice.Seal(new byte[] { a[0], 6, a[2], a[3], 0x12, 0x34 }) };
                _device.OnWrite = (register, sent) =>
                {
                    if (register != 0xF101)
                        return sent;
                    if (value == "no value")
                        _device.IgnoredRegisters.Add(register);
                    if (answer == "exception" || answer == "error answer")
                        return null;
                    return value == "other" ? (ushort)101 : sent;
                };
                if (value == "value refused")
                    _device.BeforeAnswer = n =>
                    {
                        if (_device.Requests[n - 2].Function == 6)
                            _device.Registers.Remove(0xF101);
                    };
            }, ("F1.01", 100), ("F1.02", 1));

            var result = report.Results[0];
            Assert.Equal(expected, result.State);
            var isWritten = expected == WriteState.Written;
            Assert.Equal(isWritten ? WriteState.Written : WriteState.NotAttempted, report.Results[1].State);
            Assert.Equal(isWritten ? 2 : 1, _device.Writes.Count()); // never repeated
            Assert.Equal(isWritten ? ChangeEnd.Finished : ChangeEnd.WriteFailed, report.End);
            Assert.Equal(isWritten ? null : "F1.01", report.StoppedAt?.Key.ToString());
            Assert.Equal(value == "equal" ? 100 : value == "other" ? 101 : (long?)null, result.ReadBack?.Integer);
            if (expected == WriteState.Refused)
            {
                Assert.Equal((answer == "exception" ? 2 : 6, answer == "error answer"), (result.Answer.Code, result.Answer.IsDescribedCode));
                Assert.Equal(6, _device.Requests.Last().Function); // no read back
            }

            if (answer == "other answer")
                Assert.Equal(new byte[] { 0x12, 0x34 }, result.Answer.Answer.Skip(4).Take(2));
        }

        [Theory]
        [InlineData(false, WriteState.NotVerified)]
        [InlineData(true, WriteState.Unknown)]
        public void WriteOnlyItemIsNotVerified(bool isSilent, WriteState expected)
        {
            _device.Registers[0xF063] = 0;
            var report = Run(() => _device.GetFault = (n, r) => isSilent ? SilentWrite(n, r) : null, ("F0.99", 1234), ("F1.01", 100));
            Assert.Equal(expected, report.Results[0].State);
            Assert.Equal(isSilent ? WriteState.NotAttempted : WriteState.Written, report.Results[1].State);
            Assert.DoesNotContain(_device.Requests, r => r.Function == 3 && r.Register <= 0xF063 && r.Register + r.Value > 0xF063);
        }

        [Fact]
        public void EchoOfTheAdapterIsNotAnAnswer()
        {
            _device.HasEcho = true;
            var report = Run(() =>
            {
                _device.GetFault = SilentWrite;
                _device.OnWrite = (register, value) => _device.Registers[register];
            }, ("F1.01", 100));
            Assert.Equal("F1.01=Different", ChangeFixtures.Text(report));
        }

        [Fact]
        public void StopsAtTheFirstFailureWithAFullReport()
        {
            var report = Run(() => _device.OnWrite = (register, value) => register == 0xF103 ? (ushort?)null : value,
                ("F1.01", 1), ("F1.02", 2), ("F1.03", 3), ("F1.05", 5), ("F1.06", 6));
            Assert.Equal("F1.01=Written F1.02=Written F1.03=Refused F1.05=NotAttempted F1.06=NotAttempted", ChangeFixtures.Text(report));
            Assert.Equal("F101 F102 F103", ChangeFixtures.WrittenRegisters(_device));
        }

        [Theory]
        [InlineData(true, ChangeEnd.ConditionFalse)]
        [InlineData(false, ChangeEnd.ConditionUnknown)]
        public void StateOfTheEquipmentIsReadBeforeEveryWrite(bool isStarted, ChangeEnd expected)
        {
            var report = Run(() => _device.BeforeAnswer = n =>
            {
                if (_device.Writes.Count() < 3)
                    return;
                if (isStarted)
                    DriveFixtures.Set(_device, "U0.00", 1);
                else
                    _device.Registers.Remove(ChangeFixtures.Register("U0.00"));
            }, ("F1.00", 1), ("F1.04", 4), ("F1.08", 8), ("F1.12", 12), ("F1.13", 13));
            Assert.Equal("F1.00=Written F1.04=Written F1.08=Written F1.12=NotAttempted F1.13=NotAttempted", ChangeFixtures.Text(report));
            Assert.Equal((expected, "F1.12"), (report.End, report.StoppedAt.Key.ToString()));
            Assert.Equal("Only while the drive is stopped", report.Condition.Get("en"));
            Assert.Equal(3, _device.Writes.Count());
        }

        [Fact]
        public void AcceptedUnknownConditionStillStopsWhenItIsFalse()
        {
            _device.Registers.Remove(ChangeFixtures.Register("U0.00"));
            using (var session = DriveFixtures.Open(_device))
            {
                var decisions = new Decisions { UnknownConditionsAccepted = new[] { ArchiveFixtures.Key("F1.00"), ArchiveFixtures.Key("F1.04") } };
                Assert.Equal(ChangeEnd.Finished, ChangeFixtures.Execute(ChangeFixtures.Plan(session, ("F1.00", 1)), decisions).End);
                var plan = ChangeFixtures.Plan(session, ("F1.04", 1));
                DriveFixtures.Set(_device, "U0.00", 2);
                Assert.Equal((ChangeEnd.ConditionFalse, "F1.04=NotAttempted"), (Do(plan, decisions, out var text), text));
            }
        }

        private static ChangeEnd Do(ChangePlan plan, Decisions decisions, out string text)
        {
            var report = ChangeFixtures.Execute(plan, decisions);
            text = ChangeFixtures.Text(report);
            return report.End;
        }

        [Fact]
        public void AcceptanceCountsOnlyForConditionsThatWereUnknown()
        {
            using (var session = DriveFixtures.Open(_device))
            {
                var plan = ChangeFixtures.Plan(session, ("F1.00", 1)); // the state is readable here
                _device.Registers.Remove(ChangeFixtures.Register("U0.00"));
                var report = ChangeFixtures.Execute(plan, new Decisions { UnknownConditionsAccepted = new[] { ArchiveFixtures.Key("F1.00") } });
                Assert.Equal(ChangeEnd.ConditionUnknown, report.End);
                Assert.Empty(_device.Writes);
            }
        }

        [Fact]
        public void ConditionThatAnotherChangeMakesTrue()
        {
            DriveFixtures.Set(_device, "F0.05", 0);
            Assert.Equal("F0.05=Written F2.01=Written", ChangeFixtures.Text(Run(null, ("F2.01", 5), ("F0.05", 1))));
        }

        [Theory]
        [InlineData("F1.01", 7, ChangeEnd.ValuesChanged, "F1.01")]
        [InlineData("F0.07", 6000, ChangeEnd.ValuesChanged, "F0.07")] // the limit of a planned value
        [InlineData("F0.00", 23, ChangeEnd.DeviceChanged, null)]
        [InlineData("F0.01", 332, ChangeEnd.DeviceChanged, null)]
        [InlineData("F0.02", 0x5858, ChangeEnd.DeviceChanged, null)] // another serial number
        public void ChangeSinceThePlanStopsBeforeWriting(string key, ushort value, ChangeEnd expected, string stoppedAt)
        {
            var report = Run(() => DriveFixtures.Set(_device, key, value), ("F1.01", 100), ("F0.08", 4000));
            Assert.Equal((expected, stoppedAt), (report.End, report.StoppedAt?.Key.ToString()));
            Assert.Equal("F0.08=NotAttempted F1.01=NotAttempted", ChangeFixtures.Text(report));
            Assert.Empty(_device.Writes);
        }

        [Fact]
        public void ValueThatCannotBeReadAnyMoreStopsBeforeWriting()
        {
            var report = Run(() => _device.Registers.Remove(0xF101), ("F1.01", 100));
            Assert.Equal(ChangeEnd.ValuesChanged, report.End);
            Assert.Empty(_device.Writes);
        }

        [Fact]
        public void LostDeviceStopsBeforeWriting()
        {
            Assert.Equal(ChangeEnd.DeviceLost, Run(() => _device.GetFault = (n, r) => Fault.Silent, ("F1.01", 100)).End);
            Assert.Empty(_device.Writes);
        }

        [Fact]
        public void OrderAndPausesOfTheDescriptionAreKept()
        {
            var description = ChangeFixtures.Changed(("pauseAfterMs: 20 ", "pauseAfterMs: 700 "));
            using (var session = DriveFixtures.Open(_device, description: description))
                ChangeFixtures.Execute(ChangeFixtures.Plan(session, ("F1.01", 100), ("F0.10", 20), ("F0.09", 100), ("F0.08", 5100), ("F0.07", 6000), ("F0.06", 0), ("F0.05", 0)));
            Assert.Equal("F008 F009 F00A F007 F00B F00C F101", ChangeFixtures.WrittenRegisters(_device));
            var write = _device.Writes.Single(w => w.Register == 0xF00C);
            var next = _device.Requests[_device.Requests.IndexOf(write) + 1];
            Assert.InRange((next.Time - write.Time).TotalMilliseconds, 700, 800);
        }

        [Fact]
        public void CancellationTakesEffectBeforeAnyRequest()
        {
            var changes = new[] { ("F1.00", 1L), ("F1.01", 2L), ("F0.10", 3L) };
            var before = DriveFixtures.Create().Registers;
            var total = int.MaxValue;
            for (var n = 1; n <= total; n++)
            {
                var device = DriveFixtures.Create();
                using (var session = DriveFixtures.Open(device))
                using (var source = new CancellationTokenSource())
                {
                    var plan = ChangeFixtures.Plan(session, changes);
                    var start = device.Requests.Count;
                    if (n == 1)
                    {
                        ChangeFixtures.Execute(plan);
                        total = device.Requests.Count - start;
                        Assert.True(total > 8);
                        continue;
                    }

                    // During request n - 1, so before request n.
                    var cancelled = TimeSpan.Zero;
                    device.BeforeAnswer = number =>
                    {
                        if (number != start + n - 1)
                            return;
                        source.Cancel();
                        cancelled = device.Clock.Elapsed;
                    };
                    var report = ChangeFixtures.Execute(plan, token: source.Token);
                    Assert.Equal(ChangeEnd.Cancelled, report.End);
                    Assert.Equal(start + n - 1, device.Requests.Count);
                    Assert.True(device.Clock.Elapsed - cancelled < TimeSpan.FromSeconds(2));
                    var isWriteLast = device.Requests.Last().Function == 6;
                    Assert.Equal(isWriteLast ? 1 : 0, report.Results.Count(r => r.State == WriteState.Unknown));
                    foreach (var result in report.Results.Where(r => r.State != WriteState.Unknown))
                    {
                        var register = DriveFixtures.Address(result.Write.Item).Register;
                        Assert.Equal(result.State == WriteState.Written ? result.Write.New.Integer : before[register], device.Registers[register]);
                    }
                }
            }
        }

        [Fact]
        public void CancellationEndsAPause()
        {
            var description = ChangeFixtures.Changed(("pauseAfterMs: 20 ", "pauseAfterMs: 30000 "));
            using (var session = DriveFixtures.Open(_device, description: description))
            using (var source = new CancellationTokenSource())
            {
                var plan = ChangeFixtures.Plan(session, ("F0.10", 200));
                _device.OnWrite = (register, value) =>
                {
                    source.Cancel();
                    return value;
                };
                var start = _device.Clock.Elapsed;
                var report = ChangeFixtures.Execute(plan, token: source.Token);
                Assert.Equal((ChangeEnd.Cancelled, WriteState.Unknown), (report.End, report.Results[0].State));
                Assert.True(_device.Clock.Elapsed - start < TimeSpan.FromSeconds(2));
            }
        }

        [Fact]
        public void RemovedAdapterMakesTheResultUnknown()
        {
            var report = Run(() => _device.BeforeAnswer = n =>
            {
                if (_device.Requests[n - 1].Function == 6)
                    _device.RemovedAfter = n;
            }, ("F1.01", 100), ("F1.02", 1));
            Assert.Equal("F1.01=Unknown F1.02=NotAttempted", ChangeFixtures.Text(report));
            Assert.Equal((ChangeEnd.PortError, true, 0), (report.End, report.PortFailure != null, _device.OpenPorts));
        }

        [Fact]
        public void ReportAgreesWithTheDeviceOnABadLine()
        {
            var states = new HashSet<WriteState>();
            for (var seed = 0; seed < 400; seed++)
            {
                var random = new Random(seed);
                var device = DriveFixtures.Create();
                device.HasEcho = seed % 3 == 0;
                using (var session = DriveFixtures.Open(device))
                {
                    var plan = ChangeFixtures.Plan(session, ("F1.00", 1), ("F1.01", 2), ("F1.02", 3), ("F1.04", 4), ("F1.05", 5));
                    var before = new Dictionary<int, ushort>(device.Registers);
                    device.OnWrite = (register, value) => random.Next(12) == 0 ? (ushort?)null : random.Next(12) == 0 ? before[register] : value;
                    device.GetFault = (n, r) => CreateFault(random);
                    foreach (var result in ChangeFixtures.Execute(plan).Results)
                    {
                        states.Add(result.State);
                        var register = DriveFixtures.Address(result.Write.Item).Register;
                        if (result.State == WriteState.Written)
                            Assert.Equal(result.Write.New.Integer, device.Registers[register]);
                        if (result.State == WriteState.NotAttempted || result.State == WriteState.Refused || result.State == WriteState.Different)
                            Assert.Equal(before[register], device.Registers[register]);
                        Assert.Equal(result.State == WriteState.NotAttempted ? 0 : 1, device.Writes.Count(w => w.Register == register));
                    }
                }
            }

            Assert.Equal(5, states.Count); // all but "not verified"
        }

        private static Fault CreateFault(Random random)
        {
            switch (random.Next(12))
            {
                case 0:
                    return Fault.Silent;
                case 1:
                    return new Fault { DelayMs = random.Next(900) };
                case 2:
                    return new Fault { Before = Enumerable.Range(0, random.Next(1, 9)).Select(i => (byte)random.Next(256)).ToArray() };
                case 3:
                    var (position, bit) = (random.Next(7), 1 << random.Next(8));
                    return new Fault { Change = a => a.Select((b, i) => i == position ? (byte)(b ^ bit) : b).ToArray() };
                case 4:
                    var length = random.Next(1, 5);
                    return new Fault { Change = a => a.Take(length).ToArray() };
                default:
                    return null;
            }
        }

        [Fact]
        public void SecretValuesAreHiddenInTheRecord()
        {
            using (var session = DriveFixtures.Open(_device))
            {
                Assert.Equal(ChangeEnd.Finished, ChangeFixtures.Execute(ChangeFixtures.Plan(session, ("F0.21", 0x7E57))).End);
                Assert.DoesNotContain(session.Frames.GetFrames(), f => f.ToString().Replace(" ", "").Contains("7E57"));
            }
        }

        [Fact]
        public void ReportsProgress()
        {
            var seen = new List<string>();
            using (var session = DriveFixtures.Open(_device))
                ChangeExecutor.Execute(ChangeFixtures.Confirm(ChangeFixtures.Plan(session, ("F1.01", 100), ("F1.02", 1))), progress: new Progress(seen));
            Assert.Equal(new[] { "1/2 F1.01", "2/2 F1.02" }, seen);
        }

        private sealed class Progress : IProgress<OperationProgress>
        {
            private readonly List<string> _seen;

            public Progress(List<string> seen) => _seen = seen;

            public void Report(OperationProgress value) => _seen.Add($"{value.Done}/{value.Total} {value.Item.Key}");
        }
    }
}

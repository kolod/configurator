using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Modbus;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Communication;
using Xunit;
using static Configurator.Core.Tests.Routing.TestRouter;

namespace Configurator.Core.Tests.Routing
{
    /// <summary>What a write has done is never told wrongly, wherever the network breaks (FR-011, FR-012, SC-004).</summary>
    public class CutConnectionTests
    {
        private static readonly string[] Changed = { "F0.06", "F1.00", "F1.01", "F0.23" };

        // Without signs of life the messages can be counted.
        private static RouteTimes CreateQuietTimes()
        {
            var times = CreateTimes();
            times.Alive = times.Loss = TimeSpan.FromMinutes(5);
            return times;
        }

        private static DeviceSession Open(RouteConnection main)
        {
            var attempt = ConnectionAttempt.Manual(DriveFixtures.Drive.Interfaces[0], DriveFixtures.Settings, main.Adapters[0]);
            var result = DeviceSession.Open(DriveFixtures.Drive, attempt, null, CancellationToken.None, main.OpenLine, new SkippingClock());
            Assert.True(result.Failure == null, result.Failure?.PortFailure?.ToString());
            return result.Session;
        }

        [Theory]
        [InlineData("before", RouteDirection.Calls)]
        [InlineData("after", RouteDirection.Calls)]
        [InlineData("before", RouteDirection.Waits)]
        [InlineData("after", RouteDirection.Waits)]
        public void ReportAgreesWithTheDeviceWhereverTheConnectionBreaks(string place, RouteDirection direction)
        {
            ValueVersion version;
            using (var session = DriveFixtures.Open(ChangeFixtures.CreateLockable()))
                version = ChangeFixtures.Backup(session);

            SimulatedDevice device = null;
            var clock = new VirtualClock();
            var times = CreateQuietTimes();
            // How long the main program waits after each cut. Enough here, because the clock of the simulated line stands still at rest.
            times.Validity = TimeSpan.FromMilliseconds(50);
            using (var router = new TestRouter((a, s) => device.OpenLine(a, s), new[] { DriveFixtures.Adapter }, clock, times, direction: direction, hasNetwork: true))
            {
                var total = int.MaxValue;
                var unknown = 0;
                for (var stop = 0; stop <= total; stop++)
                {
                    device = ChangeFixtures.CreateLockable(clock);
                    foreach (var key in Changed)
                        DriveFixtures.Set(device, key, 2);
                    var before = new Dictionary<int, ushort>(device.Registers);
                    using (var main = router.Connect())
                    using (var session = Open(main))
                    {
                        var plan = ChangeFixtures.PlanRestore(session, version, "F0.23");
                        Assert.Equal("F0.06 F1.00 F1.01 F0.23", ChangeFixtures.Keys(plan.Writes));
                        var start = router.Network.Count;
                        var last = start + stop;
                        if (stop > 0)
                            router.Network.Rule = p => (p.CutsBefore, p.CutsAfter) = (p.Number == last && place == "before", p.Number == last && place == "after");
                        var report = ChangeFixtures.Execute(plan, ChangeFixtures.Decide(true));
                        var writes = device.Writes.Count();
                        router.Network.Rule = p => { };
                        if (stop == 0)
                        {
                            Assert.Equal(ChangeEnd.Finished, report.End);
                            total = router.Network.Count - start;
                            Assert.True(total > 40);
                        }
                        // The answer to the last message may still get through.
                        else if (stop < total - 1 || place == "before")
                        {
                            // As with a direct connection, silence after the last setting looks like a change of the connection.
                            if (report.End == ChangeEnd.Finished)
                                Assert.Equal(Reconnection.Now, report.Reconnection);
                            Assert.Equal(PortFailureKind.ConnectionLost, main.Failure?.Kind);
                            unknown += report.Results.Count(r => r.State == WriteState.Unknown);
                            // Never a refusal or a success without the word of the device.
                            Assert.All(report.Results, r => Assert.Contains(r.State, new[] { WriteState.NotAttempted, WriteState.Written, WriteState.Unknown }));
                        }

                        main.Dispose();
                        router.WaitForEnd();
                        Assert.Equal(writes, device.Writes.Count());
                        RestoreRoundTripTests.Check(report, device, before, stop > 0);
                    }
                }

                // For each of the four values the write, its answer, the reading of the new value and its answer.
                Assert.InRange(unknown, 12, 16);
            }
        }

        /// <summary>What was held up in the network comes when the report has been told already.</summary>
        [Theory]
        [InlineData(false, RouteDirection.Calls)]
        [InlineData(true, RouteDirection.Calls)]
        [InlineData(false, RouteDirection.Waits)]
        [InlineData(true, RouteDirection.Waits)]
        public async Task AWriteThatIsHeldUpIsNotSentLater(bool isCut, RouteDirection direction)
        {
            var lines = new SimulatedLines();
            lines.AddDrive(lines.Add(DriveFixtures.Adapter), DriveFixtures.Settings);
            var times = CreateTimes();
            times.Validity = TimeSpan.FromMilliseconds(700);
            // The clock of the router has to go on by itself here.
            using (var router = new TestRouter((a, s) => new SerialLine(lines.Open(a.Port, s), SystemClock.Instance, s), lines.Adapters, SystemClock.Instance, times, direction: direction, hasNetwork: true))
            using (var main = router.Connect())
            {
                var line = main.OpenLine(main.Adapters[0], DriveFixtures.Settings);
                router.Network.Hold();
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var exchange = Run(() => line.Exchange(Request(ModbusFrame.Write(1, 0xF007, 5)), CancellationToken.None));
                if (isCut)
                {
                    await Task.Delay(100);
                    router.Network.CutMain();
                }

                var result = await exchange;
                Assert.Equal((LineStatus.PortFailed, PortFailureKind.ConnectionLost), (result.Status, result.Failure.Kind));
                Assert.True(watch.Elapsed >= times.Validity);
                Assert.NotNull(result.SentAt);
                router.Network.Release();
                router.WaitForEnd();
                Assert.Empty(lines.Requests);
            }
        }

        /// <summary>SC-006, at rest and during a request; both sides notice it.</summary>
        [Theory]
        [InlineData(false, RouteDirection.Calls)]
        [InlineData(true, RouteDirection.Calls)]
        [InlineData(false, RouteDirection.Waits)]
        [InlineData(true, RouteDirection.Waits)]
        public async Task ANetworkThatStandsStillIsNoticed(bool isBusy, RouteDirection direction)
        {
            Assert.InRange((RouteTimes.Default.Loss + RouteTimes.Default.Network).TotalSeconds, 5, 10);
            var times = CreateTimes();
            times.Loss = TimeSpan.FromSeconds(1);
            var busy = new BusyLine();
            using (var router = new TestRouter((a, s) => busy, new[] { DriveFixtures.Adapter }, SystemClock.Instance, times, direction: direction, hasNetwork: true))
            using (var main = router.Connect())
            {
                var lost = new TaskCompletionSource<PortFailure>();
                main.Lost += c => lost.SetResult(c.Failure);
                var line = main.OpenLine(main.Adapters[0], DriveFixtures.Settings);
                var exchange = isBusy ? Run(() => line.Exchange(TestRouter.Read(), CancellationToken.None)) : null;
                if (isBusy)
                    Wait(() => busy.IsAsked.IsSet);
                await Task.Delay(1500);
                Assert.Null(main.Failure);

                router.Network.Hold();
                Assert.Same(lost.Task, await Task.WhenAny(lost.Task, Task.Delay(5000)));
                Assert.Equal(PortFailureKind.ConnectionLost, (await lost.Task).Kind);
                busy.CanAnswer.Set();
                router.WaitForEnd(TimeSpan.FromSeconds(5));
                Assert.False(busy.IsOpen);
                if (isBusy)
                    Assert.Equal(PortFailureKind.ConnectionLost, (await exchange).Failure.Kind);
            }
        }

        /// <summary>FR-014: one side does not depend on the other one, whose end of the connection may never arrive.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void EachSideNoticesTheSilenceByItself(bool isMain)
        {
            var (quick, slow) = (CreateTimes(), CreateTimes());
            (quick.Loss, slow.Loss) = (TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(5));
            using (var router = new TestRouter((a, s) => new BusyLine(), new[] { DriveFixtures.Adapter }, SystemClock.Instance, isMain ? slow : quick, hasNetwork: true))
            using (var main = router.Connect(times: isMain ? quick : slow))
            {
                router.Network.Hold();
                if (isMain)
                    Wait(() => main.Failure?.Kind == PortFailureKind.ConnectionLost, TimeSpan.FromSeconds(5));
                else
                    router.WaitForEnd(TimeSpan.FromSeconds(5));
            }
        }

        /// <summary>FR-013: the router works, but does not tell what became of a request.</summary>
        [Theory]
        [InlineData(RouteDirection.Calls)]
        [InlineData(RouteDirection.Waits)]
        public async Task ARouterThatNeverTellsTheResultIsALostConnection(RouteDirection direction)
        {
            var times = CreateTimes();
            times.Validity = TimeSpan.FromMilliseconds(500);
            var busy = new BusyLine();
            using (var router = new TestRouter((a, s) => busy, new[] { DriveFixtures.Adapter }, SystemClock.Instance, times, direction: direction, hasNetwork: true))
            using (var main = router.Connect())
            {
                try
                {
                    var line = main.OpenLine(main.Adapters[0], DriveFixtures.Settings);
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    var exchange = Run(() => line.Exchange(TestRouter.Read(), CancellationToken.None));
                    Assert.Same(exchange, await Task.WhenAny(exchange, Task.Delay(TimeSpan.FromSeconds(20))));
                    var result = await exchange;
                    Assert.Equal((LineStatus.PortFailed, PortFailureKind.ConnectionLost), (result.Status, result.Failure.Kind));
                    // Validity, the time of the device and of the network: not earlier, because the answer could still come.
                    Assert.InRange(watch.Elapsed.TotalSeconds, 1.8, 6);
                    Assert.Equal(PortFailureKind.ConnectionLost, main.Failure.Kind);
                }
                finally
                {
                    // The router waits for its line at the end, also after a failure.
                    busy.CanAnswer.Set();
                }
            }
        }

        /// <summary>Repeated readings and a lost connection: the program does not go on asking.</summary>
        [Theory]
        [InlineData(RouteDirection.Calls)]
        [InlineData(RouteDirection.Waits)]
        public void ReadingEndsWithTheConnection(RouteDirection direction)
        {
            var device = ChangeFixtures.CreateLockable();
            var times = CreateQuietTimes();
            times.Validity = TimeSpan.FromMilliseconds(300);
            using (var router = new TestRouter(device.OpenLine, new[] { DriveFixtures.Adapter }, device.Clock, times, direction: direction, hasNetwork: true))
            using (var main = router.Connect())
            using (var session = Open(main))
            {
                var last = router.Network.Count + 9;
                router.Network.Rule = p => p.CutsBefore = p.Number == last;
                var outcome = DeviceReader.ReadAll(session, Archives.ArchiveFixtures.Time, "1.0");
                Assert.Equal((ReadEnd.PortError, PortFailureKind.ConnectionLost), (outcome.End, outcome.PortFailure.Kind));
                Assert.NotEmpty(outcome.Version.Values);
                Assert.False(outcome.Version.IsComplete);
            }
        }
    }
}

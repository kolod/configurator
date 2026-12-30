using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.Core.Tests.Routing
{
    /// <summary>The same work directly and through a router gives the same requests, values and reports (FR-004, SC-001).</summary>
    public class RoutedDeviceTests
    {
        private static readonly string[] Changed = { "F0.06", "F1.00", "F1.01", "F0.23" };

        /// <summary>What all kinds of work left behind.</summary>
        internal sealed class Outcome
        {
            public string Requests { get; set; }
            public string Values { get; set; }
            public string Report { get; set; }
        }

        private static DeviceSession Open(Func<AdapterInfo, ModbusRtuConnection, ILine> openLine, IClock clock, AdapterInfo adapter)
        {
            var result = DeviceSession.Open(DriveFixtures.Drive, ConnectionAttempt.Manual(DriveFixtures.Drive.Interfaces[0], DriveFixtures.Settings, adapter), null,
                CancellationToken.None, openLine, clock);
            Assert.True(result.Failure == null, result.Failure?.PortFailure?.ToString());
            return result.Session;
        }

        /// <summary>Backup, change and restore.</summary>
        internal static Outcome Work(SimulatedDevice device, Func<AdapterInfo, ModbusRtuConnection, ILine> openLine, IClock clock, AdapterInfo adapter)
        {
            using (var session = Open(openLine, clock, adapter))
            {
                var backup = ChangeFixtures.Backup(session);
                var changes = Changed.Select(k => (k, (long)(k == "F0.06" ? 2 : 3))).ToArray();
                var changed = ChangeFixtures.Execute(ChangeFixtures.Plan(session, changes), new Decisions { ConverterAccepted = adapter.IsConverter, Passwords = new[] { RawValue.FromInteger(ChangeFixtures.Password) } });
                // The decision about a converter is needed once.
                var restored = ChangeFixtures.Execute(ChangeFixtures.PlanRestore(session, backup, "F0.23"), ChangeFixtures.Decide(true));
                Assert.All(new[] { changed, restored }, r => Assert.Equal(ChangeEnd.Finished, r.End));
                var after = ChangeFixtures.Backup(session);
                Assert.Empty(VersionComparer.Compare(DriveFixtures.Drive, backup, after, ComparisonMode.Everything));
                return new Outcome
                {
                    Requests = string.Join("\n", device.Requests.Select(r => BitConverter.ToString(r.Frame))),
                    Values = Describe(backup) + "\n" + Describe(after),
                    Report = ChangeFixtures.Text(changed) + "\n" + ChangeFixtures.Text(restored)
                };
            }
        }

        private static string Describe(ValueVersion version) => string.Join("\n", version.Values.Select(v => v.Key + "=" + v.Value).OrderBy(t => t, StringComparer.Ordinal)
            .Concat(version.Unread.Select(u => u.Key + ":" + u.Value).OrderBy(t => t, StringComparer.Ordinal)));

        [Theory]
        [InlineData(RouteDirection.Calls)]
        [InlineData(RouteDirection.Waits)]
        public void GivesTheSameAsADirectConnection(RouteDirection direction)
        {
            var direct = ChangeFixtures.CreateLockable();
            var expected = Work(direct, direct.OpenLine, direct.Clock, DriveFixtures.Adapter);

            var device = ChangeFixtures.CreateLockable();
            using (var router = new TestRouter(device.OpenLine, new[] { DriveFixtures.Adapter }, device.Clock, direction: direction))
            using (var main = router.Connect())
            {
                var actual = Work(device, main.OpenLine, new SkippingClock(), main.Adapters[0]);
                Assert.Equal(expected.Requests, actual.Requests);
                Assert.Equal(expected.Values, actual.Values);
                Assert.Equal(expected.Report, actual.Report);
                Assert.Equal(direct.Registers.OrderBy(r => r.Key), device.Registers.OrderBy(r => r.Key));
                Assert.Equal(device.Requests.Count, router.Host.Status.Requests);
            }

            Assert.Equal(0, device.OpenPorts);
        }

        /// <summary>Repetitions, noise, wrong checksums and late answers are the same as well.</summary>
        [Theory]
        [InlineData(RouteDirection.Calls)]
        [InlineData(RouteDirection.Waits)]
        public void ADisturbedLineGivesTheSameToo(RouteDirection direction)
        {
            var direct = Create();
            var expected = Work(direct, direct.OpenLine, direct.Clock, DriveFixtures.Adapter);
            var device = Create();
            using (var router = new TestRouter(device.OpenLine, new[] { DriveFixtures.Adapter }, device.Clock, direction: direction))
            using (var main = router.Connect())
            {
                var actual = Work(device, main.OpenLine, new SkippingClock(), main.Adapters[0]);
                Assert.Equal(expected.Requests, actual.Requests);
                Assert.Equal(expected.Values, actual.Values);
                Assert.Equal(expected.Report, actual.Report);
            }

            SimulatedDevice Create()
            {
                var result = ChangeFixtures.CreateLockable();
                result.GetFault = (number, request) => request.Function != 3 ? null :
                    number % 7 == 3 ? Fault.Silent : number % 11 == 4 ? new Fault { DelayMs = 700 } : number % 13 == 5 ? new Fault { Before = new byte[] { 0, 0xFF } } : null;
                return result;
            }
        }

        /// <summary>Acceptance scenario 1: several lines, speeds and addresses.</summary>
        [Theory]
        [InlineData(RouteDirection.Calls)]
        [InlineData(RouteDirection.Waits)]
        public void FindsTheSameDevices(RouteDirection direction)
        {
            var direct = CreateLines();
            var expected = Search(direct, direct.OpenLine, direct.Clock, direct.Adapters);
            Assert.Equal(3, expected.Split('\n').Length);

            var lines = CreateLines();
            using (var router = new TestRouter(lines, direction: direction))
            using (var main = router.Connect())
                Assert.Equal(expected, Search(lines, main.OpenLine, new SkippingClock(), main.Adapters));
            Assert.Equal(direct.Requests.Select(r => r + " " + BitConverter.ToString(r.Request.Frame)), lines.Requests.Select(r => r + " " + BitConverter.ToString(r.Request.Frame)));
            Assert.Equal(0, lines.OpenPorts);

            SimulatedLines CreateLines()
            {
                var result = new SimulatedLines();
                var line = result.Add(DriveFixtures.Adapter);
                result.AddDrive(line, new ModbusRtuConnection(9600, new SerialFrame('N', 1), 2), "A");
                result.AddDrive(line, new ModbusRtuConnection(9600, new SerialFrame('N', 1), 5), "B");
                result.AddDrive(result.Add("COM8"), DriveFixtures.Settings, "C");
                result.Add("COM9").SetInUse();
                return result;
            }

            string Search(SimulatedLines lines2, Func<AdapterInfo, ModbusRtuConnection, ILine> openLine, IClock clock, IReadOnlyList<AdapterInfo> adapters)
            {
                var workspace = OnlineFixtures.Create(lines2);
                var proposal = workspace.GetProposal(null, OnlineFixtures.Describe(OnlineFixtures.DriveYaml));
                var found = new List<string>();
                var result = DeviceFinder.Find(new SearchRequest(proposal, proposal.Interface, adapters), d => found.Add(d.Attempt.Adapter.Port + " " + d.Attempt.Settings + " " + d.Identity.Serial),
                    null, CancellationToken.None, openLine, clock);
                Assert.Equal((SearchEnd.Finished, "COM9"), (result.End, Assert.Single(result.UnusablePorts).Adapter.Port));
                return string.Join("\n", found);
            }
        }

        /// <summary>SC-003: the time for the network is not time in which the device has to answer.</summary>
        [Theory]
        [InlineData(RouteDirection.Calls)]
        [InlineData(RouteDirection.Waits)]
        public void ASlowNetworkDoesNotMakeADeviceSilent(RouteDirection direction)
        {
            // The device needs almost all of its time for an answer, and the network more than all of it.
            var device = ChangeFixtures.CreateLockable();
            device.AnswerMs = 450;
            var times = TestRouter.CreateTimes();
            // The simulated network takes one message after the other.
            times.Alive = RouteTimes.Default.Alive;
            using (var router = new TestRouter(device.OpenLine, new[] { DriveFixtures.Adapter }, device.Clock, times, direction: direction, hasNetwork: true))
            {
                router.Network.Delay = TimeSpan.FromMilliseconds(300);
                using (var main = router.Connect())
                using (var session = Open(main.OpenLine, new SkippingClock(), main.Adapters[0]))
                {
                    var plan = ChangeFixtures.Plan(session, ("F1.01", 3), ("F1.02", 4));
                    var report = ChangeFixtures.Execute(plan, new Decisions { Passwords = new[] { RawValue.FromInteger(ChangeFixtures.Password) } });
                    Assert.Equal(ChangeEnd.Finished, report.End);
                    Assert.All(report.Results, r => Assert.Equal(WriteState.Written, r.State));
                    Assert.Equal(device.Requests.Count, router.Host.Status.Answers);
                    Assert.Equal(device.Writes.Count(), device.Writes.Select(w => w.Register).Distinct().Count());
                }
            }
        }

        /// <summary>Acceptance scenario 4: three things that must not be mixed up.</summary>
        [Theory]
        [InlineData(RouteDirection.Calls)]
        [InlineData(RouteDirection.Waits)]
        public void ASilentDeviceIsNotALostConnection(RouteDirection direction)
        {
            var device = ChangeFixtures.CreateLockable();
            using (var router = new TestRouter(device.OpenLine, new[] { DriveFixtures.Adapter }, device.Clock, direction: direction))
            using (var main = router.Connect())
            {
                device.IsAbsent = true;
                var attempt = ConnectionAttempt.Manual(DriveFixtures.Drive.Interfaces[0], DriveFixtures.Settings, main.Adapters[0]);
                Assert.Equal(ExchangeKind.NoAnswer, DeviceSession.Open(DriveFixtures.Drive, attempt, null, CancellationToken.None, main.OpenLine, new SkippingClock()).Failure.Kind);
                Assert.Null(main.Failure);

                device.IsAbsent = false;
                using (var session = Open(main.OpenLine, new SkippingClock(), main.Adapters[0]))
                {
                    device.RemovedAfter = device.Requests.Count + 5;
                    var outcome = DeviceReader.ReadAll(session, ArchiveFixtures.Time, "1.0");
                    Assert.Equal((ReadEnd.PortError, PortFailureKind.Removed), (outcome.End, outcome.PortFailure.Kind));
                    Assert.Null(main.Failure);
                }

                device.RemovedAfter = null;
                using (var session = Open(main.OpenLine, new SkippingClock(), main.Adapters[0]))
                {
                    router.Host.Stop();
                    var outcome = DeviceReader.ReadAll(session, ArchiveFixtures.Time, "1.0");
                    Assert.Equal((ReadEnd.PortError, PortFailureKind.RouterStopped), (outcome.End, outcome.PortFailure.Kind));
                }
            }
        }

        /// <summary>FR-013 and FR-012: an answer that comes late to a repeated request is not taken for another one.</summary>
        [Theory]
        [InlineData(RouteDirection.Calls)]
        [InlineData(RouteDirection.Waits)]
        public void LateAnswersAreNotMixedUp(RouteDirection direction)
        {
            var device = ChangeFixtures.CreateLockable();
            device.GetFault = (number, request) => number % 5 == 0 ? new Fault { DelayMs = 900 } : null;
            using (var router = new TestRouter(device.OpenLine, new[] { DriveFixtures.Adapter }, device.Clock, direction: direction))
            using (var main = router.Connect())
            using (var session = Open(main.OpenLine, new SkippingClock(), main.Adapters[0]))
                Assert.All(ChangeFixtures.Backup(session).Values, v => Assert.Equal(DriveFixtures.Expected(device, DriveFixtures.Drive.Find(v.Key)), v.Value));
        }
    }

    /// <summary>SC-002 (research R-18). Alone, because it measures.</summary>
    [CollectionDefinition(nameof(RouteTimeTests), DisableParallelization = true)]
    [Collection(nameof(RouteTimeTests))]
    public class RouteTimeTests
    {
        /// <summary>Takes as long as a real line with this speed, and a device that answers after some milliseconds.</summary>
        private sealed class SlowLine : ILine
        {
            private readonly ILine _line;
            private readonly double _byteMs;

            public SlowLine(ILine line, ModbusRtuConnection settings) => (_line, _byteMs) = (line, SerialLine.GetByteMs(settings));

            public LineResult Exchange(Core.Communication.LineRequest request, CancellationToken token)
            {
                var watch = Stopwatch.StartNew();
                var result = _line.Exchange(request, token);
                // Two pauses of 3.5 characters, the request, the answer, and what a device usually needs for thinking.
                var time = TimeSpan.FromTicks((long)((7 + request.Frame.Length + result.Received.Length) * _byteMs * TimeSpan.TicksPerMillisecond) + 5 * TimeSpan.TicksPerMillisecond);
                while (watch.Elapsed < time)
                    if (time - watch.Elapsed > TimeSpan.FromMilliseconds(20))
                        Thread.Sleep(1);
                return result;
            }

            public void Configure(ModbusRtuConnection settings) => _line.Configure(settings);
            public void Dispose() => _line.Dispose();
        }

        [Fact]
        public void LoadingTakesHardlyLonger()
        {
            var settings = new ModbusRtuConnection(19200, new SerialFrame('E', 1), 1);
            var device = DriveFixtures.Create(settings);
            using (var router = new TestRouter((a, s) => new SlowLine(device.OpenLine(a, s), s), new[] { DriveFixtures.Adapter }, device.Clock))
            using (var main = router.Connect())
            {
                // The first time everything is compiled.
                Measure(main.OpenLine, main.Adapters[0]);
                var (direct, _) = Measure((a, s) => new SlowLine(device.OpenLine(a, s), s), DriveFixtures.Adapter);
                var (routed, count) = Measure(main.OpenLine, main.Adapters[0]);
                Assert.True(count >= 350);
                Assert.True(direct > TimeSpan.FromSeconds(0.5), direct.ToString());
                Assert.True(routed.Ticks <= direct.Ticks * 1.25, $"{direct} directly, {routed} through the router");
            }

            (TimeSpan Time, int Count) Measure(Func<AdapterInfo, ModbusRtuConnection, ILine> openLine, AdapterInfo adapter)
            {
                var watch = Stopwatch.StartNew();
                var opened = DeviceSession.Open(DriveFixtures.Drive, ConnectionAttempt.Manual(DriveFixtures.Drive.Interfaces[0], settings, adapter), null, CancellationToken.None,
                    openLine, new SkippingClock());
                using (opened.Session)
                {
                    var outcome = DeviceReader.ReadAll(opened.Session, ArchiveFixtures.Time, "1.0");
                    Assert.Equal(ReadEnd.Finished, outcome.End);
                    return (watch.Elapsed, outcome.Version.Values.Count);
                }
            }
        }
    }
}

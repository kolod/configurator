using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Modbus;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Descriptions;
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
    /// <summary>Devices with the OVEN protocol behind a router (feature 006).</summary>
    public class RoutedOvenTests
    {
        private static readonly (string Key, RawValue Value)[] Changes =
        {
            ("C.SP[1]", RawValue.FromDecimal(155.0m)), ("HYSt[1]", RawValue.FromDecimal(0.7m)), ("C.SP[8]", RawValue.FromDecimal(12m))
        };

        private static Core.Communication.OpenResult TryOpen(Func<AdapterInfo, SerialConnection, ILine> openLine, IClock clock, AdapterInfo adapter,
            SessionOptions options = null) => DeviceSession.Open(OvenFixtures.Controller,
            ConnectionAttempt.Manual(OvenFixtures.Controller.Interfaces[0], OvenFixtures.Settings, adapter), options, CancellationToken.None, openLine, clock);

        private static DeviceSession Open(Func<AdapterInfo, SerialConnection, ILine> openLine, IClock clock, AdapterInfo adapter, SessionOptions options = null)
        {
            var result = TryOpen(openLine, clock, adapter, options);
            Assert.True(result.Failure == null, result.Failure?.Kind + " " + result.Failure?.PortFailure);
            return result.Session;
        }

        /// <summary>Backup, change and restore; everything that is seen of it.</summary>
        private static string[] Work(SimulatedOvenDevice device, Func<AdapterInfo, SerialConnection, ILine> openLine, IClock clock, AdapterInfo adapter)
        {
            using (var session = Open(openLine, clock, adapter))
            {
                var backup = OvenFixtures.ReadAll(session).Version;
                var changed = ChangeFixtures.Execute(OvenFixtures.Plan(session, Changes));
                var plan = ChangePlanner.PlanRestore(session, backup, ArchiveFixtures.Time.AddHours(1), "1.0", new ItemKey[0]);
                Assert.Equal(Changes.Length, plan.Writes.Count);
                var restored = ChangeFixtures.Execute(plan, new Decisions { CopyDeclined = true, IncompleteCopyAccepted = true });
                Assert.All(new[] { changed, restored }, r => Assert.Equal(ChangeEnd.Finished, r.End));
                Assert.All(changed.Results.Concat(restored.Results), r => Assert.Equal(WriteState.Written, r.State));
                var after = OvenFixtures.ReadAll(session).Version;
                Assert.Empty(VersionComparer.Compare(OvenFixtures.Controller, backup, after, ComparisonMode.Everything));
                return new[]
                {
                    string.Join("\n", device.Requests.Select(r => BitConverter.ToString(r.Frame))),
                    string.Join("\n", backup.Values.Select(v => v.Key + "=" + v.Value).OrderBy(t => t, StringComparer.Ordinal)),
                    ChangeFixtures.Text(changed) + "\n" + ChangeFixtures.Text(restored)
                };
            }
        }

        /// <summary>FR-001, SC-001. The device damages the acknowledgement of every change in all cases.</summary>
        [Theory]
        [InlineData(RouteDirection.Calls, false, false)]
        [InlineData(RouteDirection.Waits, false, false)]
        [InlineData(RouteDirection.Calls, true, false)]
        [InlineData(RouteDirection.Calls, false, true)]
        [InlineData(RouteDirection.Waits, true, true)]
        public void GivesTheSameAsADirectConnection(RouteDirection direction, bool hasEcho, bool isDisturbed)
        {
            var direct = Create();
            var expected = Work(direct, direct.OpenLine, direct.Clock, DriveFixtures.Adapter);
            Assert.Equal(2 * Changes.Length, direct.Writes.Count());

            var device = Create();
            using (var router = new TestRouter(device.OpenLine, new[] { DriveFixtures.Adapter }, device.Clock, direction: direction))
            using (var main = router.Connect())
            {
                Assert.Equal(expected, Work(device, main.OpenLine, new SkippingClock(), main.Adapters[0]));
                Assert.Equal(device.Requests.Count, router.Host.Status.Requests);
            }

            Assert.Equal(0, device.OpenPorts);

            SimulatedOvenDevice Create()
            {
                var result = OvenFixtures.Create();
                result.HasEcho = hasEcho;
                if (isDisturbed)
                    // An acknowledgement that comes too late looks like the answer to the reading after it. Never three faults in a row, which
                    // would leave a value unread.
                    result.GetFault = (number, request) => request.IsWrite ? new Fault { DelayMs = 400 } :
                        number % 40 == 3 ? Fault.Silent : number % 40 == 13 ? new Fault { DelayMs = 400 } : number % 40 == 23 ? new Fault { Before = new byte[] { 0, 0x23 } } : null;
                return result;
            }
        }

        /// <summary>A late acknowledgement tells what was sent and not what the device holds.</summary>
        [Fact]
        public void ALateAcknowledgementIsNoProof()
        {
            var device = OvenFixtures.Create();
            device.DamagesAnswers = false;
            device.OnOvenWrite = data => new byte[] { 0x15 };
            device.GetFault = (number, request) => request.IsWrite ? new Fault { DelayMs = 320 } : null;
            using (var router = new TestRouter(device.OpenLine, new[] { DriveFixtures.Adapter }, device.Clock))
            using (var main = router.Connect())
            using (var session = Open(main.OpenLine, new SkippingClock(), main.Adapters[0]))
            {
                var report = ChangeFixtures.Execute(OvenFixtures.Plan(session, Changes));
                Assert.Equal(new[] { WriteState.Different, WriteState.NotAttempted, WriteState.NotAttempted }, report.Results.Select(r => r.State));
                Assert.Single(device.Writes);
            }
        }

        /// <summary>FR-003, SC-002: whatever message is the last one, the report agrees with the device, and nothing is written later.</summary>
        [Theory]
        [InlineData(true, RouteDirection.Calls)]
        [InlineData(false, RouteDirection.Calls)]
        [InlineData(true, RouteDirection.Waits)]
        [InlineData(false, RouteDirection.Waits)]
        public void ReportAgreesWithTheDeviceWhereverTheConnectionBreaks(bool isBefore, RouteDirection direction)
        {
            SimulatedOvenDevice device = null;
            var clock = new VirtualClock();
            var times = TestRouter.CreateTimes();
            // Without signs of life the messages can be counted.
            times.Alive = times.Loss = TimeSpan.FromMinutes(5);
            times.Validity = TimeSpan.FromMilliseconds(50);
            // After a damaged acknowledgement the main program waits for a multiple of this after a cut.
            var options = new SessionOptions(SessionOptions.MinTimeoutMs);
            using (var router = new TestRouter((a, s) => device.OpenLine(a, s), new[] { DriveFixtures.Adapter }, clock, times, direction: direction, hasNetwork: true))
            {
                var total = int.MaxValue;
                var unknown = 0;
                for (var stop = 0; stop <= total; stop++)
                {
                    device = OvenFixtures.Create(clock: clock);
                    using (var main = router.Connect())
                    using (var session = Open(main.OpenLine, new SkippingClock(), main.Adapters[0], options))
                    {
                        var plan = OvenFixtures.Plan(session, Changes);
                        var before = plan.Writes.Select(w => Get(w.Item)).ToList();
                        var last = router.Network.Count + stop;
                        if (stop > 0)
                            router.Network.Rule = p => (p.CutsBefore, p.CutsAfter) = (p.Number == last && isBefore, p.Number == last && !isBefore);
                        var report = ChangeFixtures.Execute(plan);
                        var writes = device.Writes.Count();
                        router.Network.Rule = p => { };
                        if (stop == 0)
                        {
                            Assert.Equal((ChangeEnd.Finished, Changes.Length), (report.End, writes));
                            total = router.Network.Count - last;
                            Assert.True(total > 10);
                        }

                        main.Dispose();
                        router.WaitForEnd();
                        Assert.Equal(writes, device.Writes.Count());
                        for (var i = 0; i < Changes.Length; i++)
                        {
                            var result = report.Results[i];
                            var address = OvenFixtures.Address(result.Write.Item);
                            var count = device.Writes.Cast<OvenRequest>().Count(w => w.Address == address.Index && w.Code == SimulatedOvenDevice.GetCode(address.Name));
                            Assert.Contains(result.State, new[] { WriteState.Written, WriteState.Unknown, WriteState.NotAttempted });
                            Assert.InRange(count, result.State == WriteState.Written ? 1 : 0, result.State == WriteState.NotAttempted ? 0 : 1);
                            if (count == 0)
                                Assert.Equal(before[i], Get(result.Write.Item));
                            else
                                Assert.NotEqual(before[i], Get(result.Write.Item));
                        }

                        unknown += report.Results.Count(r => r.State == WriteState.Unknown);
                    }
                }

                Assert.True(unknown >= 2 * Changes.Length, unknown.ToString());
            }

            byte[] Get(Item item) => device.Get(OvenFixtures.Address(item).Name, OvenFixtures.Address(item).Index);
        }

        /// <summary>One connection serves devices of both protocols, also on the same line.</summary>
        [Fact]
        public void BothProtocolsAreFound()
        {
            var lines = new SimulatedLines();
            var line = lines.Add(DriveFixtures.Adapter);
            line.Devices.Add(OvenFixtures.Create(OvenFixtures.Connection(16), lines.Clock));
            lines.AddDrive(line, new ModbusRtuConnection(9600, new SerialFrame('N', 1), 2), "A");
            using (var router = new TestRouter(lines))
            using (var main = router.Connect())
                for (var i = 0; i < 2; i++)
                {
                    Assert.Equal(new[] { 16 }, Find(DescriptionFixtures.FileText("aqteck.tpm138-oven.yaml"), main, out _));
                    Assert.Equal(new[] { 2 }, Find(OnlineFixtures.DriveYaml, main, out _));
                }

            Assert.Empty(lines.Writes);
            Assert.Equal(0, lines.OpenPorts);
        }

        /// <returns>The addresses.</returns>
        private static IEnumerable<int> Find(string yaml, IRouteConnection main, out SearchResult result)
        {
            var proposal = new ConnectionProposal(OnlineFixtures.Describe(yaml), new PreviousSession[0], null);
            var found = new List<int>();
            result = DeviceFinder.Find(new SearchRequest(proposal, proposal.Interface, main.Adapters, 9600, new SerialFrame('N', 1)),
                d => found.Add(((SerialConnection)d.Attempt.Settings).Address), null, CancellationToken.None, (a, s) => main.OpenLine(a, s, true, CancellationToken.None), new SkippingClock());
            return found;
        }

        /// <summary>FR-004, FR-005, SC-003.</summary>
        [Fact]
        public void AnOlderRouterIsTold()
        {
            var lines = new SimulatedLines();
            var line = lines.Add(DriveFixtures.Adapter);
            line.Devices.Add(OvenFixtures.Create(clock: lines.Clock));
            lines.AddDrive(line, new ModbusRtuConnection(9600, new SerialFrame('N', 1), 2), "A");
            using (var router = new OlderRouter(lines))
            using (var main = (RouteConnection)RouteConnection.Open(router.Route, TestRouter.Key, SystemClock.Instance, TestRouter.CreateTimes(), CancellationToken.None))
            {
                var failure = TryOpen(main.OpenLine, new SkippingClock(), main.Adapters[0]).Failure;
                Assert.Equal((ExchangeKind.PortError, PortFailureKind.RouterTooOld), (failure.Kind, failure.PortFailure.Kind));

                Assert.Empty(Find(DescriptionFixtures.FileText("aqteck.tpm138-oven.yaml"), main, out var result));
                Assert.Equal(PortFailureKind.RouterTooOld, Assert.Single(result.UnusablePorts).Failure.Kind);
                Assert.Equal("The router does not know the protocol of this device. Update the router program at the other computer.", DeviceText.Get(result.UnusablePorts[0].Failure, "en"));
                // It did not get the frame to the line, so the record must not say so.
                Assert.Empty(result.Frames.GetFrames());
                Assert.Empty(lines.Requests);
                Assert.Equal(2, router.RefusedCount);

                Assert.Equal(new[] { 2 }, Find(OnlineFixtures.DriveYaml, main, out _));
                Assert.Null(main.Failure);
            }
        }

        /// <summary>A router from before this feature, with one line. It knows the functions up to 108.</summary>
        private sealed class OlderRouter : IDisposable
        {
            private readonly SimulatedLines _lines;
            private readonly TcpListener _listener = new TcpListener(IPAddress.Loopback, 0);
            private readonly RouterCertificate _certificate = new RouterCertificate();
            private int _refusedCount;

            public OlderRouter(SimulatedLines lines)
            {
                _lines = lines;
                _listener.Start();
                Route = new Route(RouteDirection.Calls, "127.0.0.1", ((IPEndPoint)_listener.LocalEndpoint).Port, RouteKind.Router);
                new Thread(Work) { IsBackground = true }.Start();
            }

            public Route Route { get; }
            public int RefusedCount => Volatile.Read(ref _refusedCount);

            public void Dispose()
            {
                _listener.Stop();
                _certificate.Dispose();
            }

            private void Work()
            {
                try
                {
                    using (var client = _listener.AcceptTcpClient())
                    using (var stream = ProtectedStream.Accept(client.GetStream(), _certificate, new ScramSecret(TestRouter.Key), TestRouter.CreateTimes()))
                    {
                        ILine line = null;
                        for (var request = stream.Read(); request != null; request = stream.Read())
                            stream.Write(Answer(request, ref line));
                        line?.Dispose();
                    }
                }
                catch (Exception e) when (e is System.IO.IOException || e is SocketException || e is ObjectDisposedException || e is InvalidOperationException)
                {
                }
            }

            private RouterMessage Answer(RouterMessage request, ref ILine line)
            {
                var clock = (uint)_lines.Clock.Elapsed.TotalMilliseconds;
                switch (request.Function)
                {
                    case 102:
                        return request.AnswerInformation(clock, "Hall 3", "1.0", new[] { new RemoteLine(1, _lines.Adapters[0].Port, null, null, null, null) });
                    case 103:
                        line?.Dispose();
                        line = _lines.OpenLine(_lines.Adapters[0], request.ReadOpenLine().Settings);
                        return request.AnswerOpenLine(clock, null);
                    case 104:
                        return request.AnswerPassOn(clock, line.Exchange(request.ReadPassOn().Request, CancellationToken.None));
                    case 105:
                        line?.Dispose();
                        line = null;
                        return request.AnswerDone(clock);
                    case 106:
                        return request.AnswerDone(clock);
                    default:
                        Interlocked.Increment(ref _refusedCount);
                        return request.Refuse(1, clock);
                }
            }
        }
    }
}

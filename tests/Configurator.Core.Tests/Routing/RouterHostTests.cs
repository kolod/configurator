using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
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
    /// <summary>The rules of the router ("After the authentication" and "Passing on" in contracts/router-exchange.md).</summary>
    public class RouterHostTests
    {
        private static readonly SerialConnection Settings = DriveFixtures.Settings;
        private readonly SimulatedLines _lines = new SimulatedLines();
        private readonly SimulatedDevice _device;

        public RouterHostTests() => _device = _lines.AddDrive(_lines.Add(DriveFixtures.Adapter), Settings);

        private static byte[] Frame(params byte[] content) => SimulatedDevice.Seal(content);

        /// <summary>A request to pass on a frame that may be wrong.</summary>
        private static RouterMessage PassOn(int transaction, byte[] frame, uint validUntil, byte line = 1, byte function = RouterMessage.Passing) => new RouterMessage(transaction, function,
            new byte[] { line, 0, 1, 0, 0, 0, 0, 0, (byte)(validUntil >> 24), (byte)(validUntil >> 16), (byte)(validUntil >> 8), (byte)validUntil }.Concat(frame).ToArray());

        private uint Later(double seconds = 4) => (uint)(_lines.Clock.Elapsed.TotalMilliseconds + seconds * 1000);

        [Fact]
        public void APortIsOpenOnlyWhileItIsUsed()
        {
            _lines.Add("COM8");
            using (var router = new TestRouter(_lines))
            {
                Assert.Equal(RouterState.Waiting, router.Host.Status.State);
                var main = router.Connect();
                Assert.Equal((RouterState.Connected, "127.0.0.1", (string)null), (router.Host.Status.State, router.Host.Status.Address, router.Host.Status.Port));
                Assert.Equal(0, _lines.OpenPorts);
                using (var line = main.OpenLine(main.Adapters[0], Settings))
                {
                    Assert.Equal(1, _lines.OpenPorts);
                    Assert.Equal(("COM7", 38400), (router.Host.Status.Port, router.Host.Status.Settings.BaudRate));
                    Assert.Equal(7, line.Exchange(TestRouter.Read(), CancellationToken.None).Received.Length);
                    // Another speed on the same line, then another line.
                    line.Configure(new ModbusRtuConnection(9600, new SerialFrame('E', 1), 1));
                    Assert.Equal(("COM7", 9600), (router.Host.Status.Port, router.Host.Status.Settings.BaudRate));
                    var other = main.OpenLine(main.Adapters[1], Settings);
                    Assert.Equal((1, "COM8"), (_lines.OpenPorts, router.Host.Status.Port));
                    other.Dispose();
                    Assert.Equal((0, (string)null), (_lines.OpenPorts, router.Host.Status.Port));
                }

                main.OpenLine(main.Adapters[0], Settings);
                Assert.Equal(1, _lines.OpenPorts);
                main.Dispose();
                router.WaitForEnd(TimeSpan.FromSeconds(2));
                Assert.Equal((0, (string)null), (_lines.OpenPorts, router.Host.Status.Port));
                router.Connect().OpenLine(DriveFixtures.Adapter, Settings);
            }

            Assert.Equal(0, _lines.OpenPorts);
        }

        [Fact]
        public void TellsItsLines()
        {
            _lines.Add(new AdapterInfo("COM5", "A10X", "0403", "6001", "USB Serial Port"));
            _lines.Add("COM9");
            // COM4 is not plugged in at the moment. COM9 was not chosen, so it does not exist for the main program.
            using (var router = new TestRouter(_lines, ports: new[] { "COM4", "COM5" }))
            {
                var main = router.Connect();
                Assert.Equal((RouteKind.Router, "Hall 3", "1.0"), (main.Identity.Kind, main.Identity.Name, main.Identity.Version));
                Assert.Equal("Hall 3", main.Route.Name);
                Assert.Equal(new[] { "COM4", "COM5" }, main.Adapters.Select(a => a.Port));
                Assert.All(main.Adapters, a => Assert.Same(main.Route, a.Route));
                var adapter = main.Adapters[1];
                Assert.Equal(("A10X", "0403", "6001", "USB Serial Port"), (adapter.Serial, adapter.Vid, adapter.Pid, adapter.Name));
                Assert.Equal(PortFailureKind.NotFound, Assert.Throws<PortException>(() => main.OpenLine(main.Adapters[0], Settings)).Failure.Kind);
                Assert.Equal(("COM4", PortFailureKind.NotFound), (router.Host.Status.FailedPort, router.Host.Status.PortFailure.Kind));
                Assert.Equal(PortFailureKind.NotFound, Assert.Throws<PortException>(() => main.OpenLine(new AdapterInfo("COM9", null, null, null), Settings)).Failure.Kind);
                main.Dispose();
                router.WaitForEnd();

                using (var raw = router.OpenRaw())
                    foreach (var number in new[] { 0, 3, 255 })
                        Assert.Equal(RouterMessage.WrongData, Ask(raw, RouterMessage.OpenLine(5, number, Settings)).ReadRefusal(true));
            }

            Assert.Equal(0, _lines.OpenPorts);
        }

        /// <summary>Plugged in again, an adapter can have another name; the main program goes on with the one that it knows.</summary>
        [Fact]
        public void AnAdapterIsRecognisedUnderAnotherName()
        {
            var present = new List<AdapterInfo> { new AdapterInfo("COM5", "A", "0403", "6001"), new AdapterInfo("COM6", "B", "0403", "6001") };
            var opened = new List<string>();
            using (var router = new TestRouter((adapter, settings) =>
            {
                opened.Add(adapter.Port);
                return new RecordingLine();
            }, present, _lines.Clock, ports: new[] { "COM5" }))
            {
                // Before any main program was there.
                present[0] = new AdapterInfo("COM9", "A", "0403", "6001", "USB Serial Port (COM9)");
                using (var main = router.Connect())
                using (main.OpenLine(main.Adapters.Single(), Settings))
                {
                    Assert.Equal(("COM5", "A"), (main.Adapters[0].Port, main.Adapters[0].Serial));
                    Assert.Equal(new[] { "COM9" }, opened);
                    Assert.Equal("COM5", router.Host.Status.Port);
                }
            }
        }

        [Fact]
        public void AFailedPortIsTriedAgain()
        {
            var line = _lines.Add("COM8");
            line.SetInUse();
            using (var router = new TestRouter(_lines))
            {
                var main = router.Connect();
                Assert.Equal(PortFailureKind.AccessDenied, Assert.Throws<PortException>(() => main.OpenLine(main.Adapters[1], Settings)).Failure.Kind);
                Assert.Equal("COM8", router.Host.Status.FailedPort);
                line.SetInUse(false);
                line.RemovedAt = 1;
                var open = main.OpenLine(main.Adapters[1], Settings);
                Assert.Null(router.Host.Status.FailedPort);

                var result = open.Exchange(TestRouter.Read(), CancellationToken.None);
                Assert.Equal((LineStatus.PortFailed, PortFailureKind.Removed), (result.Status, result.Failure.Kind));
                Assert.Equal(("COM8", (string)null, 0), (router.Host.Status.FailedPort, router.Host.Status.Port, _lines.OpenPorts));
                // The connection to the router stays, with the other lines.
                open.Dispose();
                Assert.Equal(LineStatus.Done, main.OpenLine(main.Adapters[0], Settings).Exchange(TestRouter.Read(), CancellationToken.None).Status);
                Assert.Null(main.Failure);
            }
        }

        [Fact]
        public void ASecondMainProgramIsRefusedAndDisturbsNobody()
        {
            using (var router = new TestRouter(_lines))
            {
                var first = router.Connect();
                var line = first.OpenLine(first.Adapters[0], Settings);
                for (var i = 0; i < 3; i++)
                {
                    Assert.Equal(RouteFailureKind.InUse, Assert.Throws<RouteException>(() => router.Connect()).Failure.Kind);
                    Assert.Equal(LineStatus.Done, line.Exchange(TestRouter.Read(), CancellationToken.None).Status);
                }

                Assert.Equal((1, RouterState.Connected), (_lines.OpenPorts, router.Host.Status.State));
                first.Dispose();
                router.WaitForEnd();
                router.Connect();
            }
        }

        [Fact]
        public void WrongRequestsAreRefusedAndNeverSent()
        {
            using (var router = new TestRouter(_lines))
            using (var main = router.OpenRaw())
            {
                var good = Frame(1, 3, 0, 0, 0, 1);
                Refuses(PassOn(1, good, Later())); // no line is open
                Assert.Null(Ask(main, RouterMessage.OpenLine(2, 1, Settings)).ReadOpened());
                Refuses(PassOn(3, good, Later(), 2));
                Refuses(PassOn(4, new byte[0], Later()));
                Refuses(PassOn(5, good.Take(3).ToArray(), Later()));
                Refuses(PassOn(6, good.Take(7).Concat(new[] { (byte)(good[7] ^ 1) }).ToArray(), Later()));
                Refuses(PassOn(7, Frame(0, 3, 0, 0, 0, 1), Later()));
                Refuses(PassOn(8, Frame(248, 3, 0, 0, 0, 1), Later()));
                Refuses(PassOn(9, Frame(new byte[] { 1, 16 }.Concat(new byte[253]).ToArray()), Later()));
                Refuses(new RouterMessage(10, RouterMessage.Passing, new byte[] { 1 }));
                Refuses(new RouterMessage(11, RouterMessage.Opening, new byte[] { 1, 0, 0, 0, 0, (byte)'N', 1 }));
                Refuses(new RouterMessage(12, 99, new byte[0]), RouterMessage.UnknownFunction);
                Refuses(new RouterMessage(13, 3, new byte[] { 0, 0, 0, 1 }), RouterMessage.UnknownFunction);
                Assert.Empty(_lines.Requests);
                Assert.Equal(0, router.Host.Status.Requests);

                // The connection goes on, and a right one reaches the device exactly as it is.
                Assert.Equal(LineStatus.Done, Ask(main, PassOn(14, good, Later())).ReadPassed().Status);
                Assert.Equal(good, Assert.Single(_lines.Requests).Request.Frame);

                void Refuses(RouterMessage request, int code = RouterMessage.WrongData)
                {
                    var answer = Ask(main, request);
                    Assert.True(answer.IsRefusal);
                    Assert.Equal(code, answer.ReadRefusal(true));
                    Assert.Equal((uint)_lines.Clock.Elapsed.TotalMilliseconds, answer.ReadClock());
                }
            }
        }

        /// <summary>Each function takes only whole frames of its own protocol, so nothing else can get to the line.</summary>
        [Fact]
        public void WrongOvenRequestsAreRefusedAndNeverSent()
        {
            byte[] Text(string text) => System.Text.Encoding.ASCII.GetBytes(text);
            var good = Text("#GGHGTMOHIHIM\r");
            Assert.Equal(good, OvenFixtures.ReadRequest(0, "dev"));
            using (var router = new TestRouter(_lines))
            using (var main = router.OpenRaw())
            {
                Ask(main, RouterMessage.OpenLine(1, 1, Settings));
                Refuses(good, RouterMessage.Passing);
                Refuses(Frame(1, 3, 0, 0, 0, 1));
                Refuses(new byte[0]);
                Refuses(good.Concat(good).ToArray());
                Refuses(good.Concat(new byte[] { 0 }).ToArray());
                Refuses(new byte[] { 0 }.Concat(good).ToArray());
                for (var length = 1; length < good.Length; length++)
                {
                    Refuses(good.Take(length).ToArray());
                    Refuses(good.Select((b, i) => i == length ? (byte)(b ^ 1) : b).ToArray());
                }

                Assert.Empty(_lines.Requests);
                // Address 0 and those above 247 exist here.
                foreach (var address in new[] { 0, 255 })
                {
                    var frame = OvenFixtures.ReadRequest(address, "dev");
                    Assert.Equal(LineStatus.Done, Ask(main, PassOn(3, frame, Later(), function: RouterMessage.PassingOven)).ReadPassed().Status);
                    Assert.Equal(frame, _lines.Requests.Last().Request.Frame);
                }

                Assert.Equal(2, _lines.Requests.Count);

                void Refuses(byte[] frame, byte function = RouterMessage.PassingOven) =>
                    Assert.Equal(RouterMessage.WrongData, Ask(main, PassOn(2, frame, Later(), function: function)).ReadRefusal(true));
            }
        }

        [Fact]
        public void EveryRequestIsSentOnce()
        {
            using (var router = new TestRouter(_lines))
            using (var main = router.Connect())
            using (var line = main.OpenLine(main.Adapters[0], Settings))
            {
                Assert.Equal(7, line.Exchange(TestRouter.Read(), CancellationToken.None).Received.Length);
                Assert.Empty(line.Exchange(TestRouter.Read(address: 9), CancellationToken.None).Received);
                var write = Request(ModbusFrame.Write(1, DriveFixtures.Address(DriveFixtures.Drive.Find("F0.07")).Register, 1234));
                Assert.Equal(write.Frame, line.Exchange(write, CancellationToken.None).Received);
                Assert.Equal(new[] { 1, 9, 1 }, _lines.Requests.Select(r => (int)r.Request.Frame[0]));
                Assert.Equal(1234, DriveFixtures.Expected(_device, DriveFixtures.Drive.Find("F0.07")).Integer);
                Assert.Equal((3L, 2L, 1L), (router.Host.Status.Requests, router.Host.Status.Answers, router.Host.Status.MissingAnswers));
            }
        }

        /// <summary>Whatever kept a request on its way: a slow network, or a computer that slept.</summary>
        [Fact]
        public void ARequestThatComesTooLateIsNotSent()
        {
            using (var router = new TestRouter(_lines))
            using (var main = router.OpenRaw())
            {
                Ask(main, RouterMessage.OpenLine(2, 1, Settings));
                var frame = Frame(1, 6, 0, 0, 0, 1);
                var validUntil = Later();
                _lines.Clock.Wait(TimeSpan.FromMilliseconds(4010));
                Assert.Equal(LineStatus.TooLate, Ask(main, PassOn(3, frame, validUntil)).ReadPassed().Status);
                Assert.Empty(_lines.Requests);
                Assert.Equal(LineStatus.Done, Ask(main, PassOn(4, frame, Later())).ReadPassed().Status);

                // The clock wraps around after 49 days.
                _lines.Clock.Wait(TimeSpan.FromMilliseconds(uint.MaxValue) - _lines.Clock.Elapsed - TimeSpan.FromSeconds(2));
                Assert.Equal(LineStatus.Done, Ask(main, PassOn(5, frame, unchecked((uint)(ulong)_lines.Clock.Elapsed.TotalMilliseconds + 4000))).ReadPassed().Status);
                _lines.Clock.Wait(TimeSpan.FromSeconds(5));
                Assert.Equal(LineStatus.TooLate, Ask(main, PassOn(6, frame, uint.MaxValue - 1)).ReadPassed().Status);
                Assert.Equal(2, _lines.Requests.Count);
            }
        }

        private static (TestRouter Router, BusyLine Line) CreateBusy(bool isSent, RouteTimes times = null)
        {
            var line = new BusyLine { IsSent = isSent };
            return (new TestRouter((a, s) => line, new[] { DriveFixtures.Adapter }, SystemClock.Instance, times), line);
        }

        [Theory]
        [InlineData(false, LineStatus.Withdrawn)]
        [InlineData(true, LineStatus.Done)]
        public async Task ARequestCanBeWithdrawnUntilItIsSent(bool isSent, object expected)
        {
            var (router, busy) = CreateBusy(isSent);
            using (router)
            using (var main = router.Connect())
            using (var source = new CancellationTokenSource())
            {
                var line = main.OpenLine(main.Adapters[0], Settings);
                var exchange = Run(() => line.Exchange(TestRouter.Read(), source.Token));
                Wait(() => busy.IsAsked.IsSet);
                source.Cancel();
                if (isSent)
                {
                    await Task.Delay(300);
                    Assert.False(exchange.IsCompleted);
                    busy.CanAnswer.Set();
                }

                var result = await exchange;
                Assert.Equal(expected, result.Status);
                Assert.Equal(isSent ? BusyLine.Answer : new byte[0], result.Received);
                Assert.Equal(LineStatus.Withdrawn, line.Exchange(TestRouter.Read(), source.Token).Status);
                Assert.Equal(1, busy.Exchanges);
                Assert.Null(main.Failure);
            }
        }

        [Fact]
        public async Task SignsOfLifeAreAnsweredDuringARequest()
        {
            var times = CreateTimes();
            times.Loss = TimeSpan.FromSeconds(1.5);
            var (router, busy) = CreateBusy(true, times);
            using (router)
            using (var main = router.Connect())
            {
                var line = main.OpenLine(main.Adapters[0], Settings);
                var exchange = Run(() => line.Exchange(TestRouter.Read(), CancellationToken.None));
                await Task.Delay(2500);
                Assert.Null(main.Failure);
                Assert.Equal(RouterState.Connected, router.Host.Status.State);
                busy.CanAnswer.Set();
                Assert.Equal(LineStatus.Done, (await exchange).Status);
            }
        }

        [Fact]
        public void OnlyOneRequestAtATime()
        {
            var (router, busy) = CreateBusy(false);
            using (router)
            using (var main = router.OpenRaw())
            {
                Ask(main, RouterMessage.OpenLine(2, 1, Settings));
                var clock = Ask(main, RouterMessage.Alive(3)).ReadClock();
                main.Write(PassOn(4, Frame(1, 3, 0, 0, 0, 1), clock + 10000));
                main.Write(PassOn(5, Frame(1, 3, 0, 0, 0, 1), clock + 10000));
                Assert.True(HasEnded(main));
                router.WaitForEnd(TimeSpan.FromSeconds(2));
                Assert.Equal((1, false), (busy.Exchanges, busy.IsOpen));
            }
        }

        /// <summary>FR-012: nobody would learn what became of it.</summary>
        [Fact]
        public async Task ARequestIsNotSentAfterTheEndOfTheConnection()
        {
            var (router, busy) = CreateBusy(false);
            using (router)
            {
                var main = router.Connect();
                var line = main.OpenLine(main.Adapters[0], Settings);
                var exchange = Run(() => line.Exchange(TestRouter.Read(), CancellationToken.None));
                Wait(() => busy.IsAsked.IsSet);
                main.Dispose();
                Assert.Equal(PortFailureKind.ConnectionLost, (await exchange).Failure.Kind);
                router.WaitForEnd(TimeSpan.FromSeconds(2));
                Assert.False(busy.IsOpen);
                Assert.Equal(0, router.Host.Status.Requests);
            }
        }

        [Fact]
        public async Task StoppingFinishesTheRequestAndTellsTheMainProgram()
        {
            var (router, busy) = CreateBusy(true);
            using (router)
            using (var main = router.Connect())
            {
                PortFailure lost = null;
                main.Lost += c => lost = c.Failure;
                var line = main.OpenLine(main.Adapters[0], Settings);
                var exchange = Run(() => line.Exchange(TestRouter.Read(), CancellationToken.None));
                Wait(() => busy.IsAsked.IsSet);
                var port = router.Host.Port;
                var stopping = Run(() =>
                {
                    router.Host.Stop();
                    return Stopwatch.StartNew();
                });
                await Task.Delay(200);
                Assert.False(stopping.IsCompleted);
                Assert.True(busy.IsOpen);

                busy.CanAnswer.Set();
                Assert.Equal(BusyLine.Answer, (await exchange).Received);
                Wait(() => lost != null);
                Assert.Equal(PortFailureKind.RouterStopped, lost.Kind);
                Assert.Equal(PortFailureKind.RouterStopped, line.Exchange(TestRouter.Read(), CancellationToken.None).Failure.Kind);
                await stopping;
                Assert.False(busy.IsOpen);
                Assert.Equal((RouterState.Stopped, 1), (router.Host.Status.State, busy.Exchanges));

                // Others can use the network port at once, and so can this router.
                var other = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
                other.Start();
                other.Stop();
                Assert.Null(router.Host.Start());
                router.Connect();
            }
        }

        /// <summary>FR-009: only the main program knows the device, for example what pause it needs.</summary>
        [Fact]
        public void TheLineGetsTheRequestWithItsTimes()
        {
            var line = new RecordingLine();
            using (var router = new TestRouter((adapter, settings) => line, _lines.Adapters, _lines.Clock))
            using (var main = router.Connect())
            {
                var frame = TestRouter.Read().Frame;
                main.OpenLine(main.Adapters[0], Settings).Exchange(new Configurator.Core.Communication.LineRequest(frame, EchoMode.Echo, TimeSpan.FromMilliseconds(700),
                    TimeSpan.FromMilliseconds(50), 7), CancellationToken.None);
                Assert.Equal(frame, line.Last.Frame);
                Assert.Equal((EchoMode.Echo, 700, 50, 7), (line.Last.Echo, line.Last.Timeout.TotalMilliseconds, line.Last.Pause.TotalMilliseconds, line.Last.AnswerLength));
            }
        }

        /// <summary>The answer to an earlier request may still come, and the router waits for it before it sends; that must not count as too late.</summary>
        [Fact]
        public void AfterAMissingAnswerARequestIsValidForLonger()
        {
            var line = new RecordingLine();
            using (var router = new TestRouter((adapter, settings) => line, _lines.Adapters, _lines.Clock))
            using (var main = router.Connect())
            {
                var remote = main.OpenLine(main.Adapters[0], Settings);
                foreach (var answer in new[] { BusyLine.Answer, new byte[0], BusyLine.Answer, BusyLine.Answer })
                {
                    line.Received = answer;
                    remote.Exchange(TestRouter.Read(), CancellationToken.None);
                }

                // Opened again, the line begins anew.
                remote.Configure(Settings);
                remote.Exchange(TestRouter.Read(), CancellationToken.None);
                var expected = TestRouter.Read().Timeout.TotalSeconds * SerialLine.MinDrainFactor;
                var more = line.ValidUntil.Select(v => (v - line.ValidUntil[0]).TotalSeconds).ToList();
                // The clock of the main program goes on meanwhile.
                Assert.Equal(5, more.Count);
                Assert.InRange(more[1], 0, expected / 2);
                Assert.InRange(more[2], expected, expected * 1.5);
                Assert.InRange(more[3], expected, expected * 1.5);
                Assert.InRange(more[4], 0, expected / 2);
            }
        }

        private sealed class RecordingLine : ILine
        {
            public byte[] Received { get; set; } = BusyLine.Answer;
            public List<TimeSpan> ValidUntil { get; } = new List<TimeSpan>();
            public Configurator.Core.Communication.LineRequest Last { get; private set; }

            public LineResult Exchange(Configurator.Core.Communication.LineRequest request, CancellationToken token)
            {
                ValidUntil.Add(request.ValidUntil.Value);
                Last = request;
                return new LineResult(LineStatus.Done, Received, TimeSpan.Zero, TimeSpan.Zero);
            }

            public void Configure(SerialConnection settings)
            {
            }

            public void Dispose()
            {
            }
        }

        [Fact]
        public void ASilentMainProgramIsLost()
        {
            var times = CreateTimes();
            times.Loss = TimeSpan.FromSeconds(1);
            using (var router = new TestRouter(_lines, times))
            using (var main = router.OpenRaw())
            {
                Ask(main, RouterMessage.OpenLine(2, 1, Settings));
                var watch = Stopwatch.StartNew();
                for (var i = 0; i < 4; i++)
                {
                    Thread.Sleep(400);
                    Ask(main, RouterMessage.Alive(3 + i));
                }

                Assert.Equal(1, _lines.OpenPorts);
                watch.Restart();
                Assert.True(HasEnded(main));
                Assert.InRange(watch.Elapsed.TotalSeconds, 0.9, 5);
                router.WaitForEnd(TimeSpan.FromSeconds(2));
                Assert.Equal(0, _lines.OpenPorts);
            }
        }

        [Fact]
        public void OnlyFourCallersWithoutProofAtATime()
        {
            var times = CreateTimes();
            times.Protection = TimeSpan.FromSeconds(4);
            using (var router = new TestRouter(_lines, times))
            {
                var callers = Enumerable.Range(0, RouterHost.MaxCallers + 1).Select(i =>
                {
                    var client = new TcpClient(AddressFamily.InterNetwork) { ReceiveTimeout = 15000 };
                    client.Connect(IPAddress.Loopback, router.Host.Port);
                    // Only one after the other it is certain which one is the last.
                    Thread.Sleep(100);
                    return client;
                }).ToList();
                var watch = Stopwatch.StartNew();
                Assert.True(IsClosed(callers.Last()));
                Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2));
                Assert.All(callers.Take(RouterHost.MaxCallers), c => Assert.True(IsClosed(c)));
                Assert.InRange(watch.Elapsed.TotalSeconds, 2, 12);
                callers.ForEach(c => c.Close());
                Wait(() =>
                {
                    try
                    {
                        router.Connect();
                        return true;
                    }
                    catch (RouteException)
                    {
                        return false;
                    }
                });
            }

            bool IsClosed(TcpClient client)
            {
                try
                {
                    return client.GetStream().Read(new byte[1], 0, 1) == 0;
                }
                catch (System.IO.IOException e)
                {
                    return (e.InnerException as SocketException)?.SocketErrorCode != SocketError.TimedOut;
                }
            }
        }

        [Fact]
        public void TellsWhyItCannotWait()
        {
            var other = new TcpListener(IPAddress.Loopback, 0) { ExclusiveAddressUse = true };
            other.Start();
            var settings = new RouterSettings { Ports = new[] { "COM7" }, Key = Key, NetworkPort = ((IPEndPoint)other.LocalEndpoint).Port };
            using (var host = new RouterHost(settings, new RouterAccess { IsLocal = true }))
            {
                Assert.Equal(RouteFailureKind.PortInUse, host.Start().Kind);
                Assert.Equal((RouterState.Stopped, RouteFailureKind.PortInUse), (host.Status.State, host.Status.Failure.Kind));
                other.Stop();
                Assert.Null(host.Start());
                Assert.Equal((RouterState.Waiting, true), (host.Status.State, host.Status.Failure == null));
                Assert.Throws<InvalidOperationException>(() => host.Start());
                // Nobody else can take it.
                Assert.Throws<SocketException>(() => new TcpListener(IPAddress.Loopback, settings.NetworkPort).Start());
            }

            Assert.Throws<ArgumentException>(() => new RouterHost(new RouterSettings { Key = Key }));
            Assert.Throws<ArgumentException>(() => new RouterHost(new RouterSettings { Ports = new[] { "COM7" } }));
        }

        [Fact]
        public void WaitsForBothKindsOfAddresses()
        {
            using (var router = new TestRouter(_lines))
            {
                foreach (var host in new[] { "127.0.0.1", "::1", "localhost" }.Where(h => h != "::1" || Socket.OSSupportsIPv6))
                {
                    using (var main = RouteConnection.Open(new Route(RouteDirection.Calls, host, router.Host.Port, RouteKind.Router), Key, SystemClock.Instance, router.Times, CancellationToken.None))
                        Assert.Equal(host, main.Route.Host);
                    router.WaitForEnd();
                }
            }
        }

        [Fact]
        public void TheStatusTellsWhatHappens()
        {
            using (var router = new TestRouter(_lines))
            {
                var seen = new List<RouterState>();
                router.Host.Changed += (sender, e) =>
                {
                    lock (seen)
                        if (seen.Count == 0 || seen.Last() != router.Host.Status.State)
                            seen.Add(router.Host.Status.State);
                };
                Assert.Equal(RouteFailureKind.WrongKey, Assert.Throws<RouteException>(() => router.Connect(key: RouterKey.Create())).Failure.Kind);
                Wait(() => router.Host.Status.Failure?.Kind == RouteFailureKind.WrongKey);
                router.Connect().Dispose();
                router.WaitForEnd();
                Assert.Null(router.Host.Status.Failure);
                router.Host.Stop();
                Assert.Equal(new[] { RouterState.Waiting, RouterState.Connected, RouterState.Waiting, RouterState.Stopped }, seen);
            }

            // It has nothing that could hold a frame or value (FR-025).
            Assert.All(typeof(RouterStatus).GetProperties().Concat(typeof(RouterHost).GetProperties()).Select(p => p.PropertyType),
                t => Assert.Contains(t, new[] { typeof(RouterState), typeof(string), typeof(SerialConnection), typeof(long), typeof(RouteFailure), typeof(PortFailure), typeof(RouterStatus) }));
        }
    }
}

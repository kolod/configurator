using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Routing
{
    /// <summary>Converters of other manufacturers, on the level of the connection (user story 5; FR-020a to FR-021f, SC-009, SC-010).</summary>
    public class ConverterTests
    {
        private const RouteKind Translating = RouteKind.Translating;
        private const RouteKind Transparent = RouteKind.Transparent;
        private const RouteDirection Calls = RouteDirection.Calls;
        private const RouteDirection Waits = RouteDirection.Waits;

        private readonly SimulatedDevice _device = ChangeFixtures.CreateLockable();
        private readonly List<RouteIdentity> _asked = new List<RouteIdentity>();

        /// <summary>The recognition of a converter that says nothing takes all of its time.</summary>
        private static RouteTimes CreateTimes(int networkMs = 1000)
        {
            var times = TestRouter.CreateTimes();
            (times.Recognition, times.Network) = (TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(networkMs));
            return times;
        }

        private SimulatedConverter Create(RouteKind kind, RouteDirection direction = Calls) => new SimulatedConverter(kind, _device.OpenLine, direction: direction);

        private ConverterConnection Open(SimulatedConverter converter, RouteTimes times = null, RouteKind known = RouteKind.Unknown, RouteListener listener = null) =>
            (ConverterConnection)RouteConnection.Open(new Route(converter.Route.Direction, converter.Route.Host, converter.Route.Port, known), null, new SkippingClock(),
                times ?? CreateTimes(), CancellationToken.None, listener ?? new RouteListener { Consent = Agree }, true);

        private bool Agree(RouteIdentity identity, bool isRouterExpected)
        {
            _asked.Add(identity);
            return true;
        }

        private static AdapterInfo Get(IRouteConnection main, RouteKind kind) => main.Adapters.Single(a => a.Route.Kind == kind);

        private static OpenResult TryConnect(IRouteConnection main, RouteKind kind, SessionOptions options = null) => DeviceSession.Open(DriveFixtures.Drive,
            ConnectionAttempt.Manual(DriveFixtures.Drive.Interfaces[0], DriveFixtures.Settings, Get(main, kind)), options, CancellationToken.None,
            (adapter, settings) => main.OpenLine(adapter, settings, false, CancellationToken.None), new SkippingClock());

        private static DeviceSession Connect(IRouteConnection main, RouteKind kind, SessionOptions options = null)
        {
            var result = TryConnect(main, kind, options);
            Assert.True(result.Failure == null, result.Failure?.Kind + " " + result.Failure?.PortFailure?.Kind);
            return result.Session;
        }

        private static LineResult Exchange(ILine line, byte[] frame, int timeoutMs = 300) =>
            line.Exchange(new Configurator.Core.Communication.LineRequest(frame, Core.Communication.EchoMode.None, TimeSpan.FromMilliseconds(timeoutMs), TimeSpan.Zero,
                Core.Communication.Modbus.ModbusFrame.GetAnswerLength(frame)), CancellationToken.None);

        private static byte[] ReadOf(string key) => Core.Communication.Modbus.ModbusFrame.Read(1, 3, ChangeFixtures.Register(key), 1);

        /// <summary>
        /// Acceptance scenarios 2 and 3: values, requests and reports are those of a direct connection, whatever else the converter sends
        /// (FR-021b, FR-021e, SC-010).
        /// </summary>
        [Theory]
        [InlineData(Translating, Calls, false)]
        [InlineData(Translating, Waits, true)]
        [InlineData(Transparent, Calls, true)]
        [InlineData(Transparent, Waits, false)]
        public void GivesTheSameAsADirectConnection(RouteKind kind, RouteDirection direction, bool isTalkative)
        {
            var direct = ChangeFixtures.CreateLockable();
            var expected = RoutedDeviceTests.Work(direct, direct.OpenLine, direct.Clock, DriveFixtures.Adapter);
            using (var converter = Create(kind, direction))
            {
                if (isTalkative)
                    (converter.Greeting, converter.SignOfLife, converter.HasOtherProgram) = (new byte[] { 0xD8, 0xB0, 0x4C, 1, 2, 3 }, new byte[] { 0xFE, 0, 0, 7 }, true);
                using (var main = Open(converter.Start()))
                {
                    Assert.Equal(isTalkative ? "D8-B0-4C-01-02-03" : null, main.Identity.Greeting);
                    var actual = RoutedDeviceTests.Work(_device, (adapter, settings) => main.OpenLine(adapter, settings, false, CancellationToken.None), new SkippingClock(), Get(main, kind));
                    Assert.Equal(expected.Requests, actual.Requests);
                    Assert.Equal(expected.Values, actual.Values);
                    Assert.Equal(expected.Report, actual.Report);
                    Assert.Equal(direct.Registers.OrderBy(r => r.Key), _device.Registers.OrderBy(r => r.Key));
                    Assert.Null(main.Failure);
                }

                Assert.Equal(1, converter.Connections);
                // The question, and then only what the device needs. Unit 0 may be turned into device 1.
                Assert.Equal(RouterMessage.Identify().ToBytes(), converter.Received[0].Take(11));
                Assert.All(converter.Received.Skip(1), r => Assert.Equal((1, true), (kind == Translating ? r[6] : r[0], (kind == Translating ? r[7] : r[1]) == 3 || (kind == Translating ? r[7] : r[1]) == 6)));
            }
        }

        /// <summary>SC-009, with the times of the program.</summary>
        [Fact]
        public void ARouterAndAConverterAreToldApartInTime()
        {
            var lines = new SimulatedLines();
            lines.Add(DriveFixtures.Adapter);
            using (var router = new TestRouter(lines))
            using (var converter = Create(Transparent).Start())
            {
                foreach (var key in new[] { TestRouter.Key, null })
                {
                    var watch = Stopwatch.StartNew();
                    using (var main = RouteConnection.Open(converter.Route, key, SystemClock.Instance, RouteTimes.Default, CancellationToken.None, new RouteListener { Consent = Agree }, true))
                        Assert.IsType<ConverterConnection>(main);
                    Assert.InRange(watch.Elapsed.TotalSeconds, 0, 3);
                }

                Assert.Equal(2, _asked.Count);
                using (var main = RouteConnection.Open(router.Route, TestRouter.Key, SystemClock.Instance, RouteTimes.Default, CancellationToken.None, new RouteListener { Consent = Agree }, true))
                    Assert.IsType<RouteConnection>(main);
                // Without a key it is a router nevertheless.
                Assert.Equal(RouteFailureKind.WrongKey, Assert.Throws<RouteException>(() => RouteConnection.Open(router.Route, null, SystemClock.Instance, RouteTimes.Default,
                    CancellationToken.None, new RouteListener { Consent = Agree }, true)).Failure.Kind);
                Assert.Equal(2, _asked.Count);
                Assert.Empty(_device.Requests);
            }
        }

        /// <summary>Without agreement nothing is used and nothing else is sent (FR-021a).</summary>
        [Theory]
        [InlineData(false, RouteKind.Unknown, false)]
        [InlineData(true, RouteKind.Unknown, true)]
        [InlineData(false, RouteKind.Router, true)]
        [InlineData(false, RouteKind.Translating, false)]
        public void WithoutConsentItIsNotUsed(bool hasKey, RouteKind known, bool isRouterExpected)
        {
            using (var converter = Create(Translating).Start())
            {
                var route = new Route(Calls, "127.0.0.1", converter.Route.Port, known);
                var expected = new List<bool>();
                foreach (var listener in new[] { null, new RouteListener(), new RouteListener { Consent = (identity, isExpected) => { expected.Add(isExpected); return false; } } })
                    Assert.Equal(RouteFailureKind.NotARouter, Assert.Throws<RouteException>(() =>
                        RouteConnection.Open(route, hasKey ? TestRouter.Key : null, SystemClock.Instance, CreateTimes(), CancellationToken.None, listener, true)).Failure.Kind);
                Assert.Equal(new[] { isRouterExpected }, expected);
                Assert.Empty(_device.Requests);
                Assert.All(converter.Received, r => Assert.Equal(RouterMessage.Identify().ToBytes(), r));
                TestRouter.Wait(() => !converter.IsConnected);
            }
        }

        /// <summary>FR-021a: whoever waits with a key cannot be led to agree to a stranger.</summary>
        [Fact]
        public async Task WaitingWithAKeyRefusesItWithoutAQuestion()
        {
            var refusals = new List<RouteRefusal>();
            using (var source = new CancellationTokenSource())
            using (var converter = Create(Translating, Waits).Start())
            {
                converter.Statement = new[] { "Fictional", "Gate", "3" };
                var waiting = TestRouter.Run(() => RouteConnection.Open(converter.Route, TestRouter.Key, SystemClock.Instance, CreateTimes(), source.Token, new RouteListener
                {
                    Consent = Agree,
                    OnRefused = r =>
                    {
                        lock (refusals)
                            refusals.Add(r);
                    }
                }, true));
                TestRouter.Wait(() =>
                {
                    lock (refusals)
                        return refusals.Count > 1;
                });
                Assert.False(waiting.IsCompleted);
                source.Cancel();
                await Assert.ThrowsAsync<RouteException>(() => waiting);
                Assert.Empty(_asked);
                Assert.All(refusals, r => Assert.Equal(("127.0.0.1", RouteFailureKind.NotARouter), (r.Address, r.Failure.Kind)));
            }
        }

        /// <summary>FR-020b: what it tells is shown and nothing is guessed.</summary>
        [Fact]
        public void ShowsWhatItTells()
        {
            foreach (var kind in new[] { Translating, Transparent })
            foreach (var direction in new[] { Calls, Waits })
            foreach (var isStating in new[] { true, false })
            {
                var isKnown = isStating && kind == Translating;
                using (var converter = Create(kind, direction))
                {
                    converter.NoAnswer = null;
                    converter.Statement = isStating ? new[] { "Fictional", "Gate 1", "3.2" } : null;
                    converter.Greeting = Encoding.ASCII.GetBytes("Hall 5");
                    using (var main = Open(converter.Start()))
                    {
                        var identity = Assert.Single(_asked);
                        Assert.Equal((isKnown ? "Fictional" : null, isKnown ? "Gate 1" : null, isKnown ? "3.2" : null, "Hall 5"), (identity.Manufacturer, identity.Model, identity.Version, identity.Greeting));
                        Assert.Equal((direction == Waits ? "127.0.0.1" : null, isKnown ? Translating : RouteKind.Unknown), (identity.Address, identity.Kind));
                        Assert.Equal((isKnown ? Translating : RouteKind.Unknown, isKnown ? "Fictional Gate 1" : "Hall 5"), (main.Route.Kind, main.Route.Name));
                        Assert.Equal(isKnown ? 1 : 2, main.Adapters.Count);
                        Assert.All(main.Adapters, a => Assert.Equal((true, "", null), (a.IsConverter, a.Port, a.ToIdentity())));
                    }
                }

                _asked.Clear();
            }
        }

        /// <summary>The refusal of the question shows a translating converter as well; an echo of it shows nothing.</summary>
        [Fact]
        public async Task ARefusalShowsTheKindAndAnEchoDoesNot()
        {
            using (var converter = Create(Translating).Start())
            using (var main = Open(converter))
                Assert.Equal((Translating, null, null), (main.Route.Kind, main.Route.Name, main.Identity.Greeting));

            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                var echo = TestRouter.Run(() =>
                {
                    using (var client = listener.AcceptTcpClient())
                    {
                        var chunk = new byte[100];
                        var requests = 0;
                        for (var count = client.GetStream().Read(chunk, 0, 100); count > 0; count = client.GetStream().Read(chunk, 0, 100), requests++)
                            client.GetStream().Write(chunk, 0, count);
                        return requests;
                    }
                });
                var route = new Route(Calls, "127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, RouteKind.Unknown);
                using (var main = RouteConnection.Open(route, null, SystemClock.Instance, CreateTimes(), CancellationToken.None, new RouteListener { Consent = Agree }, true))
                {
                    Assert.Equal((RouteKind.Unknown, 2), (main.Route.Kind, main.Adapters.Count));
                    using (var line = main.OpenLine(Get(main, Translating), DriveFixtures.Settings, true, CancellationToken.None))
                        foreach (var function in new[] { 1, 3, 4 })
                            Assert.Empty(Exchange(line, Core.Communication.Modbus.ModbusFrame.Read(1, function, 7, 1), 50).Received);
                    Assert.Equal((RouteKind.Unknown, 2), (main.Route.Kind, main.Adapters.Count));
                }

                Assert.Equal(4, await echo);
            }
            finally
            {
                listener.Stop();
            }
        }

        /// <summary>The known kind comes first, then the one that fits the network port (research R-9).</summary>
        [Theory]
        [InlineData(502, RouteKind.Unknown, Translating)]
        [InlineData(47502, RouteKind.Unknown, Transparent)]
        [InlineData(4196, RouteKind.Router, Transparent)]
        [InlineData(502, Transparent, Transparent)]
        [InlineData(47502, Translating, Translating)]
        public void TheLikelyKindIsTriedFirst(int port, RouteKind known, RouteKind first)
        {
            using (var converter = Create(Translating).Start())
            {
                var client = new TcpClient();
                client.Connect(IPAddress.Loopback, converter.Route.Port);
                using (var main = new ConverterConnection(new Route(Calls, "converter.example", port, known), new RouteIdentity(RouteKind.Unknown), client, SystemClock.Instance, CreateTimes(), null, true))
                {
                    Assert.Equal(new[] { first, first == Translating ? Transparent : Translating }, main.Adapters.Select(a => a.Route.Kind));
                    main.Confirm(main.Adapters[1]);
                    main.Confirm(first);
                    Assert.Equal((main.Identity.Kind, main.Identity.Kind), (main.Route.Kind, Assert.Single(main.Adapters).Route.Kind));
                    Assert.NotEqual(first, main.Route.Kind);
                }
            }
        }

        /// <summary>
        /// The question and the messages of one kind mean nothing on the line of the other (FR-020a): no device takes them for a request.
        /// </summary>
        [Fact]
        public void NothingIsAValidFrameByChance()
        {
            var random = new Random(7);
            ushort transaction = 0;
            for (var i = 0; i < 200000; i++)
            {
                var frame = SimulatedDevice.Seal(new[] { (byte)random.Next(1, 248), (byte)(i % 2 == 0 ? 3 : 6), (byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256) });
                var message = ModbusTcp.FromFrame(ref transaction, frame);
                Assert.InRange(message[0], 248, 253);
                if (i % 50 == 0)
                    Assert.NotEqual(SimulatedDevice.Seal(message.Take(message.Length - 2)), message);
                Assert.True(!Core.Communication.Modbus.ModbusFrame.IsIntact(message, 0, message.Length, message.Length));
            }

            var question = RouterMessage.Identify().ToBytes();
            Assert.NotEqual(SimulatedDevice.Seal(question.Take(question.Length - 2)), question);
            Assert.InRange(question[0], 248, 255);
        }

        /// <summary>In the wrong form no device answers, and nothing was written; the right one works afterwards with a new network connection (FR-021).</summary>
        [Theory]
        [InlineData(Translating, Calls)]
        [InlineData(Translating, Waits)]
        [InlineData(Transparent, Calls)]
        [InlineData(Transparent, Waits)]
        public void TheOtherKindNeedsANewConnection(RouteKind kind, RouteDirection direction)
        {
            var waiting = new List<bool>();
            using (var converter = Create(kind, direction))
            {
                converter.NoAnswer = null;
                using (var main = Open(converter.Start(), CreateTimes(300), listener: new RouteListener { Consent = Agree, OnWaiting = waiting.Add }))
                {
                    Assert.Equal(ExchangeKind.NoAnswer, TryConnect(main, kind == Translating ? Transparent : Translating, new SessionOptions(50, 0)).Failure.Kind);
                    Assert.Empty(_device.Requests);
                    Assert.Equal(RouteKind.Unknown, main.Route.Kind);
                    var before = converter.Connections;
                    Assert.True(before == 1 || direction == Calls);
                    using (var session = Connect(main, kind))
                    {
                        Assert.Equal("22", session.Identity.Model);
                        main.Confirm(session.Attempt.Adapter);
                    }

                    Assert.Equal((kind, before + 1), (main.Route.Kind, converter.Connections));
                    Assert.Equal(direction == Waits ? new[] { true, false } : new bool[0], waiting);
                    Assert.Empty(_device.Writes);
                }
            }
        }

        /// <summary>FR-021a: the user has agreed to one converter, so nobody else is accepted in its place, and the waiting can be stopped.</summary>
        [Fact]
        public async Task OnlyTheSameConverterMayCallAgain()
        {
            var refusals = new List<RouteRefusal>();
            using (var converter = Create(Transparent, Waits).Start())
            {
                converter.NoAnswer = null;
                using (var main = Open(converter, CreateTimes(300), listener: new RouteListener
                {
                    Consent = Agree,
                    OnRefused = r =>
                    {
                        lock (refusals)
                            refusals.Add(r);
                    }
                }))
                {
                    TryConnect(main, Translating, new SessionOptions(50, 0));
                    converter.IsResting = true;
                    using (var source = new CancellationTokenSource())
                    using (var stranger = new SimulatedConverter(Transparent, (adapter, settings) => new BusyLine()))
                    {
                        var opening = TestRouter.Run(() => main.OpenLine(Get(main, Transparent), DriveFixtures.Settings, true, source.Token));
                        CallFrom("127.0.0.2", main.Route.Port);
                        TestRouter.Wait(() =>
                        {
                            lock (refusals)
                                return refusals.Count > 0;
                        });
                        Assert.Equal(("127.0.0.2", RouteFailureKind.OtherCaller), (refusals[0].Address, refusals[0].Failure.Kind));
                        Assert.False(opening.IsCompleted);
                        source.Cancel();
                        await Assert.ThrowsAsync<OperationCanceledException>(() => opening);
                    }

                    // The port is not left open, and the next attempt waits again.
                    TestRouter.Wait(() => IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().All(l => l.Port != main.Route.Port));
                    Assert.Null(main.Failure);
                    converter.IsResting = false;
                    // Also if it is the kind that was used before the waiting.
                    using (var line = main.OpenLine(Get(main, Translating), DriveFixtures.Settings, true, CancellationToken.None))
                        Assert.Equal(LineStatus.Done, Exchange(line, ReadOf("F0.00"), 50).Status);
                    using (var session = Connect(main, Transparent))
                        Assert.Equal("22", session.Identity.Model);
                }
            }

            void CallFrom(string address, int port) => TestRouter.Wait(() =>
            {
                using (var client = new TcpClient(new IPEndPoint(IPAddress.Parse(address), 0)))
                {
                    try
                    {
                        client.Connect(IPAddress.Loopback, port);
                        return client.GetStream().Read(new byte[1], 0, 1) == 0;
                    }
                    catch (SocketException)
                    {
                        return false;
                    }
                    catch (System.IO.IOException)
                    {
                        return true;
                    }
                }
            });
        }

        /// <summary>Exceptions 0A and 0B, and silence, all mean that no device has answered (FR-021b, FR-021e).</summary>
        [Theory]
        [InlineData(0x0A)]
        [InlineData(0x0B)]
        [InlineData(null)]
        public void AMissingAnswerIsNoRefusal(int? exception)
        {
            using (var converter = Create(Translating))
            {
                converter.NoAnswer = (byte?)exception;
                converter.Statement = new[] { "Fictional", "Gate", "3" };
                using (var main = Open(converter.Start(), CreateTimes(300)))
                using (var line = (ConverterLine)main.OpenLine(main.Adapters[0], DriveFixtures.Settings, false, CancellationToken.None))
                {
                    _device.IsAbsent = true;
                    var result = Exchange(line, ReadOf("F0.00"), 50);
                    Assert.Equal((LineStatus.Done, 0, null), (result.Status, result.Received.Length, result.ReceivedAt));
                    Assert.Equal(exception != null, line.IsConfirmed);
                    _device.IsAbsent = false;
                    // The refusal of a device stays one.
                    Assert.Equal(SimulatedDevice.Seal(new byte[] { 1, 0x83, 2 }), Exchange(line, Core.Communication.Modbus.ModbusFrame.Read(1, 3, 0x7777, 1)).Received);
                    Assert.True(line.IsConfirmed);
                }
            }
        }

        /// <summary>
        /// FR-021e, SC-010: the answer to one request never counts for the next one, and a write without an answer stays unknown although
        /// the converter tells the new value afterwards.
        /// </summary>
        [Theory]
        [InlineData(Translating, Calls, Delivery.Missing)]
        [InlineData(Translating, Waits, Delivery.Late)]
        [InlineData(Transparent, Calls, Delivery.Late)]
        [InlineData(Transparent, Calls, Delivery.Missing)]
        [InlineData(Transparent, Waits, Delivery.Late)]
        public void AWriteWithoutAnAnswerStaysUnknown(RouteKind kind, RouteDirection direction, Delivery delivery)
        {
            using (var converter = Create(kind, direction))
            {
                (converter.NoAnswer, converter.HasMemory, converter.LateMs) = (null, true, direction == Waits ? 1500 : 0);
                using (var main = Open(converter.Start()))
                using (var session = Connect(main, kind, new SessionOptions(100, 0)))
                {
                    converter.Deliver = (number, frame) => frame[1] == 6 ? delivery : Delivery.Normal;
                    var plan = ChangeFixtures.Plan(session, ("F1.00", 5));
                    var report = ChangeFixtures.Execute(plan, new Decisions { ConverterAccepted = true, Passwords = new[] { RawValue.FromInteger(ChangeFixtures.Password) } });
                    Assert.Equal("F1.00=Unknown", ChangeFixtures.Text(report));
                    Assert.Single(_device.Writes, w => w.Register == ChangeFixtures.Register("F1.00"));
                }

                Assert.Equal(kind == Transparent && direction == Calls ? 2 : 1, Math.Min(2, converter.Connections));
            }
        }

        /// <summary>The same for reading: one register looks like any other in an answer.</summary>
        [Theory]
        [InlineData(Translating, Calls)]
        [InlineData(Transparent, Calls)]
        [InlineData(Transparent, Waits)]
        public void ALateAnswerIsNotTakenForTheNext(RouteKind kind, RouteDirection direction)
        {
            using (var converter = Create(kind, direction))
            {
                (converter.NoAnswer, converter.LateMs) = (null, direction == Waits ? 1500 : 0);
                using (var main = Open(converter.Start()))
                using (var line = main.OpenLine(Get(main, kind), DriveFixtures.Settings, false, CancellationToken.None))
                {
                    converter.Deliver = (number, frame) => number == 1 ? Delivery.Late : Delivery.Normal;
                    Assert.Empty(Exchange(line, ReadOf("F0.00"), 100).Received);
                    var result = Exchange(line, ReadOf("F0.07"), 100);
                    Assert.Equal(SimulatedDevice.Seal(new byte[] { 1, 3, 2, 5000 >> 8, 5000 & 255 }), result.Received);
                    Assert.Equal(kind == Transparent ? 7 : 0, result.Late.Length);
                    Assert.Equal(kind == Transparent && direction == Calls ? 2 : 1, converter.Connections);
                }
            }
        }

        /// <summary>"Nobody has answered" can be told only by a translating converter, also if it said nothing at the beginning.</summary>
        [Fact]
        public void AnyAnswerShowsTheKind()
        {
            using (var converter = Create(Translating))
            {
                converter.NoAnswer = null;
                using (var main = Open(converter.Start()))
                using (var line = main.OpenLine(Get(main, Translating), DriveFixtures.Settings, true, CancellationToken.None))
                {
                    Assert.Equal((RouteKind.Unknown, 2), (main.Route.Kind, main.Adapters.Count));
                    converter.NoAnswer = 0x0B;
                    Assert.Empty(Exchange(line, Core.Communication.Modbus.ModbusFrame.Read(9, 3, 0, 1), 50).Received);
                    Assert.Equal((Translating, Translating, Translating), (main.Route.Kind, main.Identity.Kind, Assert.Single(main.Adapters).Route.Kind));
                }
            }
        }

        /// <summary>A sign of life at rest does not belong to the next answer.</summary>
        [Fact]
        public void WhatComesAtRestIsForgotten()
        {
            using (var converter = Create(Transparent))
            {
                using (var main = Open(converter.Start()))
                using (var line = main.OpenLine(Get(main, Transparent), DriveFixtures.Settings, false, CancellationToken.None))
                {
                    var answer = Exchange(line, ReadOf("F0.00")).Received;
                    Assert.Equal(7, answer.Length);
                    converter.Say(new byte[] { 0xFE, 0, 0, 7 });
                    // It is on its way.
                    Thread.Sleep(200);
                    Assert.Equal(answer, Exchange(line, ReadOf("F0.00")).Received);
                }
            }
        }

        /// <summary>Most addresses are silent in a search, and a small device cannot stand one connection after the other (research R-11).</summary>
        [Fact]
        public void ASearchMakesNoNewConnections()
        {
            using (var converter = Create(Transparent).Start())
            using (var main = Open(converter, CreateTimes(50)))
            using (var line = main.OpenLine(Get(main, Transparent), DriveFixtures.Settings, true, CancellationToken.None))
            {
                foreach (var address in new[] { 2, 3, 3, 4, 2, 5 })
                    Assert.Empty(Exchange(line, Core.Communication.Modbus.ModbusFrame.Read(address, 3, 0, 1), 20).Received);
                Assert.Empty(Exchange(line, Core.Communication.Modbus.ModbusFrame.Read(3, 3, 1, 1), 20).Received);
                Assert.Equal(7, Exchange(line, ReadOf("F0.00")).Received.Length);
                Assert.Equal(1, converter.Connections);
            }
        }

        /// <summary>FR-021c: what was read back came from its memory, and the report does not hide that.</summary>
        [Theory]
        [InlineData(Translating)]
        [InlineData(Transparent)]
        public void TheReportTellsWhoConfirmed(RouteKind kind)
        {
            using (var converter = Create(kind))
            {
                converter.HasMemory = true;
                using (var main = Open(converter.Start()))
                using (var session = Connect(main, kind))
                {
                    var register = ChangeFixtures.Register("F1.00");
                    var before = _device.Registers[register];
                    // The device accepts it and keeps the old value.
                    _device.OnWrite = (r, value) => r == register ? before : value;
                    var plan = ChangeFixtures.Plan(session, ("F1.00", 5));
                    Assert.Contains(Decision.ConverterAccepted, plan.NeededDecisions);
                    var report = ChangeFixtures.Execute(plan, new Decisions { ConverterAccepted = true, Passwords = new[] { RawValue.FromInteger(ChangeFixtures.Password) } });
                    var result = Assert.Single(report.Results);
                    Assert.Equal(before, _device.Registers[register]);
                    Assert.Equal((kind == Translating, kind == Translating), (report.IsThroughMemory, result.IsConfirmedByConverter));
                    Assert.Equal(kind == Translating ? WriteState.Written : WriteState.Different, result.State);
                    Assert.Equal(kind == Translating ? "Written and confirmed by the converter." : "The device holds another value than the one sent.",
                        DeviceText.Get(result, DriveFixtures.Drive.Interfaces[0], "en"));
                    // The decision is needed once in each connection.
                    Assert.DoesNotContain(Decision.ConverterAccepted, ChangeFixtures.Plan(session, ("F1.01", 5)).NeededDecisions);
                }
            }
        }

        /// <summary>One that the program calls may end a connection at rest; one that has called is gone then.</summary>
        [Theory]
        [InlineData(Translating, Calls)]
        [InlineData(Transparent, Calls)]
        [InlineData(Translating, Waits)]
        [InlineData(Transparent, Waits)]
        public void AnEndAtRestIsALossOnlyIfTheConverterCalls(RouteKind kind, RouteDirection direction)
        {
            using (var converter = Create(kind, direction).Start())
            using (var main = Open(converter))
            {
                var losses = 0;
                main.Lost += m => Interlocked.Increment(ref losses);
                using (var line = main.OpenLine(Get(main, kind), DriveFixtures.Settings, false, CancellationToken.None))
                {
                    Assert.Equal(7, Exchange(line, ReadOf("F0.00")).Received.Length);
                    converter.IsResting = true;
                    converter.Cut();
                    if (direction == Waits)
                    {
                        TestRouter.Wait(() => losses == 1);
                        Assert.Equal(PortFailureKind.ConnectionLost, main.Failure.Kind);
                        Assert.Equal((LineStatus.PortFailed, null), (Exchange(line, ReadOf("F0.00")).Status, Exchange(line, ReadOf("F0.00")).SentAt));
                    }
                    else
                    {
                        Thread.Sleep(100);
                        Assert.Equal(7, Exchange(line, ReadOf("F0.00")).Received.Length);
                        Assert.Equal((2, 0, null), (converter.Connections, losses, main.Failure));
                    }
                }
            }
        }

        /// <summary>It is switched off: the program tries for a while and then tells it.</summary>
        [Fact]
        public void AConverterThatIsGoneIsALostConnection()
        {
            var times = CreateTimes();
            times.Connecting = TimeSpan.FromSeconds(1);
            var converter = Create(Transparent).Start();
            using (var main = Open(converter, times))
            using (var line = main.OpenLine(Get(main, Transparent), DriveFixtures.Settings, false, CancellationToken.None))
            {
                var losses = 0;
                main.Lost += m => losses++;
                converter.Dispose();
                Thread.Sleep(100);
                var result = Exchange(line, ReadOf("F0.00"));
                Assert.Equal((LineStatus.PortFailed, PortFailureKind.ConnectionLost, null), (result.Status, result.Failure.Kind, result.SentAt));
                Assert.Equal((1, PortFailureKind.ConnectionLost), (losses, main.Failure.Kind));
            }
        }
    }
}

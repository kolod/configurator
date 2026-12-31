using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Communication;
using Xunit;
using static Configurator.Core.Tests.Routing.TestRouter;

namespace Configurator.Core.Tests.Routing
{
    /// <summary>The main program waits, and the router calls (user story 2; FR-003, FR-014, FR-015, FR-018, FR-019).</summary>
    public class RouteWaiterTests
    {
        private readonly SimulatedLines _lines = new SimulatedLines();
        private readonly ConcurrentQueue<RouteRefusal> _refusals = new ConcurrentQueue<RouteRefusal>();

        public RouteWaiterTests() => _lines.AddDrive(_lines.Add(DriveFixtures.Adapter), DriveFixtures.Settings);

        /// <summary>Only looks: a test that opens the port itself would be in the way.</summary>
        private static bool IsFree(int port) => IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().All(l => l.Port != port);

        private static Route At(int port) => new Route(RouteDirection.Waits, null, port, RouteKind.Router);

        private Task<IRouteConnection> Wait(int port, CancellationToken token = default(CancellationToken), RouterKey key = null, RouteTimes times = null) =>
            Run(() => RouteConnection.Open(At(port), key ?? Key, SystemClock.Instance, times ?? CreateTimes(), token, new RouteListener { OnRefused = _refusals.Enqueue }, true));

        private RouterHost Call(int port, RouterKey key = null, RouteTimes times = null, string host = "127.0.0.1")
        {
            var settings = new RouterSettings { Ports = new[] { "COM7" }, Direction = RouteDirection.Calls, Host = host, NetworkPort = port, Key = key ?? Key, Name = "Hall 3", Version = "1.0" };
            var router = new RouterHost(settings, new RouterAccess { OpenLine = _lines.OpenLine, GetAdapters = () => _lines.Adapters, Clock = _lines.Clock, Times = times ?? CreateTimes() });
            Assert.Null(router.Start());
            return router;
        }

        private static async Task<RouteFailure> Fails(Task task) => (await Assert.ThrowsAsync<RouteException>(() => task)).Failure;

        /// <summary>Acceptance scenarios 1 and 3: it does not matter who begins.</summary>
        [Fact]
        public async Task TheRouterMayCallBeforeTheProgramWaits()
        {
            var port = GetFreePort();
            using (var router = Call(port))
            {
                TestRouter.Wait(() => router.Status.Failure != null);
                Assert.Equal((RouterState.Calling, RouteFailureKind.NotReachable), (router.Status.State, router.Status.Failure.Kind));
                using (var main = await Wait(port))
                {
                    TestRouter.Wait(() => router.Status.State == RouterState.Connected);
                    Assert.Equal(("127.0.0.1", null), (router.Status.Address, router.Status.Failure));
                    Assert.Equal(("Hall 3", "1.0", "127.0.0.1"), (main.Identity.Name, main.Identity.Version, main.Identity.Address));
                    Assert.Equal((At(port), "Hall 3"), (main.Route, main.Route.Name));
                    Assert.Equal(main.Route, Assert.Single(main.Adapters).Route);
                }

                // After every end it calls again without anybody at the router.
                TestRouter.Wait(() => router.Status.State == RouterState.Calling);
                using (await Wait(port))
                    TestRouter.Wait(() => router.Status.State == RouterState.Connected);
            }
        }

        [Fact]
        public async Task TheNetworkPortIsOpenOnlyWhileWaiting()
        {
            var port = GetFreePort();
            using (var source = new CancellationTokenSource())
            {
                var waiting = Wait(port, source.Token);
                TestRouter.Wait(() => !IsFree(port));
                await Task.Delay(300);
                Assert.False(waiting.IsCompleted);
                source.Cancel();
                Assert.Equal(RouteFailureKind.Cancelled, (await Fails(waiting)).Kind);
                Assert.True(IsFree(port));
            }

            var second = Wait(port);
            TestRouter.Wait(() => !IsFree(port));
            using (Call(port))
            using (var main = await second)
            {
                Assert.True(IsFree(port));
                Assert.Null(main.Failure);
            }

            Assert.True(IsFree(port));
            Assert.Empty(_refusals);
        }

        /// <summary>Stopping does not wait for somebody who has called and says nothing.</summary>
        [Fact]
        public async Task StoppingEndsCallsThatAreNotFinished()
        {
            var port = GetFreePort();
            using (var source = new CancellationTokenSource())
            using (var stranger = new TcpClient(AddressFamily.InterNetwork) { ReceiveTimeout = 10000 })
            {
                var waiting = Wait(port, source.Token);
                TestRouter.Wait(() => !IsFree(port));
                stranger.Connect(IPAddress.Loopback, port);
                Assert.Equal(RouterMessage.Identify().ToBytes()[0], stranger.GetStream().ReadByte());
                var watch = Stopwatch.StartNew();
                source.Cancel();
                Assert.Equal(RouteFailureKind.Cancelled, (await Fails(waiting)).Kind);
                Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
                Assert.True(HasEnded(stranger));
                Assert.True(IsFree(port));
                Assert.Empty(_refusals);
            }
        }

        private static bool HasEnded(TcpClient client)
        {
            try
            {
                while (client.GetStream().ReadByte() >= 0)
                {
                }

                return true;
            }
            catch (System.IO.IOException e)
            {
                return (e.InnerException as SocketException)?.SocketErrorCode != SocketError.TimedOut;
            }
        }

        [Fact]
        public async Task AWrongKeyIsToldOnBothSidesAndTheWaitingGoesOn()
        {
            var port = GetFreePort();
            var times = CreateTimes();
            times.CallAgain = new[] { TimeSpan.FromMilliseconds(20), TimeSpan.FromMinutes(5) };
            var waiting = Wait(port);
            TestRouter.Wait(() => !IsFree(port));
            using (var stranger = Call(port, RouterKey.Create(), times))
            {
                TestRouter.Wait(() => _refusals.Count > 0 && stranger.Status.Failure != null);
                var refusal = Assert.Single(_refusals);
                Assert.Equal(("127.0.0.1", RouteFailureKind.WrongKey), (refusal.Address, refusal.Failure.Kind));
                Assert.Equal((RouterState.Calling, RouteFailureKind.WrongKey), (stranger.Status.State, stranger.Status.Failure.Kind));
                // It waits for the longest time before it tries this again.
                await Task.Delay(500);
                Assert.Single(_refusals);
                Assert.False(waiting.IsCompleted);
                using (Call(port))
                using (var main = await waiting)
                    Assert.Equal("Hall 3", main.Identity.Name);
                Assert.Equal(RouterState.Calling, stranger.Status.State);
            }
        }

        /// <summary>FR-021a: a caller that is no router is refused, without a key as well as with one.</summary>
        [Fact]
        public async Task WithoutAKeyARouterIsRefused()
        {
            var port = GetFreePort();
            using (var source = new CancellationTokenSource())
            {
                var waiting = Run(() => RouteConnection.Open(At(port), null, SystemClock.Instance, CreateTimes(), source.Token, new RouteListener { OnRefused = _refusals.Enqueue }, true));
                using (Call(port))
                {
                    TestRouter.Wait(() => _refusals.Count > 0);
                    Assert.All(_refusals, r => Assert.Equal(RouteFailureKind.WrongKey, r.Failure.Kind));
                    Assert.False(waiting.IsCompleted);
                    source.Cancel();
                    await Fails(waiting);
                }
            }
        }

        /// <summary>FR-015.</summary>
        [Fact]
        public async Task ASecondRouterDoesNotDisturbTheFirst()
        {
            var port = GetFreePort();
            using (var first = Call(port))
            using (var main = await Wait(port))
            using (var second = Call(port))
            {
                TestRouter.Wait(() => second.Status.Failure != null);
                Assert.Equal((RouterState.Calling, RouteFailureKind.NotReachable), (second.Status.State, second.Status.Failure.Kind));
                Assert.Equal(RouterState.Connected, first.Status.State);
                using (var line = main.OpenLine(main.Adapters[0], DriveFixtures.Settings, false, CancellationToken.None))
                    Assert.Equal(7, line.Exchange(Read(), CancellationToken.None).Received.Length);
            }
        }

        /// <summary>Both call at the same moment; only one gets in, and the other one is free again.</summary>
        [Fact]
        public async Task OnlyOneOfSeveralRoutersGetsIn()
        {
            for (var i = 0; i < 5; i++)
            {
                var port = GetFreePort();
                var routers = Enumerable.Range(0, 3).Select(n => Call(port)).ToList();
                using (var main = await Wait(port))
                {
                    TestRouter.Wait(() => routers.Count(r => r.Status.State == RouterState.Connected) == 1);
                    Assert.Null(main.Failure);
                }

                routers.ForEach(r => r.Dispose());
            }
        }

        /// <summary>Both have proved the key before either is let in: the connection with the other one is ended.</summary>
        [Fact]
        public async Task TheSlowerOneOfTwoIsSentAway()
        {
            var port = GetFreePort();
            using (var routers = new BlockingCollection<TestRouter>())
            using (var barrier = new Barrier(2))
            using (var one = new TestRouter(_lines))
            using (var two = new TestRouter(_lines))
            using (var first = new TcpClient(AddressFamily.InterNetwork))
            using (var second = new TcpClient(AddressFamily.InterNetwork))
            {
                routers.Add(one);
                routers.Add(two);
                var waiting = Run(() => RouteReceiver.Wait(port, true, (caller, address) =>
                {
                    var connection = routers.Take().Connect();
                    Assert.True(barrier.SignalAndWait(20000));
                    return connection;
                }, _refusals.Enqueue, CancellationToken.None));
                TestRouter.Wait(() => !IsFree(port));
                first.Connect(IPAddress.Loopback, port);
                second.Connect(IPAddress.Loopback, port);
                using (var main = await waiting)
                {
                    TestRouter.Wait(() => one.IsFree || two.IsFree);
                    Assert.False(one.IsFree && two.IsFree);
                    Assert.Null(main.Failure);
                    Assert.Empty(_refusals);
                }
            }
        }

        [Fact]
        public async Task OnlyAFewAreExaminedAtTheSameTime()
        {
            var port = GetFreePort();
            var examined = 0;
            using (var source = new CancellationTokenSource())
            using (var goOn = new ManualResetEventSlim())
            {
                var waiting = Run(() => RouteReceiver.Wait(port, true, (caller, address) =>
                {
                    Interlocked.Increment(ref examined);
                    goOn.Wait();
                    throw new RouteException(RouteFailureKind.NotARouter);
                }, _refusals.Enqueue, source.Token));
                TestRouter.Wait(() => !IsFree(port));
                var callers = Enumerable.Range(0, RouteReceiver.MaxCallers + 2).Select(i => new TcpClient(AddressFamily.InterNetwork) { ReceiveTimeout = 10000 }).ToList();
                callers.ForEach(c => c.Connect(IPAddress.Loopback, port));
                Assert.All(callers.Skip(RouteReceiver.MaxCallers), c => Assert.True(HasEnded(c)));
                TestRouter.Wait(() => examined == RouteReceiver.MaxCallers);
                goOn.Set();
                TestRouter.Wait(() => _refusals.Count == RouteReceiver.MaxCallers);
                Assert.Equal(RouteReceiver.MaxCallers, examined);
                source.Cancel();
                await Fails(waiting);
                callers.ForEach(c => c.Close());
            }
        }

        /// <summary>The user has not entered any address, so the one of the caller is all that is known.</summary>
        [Fact]
        public void ARouterWithoutANameIsNamedByItsAddress()
        {
            using (var router = new TestRouter(_lines, direction: RouteDirection.Waits))
            {
                router.Settings.Name = " ";
                using (var main = router.Connect())
                {
                    Assert.Equal((null, "127.0.0.1"), (main.Identity.Name, main.Route.Name));
                    Assert.Equal("127.0.0.1", main.Adapters[0].Route.Name);
                }
            }
        }

        [Fact]
        public async Task ANetworkPortInUseIsTold()
        {
            var other = new TcpListener(IPAddress.Loopback, 0) { ExclusiveAddressUse = true };
            other.Start();
            Assert.Equal(RouteFailureKind.PortInUse, (await Fails(Wait(((IPEndPoint)other.LocalEndpoint).Port))).Kind);
            other.Stop();
        }

        /// <summary>Strangers can take only a few places, and only for a short time.</summary>
        [Fact]
        public async Task SilentCallersAreSentAway()
        {
            var port = GetFreePort();
            var times = CreateTimes();
            times.Recognition = TimeSpan.FromSeconds(1);
            var waiting = Wait(port, times: times);
            TestRouter.Wait(() => !IsFree(port));
            var strangers = Enumerable.Range(0, RouteReceiver.MaxCallers + 2).Select(n => new TcpClient(AddressFamily.InterNetwork) { ReceiveTimeout = 20000 }).ToList();
            strangers.ForEach(s => s.Connect(IPAddress.Loopback, port));
            Assert.All(strangers, s => Assert.True(HasEnded(s)));
            TestRouter.Wait(() => _refusals.Count == RouteReceiver.MaxCallers);
            using (Call(port))
                (await waiting).Dispose();
            strangers.ForEach(s => s.Close());
        }

        /// <summary>FR-014, and "connect again" of the state of a route connection.</summary>
        [Fact]
        public async Task ALossIsNoticedAndTheRouterCallsAgain()
        {
            using (var router = new TestRouter(_lines, direction: RouteDirection.Waits, hasNetwork: true))
            {
                using (var main = await Run(() => router.Connect()))
                {
                    main.OpenLine(main.Adapters[0], DriveFixtures.Settings);
                    router.Network.Cut();
                    TestRouter.Wait(() => main.Failure != null);
                    Assert.Equal(PortFailureKind.ConnectionLost, main.Failure.Kind);
                    router.WaitForEnd();
                    Assert.Equal(0, _lines.OpenPorts);
                    // Nobody opens the network port again without the user.
                    await Task.Delay(200);
                    Assert.True(IsFree(router.Route.Port));
                }

                using (var main = await Run(() => router.Connect()))
                    Assert.NotNull(main.Identity);
            }
        }

        [Fact]
        public void TheRouterStopsAtOnceWhileCalling()
        {
            var times = CreateTimes();
            times.CallAgain = new[] { TimeSpan.FromMinutes(5) };
            using (var router = Call(GetFreePort(), times: times))
            {
                TestRouter.Wait(() => router.Status.Failure != null);
                var watch = Stopwatch.StartNew();
                router.Stop();
                Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), watch.Elapsed.ToString());
                Assert.Equal((RouterState.Stopped, null), (router.Status.State, router.Status.Failure));
                Assert.Null(router.Start());
                Assert.Equal(RouterState.Calling, router.Status.State);
                // In the middle of a call as well.
                watch.Restart();
                router.Stop();
                Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), watch.Elapsed.ToString());
            }
        }

        [Fact]
        public async Task TheRouterStopsAtOnceWhileConnected()
        {
            var port = GetFreePort();
            using (var router = Call(port))
            using (var main = await Wait(port))
            {
                main.OpenLine(main.Adapters[0], DriveFixtures.Settings, false, CancellationToken.None);
                router.Stop();
                Assert.Equal((RouterState.Stopped, 0), (router.Status.State, _lines.OpenPorts));
                TestRouter.Wait(() => main.Failure != null);
                Assert.Equal(PortFailureKind.RouterStopped, main.Failure.Kind);
            }
        }

        /// <summary>The router calls no other address, and tells a reason once and not after every call.</summary>
        [Fact]
        public void TheRouterCallsOnlyTheAddressGiven()
        {
            var port = GetFreePort();
            var others = new List<IPEndPoint>();
            using (new RouteWaiter(port + 1, true, c => { lock (others) others.Add((IPEndPoint)c.Client.LocalEndPoint); c.Close(); }))
            {
                var calls = 0;
                using (new RouteWaiter(port, true, c => { Interlocked.Increment(ref calls); c.Close(); }))
                using (var router = Call(port, host: "localhost"))
                {
                    var changes = 0;
                    router.Changed += (sender, e) => Interlocked.Increment(ref changes);
                    TestRouter.Wait(() => Volatile.Read(ref calls) >= 6);
                    Assert.InRange(changes, 0, 2);
                    Assert.Equal(RouteFailureKind.NotARouter, router.Status.Failure.Kind);
                }
            }

            Assert.Empty(others);
        }

        /// <summary>For the agent port of the bridge: other addresses of the computer stay closed, and the port belongs to one program.</summary>
        [Fact]
        public void CanWaitAtOneAddressOnly()
        {
            var port = GetFreePort();
            var callers = 0;
            using (new RouteWaiter(port, IPAddress.Parse("127.0.0.2"), c => { Interlocked.Increment(ref callers); c.Close(); }))
            {
                var listener = Assert.Single(IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners(), l => l.Port == port);
                Assert.Equal("127.0.0.2", listener.Address.ToString());
                Assert.Throws<SocketException>(() => new RouteWaiter(port, IPAddress.Parse("127.0.0.2"), c => c.Close()));
                using (var client = new TcpClient(AddressFamily.InterNetwork))
                    client.Connect("127.0.0.2", port);
                TestRouter.Wait(() => Volatile.Read(ref callers) == 1);
            }

            Assert.True(IsFree(port));
            // Not an address of this computer.
            Assert.Throws<SocketException>(() => new RouteWaiter(port, IPAddress.Parse("192.0.2.1"), c => c.Close()));
        }

        /// <summary>A main program of a later version asks for something that this router does not know.</summary>
        [Fact]
        public void AnotherVersionIsTold()
        {
            var port = GetFreePort();
            using (new RouteWaiter(port, true, caller =>
            {
                var request = RouterMessage.Begin(1, 9).ToBytes();
                caller.GetStream().Write(request, 0, request.Length);
                RouterMessage.Read(caller.GetStream(), RouterMessage.MaxPlain);
                caller.Close();
            }))
            using (var router = Call(port))
                TestRouter.Wait(() => router.Status.Failure?.Kind == RouteFailureKind.WrongVersion);
        }

        [Fact]
        public void CallsAgainAfterTheTimesOfTheDataModel()
        {
            Assert.Equal(new[] { 1.0, 2, 5, 10 }, RouteTimes.Default.CallAgain.Select(t => t.TotalSeconds));
            var port = GetFreePort();
            var times = CreateTimes();
            times.CallAgain = new[] { 0.2, 0.5, 1.0 }.Select(TimeSpan.FromSeconds).ToArray();
            var calls = new ConcurrentQueue<double>();
            var watch = Stopwatch.StartNew();
            using (new RouteWaiter(port, true, c => { calls.Enqueue(watch.Elapsed.TotalSeconds); c.Close(); }))
            using (Call(port, times: times))
                TestRouter.Wait(() => calls.Count >= 5);
            var pauses = calls.Zip(calls.Skip(1), (a, b) => b - a).ToArray();
            foreach (var (pause, expected) in pauses.Zip(new[] { 0.2, 0.5, 1, 1 }, (p, e) => (p, e)))
                Assert.InRange(pause, expected - 0.05, expected + 0.9);
        }

        /// <summary>After a connection the pauses begin with the shortest one again.</summary>
        [Fact]
        public async Task ALossIsNoReasonForALongPause()
        {
            var port = GetFreePort();
            var times = CreateTimes();
            var pauses = times.CallAgain = new[] { TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(20) };
            using (var router = Call(port, times: times))
            {
                TestRouter.Wait(() => router.Status.Failure != null);
                var main = await Wait(port);
                pauses[1] = TimeSpan.FromMinutes(5);
                var again = Wait(port);
                TestRouter.Wait(() => !IsFree(port));
                main.Dispose();
                Assert.Same(again, await Task.WhenAny(again, Task.Delay(20000)));
                (await again).Dispose();
            }
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("192.168.1.35:47502")]
        public void CallingNeedsAnAddress(string host) => Assert.Throws<ArgumentException>(() =>
            new RouterHost(new RouterSettings { Ports = new[] { "COM7" }, Key = Key, Direction = RouteDirection.Calls, Host = host }));

        [Theory]
        [InlineData("192.168.1.20", true)]
        [InlineData("169.254.7.1", true)]
        [InlineData("2001:db8::1", true)]
        [InlineData("fd00::5", true)]
        [InlineData("127.0.0.1", false)]
        [InlineData("0.0.0.0", false)]
        [InlineData("::1", false)]
        [InlineData("fe80::1", false)]
        public void ShowsAddressesThatOthersCanUse(string address, bool isUseful) => Assert.Equal(isUseful, ReachableAddresses.IsUseful(IPAddress.Parse(address)));

        [Fact]
        public void TheAddressesAreThoseOfThisComputer()
        {
            var own = Dns.GetHostAddresses(Dns.GetHostName()).Select(a => a.ToString()).ToList();
            Assert.All(ReachableAddresses.Get(), a => Assert.Contains(a, own));
            Assert.Equal(own.Count(a => ReachableAddresses.IsUseful(IPAddress.Parse(a)) && !a.Contains(":")), ReachableAddresses.Get().Count(a => !a.Contains(":")));
        }
    }
}

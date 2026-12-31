using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Configurator.Core.Bridging;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Xunit;
using static Configurator.Core.Tests.Bridging.LocalBridge;

namespace Configurator.Core.Tests.Bridging
{
    /// <summary>Asking an internet router for the way to the outer port, whatever it answers (FR-007 to FR-012, SC-008, SC-009).</summary>
    public class PortForwardingTests : TemporaryFolder, IDisposable
    {
        private const string Own = "127.0.0.1";
        private const string Other = "127.0.0.2";
        private readonly SimulatedInternetRouter _router = new SimulatedInternetRouter();

        /// <summary>The usual times would make failures slow.</summary>
        private readonly BridgeTimes _times = CreateTimes();

        public PortForwardingTests() => (_times.ForwardingSearch, _times.ForwardingAnswer, _times.ForwardingCheck) =
            (TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(20), TimeSpan.FromMilliseconds(20));

        void IDisposable.Dispose()
        {
            _router.Dispose();
            Dispose();
        }

        private string SettingsPath => Path.Combine(Folder, BridgeSettings.FileName);

        private static BridgeSettings Choose(BridgeSettings settings)
        {
            settings.IsForwardingWanted = true;
            return settings;
        }

        /// <summary>With a file.</summary>
        private BridgeSettings Load(bool isWanted)
        {
            var settings = BridgeSettings.Load(SettingsPath);
            settings.IsForwardingWanted = isWanted;
            Assert.True(settings.Prepare());
            (settings.OuterPort, settings.AgentPort) = (0, 0);
            return settings;
        }

        private LocalBridge Start(BridgeSettings settings = null, VirtualClock clock = null) =>
            new LocalBridge(_times, clock, settings: settings ?? Choose(CreateSettings()), findWay: _router.GetWay);

        private static BridgeForwarding WaitFor(LocalBridge bridge, ForwardingState state)
        {
            Wait(() => bridge.Host.Status.Forwarding.State == state);
            return bridge.Host.Status.Forwarding;
        }

        private static ForwardingFailure WaitForFailure(LocalBridge bridge, ForwardingFailureKind kind)
        {
            var failure = WaitFor(bridge, ForwardingState.Failed).Failure;
            Assert.Equal(kind, failure.Kind);
            // Whatever has happened: an MCP server can come.
            Assert.Null(bridge.Host.Status.Failure);
            bridge.Serve();
            return failure;
        }

        private static SimulatedInternetRouter.Entry CreateForeign(string client = "192.168.1.77", string description = "Game", string port = "3074") =>
            new SimulatedInternetRouter.Entry { Client = client, Port = port, Description = description, Seconds = "0" };

        /// <summary>Acceptance scenarios 1 and 2.</summary>
        [Fact]
        public void TheOuterPortIsForwardedUntilTheEnd()
        {
            using (var bridge = Start())
            {
                var port = bridge.Host.OuterPort;
                var forwarding = WaitFor(bridge, ForwardingState.Active);
                Assert.Equal(("203.0.113.7", true, port, false, null, LeftForwarding.None),
                    (forwarding.PublicAddress, forwarding.IsReachable, forwarding.PublicPort, forwarding.IsUnlimited, forwarding.Failure, forwarding.Left));
                Assert.InRange(forwarding.End.Value - DateTimeOffset.Now, TimeSpan.FromMinutes(58), TimeSpan.FromHours(1));
                Assert.Equal($"{Own} {port} Configurator MCP bridge 3600", _router.Entries.Single(e => e.Key == port).Value.ToString());
                Assert.Contains($"AddPortMapping RemoteHost= ExternalPort={port} Protocol=TCP InternalPort={port} InternalClient={Own} Enabled=1 " +
                                "PortMappingDescription=Configurator MCP bridge LeaseDuration=3600", _router.Calls);
                // The agent port is never told to anybody.
                Assert.DoesNotContain(_router.Calls, c => c.Contains(bridge.Host.AgentPort.ToString()));
                // It stays while an MCP server comes and goes.
                bridge.Serve().Dispose();
                bridge.WaitForLoss();
                Assert.Same(forwarding, bridge.Host.Status.Forwarding);

                var watch = Stopwatch.StartNew();
                bridge.Host.Stop();
                Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(5));
                Assert.Empty(_router.Entries);
                Assert.Equal(ForwardingState.Off, bridge.Host.Status.Forwarding.State);
            }
        }

        /// <summary>Acceptance scenario 5.</summary>
        [Fact]
        public void NothingIsSentIfItIsNotChosen()
        {
            using (var bridge = Start(CreateSettings()))
            {
                bridge.Serve();
                Assert.Equal(LeftForwarding.None, bridge.Host.RemoveLeftForwarding(CancellationToken.None));
                Assert.Equal(ForwardingState.Off, bridge.Host.Status.Forwarding.State);
            }

            Assert.Equal((0, 0), (_router.Searches, _router.Calls.Count));
        }

        [Fact]
        public void OtherPortsAreTriedAndForeignEntriesStay()
        {
            var settings = Choose(CreateSettings());
            settings.OuterPort = Routing.TestRouter.GetFreePort();
            var foreign = new[]
            {
                // Of a bridge on another computer of the same network.
                CreateForeign("192.168.1.77", PortForwarding.Description, settings.OuterPort.ToString()),
                // Of another program on this computer: the internet router would replace it without a word.
                CreateForeign(Own, "Another program", settings.OuterPort.ToString()),
                CreateForeign(Own, PortForwarding.Description)
            };
            for (var i = 0; i < foreign.Length; i++)
                _router.Entries[settings.OuterPort + i] = foreign[i];
            // Not every router tells whose the port is.
            _router.Refuse = (action, p) => action == "AddPortMapping" && p == settings.OuterPort + 3 ? 718 : 0;
            using (var bridge = Start(settings))
            {
                Assert.Equal(settings.OuterPort + 4, WaitFor(bridge, ForwardingState.Active).PublicPort);
                Assert.Equal(settings.OuterPort.ToString(), _router.Entries[settings.OuterPort + 4].Port);
            }

            Assert.Equal(foreign, _router.Entries.OrderBy(e => e.Key).Select(e => e.Value));
            Assert.Equal(1, _router.Count("DeletePortMapping"));
        }

        /// <summary>For example after a restart of the internet router: a bridge on another computer was faster, with the same ports.</summary>
        [Fact]
        public void AnEntryThatSomebodyElseHasNowStays()
        {
            var settings = Choose(CreateSettings());
            settings.OuterPort = Routing.TestRouter.GetFreePort();
            var foreign = CreateForeign("192.168.1.77", PortForwarding.Description, settings.OuterPort.ToString());
            using (var bridge = Start(settings))
            {
                Assert.Equal(settings.OuterPort, WaitFor(bridge, ForwardingState.Active).PublicPort);
                _router.Entries[settings.OuterPort] = foreign;
            }

            Assert.Same(foreign, Assert.Single(_router.Entries).Value);
            Assert.Equal(0, _router.Count("DeletePortMapping"));
        }

        [Fact]
        public void OnlyAFewPortsAreTried()
        {
            var settings = Choose(CreateSettings());
            settings.OuterPort = Routing.TestRouter.GetFreePort();
            for (var i = 0; i < 5; i++)
                _router.Entries[settings.OuterPort + i] = CreateForeign();
            using (var bridge = Start(settings))
                WaitForFailure(bridge, ForwardingFailureKind.Taken);
            Assert.Equal((5, 0, 0), (_router.Entries.Count, _router.Count("AddPortMapping"), _router.Count("DeletePortMapping")));
        }

        [Fact]
        public void OneWithoutAnEndIsNotedAndRemoved()
        {
            _router.AllowsOnlyUnlimited = true;
            using (var bridge = Start(Load(true)))
            {
                var forwarding = WaitFor(bridge, ForwardingState.Active);
                Assert.True(forwarding.IsUnlimited);
                Assert.Null(forwarding.End);
                Assert.Equal("0", _router.Entries.Single().Value.Seconds);
                Assert.EndsWith($" {bridge.Host.OuterPort} {Own} {bridge.Host.OuterPort}", BridgeSettings.Load(SettingsPath).ForwardingLeftBehind);
                // The window keeps its settings meanwhile.
                Assert.True(bridge.Settings.Save());
                Assert.NotNull(BridgeSettings.Load(SettingsPath).ForwardingLeftBehind);
            }

            Assert.Empty(_router.Entries);
            Assert.Null(BridgeSettings.Load(SettingsPath).ForwardingLeftBehind);
        }

        /// <summary>Nobody could remove it after a crash.</summary>
        [Fact]
        public void OneWithoutAnEndIsNotMadeIfItCannotBeNoted()
        {
            _router.AllowsOnlyUnlimited = true;
            using (var bridge = Start())
                WaitForFailure(bridge, ForwardingFailureKind.CannotBeNoted);
            Assert.DoesNotContain(_router.Calls, c => c.EndsWith("LeaseDuration=0"));
            Assert.Empty(_router.Entries);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void OneLeftBehindIsRemovedAndTold(bool isBridgeStarted)
        {
            _router.LeaveBehind(SettingsPath);
            var adds = _router.Count("AddPortMapping");
            var settings = Load(false);
            if (isBridgeStarted)
                using (var bridge = Start(settings))
                {
                    Wait(() => bridge.Host.Status.Forwarding.Left == LeftForwarding.Removed);
                    Assert.Equal(ForwardingState.Off, bridge.Host.Status.Forwarding.State);
                }
            else
                using (var host = new BridgeHost(settings, new BridgeAccess { Times = _times, IsLocal = true, FindWay = _router.GetWay }))
                {
                    Assert.Equal(LeftForwarding.Removed, host.RemoveLeftForwarding(CancellationToken.None));
                    Assert.Equal(BridgeState.Stopped, host.Status.State);
                }

            Assert.Empty(_router.Entries);
            Assert.Equal(adds, _router.Count("AddPortMapping"));
            Assert.Null(BridgeSettings.Load(SettingsPath).ForwardingLeftBehind);
        }

        [Fact]
        public void OneLeftBehindStaysNotedUntilItIsGone()
        {
            _router.LeaveBehind(SettingsPath);
            var port = _router.Entries.Single().Key;
            _router.IsSilent = true;
            _times.ForwardingSearch = TimeSpan.FromMilliseconds(300);
            using (var bridge = Start(Load(false)))
                Wait(() => bridge.Host.Status.Forwarding.Left == LeftForwarding.Remaining);
            Assert.NotNull(BridgeSettings.Load(SettingsPath).ForwardingLeftBehind);

            // Meanwhile the port belongs to somebody else.
            _router.IsSilent = false;
            _times.ForwardingSearch = TimeSpan.FromSeconds(3);
            var (foreign, removals) = (CreateForeign(), _router.Count("DeletePortMapping"));
            _router.Entries[port] = foreign;
            using (var bridge = Start(Load(false)))
                Wait(() => bridge.Host.Status.Forwarding.Left == LeftForwarding.Removed);
            Assert.Same(foreign, _router.Entries.Single().Value);
            Assert.Equal(removals, _router.Count("DeletePortMapping"));
            Assert.Null(BridgeSettings.Load(SettingsPath).ForwardingLeftBehind);
        }

        [Theory]
        [InlineData("x")]
        [InlineData("a b c d")]
        [InlineData("uuid:1 99999999999 127.0.0.1 5")]
        public void AnUnusableNoteIsForgotten(string note)
        {
            Assert.True(Load(false).NoteForwarding(note));
            using (var bridge = Start(Load(false)))
                Wait(() => BridgeSettings.Load(SettingsPath).ForwardingLeftBehind == null);
            Assert.Equal(0, _router.Searches);
        }

        /// <summary>Acceptance scenario 3.</summary>
        [Theory]
        [InlineData(606, ForwardingFailureKind.Refused)]
        [InlineData(501, ForwardingFailureKind.Other)]
        [InlineData(724, ForwardingFailureKind.Other)]
        public void ARefusalIsTold(int code, object kind)
        {
            _router.Refuse = (action, port) => action == "AddPortMapping" ? code : 0;
            using (var bridge = Start())
                Assert.Equal(code, WaitForFailure(bridge, (ForwardingFailureKind)kind).Code);
            Assert.Equal((1, 0), (_router.Count("AddPortMapping"), _router.Count("DeletePortMapping")));
        }

        [Fact]
        public void SilenceIsToldAndItIsTriedAgain()
        {
            _router.IsSilent = true;
            _times.ForwardingSearch = TimeSpan.FromMilliseconds(300);
            _times.ForwardingRetry = TimeSpan.FromMilliseconds(100);
            using (var bridge = Start())
            {
                WaitForFailure(bridge, ForwardingFailureKind.NotFound);
                _times.ForwardingSearch = TimeSpan.FromSeconds(3);
                _router.IsSilent = false;
                Assert.Null(WaitFor(bridge, ForwardingState.Active).Failure);
            }

            Assert.Empty(_router.Entries);
        }

        [Fact]
        public void WithoutAnInternetRouterItIsNotFound()
        {
            using (var bridge = new LocalBridge(_times, settings: Choose(CreateSettings()), findWay: () => null))
                WaitForFailure(bridge, ForwardingFailureKind.NotFound);
        }

        [Fact]
        public void TheStopDoesNotWaitForTheSearchOrAnAnswer()
        {
            _times.ForwardingSearch = _times.ForwardingAnswer = TimeSpan.FromMinutes(5);
            var reached = new ManualResetEventSlim();
            _router.IsSilent = true;
            Check(() => _router.Searches > 0);
            _router.IsSilent = false;
            _router.TakeOver = (request, stream) =>
            {
                reached.Set();
                return stream.ReadByte() < 0;
            };
            Check(() => reached.IsSet);

            void Check(Func<bool> isReached)
            {
                using (var bridge = Start())
                {
                    Wait(isReached);
                    var watch = Stopwatch.StartNew();
                    bridge.Host.Stop();
                    Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(5));
                }
            }
        }

        [Fact]
        public void AnInternetRouterThatFallsSilentDoesNotHoldUpTheStop()
        {
            using (var bridge = Start())
            {
                WaitFor(bridge, ForwardingState.Active);
                _router.TakeOver = (request, stream) => stream.ReadByte() < 0;
                var watch = Stopwatch.StartNew();
                bridge.Host.Stop();
                Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(5));
            }
        }

        [Fact]
        public void ItIsRenewed()
        {
            _times.ForwardingRenewal = TimeSpan.FromMinutes(20);
            var clock = new VirtualClock();
            using (var bridge = Start(clock: clock))
            {
                var first = WaitFor(bridge, ForwardingState.Active);
                Assert.Equal(1, _router.Count("AddPortMapping"));
                _router.PublicAddress = "203.0.113.8";
                _router.WaitForRest();
                clock.Wait(TimeSpan.FromMinutes(20));
                Wait(() => bridge.Host.Status.Forwarding.PublicAddress == "203.0.113.8");
                Assert.Equal((first.PublicPort, first.End + TimeSpan.FromMinutes(20)), (bridge.Host.Status.Forwarding.PublicPort, bridge.Host.Status.Forwarding.End));
                Assert.Equal((2, 1), (_router.Count("AddPortMapping"), _router.Entries.Count));
            }
        }

        /// <summary>It is still there until its time is over, and is told as failed only then.</summary>
        [Fact]
        public void AFailedRenewalIsTriedAgainAndToldAtTheEnd()
        {
            var clock = new VirtualClock();
            using (var bridge = Start(clock: clock))
            {
                var first = WaitFor(bridge, ForwardingState.Active);
                _router.Refuse = (action, port) => action == "AddPortMapping" ? 501 : 0;
                _router.WaitForRest();
                clock.Wait(TimeSpan.FromMinutes(20));
                Wait(() => _router.Count("AddPortMapping") == 2);
                _router.WaitForRest();
                clock.Wait(TimeSpan.FromMinutes(5));
                Wait(() => _router.Count("AddPortMapping") >= 3);
                Assert.Same(first, bridge.Host.Status.Forwarding);
                _router.WaitForRest();
                clock.Wait(TimeSpan.FromMinutes(40));
                Assert.Equal(501, WaitForFailure(bridge, ForwardingFailureKind.Other).Code);
                _router.Refuse = (action, port) => 0;
                _router.WaitForRest();
                clock.Wait(TimeSpan.FromMinutes(5));
                Assert.Equal(first.PublicPort, WaitFor(bridge, ForwardingState.Active).PublicPort);
                _router.Refuse = (action, port) => action == "AddPortMapping" ? 501 : 0;
                var adds = _router.Count("AddPortMapping");
                _router.WaitForRest();
                clock.Wait(TimeSpan.FromMinutes(20));
                Wait(() => _router.Count("AddPortMapping") > adds);
            }

            Assert.Empty(_router.Entries);
        }

        [Fact]
        public void AnotherOwnAddressMovesIt()
        {
            using (var bridge = Start())
            {
                var port = WaitFor(bridge, ForwardingState.Active).PublicPort;
                _router.Own = IPAddress.Parse(Other);
                Wait(() => _router.Entries.TryGetValue(port, out var entry) && entry.Client == Other);
                Assert.Single(_router.Entries);
            }

            Assert.Empty(_router.Entries);
        }

        /// <summary>Acceptance scenario 4.</summary>
        [Theory]
        [InlineData("10.0.0.5", false)]
        [InlineData("172.16.3.4", false)]
        [InlineData("192.168.178.20", false)]
        [InlineData("100.64.0.1", false)]
        [InlineData("100.127.255.254", false)]
        [InlineData("169.254.1.1", false)]
        [InlineData("127.0.0.1", false)]
        [InlineData("224.0.0.1", false)]
        [InlineData("100.63.0.1", true)]
        [InlineData("100.128.0.1", true)]
        [InlineData("172.32.0.1", true)]
        [InlineData("198.51.100.4", true)]
        public void AnAddressThatIsNotPublicIsRecognised(string address, bool isPublic) => Assert.Equal(isPublic, PortForwarding.IsPublic(IPAddress.Parse(address)));

        [Theory]
        [InlineData("100.64.3.4", "100.64.3.4")]
        [InlineData("", null)]
        [InlineData("0.0.0.0", null)]
        [InlineData("somewhere.example", null)]
        public void WithoutAPublicAddressACallCannotArrive(string address, string shown)
        {
            _router.PublicAddress = address;
            using (var bridge = Start())
            {
                var forwarding = WaitFor(bridge, ForwardingState.Active);
                Assert.Equal((shown, false), (forwarding.PublicAddress, forwarding.IsReachable));
            }
        }

        public static IEnumerable<object[]> WrongAnswers => new Dictionary<string, Action<Stream>>
        {
            ["nothing"] = s => { },
            ["no HTTP"] = s => Write(s, "hello\r\n\r\n"),
            ["no XML"] = s => SimulatedInternetRouter.Send(s, "200 OK", "hello"),
            ["other XML"] = s => SimulatedInternetRouter.Send(s, "200 OK", "<a/>"),
            ["DTD"] = s => SimulatedInternetRouter.Send(s, "200 OK", "<!DOCTYPE a [<!ENTITY b \"c\">]><a>&b;</a>"),
            ["too long"] = s => SimulatedInternetRouter.Send(s, "200 OK", "<a>" + new string('x', InternetRouter.MaxAnswer) + "</a>"),
            ["without an end"] = s =>
            {
                Write(s, "HTTP/1.1 200 OK\r\n\r\n<a>");
                while (true)
                    Write(s, new string('x', 65536));
            },
            ["byte by byte"] = s =>
            {
                Write(s, "HTTP/1.1 200 OK\r\n\r\n<a>");
                while (true)
                {
                    Write(s, "x");
                    Thread.Sleep(20);
                }
            },
            ["silence"] = s => s.ReadByte(),
            ["redirection"] = s => SimulatedInternetRouter.Send(s, "302 Found", "", "Location: http://" + Other + ":9/x\r\n"),
            ["wrong error"] = s => SimulatedInternetRouter.Send(s, "500 Internal Server Error", "<a><errorCode>-7x</errorCode></a>")
        }.Select(a => new object[] { new WrongAnswer(a.Key, a.Value) });

        /// <summary>With a name for the list of tests.</summary>
        public sealed class WrongAnswer
        {
            internal WrongAnswer(string name, Action<Stream> send) => (Name, Send) = (name, send);
            internal string Name { get; }
            internal Action<Stream> Send { get; }
            public override string ToString() => Name;
        }

        private static void Write(Stream stream, string text)
        {
            var bytes = Encoding.ASCII.GetBytes(text);
            stream.Write(bytes, 0, bytes.Length);
        }

        [Theory]
        [MemberData(nameof(WrongAnswers))]
        public void WrongAnswersEndNothing(WrongAnswer answer)
        {
            _times.ForwardingAnswer = TimeSpan.FromSeconds(1);
            _times.ForwardingSearch = TimeSpan.FromSeconds(2);
            foreach (var isDescription in new[] { true, false })
            {
                _router.TakeOver = (request, stream) =>
                {
                    if (request.StartsWith("GET") != isDescription)
                        return false;
                    answer.Send(stream);
                    return true;
                };
                using (var bridge = Start())
                    WaitForFailure(bridge, isDescription ? ForwardingFailureKind.NotFound : ForwardingFailureKind.Unusable);
            }

            Assert.Empty(_router.Calls);
        }

        /// <summary>Everything else in it is right, so nothing but the one rule keeps it from being used.</summary>
        [Theory]
        [InlineData("", 1000, true)]
        [InlineData("", InternetRouter.MaxAnswer, false)]
        [InlineData("<!DOCTYPE root [<!ENTITY b \"c\">]>", 0, false)]
        public void ADescriptionWithADtdOrWithoutMeasureIsNotUsed(string type, int length, bool isUsed)
        {
            _times.ForwardingSearch = TimeSpan.FromSeconds(1);
            _router.Change = d => d.Replace("<root ", type + "<root ") + "<!--" + new string('x', length) + "-->";
            using (var bridge = Start())
            {
                if (isUsed)
                    WaitFor(bridge, ForwardingState.Active);
                else
                    WaitForFailure(bridge, ForwardingFailureKind.NotFound);
            }
        }

        /// <summary>Wherever the answers point to, nobody else is called (FR-012).</summary>
        [Theory]
        [InlineData("location")]
        [InlineData("name")]
        [InlineData("control")]
        [InlineData("base")]
        [InlineData("sender")]
        [InlineData("redirection")]
        [InlineData("scheme")]
        public void NoOtherHostIsCalled(string way)
        {
            _times.ForwardingSearch = TimeSpan.FromSeconds(1);
            var other = new TcpListener(IPAddress.Parse(Other), 0);
            other.Start();
            var foreign = $"http://{Other}:{((IPEndPoint)other.LocalEndpoint).Port}/";
            switch (way)
            {
                case "location": _router.Location = foreign + "rootDesc.xml"; break;
                case "name": _router.Location = $"http://localhost:{_router.Port}/rootDesc.xml"; break;
                case "control": _router.ControlAddress = foreign + "ctl/IPConn"; break;
                case "base": _router.BaseAddress = foreign; break;
                case "sender": _router.Sender = Other; break;
                case "scheme": _router.Location = "file://127.0.0.1/c$/x"; break;
                default:
                    _router.TakeOver = (request, stream) =>
                    {
                        SimulatedInternetRouter.Send(stream, "307 Temporary Redirect", "", "Location: " + foreign + "\r\n");
                        return true;
                    };
                    break;
            }

            try
            {
                using (var bridge = Start())
                    WaitForFailure(bridge, ForwardingFailureKind.NotFound);
                Assert.False(other.Pending());
                Assert.Empty(_router.Calls);
            }
            finally
            {
                other.Stop();
            }
        }

        /// <summary>With the start of all addresses given, as older devices do.</summary>
        [Fact]
        public void TheOwnBaseAddressIsUsed()
        {
            (_router.BaseAddress, _router.ControlAddress) = ($"http://127.0.0.1:{_router.Port}/ctl/", "IPConn");
            using (var bridge = Start())
                WaitFor(bridge, ForwardingState.Active);
        }
    }
}

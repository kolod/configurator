using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;
using Configurator.Core.Problems;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Routing;
using Configurator.Core.Workspaces;
using Xunit;
using static Configurator.Core.Tests.Workspaces.OnlineFixtures;

namespace Configurator.Core.Tests.Workspaces
{
    /// <summary>The way to a router as a part of the workspace, with a real router on this computer (research R-17).</summary>
    public class RouteTests : TemporaryFolder
    {
        private static readonly AdapterInfo Local = new AdapterInfo("COM1", "L", "0403", "6001");

        private readonly SimulatedLines _lines = new SimulatedLines();
        private readonly SimulatedDevice _device;
        private readonly List<Route> _calls = new List<Route>();
        private readonly List<IRouteConnection> _made = new List<IRouteConnection>();

        /// <summary>Instead of a real connection.</summary>
        private Func<CancellationToken, IRouteConnection> _instead;

        public RouteTests()
        {
            var line = _lines.Add("COM5");
            _device = _lines.AddDrive(line, DriveFixtures.Settings, "A");
            _lines.Add("COM6");
        }

        /// <summary>The ports of this computer are never opened.</summary>
        private Workspace Create(RouteTimes times = null) => new Workspace(new DeviceAccess
        {
            OpenLine = (adapter, settings) => throw new InvalidOperationException("A port of this computer was opened."),
            GetAdapters = () => new[] { Local },
            Clock = _lines.Clock,
            OpenRoute = (route, key, listener, token) =>
            {
                lock (_calls)
                    _calls.Add(route);
                var connection = _instead != null ? _instead(token) : RouteConnection.Open(route, key, SystemClock.Instance, times ?? TestRouter.CreateTimes(), token, listener, true);
                lock (_made)
                    _made.Add(connection);
                return connection;
            }
        });

        private Task Run(Func<TestRouter, Workspace, Task> test) => MessageThread.Run(async () =>
        {
            using (var router = new TestRouter(_lines))
            using (var workspace = Create())
                await test(router, workspace);
        });

        private static async Task Open(Workspace workspace, Route route)
        {
            var result = await workspace.OpenRoute(route, TestRouter.Key);
            Assert.True(result.Succeeded, result.GetText("en"));
            Assert.Equal((RouteState.Open, WorkspaceOperation.None), (workspace.RouteState, workspace.Operation));
        }

        private static ConnectionRequest To(Workspace workspace, string port = "COM5") =>
            Direct(Describe(DriveYaml), adapter: workspace.GetAdapters().Single(a => a.Port == port));

        private static async Task Connect(Workspace workspace, ConnectionRequest request)
        {
            var result = await workspace.Connect(request);
            Assert.True(result.Succeeded, result.GetText("en"));
            Assert.Equal(ConnectionState.Online, workspace.Connection);
        }

        [Fact]
        public Task OpensAndClosesARoute() => Run(async (router, workspace) =>
        {
            Assert.Equal((RouteState.Closed, null, null), (workspace.RouteState, workspace.Route, workspace.RouteIdentity));
            Assert.Equal("COM1", Assert.Single(workspace.GetAdapters()).Port);
            Assert.Empty(_calls);

            var opening = workspace.OpenRoute(router.Route, TestRouter.Key);
            Assert.Equal((RouteState.Opening, WorkspaceOperation.OpeningRoute, router.Route), (workspace.RouteState, workspace.Operation, workspace.Route));
            Assert.Equal(MissingStep.WaitForOperation, workspace.CanDo(WorkspaceCommand.Connect));
            Assert.Equal(MissingStep.None, workspace.CanDo(WorkspaceCommand.Cancel));
            await Assert.ThrowsAsync<InvalidOperationException>(() => workspace.OpenRoute(router.Route, TestRouter.Key));
            Assert.True((await opening).Succeeded);

            Assert.Equal((RouteState.Open, router.Route, "Hall 3"), (workspace.RouteState, workspace.Route, workspace.RouteIdentity.Name));
            Assert.Equal("Hall 3", workspace.Route.Name);
            Assert.Equal(new[] { "COM5", "COM6" }, workspace.GetAdapters().Select(a => a.Port));
            Assert.All(workspace.GetAdapters(), a => Assert.Equal(router.Route, a.Route));
            Assert.Equal(ConnectionState.Offline, workspace.Connection);
            // Nothing was opened or sent for this.
            Assert.Equal(0, _lines.OpenPorts);
            Assert.Empty(_lines.Requests);

            workspace.CloseRoute();
            workspace.CloseRoute();
            Assert.Equal((RouteState.Closed, null, null), (workspace.RouteState, workspace.Route, workspace.RouteIdentity));
            Assert.Equal("COM1", Assert.Single(workspace.GetAdapters()).Port);
            await MessageThread.Until(() => router.Host.Status.State == RouterState.Waiting);
            Assert.Equal(new[] { router.Route }, _calls);
            Assert.Equal(TestRouter.Key, workspace.FindKey(router.Route));
        });

        [Fact]
        public Task SearchingAndConnectingNeedNoNewConnection() => Run(async (router, workspace) =>
        {
            await Open(workspace, router.Route);
            var proposal = workspace.GetProposal(null, Describe(DriveYaml));
            var searched = await workspace.Search(new SearchRequest(proposal, proposal.Interface, workspace.GetAdapters(), 38400, new SerialFrame('N', 1), 1));
            Assert.Equal((SearchEnd.Finished, 1), (searched.End, searched.DeviceCount));
            Assert.Equal(0, _lines.OpenPorts);
            var found = Assert.Single(workspace.FoundDevices);
            Assert.Equal(("COM5", router.Route), (found.Attempt.Adapter.Port, found.Attempt.Adapter.Route));

            await Connect(workspace, ConnectionRequest.Direct(proposal.Description, found.Attempt));
            workspace.SetVisible(FindAll(workspace, "F1.00"));
            await MessageThread.Until(() => workspace.Values.Get(Find(workspace, "F1.00")).State == RowState.Normal);
            // A plugged adapter of this computer has nothing to do with it.
            workspace.CheckAdapter(new AdapterInfo[0]);

            var path = Path.Combine(Folder, "a.dpar");
            await workspace.Load("1.0");
            Assert.True((await workspace.Save(SaveTarget.NewFile, path)).Succeeded);
            Assert.Equal(ConnectionState.Online, workspace.Connection);
            var saved = ParameterArchive.Open(path).Value.Versions.Last().Connection;
            Assert.Equal((router.Route, "Hall 3", "COM5"), (saved.Route, saved.Route.Name, saved.Adapter.LastPort));
            Assert.Throws<InvalidOperationException>(() => workspace.CloseRoute());
            Assert.Single(_calls);

            // Going offline releases everything.
            await workspace.Disconnect();
            Assert.Equal((ConnectionState.Offline, RouteState.Closed), (workspace.Connection, workspace.RouteState));
            await MessageThread.Until(() => router.Host.Status.State == RouterState.Waiting);
            Assert.Equal(0, _lines.OpenPorts);
        });

        [Fact]
        public Task ARouterThatIsStoppedIsNoticedAtRest() => Run(async (router, workspace) =>
        {
            await Open(workspace, router.Route);
            await Connect(workspace, To(workspace));
            workspace.SetVisible(FindAll(workspace, "F1.00"));
            await MessageThread.Until(() => workspace.Values.Get(Find(workspace, "F1.00")).State == RowState.Normal);
            router.Host.Stop();
            await MessageThread.Until(() => workspace.Connection == ConnectionState.Lost);
            Assert.Equal(PortFailureKind.RouterStopped, workspace.LossReason.PortFailure.Kind);
            Assert.Equal((RouteState.Lost, PortFailureKind.RouterStopped), (workspace.RouteState, workspace.RouteLoss.Kind));
            Assert.Equal(RowState.Old, workspace.Values.Get(Find(workspace, "F1.00")).State);
            Assert.Null(workspace.RouteIdentity);
            Assert.Equal("COM1", Assert.Single(workspace.GetAdapters()).Port);

            // Without the router connecting again fails, and everything stays as it was.
            var result = await workspace.Connect(workspace.LostRequest);
            Assert.Equal(RouteFailureKind.NotReachable, result.RouteFailure.Kind);
            Assert.False(result.Succeeded);
            Assert.NotEmpty(result.GetText("uk"));
            Assert.Equal((ConnectionState.Lost, RouteState.Closed), (workspace.Connection, workspace.RouteState));
            Assert.Equal(RowState.Old, workspace.Values.Get(Find(workspace, "F1.00")).State);

            // Without a route in between no other port is tried.
            Assert.All(_calls, c => Assert.Equal(router.Route, c));
        });

        /// <summary>Scenario 5: after a loss the same way is made again, with the key of this run.</summary>
        [Fact]
        public Task ConnectsAgainAfterALoss() => Run(async (router, workspace) =>
        {
            using (var network = new SimulatedNetwork(router.Host.Port))
            {
                var route = new Route(RouteDirection.Calls, "127.0.0.1", network.Port, RouteKind.Router);
                await Open(workspace, route);
                await Connect(workspace, To(workspace));
                network.Cut();
                await MessageThread.Until(() => workspace.Connection == ConnectionState.Lost);
                Assert.Equal(PortFailureKind.ConnectionLost, workspace.LossReason.PortFailure.Kind);
                await MessageThread.Until(() => router.Host.Status.State == RouterState.Waiting);

                var request = workspace.LostRequest;
                Assert.Equal(route, request.Attempt.Adapter.Route);
                var connecting = workspace.Connect(request);
                Assert.Equal((RouteState.Opening, WorkspaceOperation.Connecting), (workspace.RouteState, workspace.Operation));
                Assert.True((await connecting).Succeeded);
                Assert.Equal((ConnectionState.Online, RouteState.Open), (workspace.Connection, workspace.RouteState));
                Assert.Equal(2, _calls.Count);

                // The device is lost, but not the router: that connection is used again.
                _device.IsAbsent = true;
                workspace.SetVisible(workspace.Rows.Rows.Where(r => r.Key != null).Take(25));
                await MessageThread.Until(() => workspace.Connection == ConnectionState.Lost);
                Assert.Equal(ExchangeKind.NoAnswer, workspace.LossReason.Kind);
                Assert.Equal(RouteState.Open, workspace.RouteState);
                _device.IsAbsent = false;
                await Connect(workspace, workspace.LostRequest);
                Assert.Equal(2, _calls.Count);
            }
        });

        [Fact]
        public Task ConnectingAgainCanBeCancelled() => Run(async (router, workspace) =>
        {
            await Open(workspace, router.Route);
            await Connect(workspace, To(workspace));
            router.Host.Stop();
            await MessageThread.Until(() => workspace.Connection == ConnectionState.Lost);
            _instead = token =>
            {
                token.WaitHandle.WaitOne();
                throw new RouteException(RouteFailureKind.Cancelled);
            };
            var connecting = workspace.Connect(workspace.LostRequest);
            workspace.Cancel();
            Assert.True((await connecting).IsCancelled);
            Assert.Equal((ConnectionState.Lost, WorkspaceOperation.None, RouteState.Closed), (workspace.Connection, workspace.Operation, workspace.RouteState));

            // Going offline ends it too.
            connecting = workspace.Connect(workspace.LostRequest);
            await workspace.Disconnect();
            Assert.True((await connecting).IsCancelled);
            Assert.Equal((ConnectionState.Offline, RouteState.Closed), (workspace.Connection, workspace.RouteState));
        });

        [Fact]
        public Task OpeningCanBeCancelledUntilTheLastMoment() => Run(async (router, workspace) =>
        {
            _instead = token =>
            {
                token.WaitHandle.WaitOne();
                // It came too late for the connection itself.
                return RouteConnection.Open(router.Route, TestRouter.Key, SystemClock.Instance, router.Times, CancellationToken.None);
            };
            var opening = workspace.OpenRoute(router.Route, TestRouter.Key);
            workspace.Cancel();
            Assert.Equal(MissingStep.WaitForOperation, workspace.CanDo(WorkspaceCommand.Cancel));
            Assert.True((await opening).IsCancelled);
            Assert.Equal((RouteState.Closed, WorkspaceOperation.None), (workspace.RouteState, workspace.Operation));
            await MessageThread.Until(() => router.Host.Status.State == RouterState.Waiting);

            _instead = null;
            await Open(workspace, router.Route);
        });

        [Theory]
        [InlineData(RouteFailureKind.NotReachable)]
        [InlineData(RouteFailureKind.NameUnknown)]
        [InlineData(RouteFailureKind.PortInUse)]
        [InlineData(RouteFailureKind.NotAllowed)]
        [InlineData(RouteFailureKind.WrongKey)]
        [InlineData(RouteFailureKind.InUse)]
        [InlineData(RouteFailureKind.WrongVersion)]
        [InlineData(RouteFailureKind.NotARouter)]
        [InlineData(RouteFailureKind.NoAnswer)]
        [InlineData(RouteFailureKind.OtherCaller)]
        [InlineData(RouteFailureKind.Cancelled)]
        [InlineData(RouteFailureKind.Other)]
        public Task EveryFailureIsTold(RouteFailureKind kind) => MessageThread.Run(async () =>
        {
            using (var workspace = Create())
            {
                var route = new Route(RouteDirection.Calls, "router.example", 47502, RouteKind.Router);
                _instead = token => throw new RouteException(kind);
                var opened = await workspace.OpenRoute(route, TestRouter.Key);
                Assert.Equal((false, kind, kind == RouteFailureKind.Cancelled), (opened.Succeeded, opened.Failure.Kind, opened.IsCancelled));
                Assert.Equal((RouteState.Closed, WorkspaceOperation.None, ConnectionState.Offline), (workspace.RouteState, workspace.Operation, workspace.Connection));
                Assert.Null(workspace.FindKey(route));

                var connected = await workspace.Connect(Direct(Describe(DriveYaml), adapter: new AdapterInfo("COM5", null, null, null, null, route)));
                Assert.Equal((false, kind, kind == RouteFailureKind.Cancelled), (connected.Succeeded, connected.RouteFailure.Kind, connected.IsCancelled));
                Assert.Equal((RouteState.Closed, WorkspaceOperation.None, ConnectionState.Offline), (workspace.RouteState, workspace.Operation, workspace.Connection));
                foreach (var language in ProblemText.Languages)
                    Assert.True(opened.GetText(language).Length > 5 && opened.GetText(language) == connected.GetText(language));
                Assert.Equal(new[] { route, route }, _calls);
            }
        });

        [Fact]
        public Task AWrongKeyAndABusyRouterAreToldApart() => Run(async (router, workspace) =>
        {
            Assert.Equal(RouteFailureKind.WrongKey, (await workspace.OpenRoute(router.Route, RouterKey.Create())).Failure.Kind);
            Assert.Equal(RouteFailureKind.WrongKey, (await workspace.OpenRoute(router.Route, null)).Failure.Kind);
            Assert.Null(workspace.FindKey(router.Route));
            await MessageThread.Until(() => router.Host.Status.State == RouterState.Waiting);
            using (await TestRouter.Run(() => router.Connect()))
                Assert.Equal(RouteFailureKind.InUse, (await workspace.OpenRoute(router.Route, TestRouter.Key)).Failure.Kind);
        });

        /// <summary>The connection may end after the device has answered and before the window knows of either.</summary>
        [Fact]
        public Task ALossBeforeTheWindowKnowsOfTheConnectionIsNoticed() => Run(async (router, workspace) =>
        {
            var connecting = workspace.Connect(Direct(Describe(DriveYaml), adapter: new AdapterInfo("COM5", null, null, null, null, router.Route)));
            Assert.Equal(RouteFailureKind.WrongKey, (await connecting).RouteFailure.Kind);
            await Open(workspace, router.Route);
            workspace.CloseRoute();
            await MessageThread.Until(() => router.Host.Status.State == RouterState.Waiting);

            var states = new List<ConnectionState>();
            workspace.Changed += (sender, e) => states.Add(workspace.Connection);
            connecting = workspace.Connect(Direct(Describe(DriveYaml), adapter: new AdapterInfo("COM5", null, null, null, null, router.Route)));
            // The messages for the window wait meanwhile.
            var count = -1;
            while (count != _lines.Requests.Count || count == 0)
            {
                count = _lines.Requests.Count;
                Thread.Sleep(300);
            }

            router.Host.Stop();
            Assert.True(SpinWait.SpinUntil(() => _made.Last().Failure != null, 10000));
            Assert.True((await connecting).Succeeded);
            await MessageThread.Until(() => workspace.Connection == ConnectionState.Lost);
            Assert.Contains(ConnectionState.Online, states);
            Assert.Equal(PortFailureKind.RouterStopped, workspace.LossReason.PortFailure.Kind);
        });

        [Fact]
        public Task ALossWithoutADeviceIsNoticed() => Run(async (router, workspace) =>
        {
            await Open(workspace, router.Route);
            var adapters = workspace.GetAdapters();
            router.Host.Stop();
            await MessageThread.Until(() => workspace.RouteState == RouteState.Lost);
            Assert.Equal((ConnectionState.Offline, PortFailureKind.RouterStopped, router.Route), (workspace.Connection, workspace.RouteLoss.Kind, workspace.Route));
            // Its lines cannot be searched any more.
            var proposal = workspace.GetProposal(null, Describe(DriveYaml));
            await Assert.ThrowsAsync<ArgumentException>(() => workspace.Search(new SearchRequest(proposal, proposal.Interface, adapters)));
            workspace.CloseRoute();
            Assert.Equal((RouteState.Closed, null, null), (workspace.RouteState, workspace.RouteLoss, workspace.Route));

            // Going offline does the same, also without a device.
            router.Host.Start();
            await Open(workspace, router.Route);
            await workspace.Disconnect();
            Assert.Equal((RouteState.Closed, null), (workspace.RouteState, workspace.Route));
            await MessageThread.Until(() => router.IsFree);
        });

        [Fact]
        public Task LeavingTheProgramEndsTheConnection() => Run(async (router, workspace) =>
        {
            await Open(workspace, router.Route);
            await Connect(workspace, To(workspace));
            workspace.Dispose();
            await MessageThread.Until(() => router.Host.Status.State == RouterState.Waiting && _lines.OpenPorts == 0);

            using (var other = Create())
            {
                await Open(other, router.Route);
                other.Dispose();
                await MessageThread.Until(() => router.Host.Status.State == RouterState.Waiting);
            }

            // Also one that is made only afterwards.
            var release = new ManualResetEventSlim();
            _instead = token =>
            {
                release.Wait();
                return RouteConnection.Open(router.Route, TestRouter.Key, SystemClock.Instance, router.Times, CancellationToken.None);
            };
            using (var other = Create())
                _ = other.OpenRoute(router.Route, TestRouter.Key);
            var before = _made.Count;
            release.Set();
            await MessageThread.Until(() => _made.Count > before);
            await MessageThread.Until(() => router.Host.Status.State == RouterState.Waiting);
        });

        [Fact]
        public Task ProposesTheRouteOfThePreviousSession() => Run(async (router, workspace) =>
        {
            var description = Describe(DriveYaml);
            var settings = Remember(ProgramSettings.Load(Path.Combine(Folder, "x.ini")));
            Assert.Null(workspace.GetProposal(settings, description).Route);
            var remembered = new Route(RouteDirection.Calls, "10.0.0.1", 502, RouteKind.Router, "Old");
            settings.Route = remembered;
            var proposal = workspace.GetProposal(settings, description);
            Assert.Equal((remembered, "Old"), (proposal.Route, proposal.Route.Name));

            // The one of this run is newer.
            await Open(workspace, router.Route);
            await Connect(workspace, To(workspace));
            await workspace.Disconnect();
            proposal = workspace.GetProposal(settings, description);
            Assert.Equal((router.Route, "COM5"), (proposal.Route, proposal.Saved.Adapter.LastPort));

            // Proposing and opening files connect to nothing.
            Assert.Single(_calls);
        });

        /// <summary>User story 2: everything as before, when the router calls.</summary>
        [Fact]
        public Task WorksWithARouterThatCalls() => MessageThread.Run(async () =>
        {
            using (var router = new TestRouter(_lines, direction: RouteDirection.Waits))
            using (var workspace = Create())
            {
                await Open(workspace, router.Route);
                Assert.Equal(("Hall 3", "127.0.0.1", router.Route), (workspace.RouteIdentity.Name, workspace.RouteIdentity.Address, workspace.Route));
                Assert.Null(workspace.RouteRefusal);
                await Connect(workspace, To(workspace));
                var path = Path.Combine(Folder, "b.dpar");
                await workspace.Load("1.0");
                Assert.True((await workspace.Save(SaveTarget.NewFile, path)).Succeeded);
                var saved = ParameterArchive.Open(path).Value.Versions.Last().Connection.Route;
                Assert.Equal((router.Route, RouteDirection.Waits, "", "Hall 3"), (saved, saved.Direction, saved.Host, saved.Name));

                // The router is restarted; connecting again waits for it, with the key of this run.
                router.Host.Stop();
                await MessageThread.Until(() => workspace.Connection == ConnectionState.Lost);
                var connecting = workspace.Connect(workspace.LostRequest);
                Assert.Equal((RouteState.Opening, WorkspaceOperation.Connecting), (workspace.RouteState, workspace.Operation));
                await Task.Delay(100);
                Assert.False(connecting.IsCompleted);
                router.Host.Start();
                Assert.True((await connecting).Succeeded);
                Assert.Equal(2, _calls.Count);
                await workspace.Disconnect();
                await MessageThread.Until(() => router.IsFree);
                Assert.Equal(0, _lines.OpenPorts);
            }
        });

        [Fact]
        public Task WaitingTellsWhoWasRefusedAndCanBeStopped() => MessageThread.Run(async () =>
        {
            using (var router = new TestRouter(_lines, direction: RouteDirection.Waits))
            using (var workspace = Create())
            {
                var changes = 0;
                workspace.Changed += (sender, e) => changes += workspace.RouteRefusal == null ? 0 : 1;
                var opening = workspace.OpenRoute(router.Route, RouterKey.Create());
                await MessageThread.Until(() => workspace.RouteRefusal != null);
                Assert.Equal(("127.0.0.1", RouteFailureKind.WrongKey), (workspace.RouteRefusal.Address, workspace.RouteRefusal.Failure.Kind));
                Assert.True(changes > 0);
                Assert.False(opening.IsCompleted);
                Assert.Equal(RouteState.Opening, workspace.RouteState);
                workspace.Cancel();
                Assert.True((await opening).IsCancelled);
                Assert.Equal((RouteState.Closed, null, null), (workspace.RouteState, workspace.RouteRefusal, workspace.FindKey(router.Route)));

                // The next one begins without the old reason.
                await Open(workspace, router.Route);
                Assert.Null(workspace.RouteRefusal);
            }
        });

        [Fact]
        public Task LeavingTheProgramEndsTheWaiting() => MessageThread.Run(async () =>
        {
            var route = new Route(RouteDirection.Waits, null, TestRouter.GetFreePort(), RouteKind.Router);
            var workspace = Create();
            _ = workspace.OpenRoute(route, TestRouter.Key);
            await MessageThread.Until(IsOpen);
            workspace.Dispose();
            await MessageThread.Until(() => !IsOpen());

            bool IsOpen() => IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(l => l.Port == route.Port);
        });

        [Fact]
        public Task ADirectConnectionEndsTheRoute() => MessageThread.Run(async () =>
        {
            using (var router = new TestRouter(_lines))
            {
                var device = DriveFixtures.Create();
                var access = new DeviceAccess { OpenLine = device.OpenLine, Clock = device.Clock, GetAdapters = () => new[] { DriveFixtures.Adapter },
                    OpenRoute = (route, key, listener, token) => RouteConnection.Open(route, key, SystemClock.Instance, router.Times, token, listener, true) };
                using (var workspace = new Workspace(access))
                {
                    await Open(workspace, router.Route);
                    await Connect(workspace, Direct(Describe(DriveYaml)));
                    Assert.Equal((RouteState.Closed, null), (workspace.RouteState, workspace.Attempt.Adapter.Route));
                    await MessageThread.Until(() => router.Host.Status.State == RouterState.Waiting);
                    Assert.Empty(_lines.Requests);
                }
            }
        });
    }
}

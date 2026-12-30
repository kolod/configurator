using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Routing;
using Configurator.Core.Workspaces;
using Xunit;
using static Configurator.Core.Tests.Workspaces.OnlineFixtures;

namespace Configurator.Core.Tests.Workspaces
{
    /// <summary>Converters of other manufacturers in the workspace: agreement, search in both forms, file (user story 5).</summary>
    public class ConverterTests : TemporaryFolder
    {
        private const RouteKind Translating = RouteKind.Translating;
        private const RouteKind Transparent = RouteKind.Transparent;
        private const RouteDirection Calls = RouteDirection.Calls;
        private const RouteDirection Waits = RouteDirection.Waits;

        private readonly SimulatedLines _lines = new SimulatedLines();
        private readonly SimulatedDevice _device;
        private readonly List<bool> _asked = new List<bool>();
        private bool _agrees = true;

        public ConverterTests() => _device = _lines.AddDrive(_lines.Add(DriveFixtures.Adapter), DriveFixtures.Settings);

        private static RouteTimes CreateTimes()
        {
            var times = TestRouter.CreateTimes();
            (times.Recognition, times.Network) = (TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(400));
            return times;
        }

        private Workspace Create() => new Workspace(new DeviceAccess
        {
            OpenLine = (adapter, settings) => throw new InvalidOperationException("A port of this computer was opened."),
            GetAdapters = () => new AdapterInfo[0],
            Clock = _lines.Clock,
            OpenRoute = (route, key, listener, token) => RouteConnection.Open(route, key, new SkippingClock(), CreateTimes(), token, listener, true)
        });

        private SimulatedConverter CreateConverter(RouteKind kind, RouteDirection direction, bool answersForDevice = false) =>
            new SimulatedConverter(kind, _lines.OpenLine, direction: direction) { NoAnswer = answersForDevice ? (byte?)0x0B : null };

        private bool Ask(RouteIdentity identity, bool isRouterExpected)
        {
            _asked.Add(isRouterExpected);
            return _agrees;
        }

        private async Task Open(Workspace workspace, Route route)
        {
            var result = await workspace.OpenRoute(route, null, Ask);
            Assert.True(result.Succeeded, result.GetText("en"));
        }

        private static SearchRequest Request(Workspace workspace, int? address = 1, DescriptionEntry description = null)
        {
            var proposal = workspace.GetProposal(null, description ?? Describe(DriveYaml));
            return new SearchRequest(proposal, proposal.Interface, workspace.GetAdapters(), address: address, options: new SessionOptions(100, 0));
        }

        /// <summary>
        /// Acceptance scenarios 1 to 4: agreement, search, work, file and the same way again (FR-007, FR-021, FR-021a, SC-009).
        /// </summary>
        [Theory]
        [InlineData(Translating, Calls)]
        [InlineData(Translating, Waits)]
        [InlineData(Transparent, Calls)]
        [InlineData(Transparent, Waits)]
        public Task FindsTheKindAndKeepsIt(RouteKind kind, RouteDirection direction) => MessageThread.Run(async () =>
        {
            var path = Path.Combine(Folder, "a.dpar");
            var description = Describe(DriveYaml);
            using (var converter = CreateConverter(kind, direction).Start())
            using (var workspace = Create())
            {
                await Open(workspace, converter.Route);
                Assert.Equal(new[] { false }, _asked);
                Assert.Equal((RouteState.Open, RouteKind.Unknown, 2), (workspace.RouteState, workspace.Route.Kind, workspace.GetAdapters().Count));
                Assert.Null(workspace.FindKey(workspace.Route));
                var awaited = new List<bool>();
                workspace.Changed += (sender, e) =>
                {
                    if (awaited.LastOrDefault() != workspace.IsConverterAwaited)
                        awaited.Add(workspace.IsConverterAwaited);
                };

                var result = await workspace.Search(Request(workspace, 1, description));
                Assert.Equal((SearchEnd.Finished, 1), (result.End, result.DeviceCount));
                var found = Assert.Single(workspace.FoundDevices);
                Assert.Equal((kind, true, kind, kind), (found.Attempt.Adapter.Route.Kind, found.Attempt.Adapter.IsConverter, workspace.Route.Kind, workspace.RouteIdentity.Kind));
                Assert.Single(workspace.GetAdapters());
                // Transparent comes first at this port, and only a calling converter has to be awaited.
                Assert.Equal(direction == Waits && kind == Translating ? new[] { true, false } : new bool[0], awaited);
                Assert.Equal(kind == Translating ? 2 : 1, converter.Connections);
                Assert.Empty(_lines.Writes);

                Assert.True((await workspace.Connect(ConnectionRequest.Direct(description, found.Attempt, new SessionOptions(500, 0)))).Succeeded);
                await workspace.Load("1.0");
                Assert.True((await workspace.Save(SaveTarget.NewFile, path)).Succeeded);
                var saved = ParameterArchive.Open(path).Value.Versions.Last().Connection;
                Assert.Equal((converter.Route.Direction, converter.Route.Host, converter.Route.Port, kind, null), (saved.Route.Direction, saved.Route.Host, saved.Route.Port, saved.Route.Kind, saved.Adapter));
                await workspace.Disconnect();
                Assert.Equal(new[] { false }, _asked);

                // Again: neither a question nor the other kind.
                var proposal = workspace.GetProposal(null, description);
                Assert.Equal((kind, null), (proposal.Route.Kind, proposal.Key));
                await Open(workspace, proposal.Route);
                Assert.Equal((1, kind), (_asked.Count, workspace.GetAdapters()[0].Route.Kind));
                var before = converter.Connections;
                result = await workspace.Search(new SearchRequest(proposal, proposal.Interface, workspace.GetAdapters(), address: 1, options: new SessionOptions(100, 0)));
                Assert.Equal((1, before, DeviceKind.Previous), (result.DeviceCount, converter.Connections, Assert.Single(workspace.FoundDevices).Kind));
            }

            // Another run of the program knows the kind from the file, but asks again.
            using (var converter = CreateConverter(kind, direction).Start())
            using (var workspace = Create())
            {
                await workspace.Open(path);
                var proposal = workspace.GetProposal(null);
                Assert.Equal(kind, proposal.Route.Kind);
                await Open(workspace, new Route(direction, converter.Route.Host, converter.Route.Port, proposal.Route.Kind));
                Assert.Equal((2, kind), (_asked.Count, workspace.GetAdapters()[0].Route.Kind));
            }
        });

        /// <summary>The factory address comes first in both forms, then all others in the form that was used last by a converter that calls.</summary>
        [Fact]
        public Task ASearchChangesTheKindSeldom() => MessageThread.Run(async () =>
        {
            _device.Connection = new ModbusRtuConnection(DriveFixtures.Settings.BaudRate, DriveFixtures.Settings.Frame, 3);
            foreach (var kind in new[] { Translating, Transparent })
                using (var converter = CreateConverter(kind, Waits).Start())
                using (var workspace = Create())
                {
                    await Open(workspace, converter.Route);
                    var searching = workspace.Search(Request(workspace, null));
                    await MessageThread.Until(() => workspace.FoundDevices.Count > 0 || kind == Transparent && converter.Connections > 1 && workspace.Progress?.Done > 3);
                    workspace.Cancel();
                    Assert.Equal(SearchEnd.Cancelled, (await searching).End);
                    Assert.Equal(2, converter.Connections);
                }
        });

        /// <summary>A converter that tells that nobody has answered has shown its kind, so the other one is not tried (FR-021).</summary>
        [Fact]
        public Task AMissingAnswerCanShowTheKind() => MessageThread.Run(async () =>
        {
            _device.IsAbsent = true;
            using (var converter = CreateConverter(Translating, Calls))
            using (var workspace = Create())
            {
                converter.NoAnswer = null;
                converter.Start();
                await Open(workspace, converter.Route);
                converter.NoAnswer = 0x0B;
                // The question of the recognition had no answer, that of the search has one.
                var result = await workspace.Search(Request(workspace));
                Assert.Equal((SearchEnd.Finished, 0, 2), (result.End, result.DeviceCount, converter.Connections));
                Assert.Equal((RouteKind.Translating, RouteState.Open), (workspace.Route.Kind, workspace.RouteState));
            }
        });

        [Fact]
        public Task SpeedAndFrameCannotBeChosen() => MessageThread.Run(async () =>
        {
            using (var converter = CreateConverter(Transparent, Calls).Start())
            using (var workspace = Create())
            {
                await Open(workspace, converter.Route);
                var proposal = workspace.GetProposal(null, Describe(DriveYaml));
                Assert.Throws<ArgumentException>(() => new SearchRequest(proposal, proposal.Interface, workspace.GetAdapters(), 9600));
                Assert.Throws<ArgumentException>(() => new SearchRequest(proposal, proposal.Interface, workspace.GetAdapters(), null, new SerialFrame('N', 1)));
            }
        });

        /// <summary>FR-021a: one question for each converter, a separate one if a router was expected, and none of it without a window.</summary>
        [Fact]
        public Task AsksOnceForEachConverter() => MessageThread.Run(async () =>
        {
            using (var converter = CreateConverter(Translating, Calls, true).Start())
            using (var other = new SimulatedConverter(Translating, (adapter, settings) => new BusyLine()).Start())
            using (var workspace = Create())
            {
                Assert.Equal(RouteFailureKind.NotARouter, (await workspace.OpenRoute(converter.Route, null)).Failure.Kind);
                _agrees = false;
                Assert.Equal(RouteFailureKind.NotARouter, (await workspace.OpenRoute(converter.Route, null, Ask)).Failure.Kind);
                Assert.Equal((RouteState.Closed, 1), (workspace.RouteState, _asked.Count));
                // A refusal is not remembered beyond the attempt, an agreement is.
                _agrees = true;
                await Open(workspace, converter.Route);
                await Open(workspace, converter.Route);
                Assert.True((await workspace.OpenRoute(converter.Route, null)).Succeeded);
                Assert.Equal(new[] { false, false }, _asked);
                await Open(workspace, other.Route);
                Assert.Equal(new[] { false, false, false }, _asked);

                Assert.True((await workspace.OpenRoute(converter.Route, TestRouter.Key, Ask)).Succeeded);
                Assert.Null(workspace.FindKey(workspace.Route));
                Assert.True((await workspace.OpenRoute(new Route(Calls, "127.0.0.1", converter.Route.Port, RouteKind.Router), null, Ask)).Succeeded);
                Assert.Equal(new[] { false, false, false, true, true }, _asked);
                Assert.Null(workspace.FindKey(converter.Route));
                Assert.Equal(RouteFailureKind.NotARouter, (await workspace.OpenRoute(converter.Route, TestRouter.Key)).Failure.Kind);
            }
        });

        /// <summary>Many converters call again and again; one refusal by the user is enough while the program waits.</summary>
        [Fact]
        public Task ADeclinedCallerIsNotAskedAboutAgain() => MessageThread.Run(async () =>
        {
            _agrees = false;
            using (var converter = CreateConverter(Translating, Waits, true).Start())
            using (var workspace = Create())
            {
                var refusals = 0;
                workspace.Changed += (sender, e) => refusals += workspace.RouteRefusal != null ? 1 : 0;
                var opening = workspace.OpenRoute(converter.Route, null, Ask);
                await MessageThread.Until(() => refusals > 2);
                Assert.Single(_asked);
                Assert.Equal(("127.0.0.1", RouteFailureKind.NotARouter), (workspace.RouteRefusal.Address, workspace.RouteRefusal.Failure.Kind));
                workspace.Cancel();
                Assert.True((await opening).IsCancelled);
                _agrees = true;
                await Open(workspace, converter.Route);
                Assert.Equal(2, _asked.Count);
            }
        });

        /// <summary>The waiting for a converter that has to call again can be stopped, and the next search waits again (R-9).</summary>
        [Fact]
        public Task WaitingForTheOtherKindCanBeStopped() => MessageThread.Run(async () =>
        {
            using (var converter = CreateConverter(Translating, Waits).Start())
            using (var workspace = Create())
            {
                await Open(workspace, converter.Route);
                converter.IsResting = true;
                var searching = workspace.Search(Request(workspace));
                await MessageThread.Until(() => workspace.IsConverterAwaited);
                workspace.Cancel();
                Assert.Equal(SearchEnd.Cancelled, (await searching).End);
                Assert.Equal((false, RouteState.Open, WorkspaceOperation.None), (workspace.IsConverterAwaited, workspace.RouteState, workspace.Operation));
                Assert.Empty(_lines.Requests);

                converter.IsResting = false;
                Assert.Equal((SearchEnd.Finished, 1), ((await workspace.Search(Request(workspace))).End, workspace.FoundDevices.Count));

                // Leaving the program ends it as well.
                workspace.CloseRoute();
                Assert.Equal((RouteState.Closed, null), (workspace.RouteState, workspace.Route));
            }
        });

        /// <summary>FR-008: a network connection that breaks is told, and connecting again needs no question.</summary>
        [Theory]
        [InlineData(Translating)]
        [InlineData(Transparent)]
        public Task ConnectsAgainAfterALoss(RouteKind kind) => MessageThread.Run(async () =>
        {
            using (var converter = CreateConverter(kind, Waits).Start())
            using (var workspace = Create())
            {
                await Open(workspace, converter.Route);
                var adapter = workspace.GetAdapters().Single(a => a.Route.Kind == kind);
                Assert.True((await workspace.Connect(Direct(Describe(DriveYaml), options: new SessionOptions(500, 0), adapter: adapter))).Succeeded);
                Assert.Equal(kind, workspace.Route.Kind);
                converter.IsResting = true;
                converter.Cut();
                await MessageThread.Until(() => workspace.Connection == ConnectionState.Lost);
                Assert.Equal((PortFailureKind.ConnectionLost, RouteState.Lost, kind), (workspace.LossReason.PortFailure.Kind, workspace.RouteState, workspace.Route.Kind));
                var connecting = workspace.Connect(workspace.LostRequest);
                Assert.Equal(RouteState.Opening, workspace.RouteState);
                converter.IsResting = false;
                Assert.True((await connecting).Succeeded);
                Assert.Single(_asked);
                Assert.Single(workspace.GetAdapters());
            }
        });
    }
}

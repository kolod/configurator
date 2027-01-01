using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Agents;
using Configurator.Core.Communication;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.Core.Tests.Agents
{
    /// <summary>An agent and the person at the same device; the person comes first (FR-007, FR-020, FR-021, SC-007 of specs/008-mcp-server).</summary>
    public class TogetherTests : TemporaryFolder
    {
        private const string Drive = "\"description\":\"folder:example.drive22\"";
        private const string ConnectFirst = "{" + Drive + ",\"adapter\":\"COM7\",\"baudRate\":38400,\"frame\":\"8N1\",\"address\":1}";
        private static readonly DescriptionEntry DriveEntry = OnlineFixtures.Describe(OnlineFixtures.DriveYaml);
        private static readonly DescriptionEntry PanelEntry = OnlineFixtures.Describe(WorkspaceFixtures.Yaml);

        private readonly SimulatedDevice _device = DriveFixtures.Create();

        private LocalAccess Create(TimeSpan? patience = null)
        {
            var parts = LocalAccess.CreateParts();
            parts.Patience = patience ?? TimeSpan.FromMilliseconds(300);
            return new LocalAccess(AgentFunctions.All, () => OnlineFixtures.Create(_device, true), new[] { DriveEntry, PanelEntry }, parts: parts);
        }

        private static void ConnectPerson(LocalAccess access) => Assert.True(access.Do(() => access.Workspace.Connect(OnlineFixtures.Direct(DriveEntry))).Succeeded);

        /// <summary>The device stops at the next request until the result is disposed.</summary>
        private Pause Hold() => new Pause(_device);

        private sealed class Pause : IDisposable
        {
            private readonly ManualResetEventSlim _begun = new ManualResetEventSlim();
            private readonly ManualResetEventSlim _goOn = new ManualResetEventSlim();
            private readonly SimulatedDevice _device;

            public Pause(SimulatedDevice device)
            {
                _device = device;
                device.OnRequest = number =>
                {
                    _begun.Set();
                    Assert.True(_goOn.Wait(TimeSpan.FromSeconds(30)));
                };
            }

            public void WaitForRequest() => Assert.True(_begun.Wait(TimeSpan.FromSeconds(30)));

            public void Dispose()
            {
                _device.OnRequest = number => { };
                _goOn.Set();
            }
        }

        [Fact]
        public void TheAgentUsesTheConnectionOfThePersonAndCannotEndIt()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                ConnectPerson(access);
                Assert.Equal("person", agent.Call("get_connection")["connectedBy"]);
                Assert.Equal("50.00", agent.Call("read_parameters", "{\"numbers\":[\"F0.07\"]}").List("values").Single()["value"]);
                Assert.Equal("busy", agent.Call("disconnect_device").Error);
                Assert.Equal("busy", agent.Call("connect_device", ConnectFirst).Error);
                Assert.Equal("busy", agent.Call("search_devices", "{" + Drive + "}").Error);
                Assert.Equal(ConnectionState.Online, access.Do(() => access.Workspace.Connection));
            }
        }

        /// <summary>A connection that the person makes after one of an agent, even with the same settings, is not one of the agent.</summary>
        [Fact]
        public void EachConnectionBelongsToTheOneWhoMadeIt()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                Assert.Equal("agent", agent.Call("connect_device", ConnectFirst)["connectedBy"]);
                access.Do(async () =>
                {
                    await access.Workspace.Disconnect();
                    return 0;
                });
                ConnectPerson(access);
                Assert.Equal("person", agent.Call("get_connection")["connectedBy"]);
                Assert.Equal("busy", agent.Call("disconnect_device").Error);

                // It stays one of the agent when the access was off meanwhile.
                access.Do(async () =>
                {
                    await access.Workspace.Disconnect();
                    return 0;
                });
                Assert.Null(agent.Call("connect_device", ConnectFirst).Error);
                access.Do(() => access.Server.Stop());
                Assert.Equal(ConnectionState.Online, access.Do(() => access.Workspace.Connection));
                access.Start();
                using (var later = access.CreateAgent())
                    Assert.Equal("offline", later.Call("disconnect_device")["state"]);
            }
        }

        [Fact]
        public void WhileThePersonIsBusyTheAgentWaitsAndIsThenRefused()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                ConnectPerson(access);
                access.Do(() => access.Workspace.IsReserved = true);
                var before = _device.Requests.Count;
                var watch = Stopwatch.StartNew();
                Assert.Equal("busy", agent.Call("read_parameters", "{\"group\":\"F0\"}").Error);
                Assert.InRange(watch.Elapsed.TotalSeconds, 0.29, 10);
                Assert.Equal(before, _device.Requests.Count);
                // What only looks does not wait.
                Assert.Equal("online", agent.Call("get_connection")["state"]);
                Assert.Null(agent.Call("list_parameters").Error);
                Assert.Null(agent.Call("list_interfaces").Error);
                access.Do(() => access.Workspace.IsReserved = false);
                Assert.Null(agent.Call("read_parameters", "{\"group\":\"F0\"}").Error);
            }
        }

        [Fact]
        public void TheAgentGoesOnAsSoonAsThePersonHasFinished()
        {
            using (var access = Create(TimeSpan.FromSeconds(60)))
            using (var agent = access.CreateAgent())
            {
                ConnectPerson(access);
                Task<ReadOutcome> loading;
                using (var pause = Hold())
                {
                    loading = access.Do(() => Task.FromResult(access.Workspace.Load("1.0")));
                    pause.WaitForRequest();
                    agent.Begin("read_parameters", "{\"numbers\":[\"F0.07\"]}");
                    LocalAccess.Wait(() => access.Status.Work != null);
                    // It does not end the work of the person.
                    Assert.Equal(WorkspaceOperation.Loading, access.Do(() => access.Workspace.Operation));
                }

                Assert.Null(agent.End().Error);
                Assert.Equal(ReadEnd.Finished, access.Do(() => loading).End);
            }
        }

        [Theory]
        [InlineData("search_devices")]
        [InlineData("connect_device")]
        [InlineData("read_parameters")]
        public void ACommandOfThePersonEndsTheWorkOfAnAgentAfterThePresentRequest(string tool)
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                if (tool == "read_parameters")
                    Assert.Null(agent.Call("connect_device", ConnectFirst).Error);
                var before = _device.Requests.Count;
                var atCommand = 0;
                Task<int> command;
                using (var pause = Hold())
                {
                    agent.Begin(tool, tool == "read_parameters" ? "{\"group\":\"F1\"}" : tool == "search_devices" ? "{" + Drive + "}" : ConnectFirst);
                    pause.WaitForRequest();
                    // As the window does it. Measured on its thread: the way back to this one may wait for other tests.
                    var watch = Stopwatch.StartNew();
                    var reaction = TimeSpan.MaxValue;
                    command = access.Do(() =>
                    {
                        var running = Command();
                        reaction = watch.Elapsed;
                        return Task.FromResult(running);
                    });
                    Assert.True(reaction < TimeSpan.FromSeconds(0.2), reaction.ToString());
                }

                Assert.Equal(0, access.Do(() => command));
                var answer = agent.End();
                Assert.Equal(("cancelled", "person"), (answer.Error, answer["cause"]));
                Assert.Equal(before + 1, atCommand);

                async Task<int> Command()
                {
                    access.Workspace.IsReserved = true;
                    await access.Workspace.YieldToPerson();
                    atCommand = _device.Requests.Count;
                    if (tool == "read_parameters")
                        await access.Workspace.Load("1.0");
                    else
                        Assert.True((await access.Workspace.Connect(OnlineFixtures.Direct(DriveEntry))).Succeeded);
                    access.Workspace.IsReserved = false;
                    return 0;
                }
            }
        }

        [Fact]
        public void ThePersonCanDisconnectWhileAnAgentReads()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                ConnectPerson(access);
                Task ending;
                using (var pause = Hold())
                {
                    agent.Begin("read_parameters", "{\"group\":\"F1\"}");
                    pause.WaitForRequest();
                    ending = access.Do(() => Task.FromResult(access.Workspace.Disconnect()));
                }

                Assert.Equal(("cancelled", "person"), (agent.End() is var answer ? answer.Error : null, answer["cause"]));
                access.Do(async () =>
                {
                    await ending;
                    return 0;
                });
                Assert.Equal("not-connected", agent.Call("read_parameters", "{\"group\":\"F1\"}").Error);
            }
        }

        [Fact]
        public void TheOpenFileDecidesWhichDescriptionIsUsed()
        {
            var path = Path.Combine(Folder, "panel.dpar");
            WorkspaceFixtures.WritePanelFile(path);
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                Assert.Equal("no-file", agent.Call("search_devices", "{\"description\":\"open-file\"}").Error);
                Assert.True(access.Do(() => access.Workspace.Open(path)).Succeeded);
                foreach (var tool in new[] { ("search_devices", "{" + Drive + "}"), ("connect_device", ConnectFirst) })
                    Assert.Equal("other-description", agent.Call(tool.Item1, tool.Item2).Error);
                Assert.Empty(_device.Requests);

                // The same description under its own name is as good as that of the file.
                foreach (var id in new[] { "open-file", "folder:example.panel5" })
                {
                    var answer = agent.Call("connect_device", DeviceToolTests.ConnectPanel.Replace("folder:example.panel5", id));
                    Assert.Equal("connection-failed", answer.Error);
                }
            }
        }

        /// <summary>A file with another description ends the connection of an agent as it ends that of the person, with the same question.</summary>
        [Fact]
        public void ThePersonCanOpenAnotherFile()
        {
            var path = Path.Combine(Folder, "panel.dpar");
            WorkspaceFixtures.WritePanelFile(path);
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                Assert.Null(agent.Call("connect_device", ConnectFirst).Error);
                Assert.True(access.Do(() => access.Workspace.Open(path)).MustDisconnect);
                Assert.True(access.Do(() => access.Workspace.Open(path, true)).Succeeded);
                Assert.Equal("offline", agent.Call("get_connection")["state"]);
            }
        }

        [Fact]
        public void TwoAgentsTakeTurns()
        {
            using (var access = Create(TimeSpan.FromSeconds(60)))
            using (var first = access.CreateAgent("First"))
            using (var second = access.CreateAgent("Second"))
            {
                Assert.Null(first.Call("connect_device", ConnectFirst).Error);
                using (var pause = Hold())
                {
                    first.Begin("read_parameters", "{\"group\":\"F1\"}");
                    pause.WaitForRequest();
                    second.Begin("read_parameters", "{\"group\":\"F2\"}");
                    LocalAccess.Wait(() => access.Status.Work?.Agent == "Second");
                }

                Assert.All(new[] { first, second }, a => Assert.Null(a.End().Error));
            }
        }

        /// <summary>SC-007: nothing is sent after the end of the access, except what was on the line already.</summary>
        [Theory]
        [InlineData("search_devices")]
        [InlineData("connect_device")]
        [InlineData("read_parameters")]
        public void StoppingEndsWhatIsRunning(string tool)
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                if (tool == "read_parameters")
                    Assert.Null(agent.Call("connect_device", ConnectFirst).Error);
                var before = _device.Requests.Count;
                using (var pause = Hold())
                {
                    agent.Begin(tool, tool == "read_parameters" ? "{\"group\":\"F1\"}" : tool == "search_devices" ? "{" + Drive + "}" : ConnectFirst);
                    pause.WaitForRequest();
                    access.Do(() => access.Server.Stop());
                    access.Do(() => { });
                }

                LocalAccess.Wait(() => access.Do(() => !access.Workspace.IsBusy));
                Assert.Equal(before + 1, _device.Requests.Count);
                Assert.Equal(tool == "read_parameters" ? ConnectionState.Online : ConnectionState.Offline, access.Do(() => access.Workspace.Connection));
                LocalAccess.Wait(() => access.ReadLog().Count(l => (string)l["kind"] == "result") == access.ReadLog().Count(l => (string)l["kind"] == "request"));
                Assert.Equal("access", ((Dictionary<string, object>)access.ReadLog().Last(l => (string)l["kind"] == "result")["answer"])["cause"]);
            }
        }

        /// <summary>A request that waits for the person must not begin after the end either.</summary>
        [Fact]
        public void StoppingEndsWhatIsWaiting()
        {
            using (var access = Create(TimeSpan.FromSeconds(60)))
            using (var agent = access.CreateAgent())
            {
                ConnectPerson(access);
                access.Do(() => access.Workspace.IsReserved = true);
                var before = _device.Requests.Count;
                agent.Begin("read_parameters", "{\"group\":\"F1\"}");
                LocalAccess.Wait(() => access.Status.Work != null);
                access.Do(() => access.Server.Stop());
                access.Do(() => access.Workspace.IsReserved = false);
                LocalAccess.Wait(() => access.ReadLog().Any(l => (string)l["kind"] == "result"));
                Assert.Equal(before, _device.Requests.Count);
            }
        }
    }
}

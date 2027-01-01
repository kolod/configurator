using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Configurator.Core.Agents;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Routing;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Workspaces;
using Xunit;
using static Configurator.Core.Tests.Agents.SimulatedMcpAgent;

namespace Configurator.Core.Tests.Agents
{
    /// <summary>The tools for interfaces and devices (contracts/mcp-tools.md of specs/008-mcp-server).</summary>
    public class DeviceToolTests
    {
        private const string Drive = "\"description\":\"folder:example.drive22\"";
        private const string ConnectFirst = "{" + Drive + ",\"adapter\":\"COM7\",\"baudRate\":38400,\"frame\":\"8N1\",\"address\":1}";
        private static readonly DescriptionEntry DriveEntry = OnlineFixtures.Describe(OnlineFixtures.DriveYaml);

        private static LocalAccess Create(SimulatedLines lines) => new LocalAccess(AgentFunctions.All, () => OnlineFixtures.Create(lines, true), new[] { DriveEntry });
        private static LocalAccess Create(SimulatedDevice device, DescriptionEntry entry = null) => new LocalAccess(AgentFunctions.All, () => OnlineFixtures.Create(device, true), new[] { entry ?? DriveEntry });

        private static string Row(Dictionary<string, object> row, params string[] names) => string.Join(" ", names.Select(n => row.TryGetValue(n, out var value) ? Convert.ToString(value, CultureInfo.InvariantCulture) : "-"));
        private static Dictionary<string, object> Part(ToolAnswer answer, string name) => (Dictionary<string, object>)answer[name];

        [Fact]
        public void ListsTheAdapters()
        {
            var lines = new SimulatedLines();
            lines.Add(new AdapterInfo("COM7", "A1", "0403", "6001", "USB Serial Port"));
            lines.Add("COM12");
            using (var access = Create(lines))
            using (var agent = access.CreateAgent())
            {
                var answer = agent.Call("list_interfaces");
                Assert.Equal(new[] { "COM7 USB Serial Port False", "COM12 - False" }, answer.List("adapters").Select(a => Row(a, "name", "description", "router")));
                Assert.Empty(lines.Requests);
                Assert.Equal(0, lines.OpenPorts);
            }
        }

        [Fact]
        public void UsesTheRouterThatThePersonHasConnected()
        {
            var remote = new SimulatedLines();
            remote.AddDrive(remote.Add("COM3"), DriveFixtures.Settings, "SN-REMOTE");
            var local = new SimulatedLines();
            local.Add("COM7");
            RoutedWorkspace routed = null;
            using (var access = new LocalAccess(AgentFunctions.All, () => (routed = new RoutedWorkspace(remote, local)).Workspace, new[] { DriveEntry }))
            using (routed)
            using (var agent = access.CreateAgent())
            {
                Assert.Equal(new[] { "COM7 False" }, agent.Call("list_interfaces").List("adapters").Select(a => Row(a, "name", "router")));
                Assert.True(access.Do(() => access.Workspace.OpenRoute(routed.Route, routed.Key)).Succeeded);
                var adapters = agent.Call("list_interfaces");
                Assert.Equal(new[] { "COM3 True" }, adapters.List("adapters").Select(a => Row(a, "name", "router")));
                var found = agent.Call("search_devices", "{" + Drive + ",\"baudRate\":38400,\"address\":1}");
                Assert.Equal(new[] { "COM3 True SN-REMOTE" }, found.List("devices").Select(d => Row(d, "adapter", "router", "serial")));
                var connected = agent.Call("connect_device", ConnectFirst.Replace("COM7", "COM3"));
                Assert.Equal(("online", true), (connected["state"], connected["router"]));
                Assert.Equal("50.00", agent.Call("read_parameters", "{\"numbers\":[\"F0.07\"]}").List("values").Single()["value"]);
                // Where the router is belongs to the person.
                Assert.DoesNotContain(routed.Route.Port.ToString(CultureInfo.InvariantCulture), adapters.Text + found.Text + connected.Text);
                Assert.DoesNotContain(routed.Route.Host, adapters.Text + found.Text + connected.Text);
            }
        }

        [Fact]
        public void FindsDevicesOfEachKind()
        {
            var lines = OnlineFixtures.CreateKinds();
            // Otherwise it has ended before there is something to tell.
            lines.OnRequest = number => Thread.Sleep(1);
            using (var access = Create(lines))
            using (var agent = access.CreateAgent())
            {
                var answer = agent.Call("search_devices", "{" + Drive + ",\"baudRate\":38400,\"frame\":\"8N1\"}", "1");
                Assert.Equal("finished", answer["end"]);
                Assert.Equal(new[]
                {
                    "identified rs485 COM7 38400 8N1 1 22 SN-0001 3.31", "identified rs485 COM7 38400 8N1 3 22 SN-0003 3.31", "not-identified rs485 COM7 38400 8N1 12 22 SN-0012 -",
                    "other-type rs485 COM7 38400 8N1 247 23 SN-0247 3.31"
                }, answer.List("devices").Select(d => Row(d, "kind", "interface", "adapter", "baudRate", "frame", "address", "model", "serial", "firmware")));
                Assert.True((int)answer["attempts"] >= 247);
                Assert.NotEmpty(agent.Notifications);
                Assert.Empty(lines.Writes);
                Assert.Equal(0, lines.OpenPorts);
                // The window has them too.
                Assert.Equal(4, access.Do(() => access.Workspace.FoundDevices.Count));
                Assert.Equal("offline", agent.Call("get_connection")["state"]);
            }
        }

        /// <summary>Each argument alone makes the search smaller.</summary>
        [Theory]
        [InlineData("\"adapters\":[\"com12\"]", "COM12 8N1", null, null)]
        [InlineData("\"baudRate\":9600", "COM7 8N1", 9600, null)]
        [InlineData("\"frame\":\"8E1\"", "", null, null)]
        [InlineData("\"address\":5", "COM12 8N1", null, 5)]
        [InlineData("\"interface\":\"rs485\",\"adapters\":[\"COM7\",\"COM7\"],\"address\":9", "COM7 8N1", null, 9)]
        public void SearchesOnlyWhereItIsToldTo(string argument, string expected, int? baudRate, int? address)
        {
            var lines = new SimulatedLines();
            lines.AddDrive(lines.Add("COM7"), new ModbusRtuConnection(9600, new SerialFrame('N', 1), 9));
            lines.AddDrive(lines.Add("COM12"), new ModbusRtuConnection(19200, new SerialFrame('N', 1), 5));
            using (var access = Create(lines))
            using (var agent = access.CreateAgent())
            {
                // Otherwise it takes long, although the time is not real.
                var limits = address == null ? argument + ",\"address\":" + (expected == "COM7 8N1" ? 9 : 5) : argument;
                var answer = agent.Call("search_devices", "{" + Drive + "," + limits + "}");
                Assert.Equal(expected.Length == 0 ? new string[0] : new[] { expected }, answer.List("devices").Select(d => Row(d, "adapter", "frame")));
                Assert.All(lines.Requests, r => Assert.Contains(r.Port, argument.Contains("com12") ? new[] { "COM12" } : argument.Contains("COM7") ? new[] { "COM7" } : new[] { "COM7", "COM12" }));
                Assert.All(lines.Requests, r => Assert.Equal(baudRate ?? r.Settings.BaudRate, r.Settings.BaudRate));
                Assert.All(lines.Requests, r => Assert.Equal(argument.Contains("8E1") ? 'E' : r.Settings.Frame.Parity, r.Settings.Frame.Parity));
                Assert.All(lines.Requests, r => Assert.Equal(address ?? r.Settings.Address, r.Settings.Address));
            }
        }

        [Fact]
        public void TellsWhatCannotBeSearched()
        {
            var lines = new SimulatedLines();
            using (var access = Create(lines))
            using (var agent = access.CreateAgent())
            {
                Assert.Equal("no-port", agent.Call("search_devices", "{" + Drive + "}")["end"]);
                lines.Add("COM7").SetInUse();
                lines.AddDrive(lines.Add("COM8"), DriveFixtures.Settings);
                var answer = agent.Call("search_devices", "{" + Drive + ",\"baudRate\":38400,\"address\":1}");
                Assert.Single(answer.List("devices"));
                var unusable = Assert.Single(answer.List("unusable"));
                Assert.Equal("COM7", unusable["adapter"]);
                Assert.NotEmpty((string)unusable["cause"]);
            }
        }

        [Theory]
        [InlineData("search_devices", "{}", "description")]
        [InlineData("search_devices", "{\"description\":\"C:\\\\x.yaml\"}", "description")]
        [InlineData("search_devices", "{" + Drive + ",\"interface\":\"x\"}", "interface")]
        [InlineData("search_devices", "{" + Drive + ",\"adapters\":[\"COM9\"]}", "adapters")]
        [InlineData("search_devices", "{" + Drive + ",\"adapters\":[\"192.168.1.5\"]}", "adapters")]
        [InlineData("search_devices", "{" + Drive + ",\"frame\":\"7E1\"}", "frame")]
        [InlineData("search_devices", "{" + Drive + ",\"baudRate\":0}", "baudRate")]
        [InlineData("search_devices", "{" + Drive + ",\"address\":300}", "address")]
        [InlineData("search_devices", "{" + Drive + ",\"host\":\"192.168.1.5\"}", "host")]
        [InlineData("connect_device", "{" + Drive + "}", "adapter")]
        [InlineData("connect_device", "{" + Drive + ",\"adapter\":\"COM7\",\"baudRate\":38400,\"frame\":\"8N1\",\"address\":300}", "address")]
        [InlineData("connect_device", "{" + Drive + ",\"adapter\":\"COM9\",\"baudRate\":38400,\"frame\":\"8N1\",\"address\":1}", "adapter")]
        public void WrongArgumentsAreNamedAndNothingIsSent(string tool, string arguments, string name)
        {
            var device = DriveFixtures.Create();
            using (var access = Create(device))
            using (var agent = access.CreateAgent())
            {
                var answer = agent.Call(tool, arguments);
                Assert.Equal(("invalid-argument", name), (answer.Error, answer["argument"]));
                // What is possible belongs to the description, so it may be told.
                Assert.Equal(name == "description" && arguments.Length > 2 || name == "interface", answer.Value.ContainsKey("possible"));
                if (answer.Value.ContainsKey("possible"))
                    Assert.Equal(new[] { name == "interface" ? "rs485" : "folder:example.drive22" }, answer.Texts("possible"));
                Assert.Empty(device.Requests);
            }
        }

        [Fact]
        public void ConnectsAndTellsTheDevice()
        {
            var device = DriveFixtures.Create();
            using (var access = Create(device))
            using (var agent = access.CreateAgent())
            {
                Assert.Equal("not-connected", agent.Call("read_parameters", "{\"group\":\"F0\"}").Error);
                Assert.Equal("no-description", agent.Call("list_parameters").Error);
                Assert.Equal("not-connected", agent.Call("disconnect_device").Error);
                var connected = agent.Call("connect_device", ConnectFirst);
                Assert.Equal("online agent rs485 COM7 38400 8N1 1 False True", Row(connected.Value, "state", "connectedBy", "interface", "adapter", "baudRate", "frame", "address", "router", "identified"));
                Assert.Equal("Example Drive 22, 2.2 kW 22 SN-0042 3.31 False", Row(Part(connected, "device"), "name", "model", "serial", "firmware", "verified"));
                var identity = Part(connected, "identity");
                Assert.Equal("match", identity["state"]);
                Assert.Equal(new[] { "rule match F0.00 - 22", "firmware-range match - 1.00 – 4.99 3.31" },
                    ((IList)identity["checks"]).Cast<Dictionary<string, object>>().Select(c => Row(c, "property", "state", "parameter", "expected", "actual")));
                Assert.Equal(connected.Text, agent.Call("get_connection").Text);
                Assert.Equal((ConnectionState.Online, true), access.Do(() => (access.Workspace.Connection, access.Workspace.Rows != null)));
                Assert.Equal("busy", agent.Call("connect_device", ConnectFirst).Error);
                Assert.Equal("busy", agent.Call("search_devices", "{" + Drive + "}").Error);

                // Another agent, or the same one later, can end it.
                using (var other = access.CreateAgent())
                    Assert.Equal("offline", other.Call("disconnect_device")["state"]);
                Assert.Equal((ConnectionState.Offline, 0), (access.Do(() => access.Workspace.Connection), device.OpenPorts));
                Assert.Empty(device.Writes);
            }
        }

        [Fact]
        public void TellsWhyThereIsNoConnection()
        {
            var device = DriveFixtures.Create();
            using (var access = Create(device))
            using (var agent = access.CreateAgent())
            {
                device.IsAbsent = true;
                var silent = agent.Call("connect_device", ConnectFirst);
                device.OpenFailure = PortFailure.FromOpening(5);
                var inUse = agent.Call("connect_device", ConnectFirst);
                Assert.Equal(new[] { "connection-failed", "connection-failed" }, new[] { silent.Error, inUse.Error });
                Assert.NotEmpty((string)silent["cause"]);
                Assert.NotEqual(silent["cause"], inUse["cause"]);
                Assert.Equal("offline", agent.Call("get_connection")["state"]);
            }
        }

        /// <summary>SC-008: every value, read as the agent does it, is the one of the window.</summary>
        [Fact]
        public void AllValuesAreThoseOfTheWindow()
        {
            var device = DriveFixtures.Create();
            using (var access = Create(device))
            using (var agent = access.CreateAgent())
            {
                Assert.Null(agent.Call("connect_device", ConnectFirst).Error);
                var groups = agent.Call("list_parameters").List("groups");
                var read = new Dictionary<string, Dictionary<string, object>>();
                foreach (var group in groups)
                {
                    string next = null;
                    var count = 0;
                    do
                    {
                        var answer = agent.Call("read_parameters", "{\"group\":" + Quote((string)group["id"]) + (next == null ? "" : ",\"from\":" + Quote(next)) + "}");
                        Assert.Equal("SN-0042", Part(answer, "device")["serial"]);
                        foreach (var row in answer.List("values"))
                            read.Add((string)row["number"], row);
                        count += answer.List("values").Count;
                        next = (string)answer["next"];
                    } while (next != null);
                    Assert.Equal(group["count"], count);
                }

                access.Do(() =>
                {
                    var workspace = access.Workspace;
                    workspace.Values.Culture = CultureInfo.InvariantCulture;
                    Assert.Equal(workspace.Description.Items.Count, read.Count);
                    foreach (var row in workspace.Rows.Rows.Where(r => r.Item != null))
                    {
                        var (shown, given) = (workspace.Values.Get(row), read[row.Number]);
                        Assert.Equal(row.Name.Get("en"), given["name"]);
                        if (row.Item.Flags.HasFlag(ItemFlags.Secret))
                            Assert.Equal("number name hidden", string.Join(" ", given.Keys));
                        else if (shown.State == RowState.Unread)
                            Assert.Equal("number name unread", string.Join(" ", given.Keys));
                        else
                        {
                            Assert.Equal((shown.Text, shown.Unit), (given["value"], given.TryGetValue("unit", out var unit) ? unit : ""));
                            var expected = DriveFixtures.Expected(device, row.Item);
                            Assert.Equal(expected.Kind == Core.Values.RawValueKind.Float ? expected.Float : expected.Kind == Core.Values.RawValueKind.Boolean ? expected.Boolean : expected.Kind == Core.Values.RawValueKind.Text ? expected.Text : (object)expected.Integer,
                                expected.Kind == Core.Values.RawValueKind.Float ? Convert.ToSingle(given["raw"], CultureInfo.InvariantCulture) : given["raw"] is int number ? (long)number : given["raw"]);
                        }
                    }
                });
                Assert.Contains(read.Values, r => (string)r["number"] == "U0.02" && (string)r["unread"] == "unsupported");
                Assert.Empty(device.Writes);
            }
        }

        [Fact]
        public void TellsTheReasonOfEachMissingValue()
        {
            var device = DriveFixtures.Create();
            using (var access = Create(device))
            using (var agent = access.CreateAgent())
            {
                Assert.Null(agent.Call("connect_device", ConnectFirst).Error);
                int Register(string key) => DriveFixtures.Address(DriveFixtures.Drive.Find(key)).Register;
                device.Registers.Remove(Register("F0.07"));
                device.IgnoredRegisters.Add(Register("F0.12"));
                device.GetFault = (number, request) => request.Register == Register("F0.05") ? new Fault { Change = a => SimulatedDevice.Seal(a.Take(2).Concat(new byte[] { 9, 1 })) } : null;
                var values = agent.Call("read_parameters", "{\"numbers\":[\"F0.05\",\"F0.07\",\"F0.12\",\"F0.99\",\"F0.09\"]}").List("values");
                Assert.Equal(new[] { "F0.05 invalid-response -", "F0.07 rejected -", "F0.12 timeout -", "F0.99 - -", "F0.09 - 0.00" }, values.Select(v => Row(v, "number", "unread", "value")));
            }
        }

        /// <summary>A second reading asks the device again.</summary>
        [Fact]
        public void ValuesAreReadNow()
        {
            var device = DriveFixtures.Create();
            using (var access = Create(device))
            using (var agent = access.CreateAgent())
            {
                Assert.Null(agent.Call("connect_device", ConnectFirst).Error);
                foreach (var hertz in new[] { 51, 52, 53 })
                {
                    DriveFixtures.Set(device, "F0.07", (ushort)(hertz * 100));
                    Assert.Equal(hertz + ".00", agent.Call("read_parameters", "{\"numbers\":[\"F0.07\"]}").List("values").Single()["value"]);
                }
            }
        }

        [Theory]
        [InlineData("{}", "numbers")]
        [InlineData("{\"numbers\":[]}", "numbers")]
        [InlineData("{\"numbers\":[\"F0.07\"],\"group\":\"F0\"}", "numbers")]
        [InlineData("{\"numbers\":[\"F0.07\",\"F9.99\"]}", "numbers")]
        [InlineData("{\"numbers\":[\"F0.07\"],\"from\":\"F0.07\"}", "from")]
        [InlineData("{\"group\":\"nothing\"}", "group")]
        [InlineData("{\"group\":\"F0\",\"from\":\"F1.01\"}", "from")]
        public void WhatToReadIsChecked(string arguments, string name)
        {
            var device = DriveFixtures.Create();
            using (var access = Create(device))
            using (var agent = access.CreateAgent())
            {
                Assert.Null(agent.Call("connect_device", ConnectFirst).Error);
                var before = device.Requests.Count;
                var answer = agent.Call("read_parameters", arguments);
                Assert.Equal(("invalid-argument", name), (answer.Error, answer["argument"]));
                Assert.Equal(before, device.Requests.Count);
            }
        }

        /// <summary>2,000 parameters come in parts, none twice and none missing.</summary>
        [Fact]
        public void LongListsComeInParts()
        {
            var entry = OnlineFixtures.Describe(WorkspaceFixtures.LargeYaml(2000));
            var device = new SimulatedDevice(new ModbusRtuConnection(9600, new SerialFrame('N', 1), 1));
            foreach (var item in entry.Description.Items)
                device.Registers[((ModbusAddress)item.GetAddress(entry.Description.Interfaces[0])).Register] = 7;
            using (var access = Create(device, entry))
            using (var agent = access.CreateAgent())
            {
                Assert.Null(agent.Call("connect_device", "{\"description\":\"folder:example.large\",\"adapter\":\"COM7\",\"baudRate\":9600,\"frame\":\"8N1\",\"address\":1}").Error);
                var keys = new List<string>();
                for (string next = null; next != null || keys.Count == 0;)
                {
                    var answer = agent.Call("list_parameters", next == null ? "{}" : "{\"from\":" + Quote(next) + "}");
                    Assert.Equal(entry.Description.Items.Count, answer["count"]);
                    Assert.InRange(answer.List("parameters").Count, 1, 100);
                    Assert.InRange(answer.Text.Length, 1, 60000);
                    keys.AddRange(answer.List("parameters").Select(p => (string)p["number"]));
                    next = (string)answer["next"];
                }

                Assert.Equal(entry.Description.Items.Select(i => i.Key.ToString()), keys);
                Assert.Equal(new[] { "P00.05[1]", "P00.05[2]", "P00.05[3]", "P00.05[4]" }, agent.Call("read_parameters", "{\"numbers\":[\"P00.05\"]}").List("values").Select(v => v["number"]));
                Assert.Equal("numbers", agent.Call("read_parameters", "{\"numbers\":[" + string.Join(",", Enumerable.Range(0, 30).Select(i => $"\"P{i / 20:D2}.{i % 20 * 5:D2}\"")) + "]}")["argument"]);
                var first = agent.Call("read_parameters", "{\"group\":\"G0\"}");
                Assert.Equal(100, first.List("values").Count);
                Assert.Equal(first["next"], agent.Call("read_parameters", "{\"group\":\"G0\",\"from\":" + Quote((string)first["next"]) + "}").List("values")[0]["number"]);
            }
        }

        [Fact]
        public void ParametersHaveWhatTheDescriptionTells()
        {
            var device = CreatePanel();
            using (var access = Create(device, OnlineFixtures.Describe(WorkspaceFixtures.Yaml)))
            using (var agent = access.CreateAgent())
            {
                Assert.Null(agent.Call("connect_device", ConnectPanel).Error);
                var answer = agent.Call("list_parameters");
                Assert.Equal(new[] { "basic Basic 4", "motor Motor 5", "other Other 5" }.OrderBy(g => g), answer.List("groups").Select(g => Row(g, "id", "name", "count")).OrderBy(g => g));
                var parameters = answer.List("parameters").ToDictionary(p => (string)p["number"]);
                Assert.Equal("Maximum speed Basic uint16 rpm 600 0.5 50 read-write Highest speed of the shaft Only for experts",
                    Row(parameters["B2"], "name", "group", "type", "unit", "max", "step", "default", "access", "description", "visibleIf"));
                Assert.Equal("B3", ((Dictionary<string, object>)parameters["B2"]["min"])["parameter"]);
                Assert.Equal("65535 Off", Row(((IList)parameters["B2"]["special"]).Cast<Dictionary<string, object>>().Single(), "raw", "name"));
                Assert.Equal(new[] { "0 Simple", "1 Expert" }, ((IList)parameters["B1"]["options"]).Cast<Dictionary<string, object>>().Select(o => Row(o, "raw", "name")));
                Assert.Equal("Simple", parameters["B1"]["default"]);
                Assert.Equal(new[] { "0 Start", "3 Stop" }, ((IList)parameters["IO"]["bits"]).Cast<Dictionary<string, object>>().Select(o => Row(o, "bit", "name")));
                Assert.Equal(new[] { "dangerous", "secret", "measured" }, new[] { "M1[2]", "CODE", "T" }.Select(k => ((IList)parameters[k]["marks"])[0]));
                Assert.Equal("write", parameters["RST"]["access"]);

                Assert.Equal(new[] { "B2", "B3" }, agent.Call("list_parameters", "{\"search\":\"SPEED\"}").List("parameters").Select(p => p["number"]));
                Assert.Equal(new[] { "M1[1]", "M1[2]", "M1[3]" }, agent.Call("list_parameters", "{\"search\":\"m1\",\"group\":\"Motor\"}").List("parameters").Select(p => p["number"]));
            }
        }

        [Theory]
        [InlineData("search_devices")]
        [InlineData("connect_device")]
        [InlineData("read_parameters")]
        public void TheAgentCanCancel(string tool)
        {
            var device = DriveFixtures.Create();
            using (var access = Create(device))
            using (var agent = access.CreateAgent())
            using (var begun = new ManualResetEventSlim())
            using (var goOn = new ManualResetEventSlim())
            {
                if (tool == "read_parameters")
                    Assert.Null(agent.Call("connect_device", ConnectFirst).Error);
                var before = device.Requests.Count;
                device.OnRequest = number =>
                {
                    begun.Set();
                    Assert.True(goOn.Wait(TimeSpan.FromSeconds(30)));
                };
                var id = agent.Begin(tool, tool == "search_devices" ? "{" + Drive + "}" : tool == "connect_device" ? ConnectFirst : "{\"group\":\"F1\"}");
                Assert.True(begun.Wait(TimeSpan.FromSeconds(30)));
                Assert.Equal(tool, access.Status.Work.Tool);
                agent.Cancel(id);
                access.Do(() => { });
                goOn.Set();
                LocalAccess.Wait(() => access.Status.Work == null);
                Assert.Equal(before + 1, device.Requests.Count);
                agent.Reconnect();
                Assert.Equal(tool == "read_parameters" ? "online" : "offline", agent.Call("get_connection")["state"]);
                Assert.Equal("cancelled", ((Dictionary<string, object>)access.ReadLog().Last(l => (string)l["kind"] == "result" && !(bool)l["ok"])["answer"])["error"]);
            }
        }

        [Fact]
        public void ThePersonCanCancelAndTheDevicesFoundStay()
        {
            var lines = OnlineFixtures.CreateKinds();
            using (var access = Create(lines))
            using (var agent = access.CreateAgent())
            {
                access.Do(() => access.Workspace.Changed += (sender, e) =>
                {
                    if (e.Change.HasFlag(WorkspaceChange.Devices) && access.Workspace.FoundDevices.Count == 2)
                        access.Workspace.Cancel();
                });
                var answer = agent.Call("search_devices", "{" + Drive + "}");
                Assert.Equal(("cancelled", "person"), (answer.Error, answer["cause"]));
                Assert.Equal(new[] { "SN-0001", "SN-0003" }, answer.List("devices").Take(2).Select(d => d["serial"]));
            }
        }

        [Fact]
        public void ALostDeviceIsTold()
        {
            var device = DriveFixtures.Create();
            using (var access = Create(device))
            using (var agent = access.CreateAgent())
            {
                Assert.Null(agent.Call("connect_device", ConnectFirst).Error);
                device.IsAbsent = true;
                var answer = agent.Call("read_parameters", "{\"group\":\"F1\"}");
                Assert.Equal("device-lost", answer.Error);
                Assert.NotEmpty((string)answer["cause"]);
                Assert.Equal("lost", agent.Call("get_connection")["state"]);
                Assert.Equal("not-connected", agent.Call("read_parameters", "{\"group\":\"F1\"}").Error);
                device.IsAbsent = false;
                Assert.Equal("online", agent.Call("connect_device", ConnectFirst)["state"]);
            }
        }

        /// <summary>FR-018, FR-031, FR-045: there is no way to say such a thing.</summary>
        [Fact]
        public void NoArgumentIsAPathAnAddressInTheNetworkOrAPassword()
        {
            using (var access = new LocalAccess())
            using (var agent = access.CreateAgent())
            {
                var words = new[] { "path", "file", "folder", "host", "url", "ip", "password", "key", "token", "port", "start", "stop", "reset", "log" };
                foreach (var tool in ((IList)agent.Request("tools/list")["tools"]).Cast<Dictionary<string, object>>())
                {
                    var properties = (Dictionary<string, object>)((Dictionary<string, object>)tool["inputSchema"])["properties"];
                    Assert.DoesNotContain(((string)tool["name"]).Split('_').Where(n => n != "file").Concat(properties.Keys), n => words.Contains(n.ToLowerInvariant()));
                }
            }
        }

        internal const string ConnectPanel = "{\"description\":\"folder:example.panel5\",\"adapter\":\"COM7\",\"baudRate\":9600,\"frame\":\"8N1\",\"address\":1}";

        /// <summary>The device of <see cref="WorkspaceFixtures.Yaml"/>.</summary>
        internal static SimulatedDevice CreatePanel()
        {
            var device = new SimulatedDevice(new ModbusRtuConnection(9600, new SerialFrame('N', 1), 1));
            foreach (var (register, value) in new[] { (0, 1), (1, 24690), (2, 125), (3, 1), (10, 12), (11, 34), (12, 56), (20, 1), (21, 2), (30, WorkspaceFixtures.SecretValue), (31, 5), (32, 8) })
                device.Registers[register] = (ushort)value;
            var bytes = BitConverter.GetBytes(21.5f);
            (device.Inputs[1], device.Inputs[2]) = (BitConverter.ToUInt16(bytes, 2), BitConverter.ToUInt16(bytes, 0));
            return device;
        }
    }
}

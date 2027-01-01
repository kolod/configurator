using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Configurator.Core.Agents;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Problems;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Bridging;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;
using Xunit;
using static Configurator.Core.Tests.Agents.SimulatedMcpAgent;

namespace Configurator.Core.Tests.Agents
{
    /// <summary>Secret values and keys never reach an agent or the log (FR-040, FR-042, SC-004 of specs/008-mcp-server).</summary>
    public class SecretTests
    {
        private const string SecretText = "Zx9-Geheim-77";
        private const int SecretNumber = 48151;
        private const int SecretDefault = 31337;
        private const int SecretStep = 27183;

        /// <summary>Secret values in every place that a description can have.</summary>
        private static string Yaml => @"
format: 1
device: { id: example.safe, revision: 1, name: Safe, manufacturer: Example, author: J. Smith, source: Manual, verified: false }
interfaces:
  - { id: rs485, type: modbus-rtu, baudRates: [9600], frames: [8N1], factory: { baudRate: 9600, frame: 8N1, address: 1 } }
identification: { probe: ""A1"", model: ""CODE"", serial: ""WORD"", match: [ { parameter: ""CODE"", equals: " + SecretNumber + @" } ] }
restore: { unlock: [ { parameter: ""CODE"", value: " + SecretStep + @", publicCode: true } ] }
conditions:
  open: { parameter: ""CODE"", equals: " + SecretNumber + @", text: Only with the code }
  bare: { parameter: ""CODE"", equals: " + SecretNumber + @" }
parameters:
  - { id: ""A1"", name: Mode, address: { modbus: { area: holding, register: 0 } }, type: uint16, access: read-write }
  - { id: ""CODE"", name: Code, address: { modbus: { area: holding, register: 1 } }, type: uint16, default: " + SecretDefault + @", access: read-write, flags: [secret] }
  - { id: ""WORD"", name: Word, address: { modbus: { area: holding, register: 10 } }, type: text, length: 20, access: read-write, flags: [secret] }
  - { id: ""LOST"", name: Unreadable code, address: { modbus: { area: holding, register: 60 } }, type: uint16, access: read-write, flags: [secret] }
  - { id: ""LIM"", name: Limited, address: { modbus: { area: holding, register: 2 } }, type: uint16, min: { parameter: ""A1"" }, max: { parameter: ""CODE"" }, access: read-write }
  - { id: ""SCALED"", name: Scaled, address: { modbus: { area: holding, register: 3 } }, type: uint16, display: { divisor: { parameter: ""CODE"" }, decimals: 3 }, access: read-write }
  - { id: ""SEEN"", name: Seen, address: { modbus: { area: holding, register: 4 } }, type: uint16, access: read-write, visibleIf: bare, writeIf: open }
";

        private static SimulatedDevice CreateDevice()
        {
            var device = new SimulatedDevice(new ModbusRtuConnection(9600, new SerialFrame('N', 1), 1));
            foreach (var (register, value) in new[] { (0, 7), (1, SecretNumber), (2, 9), (3, 20), (4, 1) })
                device.Registers[register] = (ushort)value;
            var bytes = Encoding.ASCII.GetBytes(SecretText.PadRight(20, '\0'));
            for (var i = 0; i < 10; i++)
                device.Registers[10 + i] = (ushort)(bytes[2 * i] << 8 | bytes[2 * i + 1]);
            return device;
        }

        [Fact]
        public void NoSecretValueLeavesTheProgram()
        {
            var device = CreateDevice();
            var texts = new List<string>();
            using (var access = new LocalAccess(AgentFunctions.All, () => OnlineFixtures.Create(device, true), new[] { OnlineFixtures.Describe(Yaml) }))
            using (var agent = access.CreateAgent())
            {
                ToolAnswer Call(string tool, string arguments = "{}")
                {
                    var answer = agent.Call(tool, arguments);
                    texts.Add(answer.Text);
                    texts.AddRange(agent.Notifications.Select(n => new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(n)));
                    return answer;
                }

                const string place = "{\"description\":\"folder:example.safe\",\"adapter\":\"COM7\",\"baudRate\":9600,\"frame\":\"8N1\",\"address\":1}";
                var found = Assert.Single(Call("search_devices", "{\"description\":\"folder:example.safe\",\"address\":1}").List("devices"));
                Assert.Equal(new[] { "model", "serial" }, ((System.Collections.IList)found["hidden"]).Cast<string>());
                var connected = Call("connect_device", place);
                Assert.Null(connected.Error);
                Assert.Contains("hidden", connected.Text);
                Call("get_connection");
                var parameters = Call("list_parameters").List("parameters").ToDictionary(p => (string)p["number"]);
                Assert.Equal(true, ((Dictionary<string, object>)parameters["CODE"]["default"])["hidden"]);
                Assert.Equal("CODE", ((Dictionary<string, object>)parameters["LIM"]["max"])["parameter"]);
                Assert.Equal("Only with the code", parameters["SEEN"]["writeIf"]);
                Assert.NotEmpty((string)parameters["SEEN"]["visibleIf"]);

                // Known, unread, as limit, as scale.
                var values = Call("read_parameters", "{\"group\":\"other\"}").List("values").ToDictionary(p => (string)p["number"]);
                foreach (var key in new[] { "CODE", "WORD", "LOST" })
                    Assert.Equal(new[] { "number", "name", "hidden" }, values[key].Keys);
                Assert.Equal("9", values["LIM"]["value"]);
                Assert.Equal(new[] { "number", "name", "note", "raw" }, values["SCALED"].Keys);
                access.Do(() => Assert.NotNull(access.Workspace.DeviceValues.Find(new Configurator.Core.Descriptions.ItemKey("CODE"))));

                // Files: with and without the secret values.
                var bytes = Encoding.UTF8.GetBytes(Yaml);
                var description = DescriptionReader.Read(bytes, "x").Value;
                ValueVersion CreateVersion(int code) => new ValueVersion(description, ArchiveFixtures.Time, ValueOrigin.Device, "1.0", ArchiveFixtures.Values(("A1", RawValue.FromInteger(7)), ("CODE", RawValue.FromInteger(code)),
                    ("WORD", RawValue.FromText(SecretText)), ("LIM", RawValue.FromInteger(9)), ("SCALED", RawValue.FromInteger(20))), null, null, null, new DeviceIdentity(code.ToString(), "1.0", SecretText));
                var file = ParameterArchive.Create(access.GetPath("x.dpar"), bytes, CreateVersion(SecretNumber), true).Value;
                Assert.True(file.AddVersion(CreateVersion(SecretNumber - 1), true).Succeeded);
                Assert.True(access.Open("x.dpar").Succeeded);
                foreach (var (tool, arguments) in new[]
                {
                    ("list_descriptions", "{}"), ("get_open_file", "{}"), ("read_saved_values", "{\"version\":1}"), ("compare_saved_versions", "{\"first\":1,\"second\":2,\"settingsOnly\":false}"),
                    ("list_parameters", "{\"description\":\"open-file\"}"), ("get_description", "{\"description\":\"folder:example.safe\"}"),
                    ("create_file", "{\"name\":\"new\",\"description\":\"open-file\"}")
                })
                {
                    var answer = Call(tool, arguments);
                    Assert.True(answer.Error == null, answer.Text);
                }

                Assert.NotNull(Call("get_description", "{\"description\":\"open-file\"}")["note"]);
                Assert.Null(Call("disconnect_device").Error);
                Assert.Equal("secret-default", Call("propose_file_description", "{\"text\":\"x\",\"reason\":\"x\"}").Error);
                Assert.Null(Call("propose_file_values", "{\"version\":1,\"changes\":[{\"number\":\"A1\",\"value\":\"8\"}],\"reason\":\"x\"}").Error);
                Call("get_proposal", "{\"proposal\":1}");
                Call("withdraw_proposal", "{\"proposal\":1}");
                Assert.Null(Call("connect_device", place.Replace("folder:example.safe", "open-file")).Error);
                Call("compare_with_device", "{\"version\":1,\"settingsOnly\":false}");
                var created = Call("create_file", "{\"name\":\"read\",\"description\":\"open-file\",\"fromDevice\":true}");
                Assert.True(created.Error == null, created.Text);
                Assert.Equal(new[] { "A1", "LIM", "SCALED", "SEEN" }, ParameterArchive.Open((string)created["path"]).Value.Versions[0].Values.Keys.Select(k => k.ToString()).OrderBy(k => k));

                // Failures.
                Call("read_parameters", "{\"numbers\":[\"CODE\",\"NO\"]}");
                device.GetFault = (number, request) => request.Register == 1 ? new Fault { Change = a => new byte[] { 1 } } : null;
                Call("read_parameters", "{\"numbers\":[\"CODE\"]}");
                device.IsAbsent = true;
                Call("read_parameters", "{\"group\":\"other\"}");
                Call("get_connection");
                texts.Add(access.ReadLogText());
            }

            var all = string.Concat(texts);
            foreach (var secret in new[] { SecretText, SecretNumber.ToString(), SecretNumber.ToString("X"), SecretDefault.ToString(), SecretStep.ToString(), (SecretNumber - 1).ToString(), (20m / SecretNumber).ToString("0.000000"), Convert.ToBase64String(Encoding.ASCII.GetBytes(SecretText)) })
                Assert.True(all.IndexOf(secret, StringComparison.OrdinalIgnoreCase) < 0, secret);
        }

        /// <summary>The agent knows its own key, but it must not get into the log this way.</summary>
        [Fact]
        public void KeysAreNotInTheLogEvenIfTheAgentWritesThem()
        {
            using (var access = new LocalAccess(AgentFunctions.All, descriptions: new[] { OnlineFixtures.Describe(OnlineFixtures.DriveYaml) }))
            {
                var token = access.Settings.Agents.Token.Text;
                using (var agent = access.CreateAgent("Agent " + token))
                {
                    Assert.Equal("invalid-argument", agent.Call("search_devices", "{\"description\":" + Quote(token) + "}").Error);
                    Assert.Equal("invalid-argument", agent.Call("search_devices", "{\"description\":\"open-file\",\"adapters\":[" + Quote("x " + token) + "]," + Quote(token) + ":1}").Error);
                    Assert.Equal("no-description", agent.Call("list_parameters", "{\"search\":" + Quote(token) + "}").Error);
                }

                var log = access.ReadLogText();
                Assert.Contains("hidden", log);
                Assert.DoesNotContain(token, log);
                Assert.DoesNotContain(token, File.ReadAllText(access.SettingsPath));
            }
        }

        /// <summary>The key that replaces another one is as secret as the first, and so is the first afterwards.</summary>
        [Fact]
        public void AReplacedKeyIsNotInTheLogEither()
        {
            using (var access = new LocalAccess(AgentFunctions.All))
            {
                var first = access.Settings.Agents.Token.Text;
                Assert.True(access.Do(() => access.Server.ReplaceToken()));
                var second = access.Settings.Agents.Token.Text;
                Assert.NotEqual(first, second);
                using (var agent = access.CreateAgent())
                    foreach (var token in new[] { first, second })
                        Assert.Equal("no-description", agent.Call("list_parameters", "{\"search\":" + Quote(token) + "}").Error);

                var log = access.ReadLogText();
                Assert.Contains("hidden", log);
                Assert.DoesNotContain(first, log);
                Assert.DoesNotContain(second, log);
            }
        }

        /// <summary>Nothing asks for these today, because every caller leaves secret items out before. A later one could forget it.</summary>
        [Fact]
        public void SecretValuesAreHeldBackWhereverTheyAreAskedFor()
        {
            var description = OnlineFixtures.Describe(Yaml).Description;
            var values = new AgentValues(description);
            var code = description.Find(ArchiveFixtures.Key("CODE"));
            Assert.Equal("{\"hidden\":true}", values.CreateState(code, RawValue.FromInteger(SecretNumber), ValueLookup.Empty).ToString());

            // A message about another item can name the value too.
            var text = new DescriptionText(Encoding.UTF8.GetBytes(Yaml), description);
            var message = text.Hide(new Problem(Severity.Warning, ProblemCode.InvalidDefault, "x", 1, 1, "LIM", SecretDefault.ToString()));
            Assert.DoesNotContain(SecretDefault.ToString(), message);
            Assert.Contains(DescriptionText.Replacement, message);
        }
    }
}

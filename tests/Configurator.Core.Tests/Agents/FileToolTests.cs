using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Configurator.Core.Agents;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Problems;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Workspaces;
using Xunit;
using static Configurator.Core.Tests.Agents.SimulatedMcpAgent;

namespace Configurator.Core.Tests.Agents
{
    /// <summary>What an agent can read from files (FR-038, FR-039 and FR-040 of specs/008-mcp-server).</summary>
    public class FileToolTests
    {
        private static LocalAccess CreatePanel(AgentFunctions functions = AgentFunctions.Files, SimulatedDevice device = null)
        {
            var access = new LocalAccess(functions, device == null ? (Func<Workspace>)null : () => OnlineFixtures.Create(device, true), new[] { OnlineFixtures.Describe(WorkspaceFixtures.Yaml) });
            access.OpenPanel();
            return access;
        }

        private static Dictionary<string, object> Get(Dictionary<string, object> tree, string name) => (Dictionary<string, object>)tree[name];

        [Fact]
        public void DescriptionsOfAllPlacesAreListed()
        {
            using (var folder = new Files())
            {
                folder.Write("a good.yaml", WorkspaceFixtures.Yaml);
                folder.Write("b again.yaml", WorkspaceFixtures.Yaml.Replace("verified: false", "verified: true"));
                // The value of a secret parameter could be in the message.
                folder.Write("c bad.yaml", WorkspaceFixtures.Yaml.Replace("max: 60000", "max: 60000, default: 48151x"));
                var bytes = Encoding.UTF8.GetBytes(OnlineFixtures.DriveYaml);
                var shipped = new DescriptionEntry(DescriptionPlace.Shipped, "drive.yaml", bytes, DescriptionReader.Read(bytes, "drive.yaml").Value, new Problem[0]);
                var entries = new[] { shipped }.Concat(DescriptionCatalog.GetAll(folder.Folder, typeof(string).Assembly)).ToList();
                using (var access = new LocalAccess(AgentFunctions.Files, descriptions: entries))
                using (var agent = access.CreateAgent())
                {
                    Assert.Equal(4, agent.Call("list_descriptions").List("descriptions").Count);
                    access.OpenPanel();
                    var answer = agent.Call("list_descriptions");
                    var all = answer.List("descriptions");
                    Assert.Equal(5, answer["count"]);
                    Assert.Equal(new[] { "shipped:example.drive22", "folder:example.panel5", "folder:example.panel5#2", null, "open-file" }, all.Select(d => d.TryGetValue("id", out var id) ? id : null));
                    Assert.Equal(new[] { "shipped", "folder", "folder", "folder", "open-file" }, all.Select(d => d["place"]));
                    // Never a folder.
                    Assert.Equal(new[] { "drive.yaml", "a good.yaml", "b again.yaml", "c bad.yaml", "Panel.dpar" }, all.Select(d => d["file"]));
                    Assert.Equal(("Example Panel", "Example", 1, false, false, 0), (all[1]["name"], all[1]["manufacturer"], all[1]["revision"], all[1]["verified"], all[1]["fromAgent"], all[1]["problems"]));
                    Assert.Equal(true, all[2]["verified"]);

                    var mistake = Assert.IsType<Dictionary<string, object>>(((IList)all[3]["mistakes"])[0]);
                    Assert.Equal(entries[3].Problems[0].Line, mistake["line"]);
                    Assert.Equal(new[] { "line", "column", "severity", "code" }, mistake.Keys);
                    Assert.DoesNotContain("48151", answer.Text);
                }
            }
        }

        [Fact]
        public void TheTextComesInParts()
        {
            using (var access = new LocalAccess(AgentFunctions.Files, descriptions: new[] { OnlineFixtures.Describe(OnlineFixtures.DriveYaml) }))
            using (var agent = access.CreateAgent())
            {
                var expected = OnlineFixtures.DriveYaml.Replace("\r\n", "\n").TrimEnd('\n') + "\n";
                foreach (var lines in new[] { "", ",\"lines\":7" })
                {
                    var text = "";
                    for (object next = 1; next != null;)
                    {
                        var answer = agent.Call("get_description", "{\"description\":\"folder:example.drive22\",\"firstLine\":" + next + lines + "}");
                        Assert.Equal((next, expected.Count(c => c == '\n')), (answer["firstLine"], answer["lines"]));
                        text += answer["text"];
                        Assert.Empty(answer.List("problems"));
                        next = answer["next"];
                    }

                    Assert.Equal(expected, text);
                }

                Assert.Equal("firstLine", agent.Call("get_description", "{\"description\":\"folder:example.drive22\",\"firstLine\":99999}")["argument"]);
                // The text is not in the log, but it can be found out which one it was.
                Assert.DoesNotContain("manufacturer: ", access.ReadLogText());
                Assert.Contains("sha256", access.ReadLogText());
            }
        }

        [Fact]
        public void LongTextsAreCut()
        {
            var yaml = WorkspaceFixtures.Yaml + string.Concat(Enumerable.Range(0, 900).Select(i => "# " + new string('x', 90) + i + "\n")) + "# " + new string('y', 70000) + "\n";
            using (var access = new LocalAccess(AgentFunctions.Files, descriptions: new[] { OnlineFixtures.Describe(yaml) }))
            using (var agent = access.CreateAgent())
            {
                var text = "";
                var parts = 0;
                for (object next = 1; next != null; parts++)
                {
                    var answer = agent.Call("get_description", "{\"description\":\"folder:example.panel5\",\"firstLine\":" + next + "}");
                    // One line alone can be longer.
                    Assert.True(((string)answer["text"]).Length <= 40001 || ((string)answer["text"]).Count(c => c == '\n') == 1);
                    text += answer["text"];
                    next = answer["next"];
                }

                Assert.Equal(yaml.Replace("\r\n", "\n"), text);
                Assert.Equal(4, parts);
            }
        }

        /// <summary>A file with warnings; those of the open file are found again.</summary>
        [Fact]
        public void ProblemsHaveTheirPlace()
        {
            using (var access = new LocalAccess(AgentFunctions.Files))
            using (var agent = access.CreateAgent())
            {
                var yaml = WorkspaceFixtures.Yaml.Replace("name: { en: Motor, uk: Двигун }", "name: { uk: Двигун }");
                var created = ParameterArchive.Create(access.GetPath("x.dpar"), Encoding.UTF8.GetBytes(yaml), WorkspaceFixtures.Version());
                Assert.True(created.Succeeded, string.Join("\n", created.Problems));
                Assert.True(access.Open("x.dpar").Succeeded);
                var problem = Assert.Single(agent.Call("get_description", "{\"description\":\"open-file\"}").List("problems"));
                Assert.Equal(("warning", "missing-english", yaml.Substring(0, yaml.IndexOf("name: { uk: Двигун }", StringComparison.Ordinal)).Count(c => c == '\n') + 1), (problem["severity"], problem["code"], problem["line"]));
                Assert.NotEmpty((string)problem["message"]);
            }
        }

        /// <summary>FR-038, FR-036: nothing but ids.</summary>
        [Theory]
        [InlineData("C:\\Windows\\win.ini")]
        [InlineData("..\\configurator.ini")]
        [InlineData("folder:..\\..\\x")]
        [InlineData("file:///C:/Windows/win.ini")]
        [InlineData("\\\\server\\share\\x.yaml")]
        [InlineData("Panel.dpar")]
        [InlineData("shipped:example.panel5")]
        public void AnyOtherFileIsOutOfReach(string id)
        {
            using (var access = CreatePanel(AgentFunctions.All))
            using (var agent = access.CreateAgent())
                foreach (var (tool, rest) in new[] { ("get_description", ""), ("list_parameters", ""), ("create_file", ",\"name\":\"x\"") })
                {
                    var answer = agent.Call(tool, "{\"description\":" + Quote(id) + rest + "}");
                    Assert.Equal(("invalid-argument", "description"), (answer.Error, answer["argument"]));
                    Assert.Equal(new[] { "folder:example.panel5", "open-file" }, answer.Texts("possible"));
                }
        }

        [Fact]
        public void WithoutAFileEveryToolSaysSo()
        {
            using (var access = new LocalAccess(AgentFunctions.All))
            using (var agent = access.CreateAgent())
                foreach (var (tool, arguments) in new[]
                {
                    ("get_open_file", "{}"), ("read_saved_values", "{\"version\":1}"), ("compare_saved_versions", "{\"first\":1,\"second\":2}"), ("compare_with_device", "{\"version\":1}"),
                    ("get_description", "{\"description\":\"open-file\"}"), ("propose_file_values", "{\"version\":1,\"changes\":[{\"number\":\"B1\",\"value\":\"0\"}],\"reason\":\"x\"}"),
                    ("propose_file_description", "{\"text\":\"x\",\"reason\":\"x\"}")
                })
                    Assert.Equal((tool, "no-file"), (tool, agent.Call(tool, arguments).Error));
        }

        [Fact]
        public void TheOpenFileAndItsVersions()
        {
            using (var access = CreatePanel())
            using (var agent = access.CreateAgent())
            {
                var answer = agent.Call("get_open_file");
                Assert.Equal(("Panel.dpar", 3, "example.panel5"), (answer["file"], answer["count"], Get(answer.Value, "description")["device"]));
                var versions = answer.List("versions");
                Assert.Equal(new object[] { 1, 2, 3 }, versions.Select(v => v["number"]));
                Assert.Equal(new object[] { "device", "before-restore", "manual" }, versions.Select(v => v["origin"]));
                Assert.Equal(new object[] { true, false, true }, versions.Select(v => v["complete"]));
                Assert.Equal("after repair", versions[0]["comment"]);
                Assert.Equal(ArchiveFixtures.Time, DateTimeOffset.Parse((string)versions[0]["time"]));
                Assert.Equal(("Panel 5", "1.02", "A-17"), (Get(versions[0], "device")["model"], Get(versions[0], "device")["firmware"], Get(versions[0], "device")["serial"]));
            }
        }

        [Fact]
        public void SavedValues()
        {
            using (var access = CreatePanel())
            using (var agent = access.CreateAgent())
            {
                var answer = agent.Call("read_saved_values", "{\"version\":2}");
                var values = answer.List("values").ToDictionary(v => (string)v["number"]);
                Assert.Equal(WorkspaceFixtures.Panel.Items.Select(i => i.Key.ToString()), values.Keys);
                Assert.Equal(("246.90", "rpm", 24690), (values["B2"]["value"], values["B2"]["unit"], values["B2"]["raw"]));
                Assert.Equal("timeout", values["M1[2]"]["unread"]);
                Assert.Equal("write-only", values["RST"]["unread"]);
                Assert.Equal(new[] { "number", "name", "hidden" }, values["CODE"].Keys);
                Assert.Equal(new[] { "OLD.9" }, answer.Texts("unknown"));
                Assert.DoesNotContain("77", answer.Text);

                Assert.Equal(new[] { "M1[1]", "M1[2]", "M1[3]", "B1" }, agent.Call("read_saved_values", "{\"version\":1,\"numbers\":[\"M1\",\"B1\"]}").List("values").Select(v => v["number"]));
                Assert.Equal(new[] { "B2", "B3" }, agent.Call("read_saved_values", "{\"version\":1,\"search\":\"SPEED\"}").List("values").Select(v => v["number"]));
                Assert.Equal(("invalid-argument", "version"), (agent.Call("read_saved_values", "{\"version\":4}").Error, agent.Call("read_saved_values", "{\"version\":4}")["argument"]));
                Assert.Equal("numbers", agent.Call("read_saved_values", "{\"version\":1,\"numbers\":[\"OLD.9\"]}")["argument"]);
                Assert.Equal("search", agent.Call("read_saved_values", "{\"version\":1,\"numbers\":[\"B1\"],\"search\":\"x\"}")["argument"]);
            }
        }

        /// <summary>FR-039: the same as in the window, apart from what is secret or unknown.</summary>
        [Theory]
        [InlineData(1, 2)]
        [InlineData(1, 3)]
        [InlineData(3, 2)]
        [InlineData(2, 2)]
        public void ComparisonsAreThoseOfTheWindow(int first, int second)
        {
            using (var access = CreatePanel())
            using (var agent = access.CreateAgent())
                foreach (var mode in new[] { ComparisonMode.Settings, ComparisonMode.Everything })
                {
                    var file = access.Do(() => access.Workspace.File);
                    var expected = VersionComparer.Compare(file.Description, file.Versions[first - 1], file.Versions[second - 1], mode).Where(d => d.Item != null).ToList();
                    var answer = agent.Call("compare_saved_versions", $"{{\"first\":{first},\"second\":{second}" + (mode == ComparisonMode.Settings ? "}" : ",\"settingsOnly\":false}"));
                    var rows = answer.List("differences");
                    Assert.Equal(expected.Select(d => d.Key.ToString()), rows.Select(r => r["number"]));
                    Assert.Equal(expected.Count, answer["count"]);
                    foreach (var (row, difference) in rows.Zip(expected, (r, d) => (r, d)))
                        foreach (var (side, value) in new[] { ("first", difference.First), ("second", difference.Second) })
                            Assert.Equal(value?.ToString(), Get(row, side).TryGetValue("raw", out var raw) ? Convert.ToString(raw, System.Globalization.CultureInfo.InvariantCulture) : null);
                    Assert.Equal(first == 2 || second == 2 ? new[] { "CODE", "OLD.9" } : new[] { "CODE" }, answer.Texts("notCompared"));
                }
        }

        [Fact]
        public void AChangedSecretValueIsNotToldAtAll()
        {
            using (var access = new LocalAccess(AgentFunctions.Files))
            using (var agent = access.CreateAgent())
            {
                var file = ParameterArchive.Create(access.GetPath("x.dpar"), Encoding.UTF8.GetBytes(WorkspaceFixtures.Yaml), WorkspaceFixtures.Version(), true).Value;
                Assert.True(file.AddVersion(WorkspaceFixtures.Version(values: WorkspaceFixtures.PanelValues(("CODE", WorkspaceFixtures.Number(1234)))), true).Succeeded);
                Assert.True(file.AddVersion(WorkspaceFixtures.Version()).Succeeded);
                Assert.True(access.Open("x.dpar").Succeeded);
                var answers = new[] { "1,\"second\":1", "1,\"second\":2", "1,\"second\":3" }.Select(a => agent.Call("compare_saved_versions", "{\"first\":" + a + ",\"settingsOnly\":false}").Text).ToList();
                Assert.Equal(answers[0].Replace("\"second\":1", "\"second\":2"), answers[1]);
                Assert.Equal(answers[0].Replace("\"second\":1", "\"second\":3"), answers[2]);
            }
        }

        [Fact]
        public void TheDeviceIsReadOnceAndCompared()
        {
            var device = DeviceToolTests.CreatePanel();
            using (var access = CreatePanel(AgentFunctions.Files | AgentFunctions.Read, device))
            using (var agent = access.CreateAgent())
            {
                Assert.Equal("not-connected", agent.Call("compare_with_device", "{\"version\":1}").Error);
                Assert.Null(agent.Call("connect_device", DeviceToolTests.ConnectPanel).Error);
                device.Registers[1] = 40000;
                device.Registers[30] = 1;
                device.Inputs[1] = 0;
                device.Requests.Clear();
                var answer = agent.Call("compare_with_device", "{\"version\":1}");
                var row = Assert.Single(answer.List("differences"));
                Assert.Equal(("B2", "different", "246.90 rpm", "400.00 rpm"), (row["number"], row["kind"], Get(row, "first")["value"], Get(row, "present")["value"]));
                Assert.Equal(new[] { "CODE" }, answer.Texts("notCompared"));
                Assert.Equal("Example Panel", Get(answer.Value, "device")["name"]);
                Assert.DoesNotContain(device.Requests, r => r.ToString().Contains("49150"));
                Assert.Empty(device.Writes);
                Assert.Equal(new[] { "B2", "T" }, agent.Call("compare_with_device", "{\"version\":1,\"settingsOnly\":false}").List("differences").Select(d => d["number"]));

                // Going on reads nothing again.
                device.Requests.Clear();
                Assert.Equal(new[] { "T" }, agent.Call("compare_with_device", "{\"version\":1,\"settingsOnly\":false,\"from\":\"B3\"}").List("differences").Select(d => d["number"]));
                Assert.Empty(device.Requests);
                Assert.Equal("from", agent.Call("compare_with_device", "{\"version\":1,\"from\":\"NO\"}")["argument"]);
            }
        }

        [Fact]
        public void AFailedReadingIsNoDifference()
        {
            var device = DeviceToolTests.CreatePanel();
            using (var access = CreatePanel(AgentFunctions.Files | AgentFunctions.Read, device))
            using (var agent = access.CreateAgent())
            {
                Assert.Null(agent.Call("connect_device", DeviceToolTests.ConnectPanel).Error);
                device.Registers.Remove(3);
                var row = agent.Call("compare_with_device", "{\"version\":1}").List("differences").Single(d => (string)d["number"] == "B4");
                Assert.Equal(("unread-in-second", "rejected"), (row["kind"], Get(row, "present")["unread"]));
                device.IsAbsent = true;
                Assert.Equal("device-lost", agent.Call("compare_with_device", "{\"version\":1}").Error);
            }
        }

        [Fact]
        public void LongListsComeInParts()
        {
            using (var access = new LocalAccess(AgentFunctions.Files))
            using (var agent = access.CreateAgent())
            {
                WorkspaceFixtures.WriteLargeFile(access.GetPath("x.dpar"));
                Assert.True(access.Open("x.dpar").Succeeded);
                var file = access.Do(() => access.Workspace.File);
                Assert.Equal(file.Description.Items.Select(i => i.Key.ToString()), Collect(agent, "read_saved_values", "\"version\":1", "values"));
                Assert.Equal(VersionComparer.Compare(file.Description, file.Versions.First(), file.Versions.Last(), ComparisonMode.Everything).Select(d => d.Key.ToString()),
                    Collect(agent, "compare_saved_versions", "\"first\":1,\"settingsOnly\":false,\"second\":" + file.Versions.Count, "differences"));
            }
        }

        private static List<string> Collect(SimulatedMcpAgent agent, string tool, string arguments, string list)
        {
            var result = new List<string>();
            for (object next = null;;)
            {
                var answer = agent.Call(tool, "{" + arguments + (next == null ? "" : ",\"from\":" + Quote((string)next)) + "}");
                Assert.InRange(answer.List(list).Count, 1, 100);
                result.AddRange(answer.List(list).Select(r => (string)r["number"]));
                next = answer["next"];
                if (next == null)
                    return result;
            }
        }

        [Fact]
        public void ParametersOfAnyDescription()
        {
            using (var access = CreatePanel())
            using (var agent = access.CreateAgent())
            {
                Assert.Equal(WorkspaceFixtures.Panel.Items.Count, agent.Call("list_parameters")["count"]);
                Assert.Equal(WorkspaceFixtures.Panel.Items.Count, agent.Call("list_parameters", "{\"description\":\"folder:example.panel5\"}")["count"]);
                access.Do(() => access.Server.SetFunctions(AgentFunctions.Read));
                var refused = agent.Call("list_parameters", "{\"description\":\"folder:example.panel5\"}");
                Assert.Equal(("not-permitted", "files"), (refused.Error, refused["function"]));
                Assert.Equal("not-connected", agent.Call("list_parameters").Error);
            }
        }

        private sealed class Files : TemporaryFolder
        {
            public new string Folder => base.Folder;
            public void Write(string name, string text) => File.WriteAllText(Path.Combine(Folder, name), text, new UTF8Encoding(false));
        }
    }
}

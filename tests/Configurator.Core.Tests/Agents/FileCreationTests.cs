using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Configurator.Core.Agents;
using Configurator.Core.Archives;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Values;
using Xunit;
using static Configurator.Core.Tests.Agents.SimulatedMcpAgent;

namespace Configurator.Core.Tests.Agents
{
    /// <summary>New files of an agent (FR-036b, FR-036c and SC-005a of specs/008-mcp-server, research R-15).</summary>
    public class FileCreationTests
    {
        private static readonly string AgentYaml = WorkspaceFixtures.Yaml.Replace("verified: false", "verified: false, agent: true");
        private const string Panel = "\"description\":\"folder:example.panel5\"";

        private static LocalAccess Create(AgentFunctions functions = AgentFunctions.ChangeFiles, SimulatedDevice device = null, AgentAccessParts parts = null) =>
            new LocalAccess(functions, () => device == null ? new Core.Workspaces.Workspace() : OnlineFixtures.Create(device, true), new[] { OnlineFixtures.Describe(WorkspaceFixtures.Yaml) }, parts: parts);

        private static string Name(string name) => "{\"name\":" + Quote(name) + "," + Panel;

        /// <summary>Everything that is there, apart from the log and the settings.</summary>
        private static string[] GetFiles(LocalAccess access) => Directory.GetFiles(Path.GetDirectoryName(access.SettingsPath), "*", SearchOption.AllDirectories)
            .Where(f => !f.StartsWith(access.LogFolder, StringComparison.OrdinalIgnoreCase) && !f.StartsWith(access.SettingsPath, StringComparison.OrdinalIgnoreCase) && f != access.Settings.Agents.CertificatePath).ToArray();

        [Fact]
        public void AFileFromANewDescriptionWithValues()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent("Agent 7"))
            {
                Assert.Null(access.Status.LastFile);
                var answer = agent.Call("create_file", "{\"name\":\"Панель (5) v1.2\",\"text\":" + Quote(AgentYaml) + ",\"comment\":\"draft\",\"values\":[{\"number\":\"B1\",\"value\":\"Expert\"},{\"number\":\"M1[2]\",\"raw\":34}]}");
                Assert.True(answer.Error == null, answer.Text);
                var path = Path.Combine(access.Settings.Agents.Folder, "Панель (5) v1.2.dpar");
                Assert.Equal((path, 1, 2, false), (answer["path"], answer["version"], answer["values"], answer["complete"]));
                Assert.Empty(answer.List("warnings"));
                Assert.Equal(new[] { path }, GetFiles(access));

                var file = ParameterArchive.Open(path).Value;
                Assert.Equal(AgentYaml, Encoding.UTF8.GetString(file.DescriptionBytes));
                var version = Assert.Single(file.Versions);
                Assert.Equal((ValueOrigin.Manual, "Agent 7", "draft"), (version.Origin, version.Agent, version.Comment));
                Assert.Equal(new[] { "B1=1", "M1[2]=34" }, version.Values.Select(v => v.Key + "=" + v.Value).OrderBy(v => v));
                // The person is told, and has to open it.
                Assert.Equal(("Панель (5) v1.2.dpar", 1), (access.Status.LastFile, access.Status.FileCount));
                Assert.Null(access.Do(() => access.Workspace.File));

                var line = access.ReadLog().Single(l => (string)l["kind"] == "file");
                using (var sha = SHA256.Create())
                    Assert.Equal(("Панель (5) v1.2.dpar", new FileInfo(path).Length, string.Concat(sha.ComputeHash(File.ReadAllBytes(path)).Select(b => b.ToString("x2")))),
                        (line["name"], Convert.ToInt64(line["length"]), line["sha256"]));
                var request = access.ReadLog().Single(l => (string)l["kind"] == "request");
                Assert.Equal(request["request"], line["request"]);
                // Neither the text nor a value: nobody has checked which of them are secret.
                Assert.DoesNotContain("manufacturer", access.ReadLogText());
                Assert.DoesNotContain("Expert", access.ReadLogText());
            }
        }

        [Fact]
        public void AFileFromAKnownDescription()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent(" "))
            {
                Assert.Null(agent.Call("create_file", Name("a.DPAR") + "}").Error);
                var file = ParameterArchive.Open(Path.Combine(access.Settings.Agents.Folder, "a.dpar")).Value;
                Assert.Equal(WorkspaceFixtures.Yaml, Encoding.UTF8.GetString(file.DescriptionBytes));
                Assert.Empty(file.Versions[0].Values);
                // Also an agent without a name is seen.
                Assert.Equal("unnamed agent", file.Versions[0].Agent);
            }
        }

        [Theory]
        [InlineData("..\\x")]
        [InlineData("../x")]
        [InlineData("a\\b")]
        [InlineData("a/b")]
        [InlineData("C:\\x")]
        [InlineData("C:x")]
        [InlineData("x:stream")]
        [InlineData("\\\\server\\share\\x")]
        [InlineData("..")]
        [InlineData(".")]
        [InlineData(".dpar")]
        [InlineData(".hidden")]
        [InlineData("x.")]
        [InlineData("x ")]
        [InlineData(" x")]
        [InlineData("-x")]
        [InlineData("x\u0000")]
        [InlineData("x\n")]
        [InlineData("x\u202Erapd")]
        [InlineData("x*")]
        [InlineData("x?")]
        [InlineData("%TEMP%")]
        [InlineData("$x")]
        [InlineData("x;y")]
        [InlineData("CON")]
        [InlineData("con.dpar")]
        [InlineData("nul.x")]
        [InlineData("Com1")]
        [InlineData("LPT9.a.b")]
        [InlineData("aux .x")]
        [InlineData("COM\u00B9")]
        [InlineData("x\uFF0Fy")]
        [InlineData("x\uD83D\uDE00")]
        public void WrongNames(string name)
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                var answer = agent.Call("create_file", Name(name) + "}");
                Assert.Equal(("invalid-argument", "name"), (answer.Error, answer["argument"]));
                Assert.Empty(GetFiles(access));
            }
        }

        [Fact]
        public void TheLengthOfANameIsLimited()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                Assert.Equal("name", agent.Call("create_file", Name(new string('x', 101)) + "}")["argument"]);
                Assert.Null(agent.Call("create_file", Name(new string('x', 100)) + "}").Error);
                Assert.Null(agent.Call("create_file", Name("Console") + "}").Error);
            }
        }

        [Fact]
        public void AnExistingFileIsNeverReplaced()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                Assert.Null(agent.Call("create_file", Name("one") + "}").Error);
                var path = Path.Combine(access.Settings.Agents.Folder, "one.dpar");
                var before = File.ReadAllBytes(path);
                Assert.Equal("file-exists", agent.Call("create_file", Name("ONE") + ",\"comment\":\"other\"}").Error);
                Assert.Equal(before, File.ReadAllBytes(path));
                Assert.Equal(new[] { path }, GetFiles(access));

                // Something of another program in the way.
                Directory.CreateDirectory(Path.Combine(access.Settings.Agents.Folder, "two.dpar"));
                Assert.NotNull(agent.Call("create_file", Name("two") + "}").Error);
                Assert.Equal(1, access.Status.FileCount);
            }
        }

        /// <summary>The folder could have been changed in the settings file by hand.</summary>
        [Fact]
        public void TheFolderOfDescriptionsStaysUntouched()
        {
            var descriptions = Path.Combine(Path.GetTempPath(), "configurator-tests-" + Guid.NewGuid().ToString("N"));
            var files = new NewFiles(() => descriptions, folder => false);
            var version = WorkspaceFixtures.Version();
            Assert.Equal("invalid-argument", Assert.Throws<ToolException>(() => files.Create("configurator-test", Encoding.UTF8.GetBytes(AgentYaml), version)).Code);
            Assert.False(Directory.Exists(descriptions));
        }

        [Fact]
        public void AFolderThatCannotBeUsed()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                // A file is in its place.
                File.WriteAllText(access.Settings.Agents.Folder, "");
                var answer = agent.Call("create_file", Name("x") + "}");
                Assert.Equal("not-saved", answer.Error);
                Assert.NotEmpty((string)answer["cause"]);
            }
        }

        [Fact]
        public void TheNumberAndSizeAreLimited()
        {
            using (var access = Create())
            {
                using (var agent = access.CreateAgent())
                {
                    Parallel.For(0, NewFiles.MaxCount + 5, new ParallelOptions { MaxDegreeOfParallelism = 4 }, () => access.CreateAgent(), (i, state, own) =>
                    {
                        own.Call("create_file", Name("f" + i) + "}");
                        return own;
                    }, own => own.Dispose());
                    Assert.Equal(NewFiles.MaxCount, GetFiles(access).Length);
                    Assert.Equal("limit-reached", agent.Call("create_file", Name("more") + "}").Error);
                }

                // For one access each.
                access.Do(() => access.Server.Stop());
                access.Start();
                using (var agent = access.CreateAgent())
                    Assert.Null(agent.Call("create_file", Name("more") + "}").Error);
            }
        }

        [Fact]
        public void TheSizeOfAllFilesIsLimited()
        {
            using (var access = Create())
            {
                var (description, version) = (Encoding.UTF8.GetBytes(AgentYaml), WorkspaceFixtures.Version());
                var files = new NewFiles(() => access.Settings.Agents.Folder, folder => true, description.Length + 1);
                files.Create("one", description, version);
                Assert.Equal("limit-reached", Assert.Throws<ToolException>(() => files.Create("two", description, version)).Code);
                Assert.Single(GetFiles(access));
            }
        }

        [Fact]
        public void DescriptionsWithMistakesAreRefusedWithTheirPlace()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                var yaml = AgentYaml.Replace("type: bits16", "type: bits17").Replace("access: read, flags: [volatile]", "access: reed, flags: [volatile]");
                var answer = agent.Call("create_file", "{\"name\":\"x\",\"text\":" + Quote(yaml) + "}");
                Assert.Equal("invalid-description", answer.Error);
                var lines = yaml.Split('\n').ToList();
                foreach (var word in new[] { "bits17", "reed" })
                {
                    var problem = answer.List("problems").First(p => ((string)p["message"]).Contains(word));
                    var line = lines.FindIndex(l => l.Contains(word));
                    Assert.Equal((line + 1, lines[line].IndexOf(word, StringComparison.Ordinal) + 1, "error"), (problem["line"], problem["column"], problem["severity"]));
                    Assert.NotEmpty((string)problem["code"]);
                }

                foreach (var text in new[] { "x", "{", "format: 1", "&a [*a, *a]" })
                    Assert.NotEmpty(agent.Call("create_file", "{\"name\":\"x\",\"text\":" + Quote(text) + "}").List("problems"));
                Assert.Empty(GetFiles(access));
            }
        }

        /// <summary>FR-036d: nobody must take it for a checked one.</summary>
        [Theory]
        [InlineData("verified: false")]
        [InlineData("verified: true, agent: true")]
        [InlineData("verified: false, agent: false")]
        [InlineData("verified: true")]
        public void TheMarksAreNeeded(string marks)
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                var answer = agent.Call("create_file", "{\"name\":\"x\",\"text\":" + Quote(WorkspaceFixtures.Yaml.Replace("verified: false", marks)) + "}");
                Assert.Equal("invalid-description", answer.Error);
                Assert.Contains("agent: true", (string)answer["message"]);
                Assert.Empty(GetFiles(access));
            }
        }

        [Fact]
        public void WrongValuesAreRefusedTogether()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                var answer = agent.Call("create_file", Name("x") + ",\"values\":[{\"number\":\"CODE\",\"value\":\"48151\"},{\"number\":\"NO\",\"value\":\"48152\"},{\"number\":\"B1\",\"value\":\"7\"},{\"number\":\"B3\",\"raw\":1}," +
                                                          "{\"number\":\"RST\",\"raw\":true},{\"number\":\"LIM\",\"value\":\"1\"},{\"number\":\"B4\",\"value\":\"2\"}]}");
                Assert.Equal("refused-proposal", answer.Error);
                Assert.Equal(new[] { "B1 invalid-value", "B3 read-only", "CODE secret", "LIM depends-on-secret", "NO unknown-item", "RST write-only" },
                    answer.List("reasons").Select(r => r["number"] + " " + r["reason"]).OrderBy(r => r, StringComparer.Ordinal));
                Assert.Empty(GetFiles(access));
                Assert.DoesNotContain("48151", access.ReadLogText());
                Assert.DoesNotContain("48152", access.ReadLogText());

                foreach (var (arguments, name) in new[]
                {
                    ("{\"name\":\"x\"}", "text"), (Name("x") + ",\"text\":\"x\"}", "text"), (Name("x") + ",\"values\":[{\"number\":\"B1\"}]}", "values"),
                    (Name("x") + ",\"values\":[{\"number\":\"B1\",\"raw\":1},{\"number\":\"B1\",\"raw\":0}]}", "values"), (Name("x") + ",\"values\":[]}", "values"), ("{" + Panel + "}", "name")
                })
                    Assert.Equal(("invalid-argument", name), (agent.Call("create_file", arguments).Error, agent.Call("create_file", arguments)["argument"]));
            }
        }

        [Fact]
        public void AFileFromTheDevice()
        {
            var device = DeviceToolTests.CreatePanel();
            using (var access = Create(AgentFunctions.ChangeFiles | AgentFunctions.Read, device))
            using (var agent = access.CreateAgent())
            {
                var arguments = Name("read") + ",\"fromDevice\":true}";
                Assert.Equal("not-connected", agent.Call("create_file", arguments).Error);
                Assert.Null(agent.Call("connect_device", DeviceToolTests.ConnectPanel).Error);
                device.Requests.Clear();
                var answer = agent.Call("create_file", arguments);
                Assert.True(answer.Error == null, answer.Text);
                Assert.Equal(true, answer["complete"]);
                var version = ParameterArchive.Open((string)answer["path"]).Value.Versions.Single();
                Assert.Equal((ValueOrigin.Device, "Test agent"), (version.Origin, version.Agent));
                Assert.Equal(RawValue.FromInteger(24690), version.Find(ArchiveFixtures.Key("B2")));
                Assert.Equal(new[] { "CODE Secret", "RST WriteOnly" }, version.Unread.Select(u => u.Key + " " + u.Value).OrderBy(u => u));
                Assert.Empty(device.Writes);

                // The person has seen the secret value; it still stays out.
                access.Do(() => access.Workspace.ReadItems(new[] { ArchiveFixtures.Key("CODE") }));
                Assert.NotNull(access.Do(() => access.Workspace.DeviceValues.Find(ArchiveFixtures.Key("CODE"))));
                answer = agent.Call("create_file", Name("again") + ",\"fromDevice\":true}");
                Assert.Null(ParameterArchive.Open((string)answer["path"]).Value.Versions.Single().Find(ArchiveFixtures.Key("CODE")));

                Assert.Equal("fromDevice", agent.Call("create_file", Name("x") + ",\"fromDevice\":true,\"values\":[{\"number\":\"B1\",\"raw\":1}]}")["argument"]);
                Assert.Equal("fromDevice", agent.Call("create_file", "{\"name\":\"x\",\"fromDevice\":true,\"text\":" + Quote(AgentYaml) + "}")["argument"]);
                access.Do(() => access.Server.SetFunctions(AgentFunctions.ChangeFiles));
                answer = agent.Call("create_file", Name("x") + ",\"fromDevice\":true}");
                Assert.Equal(("not-permitted", "read"), (answer.Error, answer["function"]));
                Assert.Equal(2, GetFiles(access).Length);
            }
        }

        /// <summary>FR-043.</summary>
        [Fact]
        public void WithoutALogNothingIsCreated()
        {
            var isBroken = false;
            var parts = LocalAccess.CreateParts();
            parts.OnLog = log =>
            {
                // So that every line opens a file.
                log.MaxFile = 1;
                log.Open = path => isBroken ? throw new IOException() : new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
            };
            using (var access = Create(parts: parts))
            using (var agent = access.CreateAgent())
            {
                isBroken = true;
                Assert.Equal("no-log", agent.Call("create_file", Name("x") + "}").Error);
                Assert.Empty(GetFiles(access));
            }
        }
    }
}

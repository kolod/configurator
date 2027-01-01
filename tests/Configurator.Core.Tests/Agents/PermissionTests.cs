using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Configurator.Core.Agents;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Workspaces;
using Xunit;
using static Configurator.Core.Agents.AgentFunctions;

namespace Configurator.Core.Tests.Agents
{
    /// <summary>What the person permits, and nothing else (FR-004, FR-005, SC-003 of specs/008-mcp-server).</summary>
    public class PermissionTests
    {
        /// <summary>The column "F" of contracts/mcp-tools.md: one of the sets is enough.</summary>
        private static readonly IReadOnlyDictionary<string, AgentFunctions[]> Needs = new Dictionary<string, AgentFunctions[]>
        {
            ["get_program_info"] = new[] { None },
            ["list_interfaces"] = new[] { AgentFunctions.Interfaces },
            ["search_devices"] = new[] { Search },
            ["get_connection"] = new[] { AgentFunctions.Read },
            ["connect_device"] = new[] { AgentFunctions.Read },
            ["disconnect_device"] = new[] { AgentFunctions.Read },
            ["read_parameters"] = new[] { AgentFunctions.Read },
            ["list_parameters"] = new[] { Files, AgentFunctions.Read },
            ["list_descriptions"] = new[] { Files },
            ["get_description"] = new[] { Files },
            ["get_open_file"] = new[] { Files },
            ["read_saved_values"] = new[] { Files },
            ["compare_saved_versions"] = new[] { Files },
            ["compare_with_device"] = new[] { Files | AgentFunctions.Read },
            ["create_file"] = new[] { ChangeFiles },
            ["propose_file_values"] = new[] { ChangeFiles },
            ["propose_file_description"] = new[] { ChangeFiles },
            ["propose_device_changes"] = new[] { Write },
            ["get_proposal"] = new[] { Write, ChangeFiles },
            ["withdraw_proposal"] = new[] { Write, ChangeFiles }
        };

        /// <summary>So that a permitted tool really does something.</summary>
        private static readonly IReadOnlyDictionary<string, string> Arguments = new Dictionary<string, string>
        {
            ["search_devices"] = "{\"description\":\"folder:example.drive22\",\"baudRate\":38400,\"frame\":\"8N1\",\"address\":1}",
            ["connect_device"] = "{\"description\":\"folder:example.drive22\",\"adapter\":\"COM7\",\"baudRate\":38400,\"frame\":\"8N1\",\"address\":1}",
            ["read_parameters"] = "{\"numbers\":[\"F0.07\"]}",
            ["propose_device_changes"] = "{\"changes\":[{\"number\":\"F1.01\",\"value\":\"100\"}],\"reason\":\"x\"}",
            ["get_description"] = "{\"description\":\"folder:example.drive22\"}",
            ["read_saved_values"] = "{\"version\":1}",
            ["compare_saved_versions"] = "{\"first\":1,\"second\":1}",
            ["compare_with_device"] = "{\"version\":1}",
            ["create_file"] = "{\"name\":\"x\",\"description\":\"folder:example.drive22\"}",
            ["propose_file_values"] = "{\"version\":1,\"changes\":[{\"number\":\"F1.01\",\"value\":\"100\"}],\"reason\":\"x\"}",
            ["propose_file_description"] = "{\"text\":\"x\",\"reason\":\"x\"}",
            ["get_proposal"] = "{\"proposal\":1}",
            ["withdraw_proposal"] = "{\"proposal\":1}"
        };

        /// <summary>What a permitted tool answers when there is nothing for it.</summary>
        private static readonly IReadOnlyDictionary<string, string> Empty = new Dictionary<string, string>
        {
            ["get_open_file"] = "no-file", ["read_saved_values"] = "no-file", ["compare_saved_versions"] = "no-file", ["compare_with_device"] = "no-file", ["propose_file_values"] = "no-file",
            ["propose_file_description"] = "no-file", ["create_file"] = "file-exists", ["propose_device_changes"] = "not-connected", ["get_proposal"] = "invalid-argument", ["withdraw_proposal"] = "invalid-argument"
        };

        [Fact]
        public void EveryToolWithEverySetOfFunctions()
        {
            var device = DriveFixtures.Create();
            using (var access = new LocalAccess(None, () => OnlineFixtures.Create(device, true), new[] { OnlineFixtures.Describe(OnlineFixtures.DriveYaml) }))
            using (var agent = access.CreateAgent())
            {
                var tools = ((System.Collections.IList)agent.Request("tools/list")["tools"]).Cast<Dictionary<string, object>>().Select(t => (string)t["name"]).ToList();
                // A new tool has to be added here with what the contract tells.
                Assert.Equal(Needs.Keys.OrderBy(n => n), tools.OrderBy(n => n));
                // Connecting is tried before reading, and disconnecting comes last.
                tools = tools.OrderBy(n => n == "disconnect_device" ? 2 : n == "search_devices" ? 0 : 1).ToList();
                for (var set = 0; set <= (int)All; set++)
                {
                    var functions = (AgentFunctions)set;
                    access.Do(() => access.Server.SetFunctions(functions));
                    foreach (var tool in tools)
                    {
                        var before = (device.Requests.Count, access.Do(() => access.Workspace.Connection));
                        var answer = agent.Call(tool, Arguments.TryGetValue(tool, out var arguments) ? arguments : "{}");
                        var isPermitted = Needs[tool].Any(n => (functions & n) == n);
                        if (isPermitted)
                        {
                            Assert.True(answer.Error == null || (Empty.TryGetValue(tool, out var error) && answer.Error == error) ||
                                        // That of the device.
                                        (tool.StartsWith("propose_file", StringComparison.Ordinal) && answer.Error == "proposal-open") ||
                                        // With the files it is that of an open one, otherwise of the device.
                                        (tool == "list_parameters" && answer.Error == (functions.HasFlag(Files) ? "no-description" : "not-connected")), tool + " " + answer.Text);
                            continue;
                        }

                        Assert.Equal((tool, "not-permitted"), (tool, answer.Error));
                        Assert.Equal(string.Join(" or ", Needs[tool].Select(n => string.Join(" and ", FunctionNames.Get(n & ~functions)))), answer["function"]);
                        Assert.Equal(before, (device.Requests.Count, access.Do(() => access.Workspace.Connection)));
                    }
                }

                Assert.Empty(device.Writes);
                Assert.Equal(64 * tools.Count, access.ReadLog().Count(l => (string)l["kind"] == "request"));
            }
        }

        /// <summary>A mistake in the arguments must not tell anything about what is not permitted.</summary>
        [Fact]
        public void ThePermissionIsCheckedBeforeTheArguments()
        {
            using (var access = new LocalAccess())
            using (var agent = access.CreateAgent())
                foreach (var tool in Needs.Keys.Where(k => Needs[k][0] != None))
                    Assert.Equal("not-permitted", agent.Call(tool, "{\"nonsense\":1}").Error);
        }

        [Theory]
        [InlineData("search_devices", Search)]
        [InlineData("connect_device", AgentFunctions.Read)]
        [InlineData("read_parameters", AgentFunctions.Read)]
        public void TakingAFunctionAwayEndsWhatIsRunning(string tool, AgentFunctions function)
        {
            var device = DriveFixtures.Create();
            using (var access = new LocalAccess(All, () => OnlineFixtures.Create(device, true), new[] { OnlineFixtures.Describe(OnlineFixtures.DriveYaml) }))
            using (var agent = access.CreateAgent())
            using (var begun = new ManualResetEventSlim())
            using (var goOn = new ManualResetEventSlim())
            {
                if (tool == "read_parameters")
                    Assert.Null(agent.Call("connect_device", Arguments["connect_device"]).Error);
                var before = device.Requests.Count;
                device.OnRequest = number =>
                {
                    begun.Set();
                    Assert.True(goOn.Wait(TimeSpan.FromSeconds(30)));
                };
                agent.Begin(tool, tool == "read_parameters" ? "{\"group\":\"F1\"}" : tool == "search_devices" ? "{\"description\":\"folder:example.drive22\"}" : Arguments[tool]);
                Assert.True(begun.Wait(TimeSpan.FromSeconds(30)));
                // Another function does not matter.
                access.Do(() => access.Server.SetFunctions(All & ~AgentFunctions.Interfaces));
                Assert.NotNull(access.Status.Work);
                access.Do(() => access.Server.SetFunctions(All & ~function));
                // The order to end it is on the thread of the window now.
                access.Do(() => { });
                goOn.Set();
                var answer = agent.End();
                Assert.Equal(("cancelled", "permission"), (answer.Error, answer["cause"]));
                Assert.Equal(before + 1, device.Requests.Count);
                Assert.Equal("not-permitted", agent.Call(tool, "{}").Error);
            }
        }
    }
}

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text;
using Configurator.Core.Bridging;
using Configurator.Core.Routing;
using Xunit;
using static Configurator.Core.Tests.Bridging.LocalBridge;

namespace Configurator.Core.Tests.Bridging
{
    /// <summary>Neither the network nor what the bridge shows has anything of the key, the token or the contents (FR-020, FR-030, SC-007).</summary>
    public class BridgeSecrecyTests
    {
        private const string Question = "secret-question-Q7ZP", Reply = "secret-reply-W4XN", Session = "secret-session-K9VD";

        private static bool Contains(byte[] where, byte[] what)
        {
            for (var start = Array.IndexOf(where, what[0]); start >= 0 && start <= where.Length - what.Length; start = Array.IndexOf(where, what[0], start + 1))
                if (what.Select((b, i) => where[start + i] == b).All(isSame => isSame))
                    return true;
            return false;
        }

        [Fact]
        public void NothingSecretIsReadableAnywhere()
        {
            using (var bridge = new LocalBridge(hasServerNetwork: true, hasAgentNetwork: true))
            {
                var secrets = new[] { bridge.Settings.Key.Text, bridge.Settings.Token.Text, Question, Reply, Session, "mcp-session-id", "tools/call" };
                var shown = new ConcurrentQueue<string>();

                // Also those that are caught.
                void Remember(object sender, FirstChanceExceptionEventArgs e) => shown.Enqueue(e.Exception.Message + e.Exception.InnerException?.Message);

                AppDomain.CurrentDomain.FirstChanceException += Remember;
                bridge.Host.Changed += (sender, e) => shown.Enqueue(Describe(bridge.Host.Status));
                try
                {
                    var server = bridge.Serve(c =>
                    {
                        c.Begin(200, "Content-Type", "text/event-stream", "Mcp-Session-Id", Session);
                        c.Send("data: " + Reply + "\n\n");
                        if (c.Text.Contains("last"))
                            c.Begin(200);
                        c.End();
                    });
                    var agent = bridge.Connect();
                    Assert.Contains(Reply, agent.Ask("POST", "{\"method\":\"tools/call\",\"id\":\"" + Question + "\"}", "Mcp-Session-Id: " + Session + "\r\n").Text);
                    Assert.Equal(401, bridge.Connect(bridge.Settings.Token.Text.Substring(1)).Ask("POST", Question).Status);
                    using (var other = bridge.Connect())
                    {
                        other.SendRaw(other.Head("POST", "Wrong field: " + Question + "\r\n") + "\r\n");
                        Assert.DoesNotContain(Question, other.Receive().Text);
                    }

                    Assert.Throws<RefusedException>(() => new SimulatedServer(bridge.ServerNetwork.Port, RouterKey.Create(), name: Question));
                    // The end is caused by the MCP server, with everything of a call at hand.
                    agent.Ask("POST", "{\"last\":\"" + Question + "\"}", "Mcp-Session-Id: " + Session + "\r\n");
                    bridge.WaitForLoss();
                    Assert.Equal(503, agent.Ask("POST", Question).Status);
                }
                finally
                {
                    AppDomain.CurrentDomain.FirstChanceException -= Remember;
                }

                Assert.NotEmpty(shown);
                foreach (var secret in secrets)
                {
                    foreach (var network in new[] { bridge.ServerNetwork, bridge.AgentNetwork })
                        foreach (var encoding in new[] { Encoding.UTF8, Encoding.Unicode })
                            Assert.False(Contains(network.GetRecord(), encoding.GetBytes(secret)), secret);
                    Assert.DoesNotContain(shown, s => s.IndexOf(secret, StringComparison.OrdinalIgnoreCase) >= 0);
                }
            }
        }

        /// <summary>Everything that a window or a command line could show.</summary>
        private static string Describe(object value) => value == null || value is string || value.GetType().IsPrimitive || value.GetType().IsEnum || value is DateTimeOffset
            ? value + "\n"
            : value + "\n" + string.Concat(value.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public).Select(p => p.Name + "=" + Describe(p.GetValue(value))));

        /// <summary>Nothing public gives the contents, not even to the program around it (FR-030).</summary>
        [Fact]
        public void NoPublicMemberGivesContents()
        {
            var types = typeof(BridgeHost).Assembly.GetExportedTypes().Where(t => t.Namespace == typeof(BridgeHost).Namespace).ToList();
            Assert.Contains(typeof(BridgeStatus), types);
            Assert.All(types.Where(t => t != typeof(BridgeSettings) && t != typeof(AgentToken)), t =>
                Assert.DoesNotContain(t.GetMembers(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public), m => GetResult(m) == typeof(byte[]) || GetResult(m) == typeof(RouterKey) || GetResult(m) == typeof(AgentToken)));
            Assert.Equal(new[] { "Agents", "Answers", "Failure", "Failures", "Forwarding", "LastRequest", "Refusal", "Refusals", "Requests", "ServerAddress", "ServerName", "ServerVersion", "Since", "State" },
                typeof(BridgeStatus).GetProperties().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal));
        }

        private static Type GetResult(MemberInfo member) => (member as PropertyInfo)?.PropertyType ?? (member as MethodInfo)?.ReturnType ?? (member as FieldInfo)?.FieldType;
    }
}

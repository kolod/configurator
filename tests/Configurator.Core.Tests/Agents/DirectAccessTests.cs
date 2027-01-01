using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Agents;
using Configurator.Core.Bridging;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Bridging;
using Xunit;

namespace Configurator.Core.Tests.Agents
{
    /// <summary>The port for agents of the program itself (research R-3 of specs/008-mcp-server).</summary>
    public class DirectAccessTests
    {
        private static bool IsOpen(LocalAccess access) =>
            IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(l => l.Port == access.Settings.Agents.Port);

        [Fact]
        public void ThePortIsOpenOnlyWhileAccessIsOn()
        {
            using (var access = new LocalAccess(isStarted: false))
            {
                Assert.Equal((AccessState.Off, null), (access.Status.State, access.Status.Failure));
                Assert.False(IsOpen(access));
                for (var i = 0; i < 3; i++)
                {
                    access.Start();
                    Assert.Equal(new[] { IPAddress.Loopback },
                        IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Where(l => l.Port == access.Settings.Agents.Port).Select(l => l.Address));
                    using (var agent = access.CreateAgent())
                    {
                        Assert.False(agent.Call("get_program_info").IsError);
                        var watch = Stopwatch.StartNew();
                        access.Do(() => access.Server.Stop());
                        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1));
                        Assert.Equal(AccessState.Off, access.Status.State);
                        Assert.True(agent.Http.HasEnded());
                    }

                    if (i > 0)
                        LocalAccess.Wait(() => !IsOpen(access));
                    // Otherwise the next start has to wait for the end by itself.
                }
            }
        }

        /// <summary>The same lines as at the bridge, in the same order.</summary>
        [Fact]
        public void TheRefusalsOfTheBridgeHoldHereToo()
        {
            using (var access = new LocalAccess())
            {
                foreach (var refusal in AgentPortTests.Refusals)
                    using (var agent = access.Connect(""))
                    {
                        var (status, request) = ((int)refusal[0], (string)refusal[1]);
                        agent.SendRaw(request.Replace("{host}", "127.0.0.1:" + access.Settings.Agents.Port).Replace("{token}", access.Settings.Agents.Token.Text));
                        var answer = agent.Receive();
                        Assert.Equal((status, "close", status == 405 || status == 413), (answer.Status, answer["Connection"], answer.Body.Length > 0));
                        Assert.Equal(status == 401 ? "Bearer" : null, answer["WWW-Authenticate"]);
                        Assert.True(agent.HasEnded());
                    }

                Assert.Empty(access.Status.Agents);
                Assert.DoesNotContain(access.ReadLog(), l => (string)l["kind"] == "request");
                using (var agent = access.CreateAgent())
                    Assert.False(agent.Call("get_program_info").IsError);
            }
        }

        [Fact]
        public void APortInUseIsTold()
        {
            using (var access = new LocalAccess(isStarted: false))
            {
                var other = new TcpListener(IPAddress.Loopback, access.Settings.Agents.Port) { ExclusiveAddressUse = true };
                other.Start();
                try
                {
                    access.Do(() => access.Server.Start());
                    LocalAccess.Wait(() => access.Status.State == AccessState.Off);
                    Assert.Equal(AccessFailureKind.PortInUse, access.Status.Failure.Kind);
                }
                finally
                {
                    other.Stop();
                }

                access.Start();
                Assert.Null(access.Status.Failure);
            }
        }

        /// <summary>The computer had this address when it was chosen.</summary>
        [Fact]
        public void AnAddressThatHasGoneIsTold()
        {
            using (var access = new LocalAccess(isStarted: false))
            {
                access.Settings.Agents.Address = IPAddress.Parse("10.254.253.252");
                access.Do(() => access.Server.Start());
                LocalAccess.Wait(() => access.Status.State == AccessState.Off && access.Status.Failure != null);
                Assert.Equal(AccessFailureKind.AddressNotAvailable, access.Status.Failure.Kind);
            }
        }

        [Fact]
        public void StoppedBeforeItHasStarted()
        {
            using (var access = new LocalAccess(isStarted: false))
            {
                for (var i = 0; i < 5; i++)
                    access.Do(() =>
                    {
                        access.Server.Start();
                        access.Server.Start();
                        Assert.Equal(AccessState.Starting, access.Server.Status.State);
                        access.Server.Stop();
                        access.Server.Stop();
                        Assert.Equal(AccessState.Off, access.Server.Status.State);
                    });
                access.Start();
                using (var agent = access.CreateAgent())
                    Assert.False(agent.Call("get_program_info").IsError);
            }
        }

        [Fact]
        public void ANewKeyEndsTheFormerOneAtOnce()
        {
            using (var access = new LocalAccess())
            using (var agent = access.CreateAgent())
            {
                var former = access.Settings.Agents.Token.Text;
                Assert.True(access.Do(() => access.Server.ReplaceToken()));
                Assert.True(agent.Http.HasEnded());
                Assert.Empty(access.Status.Agents);
                using (var old = access.Connect(former))
                    Assert.Equal(401, old.Ask("POST", "{}").Status);
                // The session was that of the former key.
                using (var other = access.Connect())
                    Assert.Equal(404, other.Ask("POST", agent.CreateRequest("ping"), agent.Fields).Status);
                using (var other = access.CreateAgent())
                    Assert.False(other.Call("get_program_info").IsError);
                Assert.Equal(access.Settings.Agents.Token.Text, Configurator.Core.Workspaces.ProgramSettings.Load(access.SettingsPath).Agents.Token.Text);
            }
        }

        [Fact]
        public void StrangersCannotKeepTheAgentOut()
        {
            using (var access = new LocalAccess())
            using (var known = access.CreateAgent())
            {
                var strangers = Enumerable.Range(0, 60).Select(i => new TcpClient("127.0.0.1", access.Settings.Agents.Port)).ToList();
                try
                {
                    var watch = Stopwatch.StartNew();
                    while (!TryAsk())
                        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10));
                    Assert.False(known.Call("get_program_info").IsError);
                }
                finally
                {
                    strangers.ForEach(s => s.Dispose());
                }

                bool TryAsk()
                {
                    try
                    {
                        using (var agent = access.CreateAgent())
                            return !agent.Call("get_program_info").IsError;
                    }
                    catch (Exception e) when (e is IOException || e is AuthenticationException || e is ObjectDisposedException)
                    {
                        return false;
                    }
                }
            }
        }

        /// <summary>Only while the port is open there is one in the key store of Windows.</summary>
        [Fact]
        public void NoKeyIsLeftInTheKeyStore()
        {
            string[] Get() => KeyContainer.GetContainers(ServerReceiver.KeyPrefix + Process.GetCurrentProcess().Id + "-").ToArray();
            string[] during;
            var before = Get();
            using (var access = new LocalAccess())
            {
                during = Get().Except(before).ToArray();
                Assert.NotEmpty(during);
            }

            // Tests that run at the same time have others.
            LocalAccess.Wait(() => !Get().Intersect(during).Any());
        }

        /// <summary>FR-007: at once, whatever is running, and without waiting for the thread of the window.</summary>
        [Fact]
        public void StopEndsWhatIsRunning()
        {
            var parts = LocalAccess.CreateParts();
            var begun = new ManualResetEventSlim();
            parts.MoreTools = new[]
            {
                new Tool
                {
                    Name = "wait", Description = "x", IsLong = true, Run = async call =>
                    {
                        begun.Set();
                        await Task.Delay(Timeout.Infinite, call.Token);
                        return null;
                    }
                }
            };
            using (var access = new LocalAccess(parts: parts))
            using (var agent = access.CreateAgent())
            {
                agent.Begin("wait");
                Assert.True(begun.Wait(20000));
                access.Do(() => access.Server.Stop());
                LocalAccess.Wait(() => !IsOpen(access));
                LocalAccess.Wait(() => access.ReadLog().Any(l => (string)l["kind"] == "result"));
                Assert.Contains("\"cause\":\"access\"", access.ReadLogText());
            }
        }

        /// <summary>Every change comes on the thread of the window.</summary>
        [Fact]
        public void ChangesAreToldOnTheThreadOfTheWindow()
        {
            using (var access = new LocalAccess(isStarted: false))
            {
                var threads = new List<int>();
                var states = new List<(AccessState, int)>();
                var window = access.Do(() => Thread.CurrentThread.ManagedThreadId);
                access.Do(() => access.Server.Changed += (sender, e) =>
                {
                    threads.Add(Thread.CurrentThread.ManagedThreadId);
                    states.Add((access.Server.Status.State, access.Server.Status.Agents.Count));
                });
                access.Start();
                using (access.CreateAgent())
                    LocalAccess.Wait(() => access.Do(() => states.Contains((AccessState.Waiting, 1))));
                access.Do(() => access.Server.Stop());
                LocalAccess.Wait(() => access.Do(() => states.Last().Item1 == AccessState.Off));
                Assert.All(threads, t => Assert.Equal(window, t));
            }
        }

        /// <summary>An agent that has nothing but the generated settings (FR-014).</summary>
        [Fact]
        public void TheGeneratedSettingsAreEnough()
        {
            using (var access = new LocalAccess())
            using (var agent = new SimulatedMcpAgent(() => SimulatedAgent.Create(AgentSettings.CreateServerPart(access.Settings.Agents), AgentSettings.CreateEnvironmentPart(access.Settings.Agents))))
            {
                agent.Initialize();
                Assert.False(agent.Call("get_program_info").IsError);
            }
        }

        /// <summary>Without a log reading goes on, and it is shown (FR-043).</summary>
        [Fact]
        public void WorksWithoutALog()
        {
            using (var access = new LocalAccess(isStarted: false))
            {
                File.WriteAllText(access.LogFolder, "a file");
                access.Start();
                // The start itself has a line.
                Assert.False(access.Status.IsLogWorking);
                using (var agent = access.CreateAgent())
                {
                    Assert.False(agent.Call("get_program_info").IsError);
                    Assert.False(access.Status.IsLogWorking);
                    File.Delete(access.LogFolder);
                    Assert.False(agent.Call("get_program_info").IsError);
                    Assert.True(access.Status.IsLogWorking);
                }
            }
        }
    }
}

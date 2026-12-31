using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Threading;
using Configurator.Core.Bridging;
using Configurator.Core.Tests.Communication;
using Xunit;
using static Configurator.Core.Tests.Bridging.LocalBridge;

namespace Configurator.Core.Tests.Bridging
{
    /// <summary>The outer port finds the right MCP server among all callers (FR-001, FR-004, FR-018, SC-006; research R-7, R-8).</summary>
    public class ServerReceiverTests
    {
        private static TcpClient Call(LocalBridge bridge, string from)
        {
            var client = new TcpClient(new IPEndPoint(IPAddress.Parse(from), 0)) { ReceiveTimeout = 20000 };
            client.Connect(IPAddress.Loopback, bridge.Host.OuterPort);
            return client;
        }

        /// <summary>Calls again like a real MCP server until it is let in.</summary>
        private static void AssertGetsIn(LocalBridge bridge, string from = "127.0.0.1")
        {
            var watch = Stopwatch.StartNew();
            while (true)
                try
                {
                    using (new SimulatedServer(bridge.Host.OuterPort, bridge.Settings.Key, from: from))
                        Wait(() => bridge.Host.Status.State == BridgeState.Connected);
                    bridge.WaitForLoss();
                    return;
                }
                catch (Exception e) when (e is IOException || e is SocketException || e is AuthenticationException || e is ObjectDisposedException)
                {
                    Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), e.ToString());
                }
        }

        private static bool IsOpen(TcpClient client) => !client.Client.Poll(0, SelectMode.SelectRead);

        [Fact]
        public void ASecondMcpServerIsRefusedWhileTheFirstAnswers()
        {
            using (var bridge = new LocalBridge())
            {
                var first = bridge.Serve();
                Assert.Null(bridge.Host.Status.Refusal);
                Assert.Equal("in use 1", Assert.Throws<RefusedException>(() => new SimulatedServer(bridge.Host.OuterPort, bridge.Settings.Key, name: "Other", from: "127.0.0.8")).Message);
                Wait(() => bridge.Host.Status.Refusal != null);
                Assert.Equal((BridgeFailureKind.InUse, "127.0.0.8"), (bridge.Host.Status.Refusal.Failure.Kind, bridge.Host.Status.Refusal.Address));
                Assert.Equal((BridgeState.Connected, "Hall 3"), (bridge.Host.Status.State, bridge.Host.Status.ServerName));
                Assert.Equal(200, bridge.Connect().Ask("POST", "{}").Status);
                Assert.Single(first.Calls);
            }
        }

        /// <summary>The MCP server notices a broken connection before the bridge, and must not have to wait for it.</summary>
        [Fact]
        public void ASecondOneIsLetInWhenTheFirstIsSilent()
        {
            Assert.Equal((3, 8), (BridgeTimes.Default.Replacing.TotalSeconds, BridgeTimes.Default.Loss.TotalSeconds));
            var times = CreateTimes();
            times.Replacing = TimeSpan.FromMilliseconds(500);
            using (var bridge = new LocalBridge(times))
            {
                var first = bridge.Serve(c => { });
                var agent = bridge.Connect();
                agent.Send("POST", "{}");
                Wait(() => first.Calls.Count == 1);
                first.IsSilent = true;
                var second = bridge.Serve(name: "Hall 4");
                var answer = agent.Receive();
                Assert.Equal(502, answer.Status);
                Assert.Contains("lost", answer.Error);
                Assert.True(first.Ended.Wait(20000));
                Assert.Equal(200, agent.Ask("POST", "{}").Status);
                // The first request was not asked again.
                Assert.Single(second.Calls);
                Assert.Equal("Hall 4", bridge.Host.Status.ServerName);
            }
        }

        /// <summary>Several with the right key at the same moment: one is let in, and the others learn why not.</summary>
        [Fact]
        public void OnlyOneOfManyIsLetIn()
        {
            using (var bridge = new LocalBridge())
            {
                var servers = new List<SimulatedServer>();
                var refused = 0;
                var calls = Enumerable.Range(0, 8).Select(i => Run(() =>
                {
                    try
                    {
                        var server = new SimulatedServer(bridge.Host.OuterPort, bridge.Settings.Key, from: "127.0.1." + (i + 1));
                        lock (servers)
                            servers.Add(server);
                    }
                    catch (RefusedException e) when (e.Message == "in use 1")
                    {
                        Interlocked.Increment(ref refused);
                    }
                })).ToList();
                calls.ForEach(c => c.GetAwaiter().GetResult());
                Assert.Equal((1, 7), (servers.Count, refused));
                servers[0].Dispose();
            }
        }

        /// <param name="hasTls">They have gone one step further before they became silent.</param>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SilentCallersCannotKeepTheMcpServerOut(bool hasTls)
        {
            using (var bridge = new LocalBridge())
            {
                var callers = new List<TcpClient>();
                try
                {
                    for (var i = 0; i < 40; i++)
                    {
                        var caller = Call(bridge, "127.0.2." + (i + 1));
                        callers.Add(caller);
                        if (hasTls)
                            new SslStream(caller.GetStream(), false, (sender, certificate, chain, errors) => true).AuthenticateAsClient("x", null, SslProtocols.Tls12, false);
                    }

                    Wait(() => callers.Count(IsOpen) == ServerReceiver.MaxCallers);
                    AssertGetsIn(bridge);
                    // Whoever has to make room is not shown as somebody who was refused.
                    Assert.Null(bridge.Host.Status.Refusal);
                }
                finally
                {
                    callers.ForEach(c => c.Close());
                }
            }
        }

        [Fact]
        public void ASteadyStreamOfCallersCannotKeepItOutEither()
        {
            using (var bridge = new LocalBridge())
            {
                var callers = new List<TcpClient>();
                var number = 0;
                using (new Timer(state =>
                {
                    var i = Interlocked.Increment(ref number);
                    var caller = Call(bridge, $"127.0.{3 + i / 250}.{1 + i % 250}");
                    lock (callers)
                        callers.Add(caller);
                }, null, 0, 10))
                {
                    Wait(() => Volatile.Read(ref number) > 50);
                    AssertGetsIn(bridge);
                }

                lock (callers)
                    callers.ForEach(c => c.Close());
            }
        }

        [Fact]
        public void OneAddressHasFewPlaces()
        {
            using (var bridge = new LocalBridge())
            {
                var callers = Enumerable.Range(0, 20).Select(i => Call(bridge, "127.0.0.9")).ToList();
                Wait(() => callers.Count(IsOpen) == ServerReceiver.MaxCallersOfOneAddress);
                AssertGetsIn(bridge);
                // From the same address too, for example behind the same internet router.
                AssertGetsIn(bridge, "127.0.0.9");
                callers.ForEach(c => c.Close());
            }
        }

        [Fact]
        public void WhichCallerMakesRoom()
        {
            var clock = new VirtualClock();
            var places = new CallerPlaces(3, 2, TimeSpan.FromSeconds(3), clock);
            var callers = Enumerable.Range(0, 5).Select(i => new TcpClient()).ToArray();
            places.Add(callers[0], IPAddress.Parse("2001:db8::1"));
            places.Add(callers[1], IPAddress.Parse("::ffff:10.0.0.1"));
            clock.Wait(TimeSpan.FromSeconds(4));
            places.Add(callers[2], IPAddress.Parse("10.0.0.1"));
            Assert.Equal(3, places.Count);
            // The oldest of the same address, not the oldest of all.
            places.Add(callers[3], IPAddress.Parse("10.0.0.1"));
            Assert.False(places.Remove(callers[1]));
            Assert.Equal(3, places.Count);
            // Neighbours in IPv6 are one address; there is room for it after the first one.
            places.Remove(callers[3]);
            places.Add(callers[3], IPAddress.Parse("2001:db8::ffff:2"));
            places.Add(callers[4], IPAddress.Parse("2001:db8:0:0:5::3"));
            Assert.False(places.Remove(callers[0]));
            Assert.True(places.Remove(callers[2]) && places.Remove(callers[3]) && places.Remove(callers[4]));
            Assert.Equal(0, places.Count);
        }

        /// <summary>Neither the newest nor the oldest has to go every time; otherwise a stranger could always push the right one out.</summary>
        [Fact]
        public void AmongNewCallersItIsRandomWhoMakesRoom()
        {
            var places = new CallerPlaces(8, 8, TimeSpan.FromSeconds(3), new VirtualClock());
            var callers = Enumerable.Range(0, 48).Select(i => new TcpClient()).ToArray();
            foreach (var caller in callers)
                places.Add(caller, IPAddress.Loopback);
            var left = callers.Select((c, i) => places.Remove(c) ? i : -1).Where(i => i >= 0).ToList();
            Assert.Equal(8, left.Count);
            Assert.NotEqual(Enumerable.Range(0, 7), left.Take(7));
            Assert.NotEqual(Enumerable.Range(40, 8), left);
        }

        [Fact]
        public void RandomAndLongDataDoNotEndTheWaiting()
        {
            using (var bridge = new LocalBridge())
            {
                var agent = bridge.Connect();
                var random = new Random(5);
                for (var i = 0; i < 60; i++)
                {
                    var data = new byte[random.Next(1, 60000)];
                    random.NextBytes(data);
                    if (i % 3 == 0)
                        // The beginning of a record of TLS.
                        (data[0], data[1], data[2 % data.Length]) = (22, 3, 1);
                    try
                    {
                        using (var caller = Call(bridge, "127.0.0." + (10 + i)))
                        {
                            Stream stream = caller.GetStream();
                            if (i % 2 == 0)
                            {
                                var protection = new SslStream(stream, false, (sender, certificate, chain, errors) => true);
                                protection.AuthenticateAsClient("x", null, SslProtocols.Tls12, false);
                                stream = protection;
                            }

                            stream.Write(data, 0, data.Length);
                        }
                    }
                    catch (IOException)
                    {
                        // The bridge has had enough.
                    }
                }

                Assert.Equal(503, agent.Ask("POST", "{}").Status);
                AssertGetsIn(bridge);
            }
        }
    }
}

using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Modbus;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Communication;
using Xunit;
using static Configurator.Core.Tests.Routing.TestRouter;

namespace Configurator.Core.Tests.Routing
{
    /// <summary>Whoever reaches the network port without the key gets nothing and changes nothing (FR-017b, FR-018, SC-007, SC-011).</summary>
    public class ForeignDataTests
    {
        private readonly SimulatedLines _lines = new SimulatedLines();

        public ForeignDataTests() => _lines.AddDrive(_lines.Add(DriveFixtures.Adapter), DriveFixtures.Settings);

        /// <summary>Sends bytes and gives everything that comes back until the router ends the connection, or null if it does not.</summary>
        private static byte[] Send(int port, byte[] bytes, bool endsSending = false, int limitMs = 20000)
        {
            using (var client = new TcpClient(AddressFamily.InterNetwork) { ReceiveTimeout = limitMs, SendTimeout = limitMs })
            {
                client.Connect(IPAddress.Loopback, port);
                var stream = client.GetStream();
                var received = new MemoryStream();
                try
                {
                    stream.Write(bytes, 0, bytes.Length);
                    if (endsSending)
                        client.Client.Shutdown(SocketShutdown.Send);
                    stream.CopyTo(received);
                }
                catch (IOException e) when ((e.InnerException as SocketException)?.SocketErrorCode == SocketError.TimedOut)
                {
                    return null;
                }
                catch (Exception e) when (e is IOException || e is SocketException) // the latter by Shutdown
                {
                    // Closed while there was still something to send.
                }

                return received.ToArray();
            }
        }

        private static bool Contains(byte[] bytes, byte[] part) =>
            Enumerable.Range(0, Math.Max(0, bytes.Length - part.Length + 1)).Any(i => part.Select((b, j) => bytes[i + j] == b).All(e => e));

        private void AssertUntouched(TestRouter router)
        {
            Assert.Empty(_lines.Requests);
            Assert.Equal(0, _lines.Adapters.Count - 1 + _lines.OpenPorts);
            // The right program can still connect and work.
            RouteConnection main = null;
            Wait(() =>
            {
                try
                {
                    main = router.Connect();
                    return true;
                }
                catch (RouteException)
                {
                    return false;
                }
            });
            using (var line = main.OpenLine(main.Adapters[0], DriveFixtures.Settings))
                Assert.Equal(LineStatus.Done, line.Exchange(TestRouter.Read(), CancellationToken.None).Status);
            Assert.Single(_lines.Requests);
        }

        [Fact]
        public void RandomDataEndsTheConnection()
        {
            using (var router = new TestRouter(_lines))
            {
                var random = new Random(4);
                for (var i = 0; i < 150; i++)
                {
                    var bytes = new byte[random.Next(1, 3000)];
                    random.NextBytes(bytes);
                    if (i % 3 == 0) // looks like a message at first
                        new byte[] { 0, 1, 0, 0, 0, (byte)random.Next(2, 255), 255, (byte)(i % 2 == 0 ? 100 : random.Next(256)) }.Take(bytes.Length).ToArray().CopyTo(bytes, 0);
                    var answer = Send(router.Host.Port, bytes, true);
                    Assert.NotNull(answer);
                    Assert.True(answer.Length < 5000);
                    Assert.DoesNotContain("COM7", Encoding.ASCII.GetString(answer));
                    Assert.DoesNotContain("Hall", Encoding.ASCII.GetString(answer));
                }

                AssertUntouched(router);
            }
        }

        /// <summary>Real Modbus TCP, as another program or a scanner sends it, never reaches the line.</summary>
        [Fact]
        public void ForeignRequestsAreRefused()
        {
            using (var router = new TestRouter(_lines))
            {
                var write = new byte[] { 0, 1, 0, 0, 0, 6, 255, 6, 0, 0, 0, 1 };
                var read = new byte[] { 0, 2, 0, 0, 0, 6, 255, 3, 0, 0, 0, 1 };
                Assert.Equal(new byte[] { 0, 1, 0, 0, 0, 3, 255, 0x86, 1, 0, 2, 0, 0, 0, 3, 255, 0x83, 1 }, Send(router.Host.Port, write.Concat(read).ToArray(), true));
                // Another unit is no message of this exchange.
                Assert.Empty(Send(router.Host.Port, new byte[] { 0, 1, 0, 0, 0, 6, 1, 6, 0, 0, 0, 1 }, true));
                Assert.Empty(Send(router.Host.Port, Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: x\r\n\r\n"), true));
                // The functions of the exchange need the proof.
                foreach (var message in new[] { RouterMessage.AskInformation(1), RouterMessage.OpenLine(1, 1, DriveFixtures.Settings), RouterMessage.PassOn(1, 1, TestRouter.Read(), 5000) })
                    Assert.Equal(message.Refuse(RouterMessage.UnknownFunction).ToBytes(), Send(router.Host.Port, message.ToBytes(), true));
                AssertUntouched(router);
            }
        }

        /// <summary>Neither endless nor very slow data holds a connection longer than the time for the proof.</summary>
        [Fact]
        public void EndlessAndSlowDataComeToAnEnd()
        {
            var times = CreateTimes();
            times.Protection = TimeSpan.FromSeconds(2);
            using (var router = new TestRouter(_lines, times))
            {
                var question = RouterMessage.Identify().ToBytes();
                foreach (var pause in new[] { 0, 100 })
                {
                    using (var client = new TcpClient(AddressFamily.InterNetwork) { SendTimeout = 10000, NoDelay = true })
                    {
                        client.Connect(IPAddress.Loopback, router.Host.Port);
                        var watch = System.Diagnostics.Stopwatch.StartNew();
                        var error = Record.Exception(() =>
                        {
                            for (var i = 0; watch.Elapsed < TimeSpan.FromSeconds(20); i++)
                            {
                                // Questions without end, or one byte now and then.
                                if (pause == 0)
                                    client.GetStream().Write(question, 0, question.Length);
                                else
                                    client.GetStream().WriteByte(question[i % question.Length]);
                                if (client.Available > 0)
                                    client.GetStream().Read(new byte[4096], 0, 4096);
                                Thread.Sleep(pause);
                            }
                        });
                        Assert.IsAssignableFrom<IOException>(error);
                        Assert.InRange(watch.Elapsed.TotalSeconds, 1.5, 15);
                    }
                }

                AssertUntouched(router);
            }
        }

        /// <summary>The same for the port of a main program that waits: whatever comes, the waiting goes on (acceptance scenario of FR-018).</summary>
        [Fact]
        public async Task RandomDataDoesNotEndTheWaiting()
        {
            var times = CreateTimes();
            // The router calls only now and then, so that the others come first.
            times.CallAgain = new[] { TimeSpan.FromSeconds(4) };
            times.Recognition = TimeSpan.FromSeconds(1);
            using (var router = new TestRouter(_lines, times, direction: RouteDirection.Waits))
            {
                var refusals = new System.Collections.Concurrent.ConcurrentQueue<RouteRefusal>();
                Wait(() => router.Host.Status.Failure != null);
                var waiting = Run(() => router.Connect(onRefused: refusals.Enqueue));
                var question = RouterMessage.Identify();
                var random = new Random(5);
                var asked = 0;
                for (var i = 0; i < 60; i++)
                {
                    var bytes = new byte[random.Next(1, 2000)];
                    random.NextBytes(bytes);
                    // Also a true answer to the recognition with nonsense behind it, and the names of somebody else.
                    if (i % 3 == 0)
                        bytes = question.AnswerIdentity().ToBytes().Concat(bytes).ToArray();
                    else if (i % 3 == 1)
                        bytes = question.Refuse(RouterMessage.UnknownFunction).ToBytes();
                    var answer = Send(router.Route.Port, bytes, true);
                    if (waiting.IsCompleted)
                        break;
                    Assert.NotNull(answer);
                    // Windows may forget the question if the connection is ended before everything was read.
                    if (answer.Length == 0)
                        continue;
                    asked++;
                    // The questions of the main program tell nothing but themselves.
                    Assert.Equal(question.ToBytes(), answer.Take(11));
                    Assert.DoesNotContain("SCRAM", Encoding.ASCII.GetString(answer));
                    Assert.False(Contains(answer, Encoding.ASCII.GetBytes(Key.Password)));
                }

                Assert.True(asked > 0);
                Assert.NotEmpty(refusals);
                Assert.All(refusals, r => Assert.Equal(("127.0.0.1", RouteFailureKind.NotARouter), (r.Address, r.Failure.Kind)));
                using (var main = await waiting)
                using (var line = main.OpenLine(main.Adapters[0], DriveFixtures.Settings))
                    Assert.Equal(LineStatus.Done, line.Exchange(TestRouter.Read(), CancellationToken.None).Status);
                Assert.Single(_lines.Requests);
            }
        }

        /// <summary>Another device that can say who it is gets nothing but the question.</summary>
        [Theory]
        [InlineData(RouterMessage.Maker)]
        [InlineData(RouterMessage.Product)]
        public async Task OnlyARouterOfThisProjectIsAsked(string name)
        {
            var answer = RouterMessage.Identify().AnswerIdentity().ToBytes();
            var at = Enumerable.Range(0, answer.Length - name.Length).First(i => Encoding.ASCII.GetString(answer, i, name.Length) == name);
            answer[at] = (byte)'X';
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                var other = Run(() =>
                {
                    using (var client = listener.AcceptTcpClient())
                    {
                        client.ReceiveTimeout = 20000;
                        var received = new MemoryStream();
                        client.GetStream().Read(new byte[11], 0, 11);
                        client.GetStream().Write(answer, 0, answer.Length);
                        client.GetStream().CopyTo(received);
                        return received.Length;
                    }
                });
                var times = CreateTimes();
                times.Protection = TimeSpan.FromSeconds(3);
                var route = new Route(RouteDirection.Calls, "127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, RouteKind.Router);
                var error = Assert.Throws<RouteException>(() => RouteConnection.Open(route, Key, SystemClock.Instance, times, CancellationToken.None));
                Assert.Equal(RouteFailureKind.NotARouter, error.Failure.Kind);
                Assert.Equal(0, await other);
            }
            finally
            {
                listener.Stop();
            }
        }

        /// <summary>A true beginning, and then every message damaged once.</summary>
        [Theory]
        [InlineData(RouteDirection.Calls)]
        [InlineData(RouteDirection.Waits)]
        public void DamagedMessagesEndTheConnection(RouteDirection direction)
        {
            var times = CreateTimes();
            times.Validity = TimeSpan.FromMilliseconds(50);
            // A damaged length makes the other side wait for more.
            times.Protection = TimeSpan.FromSeconds(4);
            using (var router = new TestRouter(_lines, times, direction: direction, hasNetwork: true))
            {
                for (var damaged = 1; damaged <= 16; damaged++)
                {
                    var number = router.Network.Count + damaged;
                    router.Network.Rule = p =>
                    {
                        if (p.Number == number)
                            p.Bytes[p.Bytes.Length - 1] ^= 1;
                    };
                    // The four messages before the protection may have texts that nobody relies on; afterwards every bit counts.
                    // A router that calls does so again, and then it goes well.
                    var refusals = 0;
                    var error = Record.Exception(() =>
                    {
                        using (var main = router.Connect(onRefused: r => refusals++))
                        using (var line = main.OpenLine(main.Adapters[0], DriveFixtures.Settings))
                        {
                            var status = line.Exchange(TestRouter.Read(), CancellationToken.None).Status;
                            Assert.True(status == LineStatus.PortFailed || damaged <= 4 || refusals == 1, damaged + " " + status);
                        }
                    });
                    Assert.True(error is RouteException || error is Configurator.Core.Communication.Ports.PortException || error == null, error?.ToString());
                    router.WaitForEnd();
                }

                router.Network.Rule = p => { };
                _lines.Requests.Clear();
                AssertUntouched(router);
            }
        }

        [Theory]
        [InlineData(RouteDirection.Calls)]
        [InlineData(RouteDirection.Waits)]
        public void ARecordOfTheTrafficTellsNothing(RouteDirection direction)
        {
            const int marked = 0x5A7E;
            var device = _lines.AddDrive(_lines.Add("COM8"), DriveFixtures.Settings, "SERIAL-4711");
            var register = DriveFixtures.Address(DriveFixtures.Drive.Find("F0.07")).Register;
            using (var router = new TestRouter(_lines, direction: direction, hasNetwork: true))
            {
                using (var main = router.Connect())
                using (var line = main.OpenLine(main.Adapters.Single(a => a.Port == "COM8"), DriveFixtures.Settings))
                {
                    for (var i = 0; i < 10; i++)
                        Assert.Equal(LineStatus.Done, line.Exchange(Request(ModbusFrame.Write(1, register, marked)), CancellationToken.None).Status);
                    line.Exchange(Request(ModbusFrame.Read(1, 3, DriveFixtures.Address(DriveFixtures.Drive.Find("F0.02")).Register, 6)), CancellationToken.None);
                }

                Assert.Equal(marked, device.Registers[register]);
                var record = router.Network.GetRecord();
                Assert.True(record.Length > 3000);
                foreach (var secret in new[]
                {
                    Encoding.ASCII.GetBytes(Key.Password), Encoding.ASCII.GetBytes(Key.Text), Encoding.ASCII.GetBytes("Hall 3"), Encoding.ASCII.GetBytes("COM8"),
                    Encoding.ASCII.GetBytes("SERIAL"), ModbusFrame.Write(1, register, marked), new[] { (byte)(register >> 8), (byte)register, (byte)0x5A, (byte)0x7E }
                })
                    Assert.False(Contains(record, secret), BitConverter.ToString(secret));
                // The check itself works.
                Assert.True(Contains(record, Encoding.ASCII.GetBytes("configurator")));
            }
        }
    }
}

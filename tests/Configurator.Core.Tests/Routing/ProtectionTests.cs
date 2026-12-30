using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Routing;
using Xunit;

namespace Configurator.Core.Tests.Routing
{
    /// <summary>Two ends on real network connections of this computer.</summary>
    public sealed class ProtectionTests : IDisposable
    {
        private static readonly RouterKey Key = RouterKey.Create();
        private static readonly ScramSecret Secret = new ScramSecret(Key);

        // Long enough for a busy computer; where the limit itself is tested, a short one is given.
        private static readonly RouteTimes Times = new RouteTimes { Protection = TimeSpan.FromSeconds(30), WrongKey = TimeSpan.FromMilliseconds(100) };

        private readonly RouterCertificate _certificate = new RouterCertificate();
        private readonly List<IDisposable> _open = new List<IDisposable>();

        public void Dispose()
        {
            _open.ForEach(o => o.Dispose());
            _certificate.Dispose();
        }

        /// <summary>Both ends of a network connection.</summary>
        private (Stream Caller, Stream Waiting) Connect(Action<SimulatedNetwork> setUp = null)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            if (setUp != null)
            {
                var network = new SimulatedNetwork(port);
                _open.Add(network);
                setUp(network);
                port = network.Port;
            }

            var caller = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
            _open.Add(caller);
            caller.Connect(IPAddress.Loopback, port);
            var waiting = listener.AcceptTcpClient();
            _open.Add(waiting);
            waiting.NoDelay = true;
            listener.Stop();
            return (caller.GetStream(), waiting.GetStream());
        }

        private Task<ProtectedStream> Accept(Stream stream, RouteTimes times = null) => Run(() => ProtectedStream.Accept(stream, _certificate, Secret, times ?? Times));
        private static Task<ProtectedStream> Open(Stream stream, RouterKey key = null, RouteTimes times = null) => Run(() => ProtectedStream.Open(stream, key ?? Key, times ?? Times));

        // A thread of its own: the pool grows too slowly for many tests that block.
        private static Task<T> Run<T>(Func<T> action) => Task.Factory.StartNew(action, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        private static async Task<RouteFailure> Fails(Task task) => (await Assert.ThrowsAsync<RouteException>(() => task)).Failure;

        private static async Task Exchange(ProtectedStream main, ProtectedStream router)
        {
            main.Write(RouterMessage.Alive(7));
            var request = await Run(router.Read);
            Assert.Equal((7, RouterMessage.Living), (request.Transaction, request.Function));
            router.Write(request.AnswerDone(42));
            Assert.Equal(42u, (await Run(main.Read)).ReadClock());
        }

        /// <summary>The router is the server of the protection, whoever has called.</summary>
        [Theory]
        [InlineData(true, 0)]
        [InlineData(false, 0)]
        [InlineData(true, 1)]
        [InlineData(false, 3)]
        public async Task WorksInBothDirections(bool isRouterWaiting, int pieceLength)
        {
            var (caller, waiting) = Connect(n => n.PieceLength = pieceLength);
            var accepting = Accept(isRouterWaiting ? waiting : caller);
            using (var main = await Open(isRouterWaiting ? caller : waiting))
            using (var router = await accepting)
            {
                await Exchange(main, router);
                main.Dispose();
                Assert.Null(await Run(router.Read));
            }
        }

        [Fact]
        public async Task TheRouterCanBeRecognisedBefore()
        {
            var (caller, waiting) = Connect();
            var accepting = Accept(waiting);
            foreach (var request in new[] { RouterMessage.Identify(), RouterMessage.Identify() })
            {
                caller.Write(request.ToBytes(), 0, request.ToBytes().Length);
                Assert.Equal("configurator", RouterMessage.Read(caller, RouterMessage.MaxPlain).ReadIdentity()[0]);
            }

            // Nothing else is told before the proof.
            foreach (var request in new[] { RouterMessage.AskInformation(5), RouterMessage.Alive(6), RouterMessage.Prove(7, "n,,"), new RouterMessage(8, 3, new byte[] { 0, 1, 0, 1 }) })
            {
                caller.Write(request.ToBytes(), 0, request.ToBytes().Length);
                Assert.Equal(request.Refuse(RouterMessage.UnknownFunction).ToBytes(), RouterMessage.Read(caller, RouterMessage.MaxPlain).ToBytes());
            }

            using (var main = await Open(caller))
            using (var router = await accepting)
                await Exchange(main, router);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task AWrongKeyIsRefused(bool isRouterWaiting)
        {
            var (caller, waiting) = Connect();
            var watch = Stopwatch.StartNew();
            var accepting = Accept(isRouterWaiting ? waiting : caller);
            Assert.Equal(RouteFailureKind.WrongKey, (await Fails(Open(isRouterWaiting ? caller : waiting, RouterKey.Create()))).Kind);
            Assert.Equal(RouteFailureKind.WrongKey, (await Fails(accepting)).Kind);
            Assert.True(watch.Elapsed >= Times.WrongKey);
        }

        /// <summary>Somebody in between speaks TLS with both sides and passes on what they say.</summary>
        [Fact]
        public async Task SomebodyInBetweenIsNoticed()
        {
            var (caller, inside) = Connect();
            var (outside, waiting) = Connect();
            var accepting = Accept(waiting);
            var opening = Open(caller);
            var heard = new List<byte>();
            using (var other = new RouterCertificate())
            {
                var begin = RouterMessage.Read(inside, RouterMessage.MaxPlain).ToBytes();
                outside.Write(begin, 0, begin.Length);
                var begun = RouterMessage.Read(outside, RouterMessage.MaxPlain).ToBytes();
                inside.Write(begun, 0, begun.Length);
                var toMain = new SslStream(inside);
                await Run(() =>
                {
                    toMain.AuthenticateAsServer(other.Certificate, false, SslProtocols.Tls12, false);
                    return 0;
                });
                var toRouter = new SslStream(outside, false, (sender, certificate, chain, errors) => true);
                await Run(() =>
                {
                    toRouter.AuthenticateAsClient("x", null, SslProtocols.Tls12, false);
                    return 0;
                });
                var passing = new[] { Pass(toMain, toRouter), Pass(toRouter, toMain) };
                Assert.Equal(RouteFailureKind.WrongKey, (await Fails(opening)).Kind);
                Assert.Equal(RouteFailureKind.WrongKey, (await Fails(accepting)).Kind);
                await Task.WhenAll(passing);
            }

            var text = Encoding.ASCII.GetString(heard.ToArray());
            Assert.Contains("n=configurator", text);
            Assert.DoesNotContain(Key.Password, text);
            Assert.DoesNotContain("v=", text);

            Task Pass(Stream from, Stream to) => Run(() =>
            {
                try
                {
                    RouterMessage message;
                    while ((message = RouterMessage.Read(from, RouterMessage.MaxProtected)) != null)
                    {
                        lock (heard)
                            heard.AddRange(message.Data);
                        to.Write(message.ToBytes(), 0, message.ToBytes().Length);
                    }
                }
                catch (Exception e) when (e is IOException || e is ObjectDisposedException || e is InvalidOperationException)
                {
                }

                from.Dispose();
                to.Dispose();
                return 0;
            });
        }

        /// <summary>Whoever does not know the key can say that it is right, but cannot prove it.</summary>
        [Fact]
        public async Task ARouterWithoutTheKeyIsNotUsed()
        {
            var (caller, waiting) = Connect();
            var opening = Open(caller);
            var pretending = Run(() =>
            {
                var begin = RouterMessage.Read(waiting, RouterMessage.MaxPlain).AnswerBegin(true).ToBytes();
                waiting.Write(begin, 0, begin.Length);
                var protection = new SslStream(waiting);
                protection.AuthenticateAsServer(_certificate.Certificate, false, SslProtocols.Tls12, false);
                var request = RouterMessage.Read(protection, RouterMessage.MaxProtected);
                var answer = request.AnswerProof(new ScramServer(new ScramSecret(RouterKey.Create()), _certificate.Binding).Answer(request.ReadProof())).ToBytes();
                protection.Write(answer, 0, answer.Length);
                answer = RouterMessage.Read(protection, RouterMessage.MaxProtected).AnswerLastProof("v=" + Convert.ToBase64String(new byte[32])).ToBytes();
                protection.Write(answer, 0, answer.Length);
                return protection;
            });
            Assert.Equal(RouteFailureKind.WrongKey, (await Fails(opening)).Kind);
            (await pretending).Dispose();
        }

        [Fact]
        public async Task AnotherVersionIsToldAndCanBeFollowedByTheRightOne()
        {
            var (caller, waiting) = Connect();
            var accepting = Accept(waiting);
            var request = RouterMessage.Begin(9, 2).ToBytes();
            caller.Write(request, 0, request.Length);
            Assert.Equal(1, RouterMessage.Read(caller, RouterMessage.MaxPlain).ReadSupportedVersion());
            (await Open(caller)).Dispose();
            (await accepting).Dispose();

            (caller, waiting) = Connect();
            var opening = Open(caller);
            var answer = new RouterMessage(RouterMessage.Read(waiting, RouterMessage.MaxPlain).Transaction, RouterMessage.Beginning, new byte[] { 1, 5 }).ToBytes();
            waiting.Write(answer, 0, answer.Length);
            var failure = await Fails(opening);
            Assert.Equal((RouteFailureKind.WrongVersion, 5), (failure.Kind, failure.SystemCode));
        }

        /// <summary>There is no way out to a connection without protection (FR-017).</summary>
        [Theory]
        [InlineData("00 01 00 00 00 03 FF E4 01")] // refused
        [InlineData("00 01 00 00 00 03 FF 64 02")]
        [InlineData("00 02 00 00 00 03 FF 64 00")] // answer to something else
        [InlineData("00 01 00 00 00 03 FF 64 00 00 02 00 00 00 03 FF 65 00")] // goes on without TLS
        [InlineData("48 54 54 50 2F 31 2E 31 20 34 30 30")]
        public async Task SomethingElseThanARouterIsNotUsed(string answer)
        {
            var (caller, waiting) = Connect();
            var opening = Open(caller);
            var bytes = answer.Split(' ').Select(b => Convert.ToByte(b, 16)).ToArray();
            waiting.Write(bytes, 0, bytes.Length);
            Assert.Equal(RouteFailureKind.NotARouter, (await Fails(opening)).Kind);
        }

        /// <summary>Silence at any point, also of somebody who sends single bytes, ends after the limit.</summary>
        [Theory]
        [InlineData(0, true)]
        [InlineData(0, false)]
        [InlineData(1, true)]
        [InlineData(1, false)]
        [InlineData(2, true)]
        [InlineData(2, false)]
        [InlineData(4, true)]
        [InlineData(4, false)]
        [InlineData(6, true)]
        [InlineData(6, false)]
        [InlineData(8, true)]
        [InlineData(8, false)]
        public async Task TheTimeIsLimitedInEveryStep(int lastMessage, bool isCallerLimited)
        {
            var (caller, waiting) = Connect(n => n.Rule = p => p.IsLost = p.Number > lastMessage);
            // The other side has more time, so that it is clear who ends the connection.
            var (little, much) = (new RouteTimes { Protection = TimeSpan.FromMilliseconds(600) }, new RouteTimes { Protection = TimeSpan.FromSeconds(60) });
            var watch = Stopwatch.StartNew();
            var accepting = Accept(waiting, isCallerLimited ? much : little);
            var opening = Open(caller, times: isCallerLimited ? little : much);
            var both = Task.WhenAll(accepting, opening);
            Assert.Same(both, await Task.WhenAny(both, Task.Delay(20000)));
            Assert.Equal(RouteFailureKind.NoAnswer, (await Fails(isCallerLimited ? opening : accepting)).Kind);
            Assert.Equal(RouteFailureKind.NotARouter, (await Fails(isCallerLimited ? accepting : opening)).Kind);
            Assert.InRange(watch.Elapsed.TotalSeconds, 0.55, 20);
        }

        [Fact]
        public async Task ACutConnectionEndsBothSidesAtOnce()
        {
            for (var cut = 1; cut <= 11; cut++)
            {
                var last = cut;
                var (caller, waiting) = Connect(n => n.Rule = p => p.CutsBefore = p.Number == last);
                var accepting = Accept(waiting);
                var opening = Open(caller);
                // The last messages are those of the finished proof, so one side may be ready already.
                var results = await Task.WhenAll(End(accepting), End(opening));
                Assert.Contains(results, r => r != null);
                Assert.All(results.Where(r => r != null), r => Assert.Equal(RouteFailureKind.NotARouter, r.Kind));
            }

            async Task<RouteFailure> End(Task<ProtectedStream> task)
            {
                try
                {
                    (await task).Dispose();
                    return null;
                }
                catch (RouteException e)
                {
                    return e.Failure;
                }
            }
        }

        [Fact]
        public async Task ChangedDataEndsTheConnection()
        {
            var isDamaging = false;
            var (caller, waiting) = Connect(n => n.Rule = p =>
            {
                if (isDamaging)
                    p.Bytes[p.Bytes.Length - 1] ^= 1;
            });
            var accepting = Accept(waiting);
            using (var main = await Open(caller))
            using (var router = await accepting)
            {
                await Exchange(main, router);
                isDamaging = true;
                main.Write(RouterMessage.Alive(8));
                await Assert.ThrowsAnyAsync<IOException>(() => Run(router.Read));
            }
        }

        [Fact]
        public async Task ManyMessagesPassInBothDirectionsAtOnce()
        {
            var (caller, waiting) = Connect();
            var accepting = Accept(waiting);
            using (var main = await Open(caller))
            using (var router = await accepting)
            {
                var data = new byte[RouterMessage.MaxProtected - 2];
                var writing = new[] { main, main, router }.Select(s => Run(() =>
                {
                    for (var i = 0; i < 300; i++)
                        s.Write(new RouterMessage(i, RouterMessage.Passing, data));
                    return 0;
                })).ToArray();
                var counts = await Task.WhenAll(Run(() => Count(router, 600)), Run(() => Count(main, 300)));
                await Task.WhenAll(writing);
                Assert.Equal(new[] { 600, 300 }, counts);
            }

            int Count(ProtectedStream stream, int expected) => Enumerable.Range(0, expected).Count(i => stream.Read().Data.Length == RouterMessage.MaxProtected - 2);
        }

        [Fact]
        public async Task SeveralRoutersInOneProgramHaveTheirOwnKeys()
        {
            var certificates = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => Run(() => new RouterCertificate())));
            Assert.Equal(4, certificates.Select(c => c.ContainerName).Distinct().Count());
            Assert.Equal(4, certificates.Select(c => BitConverter.ToString(c.Binding)).Distinct().Count());
            Assert.All(certificates, c => Assert.Contains(c.ContainerName, RouterCertificate.GetContainers()));
            certificates[0].Dispose();
            var (caller, waiting) = Connect();
            var accepting = Run(() => ProtectedStream.Accept(waiting, certificates[1], Secret, Times));
            (await Open(caller)).Dispose();
            (await accepting).Dispose();
            foreach (var certificate in certificates)
                certificate.Dispose();
            Assert.Empty(RouterCertificate.GetContainers().Intersect(certificates.Select(c => c.ContainerName)));
        }

        /// <summary>As after a router that was ended by force: no process has its number.</summary>
        [Fact]
        public void TheKeyOfAnEndedRouterIsRemoved()
        {
            // Numbers of processes are divisible by 4.
            var name = "ConfiguratorRouter-2147483645-" + Guid.NewGuid().ToString("N");
            using (var key = new RSACryptoServiceProvider(1024, new CspParameters(24, null, name) { Flags = CspProviderFlags.NoPrompt }))
                Assert.True(key.PersistKeyInCsp);
            using (new RouterCertificate())
                Assert.DoesNotContain(name, RouterCertificate.GetContainers());
            Assert.Contains(_certificate.ContainerName, RouterCertificate.GetContainers());
        }
    }
}

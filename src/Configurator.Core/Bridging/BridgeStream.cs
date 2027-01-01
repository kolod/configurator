using System;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Threading;
using Configurator.Core.Routing;

namespace Configurator.Core.Bridging
{
    /// <summary>
    /// A connection on which an MCP server and the bridge have proved the key to each other ("Protection" in contracts/bridge-exchange.md).
    /// Nothing but TLS is shown before. One thread may read while others write.
    /// </summary>
    internal sealed class BridgeStream : IDisposable
    {
        private readonly TcpClient _client;
        private readonly SslStream _stream;
        private readonly object _writing = new object();
        private bool _isLastWritten;

        private BridgeStream(TcpClient client, SslStream stream, string name, string version, string address) =>
            (_client, _stream, Name, Version, Address) = (client, stream, name, version, address);

        /// <summary>What the other side tells about itself: at most 100 characters that can be shown in one line, or null.</summary>
        public string Name { get; }

        public string Version { get; }

        /// <summary>From where it has called, or where it was called.</summary>
        public string Address { get; }

        /// <summary>Up to the point where the MCP server has said who it is. It still waits for <see cref="BridgeMessage.Accept"/>.</summary>
        /// <param name="client">Closed after a failure, and with the result.</param>
        /// <exception cref="RouteException">The caller is not an MCP server with the right key.</exception>
        public static BridgeStream Accept(TcpClient client, string address, RouterCertificate certificate, ScramSecret secret, BridgeTimes times)
        {
            var network = client.GetStream();
            return Protection.Limit(network, times.Protection, () =>
            {
                var stream = new SslStream(network, false);
                stream.AuthenticateAsServer(certificate.Certificate, false, SslProtocols.Tls12, false);
                Protection.Check(stream);

                if (Next().ReadHello() != BridgeMessage.Version)
                {
                    Write(stream, BridgeMessage.AnswerHello(false));
                    LetArrive(client, network, times);
                    throw new RouteException(RouteFailureKind.WrongVersion);
                }

                Write(stream, BridgeMessage.AnswerHello(true));
                var server = new ScramServer(secret, certificate.Binding, BridgeMessage.User);
                Write(stream, BridgeMessage.AnswerProof(server.Answer(Next().ReadProof())));
                var proof = server.Check(Next().ReadProof());
                if (proof == null)
                {
                    Thread.Sleep(times.WrongSecret);
                    Write(stream, BridgeMessage.AnswerLastProof(null));
                    LetArrive(client, network, times);
                    throw new RouteException(RouteFailureKind.WrongKey);
                }

                Write(stream, BridgeMessage.AnswerLastProof(proof));
                var (name, version) = Next().ReadIdentity();
                return new BridgeStream(client, stream, RouteIdentity.Clean(name), RouteIdentity.Clean(version), address);

                BridgeMessage Next() => BridgeMessage.Read(stream, BridgeMessage.MaxLengthBeforeProof) ?? throw new EndOfStreamException();
            });
        }

        /// <summary>The side of the MCP server, up to the point where the bridge has let it in.</summary>
        /// <param name="client">Closed after a failure, and with the result.</param>
        /// <param name="name">What the bridge shows, with the version of the program.</param>
        /// <exception cref="RouteException">
        /// There is no such connection: <see cref="RouteFailureKind.NotARouter"/> if the other side is no bridge or has not proved the key,
        /// <see cref="RouteFailureKind.NoAnswer"/> if it has ended the connection or says nothing.
        /// </exception>
        public static BridgeStream Call(TcpClient client, string address, RouterKey key, string name, string version, BridgeTimes times)
        {
            var network = client.GetStream();
            return Protection.Limit(network, times.Protection, () =>
            {
                var isProtected = false;
                try
                {
                    // Whose certificate it is follows from the proof. Another name for each connection prevents that a session is resumed.
                    var stream = new SslStream(network, false, (sender, certificate, chain, errors) => true);
                    stream.AuthenticateAsClient(Guid.NewGuid().ToString("N"), null, SslProtocols.Tls12, false);
                    Protection.Check(stream);
                    isProtected = true;

                    Write(stream, BridgeMessage.SayHello());
                    if (!Next(BridgeMessage.MaxLengthBeforeProof).ReadWelcome())
                        throw new RouteException(RouteFailureKind.WrongVersion);
                    var proof = new ScramClient(key, RouterCertificate.GetBinding(stream.RemoteCertificate), BridgeMessage.User);
                    Write(stream, BridgeMessage.AnswerProof(proof.Start()));
                    Write(stream, BridgeMessage.AnswerProof(proof.Prove(Next(BridgeMessage.MaxLengthBeforeProof).ReadProof())));
                    var last = Next(BridgeMessage.MaxLengthBeforeProof).ReadLastProof();
                    if (last == null)
                        throw new RouteException(RouteFailureKind.WrongKey);
                    // Nothing about this computer is told to somebody who only pretends to be the bridge.
                    if (!proof.IsRight(last))
                        throw new RouteException(RouteFailureKind.NotARouter);

                    Write(stream, BridgeMessage.SayIdentity(RouteIdentity.Clean(name), RouteIdentity.Clean(version)));
                    var (bridge, bridgeVersion) = Next(BridgeMessage.MaxLength).ReadAcceptance();
                    return bridge == null ? throw new RouteException(RouteFailureKind.InUse) :
                        new BridgeStream(client, stream, RouteIdentity.Clean(bridge), RouteIdentity.Clean(bridgeVersion), address);

                    BridgeMessage Next(int maxLength) => BridgeMessage.Read(stream, maxLength) ?? throw new EndOfStreamException();
                }
                catch (IOException e) when (isProtected || e.InnerException is SocketException)
                {
                    throw new RouteException(RouteFailureKind.NoAnswer, e);
                }
            });
        }

        /// <summary>A write that the other side does not take ends the connection after this time.</summary>
        public void LimitWriting(TimeSpan time) => _client.SendTimeout = (int)time.TotalMilliseconds;

        /// <summary>The next message, or null if the other side has ended the connection. Only on one thread.</summary>
        /// <exception cref="FormatException">Something else than a message.</exception>
        /// <exception cref="IOException">The connection has ended.</exception>
        public BridgeMessage Read() => BridgeMessage.Read(_stream, BridgeMessage.MaxLength);

        /// <param name="isLast">Whatever another thread still wants to write afterwards is not sent.</param>
        /// <exception cref="IOException">The connection has ended.</exception>
        public void Write(BridgeMessage message, bool isLast = false)
        {
            lock (_writing)
            {
                if (_isLastWritten)
                    throw new IOException("The connection is ending.");
                _isLastWritten = isLast;
                Write(_stream, message);
            }
        }

        /// <summary>
        /// Ends the connection after the last message has had time to arrive. Not while another thread reads: in .NET Framework its read can fail
        /// then, and the message is lost.
        /// </summary>
        public void Finish(BridgeTimes times)
        {
            LetArrive(_client, _client.GetStream(), times);
            Dispose();
        }

        /// <summary>From any thread, also while another one reads or writes.</summary>
        public void Dispose() => _client.Close();

        private static void Write(Stream stream, BridgeMessage message)
        {
            var bytes = message.ToBytes();
            stream.Write(bytes, 0, bytes.Length);
        }

        /// <summary>
        /// A connection that is closed while something unread is there loses what was sent last. So the other side gets the end, and whatever it
        /// still sends is thrown away for a moment.
        /// </summary>
        internal static void LetArrive(TcpClient client, Stream network, BridgeTimes times)
        {
            try
            {
                client.Client.Shutdown(SocketShutdown.Send);
                var buffer = new byte[4096];
                var watch = System.Diagnostics.Stopwatch.StartNew();
                for (var rest = times.Farewell; rest > TimeSpan.Zero; rest = times.Farewell - watch.Elapsed)
                {
                    network.ReadTimeout = Math.Max(1, (int)rest.TotalMilliseconds);
                    if (network.Read(buffer, 0, buffer.Length) == 0)
                        return;
                }
            }
            catch (Exception e) when (e is IOException || e is SocketException || e is ObjectDisposedException || e is InvalidOperationException)
            {
                // The other side has gone already, or the time is over.
            }
        }
    }
}

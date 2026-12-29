using System;
using System.ComponentModel;
using System.IO;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Threading;

namespace Configurator.Core.Routing
{
    /// <summary>
    /// A network connection on which both sides have proved the key: TLS 1.2, and inside it SCRAM-SHA-256-PLUS (research
    /// R-1). There is no way to a connection without it. One thread may read while others write.
    /// </summary>
    internal sealed class ProtectedStream : IDisposable
    {
        private readonly SslStream _stream;
        private readonly object _writing = new object();

        private ProtectedStream(SslStream stream) => _stream = stream;

        /// <summary>The side of the main program, after the other side was recognised as a router.</summary>
        /// <param name="stream">Closed after a failure, and with the result.</param>
        /// <exception cref="RouteException">There is no such connection.</exception>
        public static ProtectedStream Open(Stream stream, RouterKey key, RouteTimes times) => Limit(stream, times, () =>
        {
            Write(stream, RouterMessage.Begin(1, RouterMessage.Version));
            var begun = ReadAnswer(stream, 1, RouterMessage.Beginning, RouterMessage.MaxPlain);
            if (begun.ReadSupportedVersion() is int supported)
                throw new RouteException(new RouteFailure(RouteFailureKind.WrongVersion, supported));

            // Whose certificate it is follows from the proof. Another name for each connection prevents that a session is resumed.
            var protection = new SslStream(stream, false, (sender, certificate, chain, errors) => true);
            protection.AuthenticateAsClient(Guid.NewGuid().ToString("N"), null, SslProtocols.Tls12, false);
            Check(protection);

            var client = new ScramClient(key, RouterCertificate.GetBinding(protection.RemoteCertificate));
            Write(protection, RouterMessage.Prove(2, client.Start()));
            var proof = client.Prove(ReadAnswer(protection, 2, RouterMessage.Proof, RouterMessage.MaxProtected).ReadProof());
            Write(protection, RouterMessage.Prove(3, proof));
            var last = ReadAnswer(protection, 3, RouterMessage.Proof, RouterMessage.MaxProtected).ReadLastProof();
            if (last == null || !client.IsRight(last))
                throw new RouteException(RouteFailureKind.WrongKey);
            return new ProtectedStream(protection);
        });

        /// <summary>The side of the router. Before the proof it tells only that it is a router and its version.</summary>
        /// <param name="stream">Closed after a failure, and with the result.</param>
        /// <exception cref="RouteException">The caller is not a main program with the right key.</exception>
        public static ProtectedStream Accept(Stream stream, RouterCertificate certificate, ScramSecret secret, RouteTimes times) => Limit(stream, times, () =>
        {
            var isSupported = true;
            try
            {
                while (!AnswerPlain(stream, ref isSupported))
                {
                }
            }
            catch (IOException e) when (!isSupported)
            {
                throw new RouteException(RouteFailureKind.WrongVersion, e);
            }

            var protection = new SslStream(stream, false);
            protection.AuthenticateAsServer(certificate.Certificate, false, SslProtocols.Tls12, false);
            Check(protection);

            var server = new ScramServer(secret, certificate.Binding);
            var request = ReadRequest(protection, RouterMessage.MaxProtected);
            if (request.Function != RouterMessage.Proof)
                throw new FormatException("The proof is missing.");
            Write(protection, request.AnswerProof(server.Answer(request.ReadProof())));
            request = ReadRequest(protection, RouterMessage.MaxProtected);
            if (request.Function != RouterMessage.Proof)
                throw new FormatException("The proof is missing.");
            var proof = server.Check(request.ReadProof());
            if (proof == null)
                Thread.Sleep(times.WrongKey);
            Write(protection, request.AnswerLastProof(proof));
            return proof == null ? throw new RouteException(RouteFailureKind.WrongKey) : new ProtectedStream(protection);
        });

        /// <summary>The next message, or null if the other side has ended the connection. Only on one thread.</summary>
        /// <exception cref="FormatException">Something else than a message.</exception>
        /// <exception cref="IOException">The connection has ended.</exception>
        public RouterMessage Read() => RouterMessage.Read(_stream, RouterMessage.MaxProtected);

        /// <exception cref="IOException">The connection has ended.</exception>
        public void Write(RouterMessage message)
        {
            lock (_writing)
                Write(_stream, message);
        }

        public void Dispose() => _stream.Dispose();

        /// <summary>Answers one message that is not protected; true when the protection has to begin.</summary>
        private static bool AnswerPlain(Stream stream, ref bool isSupported)
        {
            var request = ReadRequest(stream, RouterMessage.MaxPlain);
            if (request.IsRecognition)
            {
                Write(stream, request.AnswerIdentity());
                return false;
            }

            if (request.Function != RouterMessage.Beginning)
            {
                Write(stream, request.Refuse(RouterMessage.UnknownFunction));
                return false;
            }

            isSupported = request.ReadVersion() == RouterMessage.Version;
            Write(stream, request.AnswerBegin(isSupported));
            return isSupported;
        }

        private static RouterMessage ReadRequest(Stream stream, int maxLength) => RouterMessage.Read(stream, maxLength) ?? throw new EndOfStreamException();

        private static RouterMessage ReadAnswer(Stream stream, int transaction, byte function, int maxLength)
        {
            var answer = ReadRequest(stream, maxLength);
            return answer.Transaction == transaction && answer.Function == function ? answer : throw new FormatException("Not the answer to the request.");
        }

        private static void Write(Stream stream, RouterMessage message)
        {
            var bytes = message.ToBytes();
            stream.Write(bytes, 0, bytes.Length);
        }

        private static void Check(SslStream stream)
        {
            if (stream.SslProtocol != SslProtocols.Tls12 || !stream.IsEncrypted || !stream.IsSigned || stream.CipherStrength < 128)
                throw new AuthenticationException("The protection is too weak.");
        }

        /// <summary>Ends the connection when the time is over or the action fails, and turns every error into a failure.</summary>
        private static ProtectedStream Limit(Stream stream, RouteTimes times, Func<ProtectedStream> action)
        {
            var isOver = 0;
            // Reading and the handshake have no time limit of their own that works in every step.
            using (var timer = new Timer(state =>
            {
                if (Interlocked.CompareExchange(ref isOver, 1, 0) == 0)
                    stream.Dispose();
            }, null, times.Protection, Timeout.InfiniteTimeSpan))
            {
                try
                {
                    var result = action();
                    if (Interlocked.CompareExchange(ref isOver, 2, 0) == 0)
                        return result;
                    throw new RouteException(RouteFailureKind.NoAnswer);
                }
                catch (Exception e) when (e is RouteException || e is IOException || e is ObjectDisposedException || e is FormatException || e is AuthenticationException ||
                                          e is Win32Exception || e is CryptographicException || e is InvalidOperationException)
                {
                    var isLate = Interlocked.Exchange(ref isOver, 2) == 1;
                    stream.Dispose();
                    throw isLate ? new RouteException(RouteFailureKind.NoAnswer, e) : e as RouteException ?? new RouteException(RouteFailureKind.NotARouter, e);
                }
            }
        }
    }
}

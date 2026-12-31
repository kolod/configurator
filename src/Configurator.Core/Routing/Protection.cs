using System;
using System.ComponentModel;
using System.IO;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Threading;

namespace Configurator.Core.Routing
{
    /// <summary>What every protected connection needs while it is made.</summary>
    internal static class Protection
    {
        /// <exception cref="AuthenticationException"/>
        public static void Check(SslStream stream)
        {
            if (stream.SslProtocol != SslProtocols.Tls12 || !stream.IsEncrypted || !stream.IsSigned || stream.CipherStrength < 128)
                throw new AuthenticationException("The protection is too weak.");
        }

        /// <summary>Ends the connection when the time is over or the action fails, and turns every error into a failure.</summary>
        /// <exception cref="RouteException">The action has failed; everything unexpected is <see cref="RouteFailureKind.NotARouter"/>.</exception>
        public static T Limit<T>(Stream stream, TimeSpan time, Func<T> action)
        {
            var isOver = 0;
            // Reading and the handshake have no time limit of their own that works in every step.
            using (var timer = new Timer(state =>
            {
                if (Interlocked.CompareExchange(ref isOver, 1, 0) == 0)
                    stream.Dispose();
            }, null, time, Timeout.InfiniteTimeSpan))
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

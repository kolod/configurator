using System;
using System.Net.Sockets;

namespace Configurator.Core.Routing
{
    /// <summary>Why a connection to a router or converter was not made.</summary>
    public enum RouteFailureKind
    {
        NotReachable,
        NameUnknown,

        /// <summary>The network port to wait on is used by another program.</summary>
        PortInUse,

        /// <summary>By Windows: rights, a reserved port or the firewall.</summary>
        NotAllowed,
        WrongKey,

        /// <summary>The router works with another main program.</summary>
        InUse,
        WrongVersion,

        /// <summary>No router where one is needed, or it breaks the exchange.</summary>
        NotARouter,
        NoAnswer,

        /// <summary>Only the converter in use may call again, and this caller has another address.</summary>
        OtherCaller,
        Cancelled,
        Other
    }

    public sealed class RouteFailure
    {
        internal RouteFailure(RouteFailureKind kind, int systemCode = 0)
        {
            Kind = kind;
            SystemCode = systemCode;
        }

        public RouteFailureKind Kind { get; }

        /// <summary>The error code of Windows, or 0.</summary>
        public int SystemCode { get; }

        /// <summary>An error while calling or beginning to wait.</summary>
        internal static RouteFailure From(SocketException error)
        {
            switch (error.SocketErrorCode)
            {
                case SocketError.ConnectionRefused:
                case SocketError.TimedOut:
                case SocketError.HostUnreachable:
                case SocketError.HostDown:
                case SocketError.NetworkUnreachable:
                case SocketError.NetworkDown:
                case SocketError.AddressNotAvailable:
                    return new RouteFailure(RouteFailureKind.NotReachable, error.ErrorCode);
                case SocketError.HostNotFound:
                case SocketError.NoData:
                case SocketError.TryAgain:
                case SocketError.NoRecovery:
                    return new RouteFailure(RouteFailureKind.NameUnknown, error.ErrorCode);
                case SocketError.AddressAlreadyInUse:
                    return new RouteFailure(RouteFailureKind.PortInUse, error.ErrorCode);
                case SocketError.AccessDenied:
                    return new RouteFailure(RouteFailureKind.NotAllowed, error.ErrorCode);
                default:
                    return new RouteFailure(RouteFailureKind.Other, error.ErrorCode);
            }
        }

        public override string ToString() => $"{Kind} ({SystemCode})";
    }

    /// <summary>Carries a failure out of the steps of making a connection.</summary>
    internal sealed class RouteException : Exception
    {
        public RouteException(RouteFailureKind kind, Exception cause = null) : this(new RouteFailure(kind), cause)
        {
        }

        public RouteException(RouteFailure failure, Exception cause = null) : base(failure.ToString(), cause) => Failure = failure;

        public RouteFailure Failure { get; }
    }
}

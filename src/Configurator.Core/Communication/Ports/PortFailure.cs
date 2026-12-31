using System;

namespace Configurator.Core.Communication.Ports
{
    public enum PortFailureKind
    {
        NotFound,
        InUse,

        /// <summary>Windows also reports this for most ports that another program has open.</summary>
        AccessDenied,
        Removed,

        /// <summary>The network connection to the router or converter has ended, or it did not tell the result in time.</summary>
        ConnectionLost,

        /// <summary>The router told that it was being stopped.</summary>
        RouterStopped,

        /// <summary>The router works, but does not know the protocol of the device.</summary>
        RouterTooOld,
        Other
    }

    /// <summary>Why a port cannot be used.</summary>
    public sealed class PortFailure
    {
        internal PortFailure(PortFailureKind kind, int systemCode)
        {
            Kind = kind;
            SystemCode = systemCode;
        }

        public PortFailureKind Kind { get; }

        /// <summary>The error code of Windows.</summary>
        public int SystemCode { get; }

        /// <summary>An error while the port is being opened.</summary>
        internal static PortFailure FromOpening(int code)
        {
            switch (code)
            {
                case 2: // ERROR_FILE_NOT_FOUND
                case 3: // ERROR_PATH_NOT_FOUND
                case 123: // ERROR_INVALID_NAME
                case 433: // ERROR_NO_SUCH_DEVICE
                case 1167: // ERROR_DEVICE_NOT_CONNECTED
                    return new PortFailure(PortFailureKind.NotFound, code);
                case 32: // ERROR_SHARING_VIOLATION
                case 170: // ERROR_BUSY
                    return new PortFailure(PortFailureKind.InUse, code);
                case 5: // ERROR_ACCESS_DENIED
                    return new PortFailure(PortFailureKind.AccessDenied, code);
                default:
                    return new PortFailure(PortFailureKind.Other, code);
            }
        }

        /// <summary>An error of a port that was open. The drivers of USB adapters report removal with different codes.</summary>
        internal static PortFailure FromUse(int code)
        {
            switch (code)
            {
                case 2: // ERROR_FILE_NOT_FOUND
                case 5: // ERROR_ACCESS_DENIED
                case 6: // ERROR_INVALID_HANDLE
                case 21: // ERROR_NOT_READY
                case 22: // ERROR_BAD_COMMAND
                case 31: // ERROR_GEN_FAILURE
                case 55: // ERROR_DEV_NOT_EXIST
                case 433: // ERROR_NO_SUCH_DEVICE
                case 995: // ERROR_OPERATION_ABORTED
                case 1167: // ERROR_DEVICE_NOT_CONNECTED
                case 1617: // ERROR_DEVICE_REMOVED
                    return new PortFailure(PortFailureKind.Removed, code);
                default:
                    return new PortFailure(PortFailureKind.Other, code);
            }
        }

        public override string ToString() => $"{Kind} ({SystemCode})";
    }

    /// <summary>Carries a failure from the port to the master, which turns it into a result.</summary>
    internal sealed class PortException : Exception
    {
        public PortException(PortFailure failure) : base(failure.ToString()) => Failure = failure;

        public PortFailure Failure { get; }
    }
}

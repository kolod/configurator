using System;

namespace Configurator.Core.Communication.Ports
{
    /// <summary>An open connection that carries bytes. Errors are <see cref="PortException"/>s.</summary>
    internal interface IByteChannel : IDisposable
    {
        void Write(byte[] data);

        /// <summary>
        /// The bytes that are there, at least one; or 0 after a short wait (at most about 50 ms) without any.
        /// </summary>
        int Read(byte[] buffer);

        /// <summary>Forgets everything received so far.</summary>
        void DiscardInput();
    }
}

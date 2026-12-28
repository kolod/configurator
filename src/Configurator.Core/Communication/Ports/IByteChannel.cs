using System;
using Configurator.Core.Interfaces;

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

        /// <summary>Changes speed and frame, and forgets everything received so far.</summary>
        void Configure(ModbusRtuConnection settings);

        /// <summary>Forgets everything received so far.</summary>
        void DiscardInput();
    }
}

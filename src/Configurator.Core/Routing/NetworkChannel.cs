using System;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Routing
{
    /// <summary>
    /// A transparent converter as a serial port. Speed and frame are set in the converter, so they change nothing here. The network
    /// connection belongs to the <see cref="ConverterConnection"/> and stays when the channel is released.
    /// </summary>
    internal sealed class NetworkChannel : IByteChannel
    {
        private static readonly TimeSpan Slice = TimeSpan.FromMilliseconds(50);

        private readonly ConverterConnection _connection;

        public NetworkChannel(ConverterConnection connection) => _connection = connection;

        public void Write(byte[] data) => _connection.Write(data);
        public int Read(byte[] buffer) => _connection.Read(buffer, Slice);
        public void DiscardInput() => _connection.Prepare();

        public void Configure(ModbusRtuConnection settings)
        {
        }

        public void Dispose()
        {
        }
    }
}

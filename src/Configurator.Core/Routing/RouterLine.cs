using System;
using System.Threading;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Routing
{
    /// <summary>A serial port of a router. The connection stays open when the line is released.</summary>
    internal sealed class RouterLine : ILine
    {
        private readonly RouteConnection _connection;
        private readonly int _number;
        private ModbusRtuConnection _settings;

        /// <summary>An answer to an earlier request may still come, and the router waits for it.</summary>
        private bool _isAnswerMissing;

        private bool _isDisposed;

        /// <exception cref="PortException">The port cannot be opened, does not accept the settings, or the connection has ended.</exception>
        public RouterLine(RouteConnection connection, int number, ModbusRtuConnection settings)
        {
            _connection = connection;
            _number = number;
            Configure(settings);
        }

        public LineResult Exchange(LineRequest request, CancellationToken token)
        {
            var waiting = _isAnswerMissing ? TimeSpan.FromTicks(request.Timeout.Ticks * SerialLine.MinDrainFactor) : TimeSpan.Zero;
            var result = _connection.PassOn(_number, request, waiting, SerialLine.GetByteMs(_settings), token);
            if (result.Status == LineStatus.Done)
                _isAnswerMissing |= !SerialLine.IsComplete(request, result.Received, result.Received.Length);
            return result;
        }

        public void Configure(ModbusRtuConnection settings)
        {
            _connection.OpenLine(_number, settings);
            _settings = settings;
            _isAnswerMissing = false;
        }

        public void Dispose()
        {
            if (_isDisposed)
                return;
            _isDisposed = true;
            _connection.ReleaseLine();
        }
    }
}

using System;
using System.Linq;
using System.Threading;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Modbus;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Routing
{
    /// <summary>
    /// The line of a translating converter. Each request gets a number, and only the answer with this number counts (research R-11).
    /// Address and checksum are taken away and added again, so that nothing else has to know the difference.
    /// </summary>
    internal sealed class ConverterLine : ILine
    {
        private const int MaxReceived = 4096;

        // The converter tells that no device has answered, or not correctly.
        private const byte PathUnavailable = 0x0A;
        private const byte NoResponse = 0x0B;

        private static readonly TimeSpan Slice = TimeSpan.FromMilliseconds(50);

        private readonly ConverterConnection _connection;
        private readonly IClock _clock;
        private readonly TimeSpan _allowance;
        private readonly double _byteMs;
        private TimeSpan? _lastUse;

        /// <summary>Something has answered in the form of a translating converter.</summary>
        public bool IsConfirmed { get; private set; }

        /// <param name="settings">For how long a long answer may take.</param>
        /// <param name="allowance">For the network and the converter, besides the time in which the device has to answer.</param>
        public ConverterLine(ConverterConnection connection, IClock clock, ModbusRtuConnection settings, TimeSpan allowance)
        {
            _connection = connection;
            _clock = clock;
            _allowance = allowance;
            _byteMs = SerialLine.GetByteMs(settings);
        }

        public LineResult Exchange(LineRequest request, CancellationToken token)
        {
            while (_lastUse + request.Pause > _clock.Elapsed && !token.IsCancellationRequested)
            {
                var rest = _lastUse.Value + request.Pause - _clock.Elapsed;
                _clock.Wait(rest < Slice ? rest : Slice);
            }

            if (token.IsCancellationRequested)
                return new LineResult(LineStatus.Withdrawn);
            TimeSpan? sentAt = null;
            try
            {
                var message = _connection.CreateMessage(request.Frame, out var transaction);
                _connection.Prepare();
                // From now on the request may have reached the device.
                sentAt = _clock.Elapsed;
                _connection.Write(message);
                var limit = sentAt.Value + Milliseconds.ToTime((request.Frame.Length + request.AnswerLength) * _byteMs) + request.Timeout + _allowance;
                var answer = Collect(message, transaction, limit);
                _lastUse = _clock.Elapsed;
                return new LineResult(LineStatus.Done, answer, answer.Length == 0 ? (TimeSpan?)null : _lastUse, sentAt);
            }
            catch (PortException e)
            {
                return new LineResult(LineStatus.PortFailed, sentAt: sentAt, failure: e.Failure);
            }
        }

        /// <summary>Speed and frame are set in the converter.</summary>
        public void Configure(ModbusRtuConnection settings)
        {
        }

        /// <summary>The network connection stays for the next line.</summary>
        public void Dispose()
        {
        }

        /// <summary>The answer as a serial frame; empty if there was none.</summary>
        private byte[] Collect(byte[] message, ushort transaction, TimeSpan limit)
        {
            var received = new byte[MaxReceived];
            var chunk = new byte[256];
            var (count, position) = (0, 0);
            while (true)
            {
                var added = _connection.Read(chunk, Slice);
                if (count + added > received.Length)
                    return new byte[0];
                Array.Copy(chunk, 0, received, count, added);
                count += added;
                for (var content = ModbusTcp.Find(received, count, transaction, ref position, out var start); content != null;
                     content = ModbusTcp.Find(received, count, transaction, ref position, out start))
                {
                    var isRead = content[1] == ModbusFrame.ReadFunction;
                    // A transparent converter whose adapter returns everything.
                    if (isRead && message.SequenceEqual(received.Skip(start).Take(position - start)))
                        continue;
                    _connection.Confirm(RouteKind.Translating);
                    IsConfirmed = true;
                    return content[1] >= 0x80 && (content[2] == PathUnavailable || content[2] == NoResponse) ? new byte[0] : ModbusTcp.ToFrame(content);
                }

                if (_clock.Elapsed >= limit)
                    return new byte[0];
            }
        }
    }
}

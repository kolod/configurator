using System;
using System.Linq;
using System.Threading;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Communication.Modbus
{
    /// <summary>Whether the adapter returns every request, as some RS-485 adapters do.</summary>
    internal enum EchoMode { Unknown, None, Echo }

    /// <summary>
    /// One request at a time with functions 03 and 06 (contracts/modbus-exchange.md, research R-2 to R-5). After a
    /// port error the port is released and every further request gives the same error.
    /// </summary>
    internal sealed class ModbusMaster : IDisposable
    {
        private const int MaxReceived = 1024;
        private const int RequestStartLength = 4; // address, function, register

        private static readonly TimeSpan WaitSlice = Milliseconds.ToTime(100);

        private readonly IByteChannel _channel;
        private readonly IClock _clock;
        private readonly FrameRecord _frames;
        private readonly int _address;
        private readonly int? _errorRegister;
        private readonly int _repetitions;
        private readonly double _byteMs;
        private readonly TimeSpan _timeout;
        private readonly TimeSpan _pause;
        private readonly byte[] _chunk = new byte[256];

        /// <summary>When the line was last used, as far as known.</summary>
        private TimeSpan _lastUse;

        private PortFailure _failure;

        // Answers to earlier attempts may still arrive.
        private byte[] _unanswered;
        private bool _isSlow;
        private bool _isUnansweredSecret;

        public ModbusMaster(IByteChannel channel, IClock clock, FrameRecord frames, ModbusRtuConnection connection,
            ModbusRtuSettings settings, SessionOptions options)
        {
            _channel = channel;
            _clock = clock;
            _frames = frames;
            _address = connection.Address;
            _errorRegister = settings.ErrorAnswer?.Register;
            _repetitions = options.Repetitions;
            _timeout = Milliseconds.ToTime(options.TimeoutMs ?? settings.TimeoutMs);
            var bitsPerByte = 9 + (connection.Frame.Parity == 'N' ? 0 : 1) + connection.Frame.StopBits;
            _byteMs = bitsPerByte * 1000.0 / connection.BaudRate;
            var silence = connection.BaudRate > 19200 ? 1.75 : 3.5 * 11 * 1000 / connection.BaudRate;
            _pause = Milliseconds.ToTime(Math.Max(silence, settings.PauseMs));
            _lastUse = clock.Elapsed;
        }

        public EchoMode Echo { get; private set; }

        /// <summary>Reads holding registers; an attempt without a valid answer is repeated.</summary>
        /// <param name="isSecret">The values must not appear in the record of frames.</param>
        public ExchangeResult Read(int register, int count, bool isSecret, CancellationToken token) =>
            Exchange(ModbusFrame.Read(_address, register, count), _repetitions, isSecret, token);

        /// <summary>Writes one holding register and is never repeated.</summary>
        /// <exception cref="InvalidOperationException">
        /// Nothing was read successfully yet: the correct answer equals the request, so an echo of the adapter would
        /// look like a successful write.
        /// </exception>
        internal ExchangeResult Write(int register, ushort value, bool isSecret, CancellationToken token)
        {
            if (_failure == null && Echo == EchoMode.Unknown)
                throw new InvalidOperationException("A write needs an answered read before it.");
            return Exchange(ModbusFrame.Write(_address, register, value), 0, isSecret, token);
        }

        public void Dispose() => _channel.Dispose();

        private ExchangeResult Exchange(byte[] request, int repetitions, bool isSecret, CancellationToken token)
        {
            if (_failure != null)
                return ExchangeResult.Failed(_failure);
            try
            {
                if (!Drain(request, token))
                    return ExchangeResult.Cancelled;
                ExchangeResult result = null;
                for (var attempt = 0; attempt <= repetitions; attempt++)
                {
                    if (!WaitForPause(token))
                        return ExchangeResult.Cancelled;
                    result = Attempt(request, isSecret);
                    if (result.IsAnswered)
                    {
                        _isSlow |= _unanswered != null;
                        return result;
                    }

                    _unanswered = request;
                    _isUnansweredSecret |= isSecret;
                }

                return result;
            }
            catch (PortException e)
            {
                _failure = e.Failure;
                _channel.Dispose();
                return ExchangeResult.Failed(_failure);
            }
        }

        /// <summary>
        /// Waits until a late answer to an earlier request can no longer be taken for the answer to this one: an
        /// answer to function 03 does not name its register. False when cancelled.
        /// </summary>
        private bool Drain(byte[] request, CancellationToken token)
        {
            // A late answer to the same read is still right.
            if (_unanswered == null || (request[1] == ModbusFrame.ReadFunction && request.SequenceEqual(_unanswered)))
                return true;
            var quietSince = _clock.Elapsed;
            var end = quietSince + Multiply(_timeout, 2 * (_repetitions + 2));
            while (_clock.Elapsed < end && _clock.Elapsed - quietSince < Multiply(_timeout, _isSlow ? 2 : 1))
            {
                if (token.IsCancellationRequested)
                    return false;
                var count = _channel.Read(_chunk);
                if (count == 0)
                    continue;
                // The device is slow, so answers to the repetitions may follow one timeout apart.
                _isSlow = true;
                quietSince = _lastUse = _clock.Elapsed;
                _frames.Add(_clock.Now, false, _chunk, count, _isUnansweredSecret ? 0 : count);
            }

            _unanswered = null;
            _isSlow = false;
            _isUnansweredSecret = false;
            return true;
        }

        /// <summary>The silent interval between frames, or the longer pause of the description. False when cancelled.</summary>
        private bool WaitForPause(CancellationToken token)
        {
            while (true)
            {
                if (token.IsCancellationRequested)
                    return false;
                var rest = _lastUse + _pause - _clock.Elapsed;
                if (rest <= TimeSpan.Zero)
                    return true;
                _clock.Wait(rest < WaitSlice ? rest : WaitSlice);
            }
        }

        private ExchangeResult Attempt(byte[] request, bool isSecret)
        {
            _channel.DiscardInput();
            _channel.Write(request);
            var isWrite = request[1] == ModbusFrame.WriteFunction;
            _frames.Add(_clock.Now, true, request, request.Length, isSecret && isWrite ? RequestStartLength : request.Length);

            // Windows takes the bytes at once; they are on the line for a while.
            _lastUse = _clock.Elapsed + GetLineTime(request.Length);
            var deadline = _lastUse + _timeout;
            var isExtended = false;
            var received = new byte[MaxReceived];
            var count = 0;
            var position = 0;
            ExchangeResult result = null;
            while (count < received.Length)
            {
                var added = _channel.Read(_chunk);
                if (added > 0)
                {
                    added = Math.Min(added, received.Length - count);
                    Array.Copy(_chunk, 0, received, count, added);
                    count += added;
                    _lastUse = _clock.Elapsed;
                    result = Judge(request, received, count, false, out position);
                    if (result != null)
                        break;
                }

                if (_clock.Elapsed < deadline)
                    continue;
                if (count == 0 || isExtended)
                    break;
                // The answer has begun in time; a long one at a low speed needs more time to arrive.
                isExtended = true;
                deadline += GetLineTime(request.Length + ModbusFrame.GetAnswerLength(request));
            }

            result = result ?? Judge(request, received, count, true, out position);
            if (count > 0)
                _frames.Add(_clock.Now, false, received, count, CountVisible(result, isSecret, isWrite, position, count));
            if (result != null)
                return result;
            return count == 0 || (Echo != EchoMode.None && FindEcho(request, received, count) == count)
                ? ExchangeResult.NoAnswer
                : ExchangeResult.Invalid(isSecret || _isUnansweredSecret ? null : received.Take(count).ToArray());
        }

        /// <summary>The answer in the received bytes, or null; finds out the echo mode.</summary>
        private ExchangeResult Judge(byte[] request, byte[] received, int count, bool isFinal, out int position)
        {
            position = 0;
            var echoEnd = Echo == EchoMode.None ? -1 : FindEcho(request, received, count);
            if (Echo == EchoMode.Echo && echoEnd < 0)
                return null;
            // The beginning of an echo must not be taken for something else.
            if (Echo == EchoMode.Unknown && echoEnd < 0 && !isFinal && count < request.Length && request.Take(count).SequenceEqual(received.Take(count)))
                return null;
            var result = ModbusFrame.FindAnswer(request, received, Math.Max(echoEnd, 0), count, _errorRegister, out position);
            if (result != null && Echo == EchoMode.Unknown)
            {
                if (echoEnd >= 0)
                    Echo = EchoMode.Echo;
                else if (position < request.Length / 2) // more bytes could be a damaged echo
                    Echo = EchoMode.None;
            }

            return result;
        }

        /// <summary>The position after the returned request, or -1.</summary>
        private static int FindEcho(byte[] request, byte[] received, int count)
        {
            for (var start = 0; start + request.Length <= count; start++)
            {
                var length = 0;
                while (length < request.Length && received[start + length] == request[length])
                    length++;
                if (length == request.Length)
                    return start + length;
            }

            return -1;
        }

        private int CountVisible(ExchangeResult result, bool isSecret, bool isWrite, int position, int count)
        {
            if (!isSecret && !_isUnansweredSecret)
                return count;
            // Where the secret begins is certain only in a valid answer without anything before it.
            if (result == null || position > 0 || _isUnansweredSecret)
                return 0;
            return result.Kind == ExchangeKind.Refused ? count : isWrite ? RequestStartLength : 3;
        }

        private TimeSpan GetLineTime(int bytes) => Milliseconds.ToTime(bytes * _byteMs);

        private static TimeSpan Multiply(TimeSpan time, int factor) => TimeSpan.FromTicks(time.Ticks * factor);
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Configurator.Core.Communication.Modbus;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Communication
{
    /// <summary>
    /// The only place with the times of a line: silence between frames, late answers, sending, and collecting until an
    /// answer is complete ("Passing on" in specs/004-modbus-router/contracts/router-exchange.md). The same class runs in the main program
    /// and in the router.
    /// </summary>
    internal sealed class SerialLine : ILine
    {
        private const int MaxReceived = 1024;

        /// <summary>For how many timeouts late answers are awaited at least, if they do not end.</summary>
        internal const int MinDrainFactor = 8;

        private static readonly TimeSpan WaitSlice = Milliseconds.ToTime(100);

        private readonly IByteChannel _channel;
        private readonly IClock _clock;
        private readonly TimeSpan _allowance;
        private readonly Action _renew;
        private readonly byte[] _chunk = new byte[256];

        /// <summary>The last request to each address whose answer did not come and may still arrive.</summary>
        private readonly Dictionary<byte, byte[]> _unanswered = new Dictionary<byte, byte[]>();

        private int _unansweredCount;
        private byte _lastAddress;
        private bool _isSlow;
        private double _byteMs;
        private TimeSpan _silence;

        /// <summary>When the line was last used, as far as known.</summary>
        private TimeSpan _lastUse;

        /// <param name="channel">Open with these settings; belongs to the line from now on.</param>
        /// <param name="allowance">For the way to the line and back, in addition to the time in which the device has to answer.</param>
        /// <param name="renew">Lets nothing arrive any more that is still under way to the channel; null if it cannot.</param>
        public SerialLine(IByteChannel channel, IClock clock, ModbusRtuConnection settings, TimeSpan allowance = default(TimeSpan), Action renew = null)
        {
            _allowance = allowance;
            _renew = renew;
            _channel = channel;
            _clock = clock;
            SetTimes(settings);
        }

        /// <summary>A serial port of this computer.</summary>
        /// <exception cref="PortException">The port cannot be opened or does not accept the settings.</exception>
        public static ILine Open(AdapterInfo adapter, ModbusRtuConnection settings) =>
            new SerialLine(Win32SerialPort.Open(adapter.Port, settings), SystemClock.Instance, settings);

        public void Configure(ModbusRtuConnection settings)
        {
            _channel.Configure(settings);
            Forget();
            SetTimes(settings);
        }

        public void Dispose() => _channel.Dispose();

        public LineResult Exchange(LineRequest request, CancellationToken token)
        {
            var late = new List<byte>();
            TimeSpan? lateAt = null;
            TimeSpan? sentAt = null;
            // The device that was asked before may only now begin to answer.
            if (request.Frame[0] != _lastAddress && _lastUse < _clock.Elapsed)
                _lastUse = _clock.Elapsed;
            _lastAddress = request.Frame[0];
            try
            {
                if (!Drain(request, late, ref lateAt, token) || !WaitForPause(request, token))
                    return new LineResult(token.IsCancellationRequested ? LineStatus.Withdrawn : LineStatus.TooLate, late: late.ToArray(), lateAt: lateAt);
                _channel.DiscardInput();
                _channel.Write(request.Frame);
                sentAt = _clock.Elapsed;
                var received = Collect(request, sentAt.Value, out var receivedAt, out var isComplete);
                NoteAnswer(request, isComplete);
                return new LineResult(LineStatus.Done, received, receivedAt, sentAt, late.ToArray(), lateAt);
            }
            catch (PortException e)
            {
                return new LineResult(LineStatus.PortFailed, sentAt: sentAt, late: late.ToArray(), lateAt: lateAt, failure: e.Failure);
            }
        }

        private void SetTimes(ModbusRtuConnection settings)
        {
            _byteMs = GetByteMs(settings);
            _silence = Milliseconds.ToTime(settings.BaudRate > 19200 ? 1.75 : 3.5 * 11 * 1000 / settings.BaudRate);
            _lastUse = _clock.Elapsed;
        }

        /// <summary>How long one byte takes on the line.</summary>
        internal static double GetByteMs(ModbusRtuConnection settings) =>
            (9 + (settings.Frame.Parity == 'N' ? 0 : 1) + settings.Frame.StopBits) * 1000.0 / settings.BaudRate;

        private void NoteAnswer(LineRequest request, bool isComplete)
        {
            if (isComplete)
            {
                // Earlier answers may follow one timeout apart.
                _isSlow |= _unanswered.ContainsKey(request.Frame[0]);
                return;
            }

            _unanswered[request.Frame[0]] = request.Frame;
            _unansweredCount++;
        }

        private void Forget()
        {
            _unanswered.Clear();
            _unansweredCount = 0;
            _isSlow = false;
        }

        /// <summary>
        /// Waits until a late answer to an earlier request can no longer be taken for the answer to this one: an
        /// answer to function 03 does not name its register, but its address. False when the frame must not be sent.
        /// </summary>
        private bool Drain(LineRequest request, List<byte> late, ref TimeSpan? lateAt, CancellationToken token)
        {
            // A late answer to the same read is still right.
            if (!_unanswered.TryGetValue(request.Frame[0], out var earlier) ||
                request.Frame[1] == ModbusFrame.ReadFunction && request.Frame.SequenceEqual(earlier))
                return CanSend(request, token);
            // Silence is needed nevertheless: some converters send an answer to every connection that they have at that moment.
            _renew?.Invoke();
            var timeout = request.Timeout + _allowance;
            var quietSince = _clock.Elapsed;
            var end = quietSince + Multiply(timeout, Math.Max(2 * (_unansweredCount + 1), MinDrainFactor));
            while (_clock.Elapsed < end && _clock.Elapsed - quietSince < Multiply(timeout, _isSlow ? 2 : 1))
            {
                if (!CanSend(request, token))
                    return false;
                var count = _channel.Read(_chunk);
                if (count == 0)
                    continue;
                // The device is slow, so answers to the repetitions may follow one timeout apart.
                _isSlow = true;
                quietSince = _lastUse = _clock.Elapsed;
                lateAt = _clock.Elapsed;
                late.AddRange(_chunk.Take(count));
            }

            Forget();
            return true;
        }

        /// <summary>The silent interval between frames, or the longer pause of the request. False when the frame must not be sent.</summary>
        private bool WaitForPause(LineRequest request, CancellationToken token)
        {
            var pause = request.Pause > _silence ? request.Pause : _silence;
            while (CanSend(request, token))
            {
                var rest = _lastUse + pause - _clock.Elapsed;
                if (rest <= TimeSpan.Zero)
                    return true;
                _clock.Wait(rest < WaitSlice ? rest : WaitSlice);
            }

            return false;
        }

        private bool CanSend(LineRequest request, CancellationToken token) =>
            !token.IsCancellationRequested && !(_clock.Elapsed > request.ValidUntil);

        private byte[] Collect(LineRequest request, TimeSpan sentAt, out TimeSpan? receivedAt, out bool isComplete)
        {
            // Windows takes the bytes at once; they are on the line for a while.
            _lastUse = sentAt + GetLineTime(request.Frame.Length);
            var deadline = _lastUse + request.Timeout + _allowance;
            var isExtended = false;
            var received = new byte[MaxReceived];
            var count = 0;
            receivedAt = null;
            isComplete = false;
            while (count < received.Length)
            {
                var added = _channel.Read(_chunk);
                if (added > 0)
                {
                    added = Math.Min(added, received.Length - count);
                    Array.Copy(_chunk, 0, received, count, added);
                    count += added;
                    receivedAt = _lastUse = _clock.Elapsed;
                    isComplete = IsComplete(request, received, count);
                    if (isComplete)
                        break;
                }

                if (_clock.Elapsed < deadline)
                    continue;
                if (count == 0 || isExtended)
                    break;
                // The answer has begun in time; a long one at a low speed needs more time to arrive.
                isExtended = true;
                deadline += GetLineTime(request.Frame.Length + request.AnswerLength);
            }

            return received.Take(count).ToArray();
        }

        /// <summary>Whether an answer has arrived; whether it is the right one is judged by the main program.</summary>
        internal static bool IsComplete(LineRequest request, byte[] received, int count)
        {
            var echoEnd = request.Echo == EchoMode.None ? -1 : ModbusFrame.FindEcho(request.Frame, received, count);
            if (echoEnd < 0 && request.Echo == EchoMode.Echo)
                return false;
            // The beginning of an echo must not be taken for something else.
            if (echoEnd < 0 && request.Echo == EchoMode.Unknown && count < request.Frame.Length && request.Frame.Take(count).SequenceEqual(received.Take(count)))
                return false;
            for (var start = Math.Max(echoEnd, 0); start < count; start++)
                if (ModbusFrame.IsAnswer(request.Frame, received, start, count - start, request.AnswerLength))
                    return true;
            return false;
        }

        private TimeSpan GetLineTime(int bytes) => Milliseconds.ToTime(bytes * _byteMs);

        private static TimeSpan Multiply(TimeSpan time, int factor) => TimeSpan.FromTicks(time.Ticks * factor);
    }
}

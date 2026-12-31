using System;
using System.Linq;
using System.Threading;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Communication
{
    /// <summary>Whether the adapter returns every request, as some RS-485 adapters do.</summary>
    internal enum EchoMode { Unknown, None, Echo }

    /// <summary>
    /// One request at a time (research R-2 to R-5 of feature 002): repeats reads, judges the answers and keeps the record. The times belong
    /// to the <see cref="ILine"/>. After a port error the line is released and every further request gives the same error.
    /// </summary>
    internal abstract class LineMaster : IDisposable
    {
        private readonly ILine _line;
        private readonly IClock _clock;
        private readonly FrameRecord _frames;
        private readonly LineProtocol _protocol;
        private readonly int _repetitions;
        private readonly TimeSpan _timeout;
        private readonly TimeSpan _pause;

        private PortFailure _failure;

        // Answers to earlier attempts may still arrive.
        private byte[] _unanswered;
        private bool _isUnansweredSecret;

        protected LineMaster(ILine line, IClock clock, FrameRecord frames, LineProtocol protocol, SerialSettings settings, SessionOptions options)
        {
            _line = line;
            _clock = clock;
            _frames = frames;
            _protocol = protocol;
            _repetitions = options.Repetitions;
            _timeout = Milliseconds.ToTime(options.TimeoutMs ?? settings.TimeoutMs);
            _pause = Milliseconds.ToTime(settings.PauseMs);
        }

        public EchoMode Echo { get; private set; }

        /// <summary>The length of the correct answer, or 0 if it is not known.</summary>
        protected abstract int GetAnswerLength(byte[] request);

        /// <summary>
        /// The first complete answer to the request, or null. Bytes before it are skipped, because switching the
        /// direction of the line often creates some.
        /// </summary>
        /// <param name="position">Where the answer starts.</param>
        protected abstract ExchangeResult FindAnswer(byte[] request, byte[] received, int start, int count, out int position);

        /// <summary>How many bytes there are before the values in a request to write and in its answer.</summary>
        protected abstract int WriteStartLength { get; }

        /// <summary>How many bytes there are before the values in the answer to a read.</summary>
        protected abstract int ReadStartLength { get; }

        /// <summary>Sends a request to read; an attempt without a valid answer is repeated.</summary>
        /// <param name="isSecret">The values must not appear in the record of frames.</param>
        protected ExchangeResult Read(byte[] request, bool isSecret, CancellationToken token) => Exchange(request, _repetitions, isSecret, token);

        /// <summary>Sends a request to write, which is never repeated.</summary>
        /// <exception cref="InvalidOperationException">
        /// Nothing was read successfully yet: the correct answer equals the request, so an echo of the adapter would
        /// look like a successful write.
        /// </exception>
        protected ExchangeResult Write(byte[] request, bool isSecret, CancellationToken token)
        {
            if (_failure == null && Echo == EchoMode.Unknown)
                throw new InvalidOperationException("A write needs an answered read before it.");
            return Exchange(request, 0, isSecret, token);
        }

        public void Dispose() => _line.Dispose();

        private ExchangeResult Exchange(byte[] request, int repetitions, bool isSecret, CancellationToken token)
        {
            if (_failure != null)
                return ExchangeResult.Failed(_failure);
            ExchangeResult result = null;
            for (var attempt = 0; attempt <= repetitions; attempt++)
            {
                result = Attempt(request, isSecret, token);
                if (result.IsAnswered || result.Kind == ExchangeKind.Cancelled || result.Kind == ExchangeKind.PortError)
                    return result;
                _unanswered = request;
                _isUnansweredSecret |= isSecret;
            }

            return result;
        }

        private ExchangeResult Attempt(byte[] request, bool isSecret, CancellationToken token)
        {
            var result = _line.Exchange(new LineRequest(request, Echo, _timeout, _pause, GetAnswerLength(request), protocol: _protocol), token);
            var isWrite = !_protocol.IsRead(request);
            Record(result.LateAt, false, result.Late, _isUnansweredSecret ? 0 : result.Late.Length);
            // Before another request the line takes late answers away; for the same read they are still right.
            if (result.SentAt != null && _unanswered != null && (isWrite || !request.SequenceEqual(_unanswered)))
            {
                _unanswered = null;
                _isUnansweredSecret = false;
            }

            Record(result.SentAt, true, request, isSecret && isWrite ? WriteStartLength : request.Length);
            switch (result.Status)
            {
                case LineStatus.Withdrawn:
                    return ExchangeResult.Cancelled;
                case LineStatus.TooLate:
                    return Fail(new PortFailure(PortFailureKind.ConnectionLost, 0));
                case LineStatus.PortFailed:
                    return Fail(result.Failure);
                default:
                    return Judge(request, result, isSecret, isWrite);
            }
        }

        private ExchangeResult Fail(PortFailure failure)
        {
            _failure = failure;
            _line.Dispose();
            return ExchangeResult.Failed(failure);
        }

        /// <summary>The answer in the received bytes; finds out the echo mode.</summary>
        private ExchangeResult Judge(byte[] request, LineResult line, bool isSecret, bool isWrite)
        {
            var received = line.Received;
            var count = received.Length;
            var echoEnd = Echo == EchoMode.None ? -1 : LineProtocol.FindEcho(request, received, count);
            var isEchoOnly = echoEnd == count && count > 0;
            ExchangeResult result = null;
            var position = 0;
            if (Echo != EchoMode.Echo || echoEnd >= 0)
                result = FindAnswer(request, received, Math.Max(echoEnd, 0), count, out position);
            if (result != null && Echo == EchoMode.Unknown)
            {
                if (echoEnd >= 0)
                    Echo = EchoMode.Echo;
                else if (position < request.Length / 2) // more bytes could be a damaged echo
                    Echo = EchoMode.None;
            }

            Record(line.ReceivedAt, false, received, CountVisible(result, isSecret, isWrite, position, count));
            if (result != null)
                return result;
            return count == 0 || isEchoOnly ? ExchangeResult.NoAnswer : ExchangeResult.Invalid(isSecret || _isUnansweredSecret ? null : received);
        }

        private int CountVisible(ExchangeResult result, bool isSecret, bool isWrite, int position, int count)
        {
            if (!isSecret && !_isUnansweredSecret)
                return count;
            // Where the secret begins is certain only in a valid answer without anything before it.
            if (result == null || position > 0 || _isUnansweredSecret)
                return 0;
            return result.Kind == ExchangeKind.Refused ? count : isWrite ? WriteStartLength : ReadStartLength;
        }

        /// <param name="at">When it was on the line; null if it was not.</param>
        private void Record(TimeSpan? at, bool isSent, byte[] bytes, int visible)
        {
            if (at != null)
                _frames.Add(_clock.Now - (_clock.Elapsed - at.Value), isSent, bytes, bytes.Length, visible);
        }
    }
}

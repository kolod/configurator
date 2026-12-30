using System;
using System.Threading;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Communication
{
    /// <summary>
    /// The way of a frame to a device and of the answer back: a serial port of this computer, or one behind a router or
    /// converter (specs/004-modbus-router/research.md, R-4). It does not know what the frames mean.
    /// </summary>
    internal interface ILine : IDisposable
    {
        /// <summary>Sends the frame at most once. A failure of the port is a result, so that what was received before is not lost.</summary>
        /// <param name="token">Has an effect only until the frame is sent.</param>
        LineResult Exchange(LineRequest request, CancellationToken token);

        /// <summary>Changes speed and frame, and forgets everything received so far.</summary>
        /// <exception cref="PortException">The adapter does not accept the settings.</exception>
        void Configure(SerialConnection settings);
    }

    /// <summary>One frame to send, and what a line has to know for collecting its answer.</summary>
    internal sealed class LineRequest
    {
        public const int MinLength = 4;
        public const int MaxLength = 256;

        /// <param name="pause">At least this much silence before the frame; the silence of 3.5 characters is kept in any case.</param>
        /// <param name="answerLength">The usual length of the answer, or 0 if it is not known.</param>
        /// <param name="validUntil">By the clock of the line; later the frame is not sent any more. Null: always valid.</param>
        /// <param name="protocol">Null for Modbus, the only one that a router passes on.</param>
        /// <exception cref="ArgumentException">Not a complete frame for exactly one device.</exception>
        public LineRequest(byte[] frame, EchoMode echo, TimeSpan timeout, TimeSpan pause, int answerLength, TimeSpan? validUntil = null,
            LineProtocol protocol = null)
        {
            Protocol = protocol ?? LineProtocol.Modbus;
            if (frame.Length < MinLength || frame.Length > MaxLength || !Protocol.IsRequest(frame))
                throw new ArgumentException("Not a frame for one device.", nameof(frame));
            Frame = frame;
            Echo = echo;
            Timeout = timeout;
            Pause = pause;
            AnswerLength = answerLength;
            ValidUntil = validUntil;
        }

        public byte[] Frame { get; }
        public EchoMode Echo { get; }

        /// <summary>From the moment when the frame has left the line until the answer begins.</summary>
        public TimeSpan Timeout { get; }

        public TimeSpan Pause { get; }
        public int AnswerLength { get; }
        public TimeSpan? ValidUntil { get; }
        public LineProtocol Protocol { get; }

        /// <summary>The address of the device in the frame.</summary>
        public byte Address => Protocol.GetAddress(Frame);
    }

    internal enum LineStatus
    {
        /// <summary>Sent, and whatever came back was collected.</summary>
        Done,

        /// <summary>Not sent, because its time was over.</summary>
        TooLate,

        /// <summary>Not sent, because it was withdrawn.</summary>
        Withdrawn,

        /// <summary>The port failed, before or after sending.</summary>
        PortFailed
    }

    /// <summary>What became of a <see cref="LineRequest"/>. The times are those of the clock of the main program.</summary>
    internal sealed class LineResult
    {
        private static readonly byte[] Nothing = new byte[0];

        public LineResult(LineStatus status, byte[] received = null, TimeSpan? receivedAt = null, TimeSpan? sentAt = null, byte[] late = null, TimeSpan? lateAt = null,
            PortFailure failure = null)
        {
            Status = status;
            Received = received ?? Nothing;
            ReceivedAt = receivedAt;
            SentAt = sentAt;
            Late = late ?? Nothing;
            LateAt = lateAt;
            Failure = failure;
        }

        public LineStatus Status { get; }

        /// <summary>Everything that came after the frame, perhaps with an echo; empty if there was nothing.</summary>
        public byte[] Received { get; }

        public TimeSpan? ReceivedAt { get; }

        /// <summary>Null if the frame was not sent, as far as known.</summary>
        public TimeSpan? SentAt { get; }

        /// <summary>What came before the frame was sent, as the answer to an earlier one.</summary>
        public byte[] Late { get; }

        public TimeSpan? LateAt { get; }

        /// <summary>Only with <see cref="LineStatus.PortFailed"/>.</summary>
        public PortFailure Failure { get; }
    }
}

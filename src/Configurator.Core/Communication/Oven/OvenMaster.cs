using System.Linq;
using System.Threading;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Communication.Oven
{
    /// <summary>Requests of the OVEN protocol (specs/005-oven-protocol/contracts/oven-exchange.md).</summary>
    internal sealed class OvenMaster : LineMaster
    {
        private readonly int _address;

        public OvenMaster(ILine line, IClock clock, FrameRecord frames, SerialConnection connection, SerialSettings settings, SessionOptions options)
            : base(line, clock, frames, LineProtocol.Oven, settings, options) => _address = connection.Address;

        protected override int WriteStartLength => OvenFrame.StartLength;
        protected override int ReadStartLength => OvenFrame.StartLength;

        /// <summary>Reads one parameter; an attempt without a valid answer is repeated.</summary>
        /// <param name="isSecret">The value must not appear in the record of frames.</param>
        public ExchangeResult Read(OvenAddress address, bool isSecret, CancellationToken token) => Read(Create(address, true, new byte[0]), isSecret, token);

        /// <summary>Writes one parameter and is never repeated.</summary>
        /// <exception cref="System.InvalidOperationException">Nothing was read successfully yet, see <see cref="LineMaster.Write"/>.</exception>
        internal ExchangeResult Write(OvenAddress address, byte[] data, bool isSecret, CancellationToken token) =>
            Write(Create(address, false, data), isSecret, token);

        /// <summary>An address beyond the last one must not become that of another device.</summary>
        private byte[] Create(OvenAddress address, bool isRead, byte[] data) =>
            new OvenFrame(checked((byte)(_address + address.Index)), address.Code, isRead, data).ToBytes();

        protected override int GetAnswerLength(byte[] request)
        {
            var frame = OvenFrame.TryRead(request, 0, request.Length);
            return frame.IsRead ? OvenFrame.GetLength(OvenFrame.MaxData) : request.Length;
        }

        protected override ExchangeResult FindAnswer(byte[] request, byte[] received, int start, int count, out int position)
        {
            var sent = OvenFrame.TryRead(request, 0, request.Length);
            for (position = start; position < count; position++)
            {
                var answer = OvenFrame.TryRead(received, position, count - position);
                if (answer == null || !OvenLineProtocol.IsAnswer(sent, answer))
                    continue;
                if (answer.Code != sent.Code)
                    return answer.Data.Length == 0 ? null : ExchangeResult.Refused(answer.Data[0], false);
                if (sent.IsRead)
                    return ExchangeResult.SuccessWith(answer.Data);
                // The acknowledgement repeats what was written.
                return answer.Data.SequenceEqual(sent.Data) ? ExchangeResult.Success(null) : null;
            }

            return null;
        }
    }
}

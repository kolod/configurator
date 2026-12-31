using System.Collections.Generic;
using Configurator.Core.Communication.Ports;

namespace Configurator.Core.Communication
{
    public enum ExchangeKind
    {
        Success,

        /// <summary>The device answered that it does not carry out the request.</summary>
        Refused,
        NoAnswer,

        /// <summary>Something arrived, but no answer to the request.</summary>
        InvalidAnswer,
        PortError,
        Cancelled
    }

    /// <summary>The result of one request, including its repetitions.</summary>
    public sealed class ExchangeResult
    {
        private static readonly ushort[] NoRegisters = new ushort[0];
        private static readonly byte[] NoData = new byte[0];

        internal static readonly ExchangeResult NoAnswer = new ExchangeResult(ExchangeKind.NoAnswer);
        internal static readonly ExchangeResult Cancelled = new ExchangeResult(ExchangeKind.Cancelled);

        private ExchangeResult(ExchangeKind kind, IReadOnlyList<ushort> registers = null, int? code = null,
            bool isDescribedCode = false, IReadOnlyList<byte> answer = null, PortFailure portFailure = null, IReadOnlyList<byte> data = null)
        {
            Kind = kind;
            Registers = registers ?? NoRegisters;
            Data = data ?? NoData;
            Code = code;
            IsDescribedCode = isDescribedCode;
            Answer = answer;
            PortFailure = portFailure;
        }

        public ExchangeKind Kind { get; }

        /// <summary>The registers that were read, or the coils as 0 and 1; empty unless a read over Modbus succeeded.</summary>
        public IReadOnlyList<ushort> Registers { get; }

        /// <summary>The bytes of the value that was read; empty unless a read over a protocol without registers succeeded.</summary>
        internal IReadOnlyList<byte> Data { get; }

        /// <summary>The code of a refusal, otherwise null.</summary>
        public int? Code { get; }

        /// <summary>The code is one of "errorAnswer" in the description and not of a Modbus exception.</summary>
        public bool IsDescribedCode { get; }

        /// <summary>The bytes of an invalid answer; null otherwise and for secret values.</summary>
        public IReadOnlyList<byte> Answer { get; }

        /// <summary>Only for <see cref="ExchangeKind.PortError"/>.</summary>
        public PortFailure PortFailure { get; }

        /// <summary>The device is there and understood the request.</summary>
        internal bool IsAnswered => Kind == ExchangeKind.Success || Kind == ExchangeKind.Refused;

        internal static ExchangeResult Success(ushort[] registers) => new ExchangeResult(ExchangeKind.Success, registers);

        internal static ExchangeResult SuccessWith(byte[] data) => new ExchangeResult(ExchangeKind.Success, data: data);

        internal static ExchangeResult Refused(int code, bool isDescribedCode) =>
            new ExchangeResult(ExchangeKind.Refused, code: code, isDescribedCode: isDescribedCode);

        internal static ExchangeResult Invalid(byte[] answer) => new ExchangeResult(ExchangeKind.InvalidAnswer, answer: answer);
        internal static ExchangeResult Failed(PortFailure failure) => new ExchangeResult(ExchangeKind.PortError, portFailure: failure);
    }
}

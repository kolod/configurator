using System;

namespace Configurator.Core.Communication
{
    /// <summary>How patient a session is.</summary>
    public sealed class SessionOptions
    {
        public const int MinTimeoutMs = 50;
        public const int MaxTimeoutMs = 60000;
        public const int MaxRepetitions = 10;

        public static readonly SessionOptions Default = new SessionOptions();

        /// <param name="timeoutMs">The longest wait for an answer; null for the value of the description.</param>
        /// <param name="repetitions">How often a read without a valid answer is repeated. Writes are never repeated.</param>
        public SessionOptions(int? timeoutMs = null, int repetitions = 2)
        {
            if (timeoutMs < MinTimeoutMs || timeoutMs > MaxTimeoutMs)
                throw new ArgumentOutOfRangeException(nameof(timeoutMs));
            if (repetitions < 0 || repetitions > MaxRepetitions)
                throw new ArgumentOutOfRangeException(nameof(repetitions));
            TimeoutMs = timeoutMs;
            Repetitions = repetitions;
        }

        public int? TimeoutMs { get; }
        public int Repetitions { get; }
    }
}

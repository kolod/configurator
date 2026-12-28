using System.Collections.Generic;

namespace Configurator.Core.Problems
{
    /// <summary>The value, or null when there are errors, together with all problems found.</summary>
    public sealed class ReadResult<T> where T : class
    {
        public ReadResult(T value, IReadOnlyList<Problem> problems)
        {
            Value = value;
            Problems = problems;
        }

        public T Value { get; }
        public IReadOnlyList<Problem> Problems { get; }
        public bool Succeeded => Value != null;
    }
}

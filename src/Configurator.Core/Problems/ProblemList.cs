using System.Collections.Generic;

namespace Configurator.Core.Problems
{
    /// <summary>Collects the problems of one file; the number is limited, the presence of errors is not lost.</summary>
    public sealed class ProblemList
    {
        public const int MaxItems = 200;

        private readonly List<Problem> _items = new List<Problem>();

        public ProblemList(string file) => File = file;

        public string File { get; }
        public IReadOnlyList<Problem> Items => _items;
        public bool HasErrors => ErrorCount > 0;

        /// <summary>All errors, including those beyond <see cref="MaxItems"/>.</summary>
        public int ErrorCount { get; private set; }

        public void Add(Severity severity, ProblemCode code, int? line, int? column, string subject,
            params object[] arguments)
        {
            if (severity == Severity.Error)
                ErrorCount++;
            if (_items.Count < MaxItems)
                _items.Add(new Problem(severity, code, File, line, column, subject, arguments));
        }
    }
}

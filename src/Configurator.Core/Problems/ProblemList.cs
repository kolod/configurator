using System;
using System.Collections.Generic;
using System.Linq;

namespace Configurator.Core.Problems
{
    /// <summary>
    /// Collects the problems of one file; the number is limited, the presence of errors is not lost. A mistake
    /// that many subparameters inherit is listed once, for the first of them.
    /// </summary>
    public sealed class ProblemList
    {
        public const int MaxItems = 200;

        private readonly List<Problem> _items = new List<Problem>();
        private readonly Dictionary<Tuple<ProblemCode, int, int?>, List<object[]>> _known =
            new Dictionary<Tuple<ProblemCode, int, int?>, List<object[]>>();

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
            if (_items.Count < MaxItems && (line == null || IsNew(code, line.Value, column, arguments)))
                _items.Add(new Problem(severity, code, File, line, column, subject, arguments));
        }

        private bool IsNew(ProblemCode code, int line, int? column, object[] arguments)
        {
            var place = Tuple.Create(code, line, column);
            if (!_known.TryGetValue(place, out var known))
                _known.Add(place, known = new List<object[]>());
            if (known.Any(k => k.Length == arguments.Length && k.Zip(arguments, AreSame).All(same => same)))
                return false;
            known.Add(arguments);
            return true;
        }

        private static bool AreSame(object first, object second) =>
            Equals(first, second) || (!(first is string) && first?.ToString() == second?.ToString());
    }
}

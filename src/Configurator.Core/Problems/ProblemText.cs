using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Configurator.Core.Resources;

namespace Configurator.Core.Problems
{
    /// <summary>Localized messages for problems, from the tables embedded in the assembly.</summary>
    public static class ProblemText
    {
        public static IReadOnlyList<string> Languages => TextTables.Languages;

        /// <summary>The contract spelling of a code, e.g. "unknown-field".</summary>
        public static string KeyOf(ProblemCode code) =>
            Regex.Replace(code.ToString(), "(?<!^)([A-Z])", "-$1").ToLowerInvariant();

        public static string KeyOf(Term term) => "Term_" + term;

        /// <summary>The message without the position. Unknown languages give English.</summary>
        public static string Get(Problem problem, string language)
        {
            var table = GetTable(language);
            // A short list of arguments must not make a message fail, so it is padded.
            var arguments = problem.Arguments
                .Select(a => a is Term term ? table[KeyOf(term)] : Convert.ToString(a, CultureInfo.InvariantCulture))
                .Concat(Enumerable.Repeat("?", 4))
                .ToArray<object>();
            return string.Format(CultureInfo.InvariantCulture, table[KeyOf(problem.Code)], arguments);
        }

        /// <summary>One line with file, position, subject and message.</summary>
        public static string Format(Problem problem, string language)
        {
            var position = problem.Line == null ? "" : $"({problem.Line},{problem.Column})";
            var subject = problem.Subject == null ? "" : problem.Subject + ": ";
            return $"{problem.File}{position}: {KeyOf(problem.Code)}: {subject}{Get(problem, language)}";
        }

        internal static IReadOnlyDictionary<string, string> GetTable(string language) =>
            TextTables.Get(TextTables.Messages, language);
    }
}

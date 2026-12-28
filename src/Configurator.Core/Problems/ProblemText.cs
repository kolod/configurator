using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Resources;
using System.Text.RegularExpressions;

namespace Configurator.Core.Problems
{
    /// <summary>Localized messages for problems, from the tables embedded in the assembly.</summary>
    public static class ProblemText
    {
        private const string Default = "en";

        private static readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> Tables =
            new ConcurrentDictionary<string, IReadOnlyDictionary<string, string>>();

        public static IReadOnlyList<string> Languages { get; } = new[] { "en", "uk", "de", "fr", "es", "ja" };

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

        internal static IReadOnlyDictionary<string, string> GetTable(string language)
        {
            var code = (language ?? Default).Split('-')[0].ToLowerInvariant();
            return Tables.GetOrAdd(Languages.Contains(code) ? code : Default, Load);
        }

        private static IReadOnlyDictionary<string, string> Load(string language)
        {
            var assembly = typeof(ProblemText).Assembly;
            using (var stream = assembly.GetManifestResourceStream($"Configurator.Messages.{language}.resources"))
            using (var reader = new ResourceReader(stream))
                return reader.Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string)e.Value);
        }
    }
}

using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Configurator.Core.Problems;
using Configurator.Core.Text;

namespace Configurator.Core.Descriptions
{
    internal static class LocalizedTextReader
    {
        private static readonly Regex Language = new Regex("^[a-z]{2,3}(-[A-Za-z0-9]{2,8})*$", RegexOptions.CultureInvariant);

        public static LocalizedText Read(TextNode node, string name, ProblemList problems, string subject)
        {
            if (node.Kind == NodeKind.Scalar)
                return new LocalizedText(node.Value);

            var fields = NodeFields.Open(node, problems, subject, name);
            if (fields == null)
                return null;

            var texts = new List<KeyValuePair<string, string>>();
            foreach (var entry in node.Entries)
            {
                if (!Language.IsMatch(entry.Key.Value))
                {
                    fields.Report(ProblemCode.UnknownField, entry.Key, entry.Key.Value);
                    continue;
                }

                var value = fields.Text(entry.Key.Value);
                if (value != null)
                    texts.Add(new KeyValuePair<string, string>(entry.Key.Value, value));
            }

            if (node.Entries.Count == 0)
                fields.Report(ProblemCode.MissingField, node, name);
            else if (node.Entries.All(e => e.Key.Value != "en"))
                problems.Add(Severity.Warning, ProblemCode.MissingEnglish, node.Line, node.Column, subject, name);
            return texts.Count == 0 ? null : new LocalizedText(texts);
        }
    }
}

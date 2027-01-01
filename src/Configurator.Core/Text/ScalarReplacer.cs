using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Configurator.Core.Text
{
    /// <summary>Takes single values out of the text of a YAML file that was read without mistakes, and leaves everything else as it is.</summary>
    internal static class ScalarReplacer
    {
        /// <param name="places">Lines and columns of values, from 1. Of a mapping every value is replaced.</param>
        public static string Replace(string text, ISet<(int Line, int Column)> places, string replacement)
        {
            var ranges = new List<(int Start, int End)>();
            var missing = new HashSet<(int, int)>(places);
            var parser = new Parser(new Scanner(new StringReader(text)));
            // Within a mapping that is to be replaced: how deep, and whether the next one at this depth is a name.
            var depth = 0;
            var isName = false;
            while (parser.MoveNext())
            {
                var start = parser.Current.Start;
                var place = ((int)start.Line, (int)start.Column);
                if (depth == 0)
                {
                    if (!(parser.Current is NodeEvent) || !missing.Contains(place) || parser.Current is SequenceStart)
                        continue;
                    missing.Remove(place);
                    if (parser.Current is MappingStart)
                        (depth, isName) = (1, true);
                    else
                        ranges.Add(((int)start.Index, (int)parser.Current.End.Index));
                }
                else if (parser.Current is MappingStart || parser.Current is SequenceStart)
                    depth++;
                else if (parser.Current is MappingEnd || parser.Current is SequenceEnd)
                    (depth, isName) = (depth - 1, true);
                else if (parser.Current is Scalar)
                {
                    if (depth > 1 || !isName)
                        ranges.Add(((int)start.Index, (int)parser.Current.End.Index));
                    isName = depth == 1 && !isName;
                }
            }

            if (missing.Count > 0)
                throw new InvalidOperationException("A value was not found in the text.");
            var result = new StringBuilder();
            var at = 0;
            foreach (var (from, to) in ranges.OrderBy(r => r.Start))
            {
                result.Append(text, at, from - at).Append(replacement);
                at = to;
            }

            return result.Append(text, at, text.Length - at).ToString();
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Configurator.Core.Problems;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Configurator.Core.Text
{
    /// <summary>
    /// Builds a node tree from YAML events (research R-1). Never creates .NET types from the file, and turns
    /// every parser failure into a problem with a position.
    /// </summary>
    internal sealed class YamlNodeReader
    {
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        private readonly ProblemList _problems;
        private readonly Parser _parser;
        private readonly string _text;
        private int _line = 1;
        private int _column = 1;
        private int _depth;

        private YamlNodeReader(string text, ProblemList problems)
        {
            _problems = problems;
            _text = text;
            _parser = new Parser(new Scanner(new StringReader(text)));
        }

        /// <summary>The root node, or null when the file cannot be read at all.</summary>
        public static TextNode Read(byte[] content, ProblemList problems)
        {
            if (content.Length > ReadLimits.MaxFileBytes)
            {
                problems.Add(Severity.Error, ProblemCode.LimitExceeded, null, null, null, Term.FileSize,
                    ReadLimits.MaxFileBytes);
                return null;
            }

            string text;
            try
            {
                text = StrictUtf8.GetString(content);
            }
            catch (DecoderFallbackException)
            {
                problems.Add(Severity.Error, ProblemCode.Syntax, 1, 1, null, Term.InvalidUtf8);
                return null;
            }

            return new YamlNodeReader(text.TrimStart('\uFEFF'), problems).ReadDocument();
        }

        private TextNode ReadDocument()
        {
            try
            {
                while (Next() is StreamStart || _parser.Current is DocumentStart)
                {
                }

                if (_parser.Current == null || _parser.Current is StreamEnd)
                    throw new ReadStoppedException(ProblemCode.Syntax, Term.EmptyFile);

                var root = ReadNode();
                if (root.IsEmpty)
                    throw new ReadStoppedException(ProblemCode.Syntax, Term.EmptyFile);

                while (Next() != null)
                {
                    if (_parser.Current is DocumentStart)
                        throw new ReadStoppedException(ProblemCode.Syntax, Term.SeveralDocuments);
                }

                return root;
            }
            catch (ReadStoppedException e)
            {
                _problems.Add(Severity.Error, e.Code, _line, _column, null, e.Arguments);
            }
            catch (YamlException e)
            {
                ReportSyntax(e);
            }
            catch (Exception e) when (!(e is OutOfMemoryException))
            {
                // The parser reports some errors, such as an unclosed bracket, with exceptions of other types.
                _problems.Add(Severity.Error, ProblemCode.Syntax, _line, _column, null, Term.InvalidSyntax);
            }

            return null;
        }

        /// <summary>
        /// The parser places some errors at the start of the block they are in, and never earlier than the last
        /// good event. A tab in the indentation is the most frequent mistake, so it is named and located.
        /// </summary>
        private void ReportSyntax(YamlException e)
        {
            var tabLine = FindTabIndentation((int)e.End.Line);
            if (tabLine != null)
                _problems.Add(Severity.Error, ProblemCode.Syntax, tabLine, 1, null, Term.TabIndentation);
            else if (e.Start.Line < _line)
                _problems.Add(Severity.Error, ProblemCode.Syntax, _line, _column, null, Term.InvalidSyntax);
            else
                _problems.Add(Severity.Error, ProblemCode.Syntax, (int)e.Start.Line, (int)e.Start.Column, null,
                    Term.InvalidSyntax);
        }

        /// <summary>
        /// A line indented with a tab after the last good event: up to the end of the error, or the next line
        /// that has content.
        /// </summary>
        private int? FindTabIndentation(int errorEnd)
        {
            using (var reader = new StringReader(_text))
            {
                string line;
                for (var number = 1; (line = reader.ReadLine()) != null; number++)
                {
                    var content = line.TrimStart(' ', '\t');
                    if (number <= _line || content.Length == 0 || content[0] == '#')
                        continue;
                    if (line.IndexOf('\t', 0, line.Length - content.Length) >= 0)
                        return number;
                    if (number >= errorEnd)
                        return null;
                }
            }

            return null;
        }

        private ParsingEvent Next()
        {
            if (!_parser.MoveNext())
                return null;
            _line = (int)_parser.Current.Start.Line;
            _column = (int)_parser.Current.Start.Column;
            return _parser.Current;
        }

        private TextNode ReadNode()
        {
            if (_parser.Current is AnchorAlias)
            {
                Forbid(Term.Alias);
                return new TextNode(NodeKind.Broken, _line, _column);
            }

            if (_parser.Current is NodeEvent node)
            {
                if (!node.Anchor.IsEmpty)
                    Forbid(Term.Anchor);
                if (!node.Tag.IsEmpty)
                    Forbid(Term.Tag);
            }

            switch (_parser.Current)
            {
                case Scalar scalar:
                    return new TextNode(NodeKind.Scalar, _line, _column, scalar.Value,
                        scalar.Style != ScalarStyle.Plain, isDoubleQuoted: scalar.Style == ScalarStyle.DoubleQuoted);
                case SequenceStart start:
                    return ReadSequence(start.Style == SequenceStyle.Flow);
                case MappingStart start:
                    return ReadMapping(start.Style == MappingStyle.Flow);
                default:
                    throw new ReadStoppedException(ProblemCode.Syntax, Term.InvalidSyntax);
            }
        }

        private TextNode ReadSequence(bool isFlow)
        {
            Enter();
            var result = new TextNode(NodeKind.Sequence, _line, _column, isFlow: isFlow);
            while (!(Next() is SequenceEnd))
                result.Items.Add(ReadNode());
            _depth--;
            return result;
        }

        private TextNode ReadMapping(bool isFlow)
        {
            Enter();
            var result = new TextNode(NodeKind.Mapping, _line, _column, isFlow: isFlow);
            var names = new HashSet<string>(StringComparer.Ordinal);
            while (!(Next() is MappingEnd))
            {
                var key = ReadNode();
                Next();
                var value = ReadNode();
                if (key.Kind == NodeKind.Broken)
                    continue;
                if (key.Kind != NodeKind.Scalar)
                    _problems.Add(Severity.Error, ProblemCode.WrongType, key.Line, key.Column, null, "?", Term.Name);
                else if (!names.Add(key.Value))
                    _problems.Add(Severity.Error, ProblemCode.Duplicate, key.Line, key.Column, null, key.Value);
                else
                    result.Entries.Add(new KeyValuePair<TextNode, TextNode>(key, value));
            }

            _depth--;
            return result;
        }

        private void Enter()
        {
            if (++_depth > ReadLimits.MaxNesting)
                throw new ReadStoppedException(ProblemCode.LimitExceeded, Term.Nesting, ReadLimits.MaxNesting);
        }

        private void Forbid(Term what) =>
            _problems.Add(Severity.Error, ProblemCode.ForbiddenYaml, _line, _column, null, what);

        private sealed class ReadStoppedException : Exception
        {
            public ReadStoppedException(ProblemCode code, params object[] arguments)
            {
                Code = code;
                Arguments = arguments;
            }

            public ProblemCode Code { get; }
            public object[] Arguments { get; }
        }
    }
}

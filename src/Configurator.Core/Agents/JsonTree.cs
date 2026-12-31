using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Configurator.Core.Agents
{
    internal enum JsonKind { Null, Boolean, Number, Text, List, Object }

    /// <summary>
    /// A value of JSON, read from an agent or made for one (research R-9). New ones are objects, to which members are added.
    /// </summary>
    internal sealed class JsonTree : IEnumerable<KeyValuePair<string, JsonTree>>
    {
        public const int MaxBytes = 4 * 1024 * 1024;
        public const int MaxDepth = 32;

        /// <summary>With all lists and objects.</summary>
        public const int MaxValues = 20000;

        public static readonly JsonTree Null = new JsonTree(JsonKind.Null, "null");

        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly Regex Number = new Regex(@"\G-?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][+-]?[0-9]+)?", RegexOptions.CultureInvariant);

        private readonly List<KeyValuePair<string, JsonTree>> _members = new List<KeyValuePair<string, JsonTree>>();
        private readonly List<JsonTree> _items = new List<JsonTree>();

        public JsonTree() : this(JsonKind.Object, null)
        {
        }

        private JsonTree(JsonKind kind, string text) => (Kind, Text) = (kind, text);

        public JsonKind Kind { get; }

        /// <summary>Of a text; of a number or a truth value as it stands in JSON; null for lists and objects.</summary>
        public string Text { get; }

        public bool IsTrue => Kind == JsonKind.Boolean && Text == "true";
        public IReadOnlyList<JsonTree> Items => _items;
        public IReadOnlyList<KeyValuePair<string, JsonTree>> Members => _members;

        /// <summary>Null if there is no such member, or this is no object.</summary>
        public JsonTree this[string name] => _members.Where(m => m.Key == name).Select(m => m.Value).FirstOrDefault();

        public static JsonTree Of(string text) => text == null ? Null : new JsonTree(JsonKind.Text, text);
        public static JsonTree Of(bool value) => new JsonTree(JsonKind.Boolean, value ? "true" : "false");
        public static JsonTree Of(long value) => new JsonTree(JsonKind.Number, value.ToString(CultureInfo.InvariantCulture));
        public static JsonTree Of(double value) => new JsonTree(JsonKind.Number, value.ToString("R", CultureInfo.InvariantCulture));
        public static JsonTree List(IEnumerable<string> texts) => List(texts.Select(Of));

        public static JsonTree List(IEnumerable<JsonTree> items)
        {
            var result = new JsonTree(JsonKind.List, null);
            result._items.AddRange(items);
            return result;
        }

        public void Add(string name, JsonTree value) => _members.Add(new KeyValuePair<string, JsonTree>(name, value ?? Null));
        public void Add(string name, string value) => Add(name, Of(value));
        public void Add(string name, bool value) => Add(name, Of(value));
        public void Add(string name, long value) => Add(name, Of(value));
        public void Add(string name, double value) => Add(name, Of(value));

        /// <summary>Compact, without line breaks.</summary>
        public override string ToString() => JsonText.Write(this);

        public IEnumerator<KeyValuePair<string, JsonTree>> GetEnumerator() => _members.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        /// <exception cref="FormatException">It is not JSON in UTF-8, has a name twice in one object, or is beyond a limit.</exception>
        public static JsonTree Parse(byte[] bytes)
        {
            if (bytes.Length > MaxBytes)
                throw new FormatException("The text is too long.");
            string text;
            try
            {
                text = Utf8.GetString(bytes);
            }
            catch (ArgumentException e)
            {
                throw new FormatException("This is not UTF-8.", e);
            }

            return new Reader(text).Read();
        }

        /// <summary>
        /// Strict as RFC 8259. The reader of the class library accepts, for example, an object without its end and a text behind the value, so an
        /// agent could mean something else than what is done.
        /// </summary>
        private sealed class Reader
        {
            private const string Escapes = "\"\\/bfnrt";
            private const string Escaped = "\"\\/\b\f\n\r\t";

            private readonly string _text;
            private int _at;
            private int _count;

            public Reader(string text) => _text = text;

            /// <summary>'\0' at the end; as a sign it is not permitted outside of texts either.</summary>
            private char Next => _at < _text.Length ? _text[_at] : '\0';

            public JsonTree Read()
            {
                var result = ReadValue(1);
                return _at == _text.Length ? result : throw Fail();
            }

            private static FormatException Fail(string message = "This is not JSON.") => new FormatException(message);

            private JsonTree ReadValue(int depth)
            {
                if (++_count > MaxValues)
                    throw Fail("There are too many values.");
                SkipSpace();
                JsonTree result;
                switch (Next)
                {
                    case '{':
                    case '[':
                        if (depth > MaxDepth)
                            throw Fail("The value is too deep.");
                        result = Next == '{' ? ReadObject(depth) : ReadList(depth);
                        break;
                    case '"':
                        result = Of(ReadText());
                        break;
                    case 't':
                        result = ReadWord("true", Of(true));
                        break;
                    case 'f':
                        result = ReadWord("false", Of(false));
                        break;
                    case 'n':
                        result = ReadWord("null", Null);
                        break;
                    default:
                        var number = Number.Match(_text, _at);
                        if (!number.Success)
                            throw Fail();
                        _at += number.Length;
                        result = new JsonTree(JsonKind.Number, number.Value);
                        break;
                }

                SkipSpace();
                return result;
            }

            private JsonTree ReadObject(int depth)
            {
                var result = new JsonTree();
                var names = new HashSet<string>();
                _at++;
                SkipSpace();
                if (Skip('}'))
                    return result;
                do
                {
                    SkipSpace();
                    var name = Next == '"' ? ReadText() : throw Fail();
                    if (!names.Add(name))
                        throw Fail("A name occurs twice.");
                    SkipSpace();
                    if (!Skip(':'))
                        throw Fail();
                    result.Add(name, ReadValue(depth + 1));
                }
                while (Skip(','));

                return Skip('}') ? result : throw Fail();
            }

            private JsonTree ReadList(int depth)
            {
                var result = List(new JsonTree[0]);
                _at++;
                SkipSpace();
                if (Skip(']'))
                    return result;
                do
                    result._items.Add(ReadValue(depth + 1));
                while (Skip(','));

                return Skip(']') ? result : throw Fail();
            }

            private JsonTree ReadWord(string word, JsonTree value)
            {
                if (string.CompareOrdinal(_text, _at, word, 0, word.Length) != 0)
                    throw Fail();
                _at += word.Length;
                return value;
            }

            private string ReadText()
            {
                var result = new StringBuilder();
                for (_at++; !Skip('"'); _at++)
                {
                    if (Next < ' ')
                        throw Fail(); // also at the end
                    if (Next != '\\')
                    {
                        result.Append(Next);
                        continue;
                    }

                    _at++;
                    var escape = Escapes.IndexOf(Next);
                    if (escape >= 0)
                        result.Append(Escaped[escape]);
                    else if (Next == 'u' && _at + 4 < _text.Length &&
                             ushort.TryParse(_text.Substring(_at + 1, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code))
                    {
                        result.Append((char)code);
                        _at += 4;
                    }
                    else
                        throw Fail();
                }

                return result.ToString();
            }

            private bool Skip(char sign)
            {
                if (Next != sign)
                    return false;
                _at++;
                return true;
            }

            private void SkipSpace()
            {
                while (Next == ' ' || Next == '\t' || Next == '\r' || Next == '\n')
                    _at++;
            }
        }
    }
}

using System;
using System.Globalization;
using System.Text;

namespace Configurator.Core.Text
{
    /// <summary>
    /// Writes strict JSON objects with one value per line. Line ends are CR LF, because Notepad before
    /// Windows 10 shows nothing else as a line end.
    /// </summary>
    internal sealed class JsonWriter
    {
        private readonly StringBuilder _text = new StringBuilder("{");
        private int _depth = 1;
        private bool _hasContent;

        public void BeginObject(string name)
        {
            WriteName(name);
            _text.Append('{');
            _depth++;
            _hasContent = false;
        }

        public void EndObject()
        {
            _depth--;
            if (_hasContent)
                NewLine();
            _text.Append('}');
            _hasContent = true;
        }

        /// <summary>A text, or null.</summary>
        public void Write(string name, string value) => WriteLiteral(name, value == null ? "null" : Quote(value));

        public void Write(string name, long value) => WriteLiteral(name, value.ToString(CultureInfo.InvariantCulture));

        public void Write(string name, bool value) => WriteLiteral(name, value ? "true" : "false");

        /// <summary>A value that is already JSON.</summary>
        public void WriteLiteral(string name, string json)
        {
            WriteName(name);
            _text.Append(json);
        }

        /// <summary>Closes the outer object and returns the file.</summary>
        public byte[] Finish()
        {
            EndObject();
            if (_depth != 0)
                throw new InvalidOperationException("An object is not closed.");
            return new UTF8Encoding(false, true).GetBytes(_text.Append("\r\n").ToString());
        }

        private void WriteName(string name)
        {
            if (_hasContent)
                _text.Append(',');
            _hasContent = true;
            NewLine();
            _text.Append(Quote(name)).Append(": ");
        }

        private void NewLine() => _text.Append("\r\n").Append(' ', _depth * 2);

        /// <summary>
        /// Besides what JSON requires, escapes what the YAML parser treats as a line break or refuses. Half of a
        /// surrogate pair is not a character and cannot be read back even as an escape, so it becomes U+FFFD
        /// (research R-2); device values with such text are refused before, see <see cref="Values.RawValue.Fits"/>.
        /// </summary>
        internal static string Quote(string value)
        {
            var result = new StringBuilder("\"", value.Length + 2);
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (c == '"' || c == '\\')
                    result.Append('\\').Append(c);
                else if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
                    result.Append(c).Append(value[++i]);
                else if (char.IsSurrogate(c))
                    result.Append('\uFFFD');
                else if (char.IsControl(c) || c == '\u2028' || c == '\u2029' || c == '\uFEFF' || c >= '\uFFFE')
                    result.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                else
                    result.Append(c);
            }

            return result.Append('"').ToString();
        }
    }
}

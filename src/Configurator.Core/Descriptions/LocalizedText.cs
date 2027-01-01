using System;
using System.Collections.Generic;
using System.Linq;

namespace Configurator.Core.Descriptions
{
    /// <summary>One text for all languages, or texts by language in file order (FR-003).</summary>
    public sealed class LocalizedText
    {
        private readonly string _single;
        private readonly IReadOnlyList<KeyValuePair<string, string>> _texts;

        public LocalizedText(string text) => _single = text ?? throw new ArgumentNullException(nameof(text));

        public LocalizedText(IEnumerable<KeyValuePair<string, string>> texts)
        {
            _texts = texts.ToList();
            if (_texts.Count == 0)
                throw new ArgumentException("At least one language is required.", nameof(texts));
        }

        /// <summary>The requested language, then its base language, then English, then the first one.</summary>
        public string Get(string language)
        {
            if (_single != null)
                return _single;
            return Find(language) ?? Find(language?.Split('-')[0]) ?? Find("en") ?? _texts[0].Value;
        }

        public override string ToString() => Get("en");

        /// <summary>By language; one for all languages has none.</summary>
        internal IEnumerable<KeyValuePair<string, string>> Texts => _texts ?? new[] { new KeyValuePair<string, string>(null, _single) };

        private string Find(string language) =>
            _texts.FirstOrDefault(t => string.Equals(t.Key, language, StringComparison.OrdinalIgnoreCase)).Value;
    }
}

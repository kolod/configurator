using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;

namespace Configurator.Core.Text
{
    /// <summary>
    /// Lines "name=value" in a file next to a program. It never causes an exception: without access to it the program works without
    /// remembering. Lines with other names stay as they are.
    /// </summary>
    internal sealed class SettingsFile
    {
        private const int MaxBytes = 64 * 1024;
        private const int MaxText = 1000;

        private readonly string _path;
        private readonly SortedDictionary<string, string> _values = new SortedDictionary<string, string>(StringComparer.Ordinal);
        private bool _isChanged;

        private SettingsFile(string path) => _path = path;

        /// <summary>False if the file is there but cannot be read, perhaps only at this moment. Writing it would then lose what it has.</summary>
        public bool IsRead { get; private set; } = true;

        public static SettingsFile Load(string path)
        {
            var result = new SettingsFile(path);
            try
            {
                result.IsRead = !File.Exists(path);
                if (!result.IsRead && new FileInfo(path).Length <= MaxBytes)
                {
                    foreach (var line in File.ReadAllLines(path, Encoding.UTF8))
                    {
                        var separator = line.IndexOf('=');
                        if (separator > 0)
                            result._values[line.Substring(0, separator).Trim()] = line.Substring(separator + 1).Trim();
                    }

                    result.IsRead = true;
                }
            }
            catch (Exception e) when (IsAccessError(e))
            {
                // Defaults are used.
            }

            return result;
        }

        /// <summary>Writes the file if something was changed.</summary>
        /// <returns>Whether the file has all values.</returns>
        public bool Save()
        {
            if (!_isChanged)
                return true;
            try
            {
                File.WriteAllText(_path, string.Concat(_values.Select(v => $"{v.Key}={v.Value}\n")), new UTF8Encoding(false));
                _isChanged = false;
                return true;
            }
            catch (Exception e) when (IsAccessError(e))
            {
                // For example a write-protected stick: nothing is remembered.
                return false;
            }
        }

        /// <summary>Null if there is no value.</summary>
        public string Get(string key) => _values.TryGetValue(key, out var value) && value.Length > 0 ? value : null;

        public void Set(string key, string value)
        {
            if (Get(key) == (string.IsNullOrEmpty(value) ? null : value))
                return;
            _values[key] = value ?? "";
            _isChanged = true;
        }

        public static bool TryNumber(string text, int min, int max, out int number) =>
            int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number) && number >= min && number <= max;

        /// <summary>A device can send any characters; a text that does not fit in a line is not remembered.</summary>
        public static string ToLine(string text) =>
            text == null || text.Length > MaxText || text.Any(c => char.IsControl(c) || c == '\u2028' || c == '\u2029') ? null : text.Trim();

        private static bool IsAccessError(Exception e) =>
            e is IOException || e is UnauthorizedAccessException || e is SecurityException || e is NotSupportedException || e is ArgumentException;
    }
}

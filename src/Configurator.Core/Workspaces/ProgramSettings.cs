using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Workspaces
{
    public sealed class WindowPlacement : IEquatable<WindowPlacement>
    {
        public WindowPlacement(int left, int top, int width, int height, bool isMaximized)
        {
            Left = left;
            Top = top;
            Width = width;
            Height = height;
            IsMaximized = isMaximized;
        }

        public int Left { get; }
        public int Top { get; }
        public int Width { get; }
        public int Height { get; }
        public bool IsMaximized { get; }

        public bool Equals(WindowPlacement other) => other != null && ToString() == other.ToString();
        public override bool Equals(object obj) => Equals(obj as WindowPlacement);
        public override int GetHashCode() => ToString().GetHashCode();

        public override string ToString() =>
            string.Join(" ", new[] { Left, Top, Width, Height, IsMaximized ? 1 : 0 }.Select(n => n.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>The device of the last connection.</summary>
    public sealed class LastDevice
    {
        public LastDevice(string descriptionId, string model, string serial)
        {
            DescriptionId = descriptionId;
            Model = model;
            Serial = serial;
        }

        /// <summary>The identifier of the device description.</summary>
        public string DescriptionId { get; }

        /// <summary>What the device told about itself, or null.</summary>
        public string Model { get; }

        /// <summary>What the device told about itself, or null.</summary>
        public string Serial { get; }
    }

    /// <summary>
    /// What the program remembers, in a file next to it. Every value is optional; one that cannot be used counts as
    /// missing. The file never causes an exception: without access to it the program works without remembering.
    /// </summary>
    public sealed class ProgramSettings
    {
        public const string FileName = "Configurator.ini";
        private const int MaxBytes = 64 * 1024;
        private const int MaxPixels = 32000;
        private const int MaxText = 1000;

        private readonly string _path;
        private readonly SortedDictionary<string, string> _values = new SortedDictionary<string, string>(StringComparer.Ordinal);
        private bool _isChanged;

        private ProgramSettings(string path) => _path = path;

        /// <summary>The code of the language, or null to follow the system.</summary>
        public string Language
        {
            get => Get("language");
            set => Set("language", value);
        }

        public WindowPlacement Window
        {
            get
            {
                var n = GetNumbers("window", -MaxPixels);
                return n?.Count == 5 && n[2] > 0 && n[3] > 0 ? new WindowPlacement(n[0], n[1], n[2], n[3], n[4] != 0) : null;
            }
            set => Set("window", value?.ToString());
        }

        /// <summary>Widths of the columns from left to right, or null.</summary>
        public IReadOnlyList<int> Columns
        {
            get => GetNumbers("columns", 1);
            set => Set("columns", value == null ? null : string.Join(" ", value.Select(v => v.ToString(CultureInfo.InvariantCulture))));
        }

        /// <summary>The folder of the last file.</summary>
        public string Folder
        {
            get => Get("folder");
            set => Set("folder", value);
        }

        /// <summary>The name of the last port.</summary>
        public string Port
        {
            get => Get("port");
            set => Set("port", value);
        }

        /// <summary>The settings of the last connection.</summary>
        public ModbusRtuConnection Connection
        {
            get
            {
                var parts = Get("connection")?.Split(' ');
                var frame = parts?.Length == 3 ? SerialFrame.TryParse(parts[1]) : null;
                return frame != null && TryNumber(parts[0], 1, int.MaxValue, out var baudRate) && TryNumber(parts[2], 1, 247, out var address)
                    ? new ModbusRtuConnection(baudRate, frame.Value, address)
                    : null;
            }
            set => Set("connection", value?.ToString());
        }

        /// <summary>The device that <see cref="Port"/> and <see cref="Connection"/> belong to, or null.</summary>
        public LastDevice Device
        {
            get
            {
                var description = Get("device");
                return description == null ? null : new LastDevice(description, Get("model"), Get("serial"));
            }
            set
            {
                Set("device", ToLine(value?.DescriptionId));
                Set("model", ToLine(value?.Model));
                Set("serial", ToLine(value?.Serial));
            }
        }

        public static ProgramSettings Load(string path)
        {
            var result = new ProgramSettings(path);
            try
            {
                if (File.Exists(path) && new FileInfo(path).Length <= MaxBytes)
                {
                    foreach (var line in File.ReadAllLines(path, Encoding.UTF8))
                    {
                        var separator = line.IndexOf('=');
                        if (separator > 0)
                            result._values[line.Substring(0, separator).Trim()] = line.Substring(separator + 1).Trim();
                    }
                }
            }
            catch (Exception e) when (IsAccessError(e))
            {
                // Defaults are used.
            }

            return result;
        }

        /// <summary>Writes the file if something was changed.</summary>
        public void Save()
        {
            if (!_isChanged)
                return;
            try
            {
                File.WriteAllText(_path, string.Concat(_values.Select(v => $"{v.Key}={v.Value}\n")), new UTF8Encoding(false));
                _isChanged = false;
            }
            catch (Exception e) when (IsAccessError(e))
            {
                // For example a write-protected stick: nothing is remembered.
            }
        }

        private static bool IsAccessError(Exception e) =>
            e is IOException || e is UnauthorizedAccessException || e is SecurityException || e is NotSupportedException || e is ArgumentException;

        private static bool TryNumber(string text, int min, int max, out int number) =>
            int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number) && number >= min && number <= max;

        private IReadOnlyList<int> GetNumbers(string key, int min)
        {
            var result = new List<int>();
            foreach (var part in Get(key)?.Split(' ') ?? new string[0])
            {
                if (!TryNumber(part, min, MaxPixels, out var number))
                    return null;
                result.Add(number);
            }

            return result.Count == 0 ? null : result;
        }

        /// <summary>A device can send any characters; a text that does not fit in a line is not remembered.</summary>
        private static string ToLine(string text) =>
            text == null || text.Length > MaxText || text.Any(c => char.IsControl(c) || c == '\u2028' || c == '\u2029') ? null : text.Trim();

        private string Get(string key) => _values.TryGetValue(key, out var value) && value.Length > 0 ? value : null;

        private void Set(string key, string value)
        {
            if (Get(key) == (string.IsNullOrEmpty(value) ? null : value))
                return;
            _values[key] = value ?? "";
            _isChanged = true;
        }
    }
}

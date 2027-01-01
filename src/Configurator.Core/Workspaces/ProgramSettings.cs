using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Configurator.Core.Agents;
using Configurator.Core.Archives;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;
using Configurator.Core.Text;

namespace Configurator.Core.Workspaces
{
    public sealed class WindowPlacement : IEquatable<WindowPlacement>
    {
        private const int MaxPixels = 32000;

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

        /// <summary>Null if the text is none of <see cref="ToString"/>.</summary>
        internal static WindowPlacement TryParse(string text)
        {
            var n = ReadNumbers(text, -MaxPixels);
            return n?.Count == 5 && n[2] > 0 && n[3] > 0 ? new WindowPlacement(n[0], n[1], n[2], n[3], n[4] != 0) : null;
        }

        /// <summary>Lengths in pixels with a space between them; null if there is none or one of them is not possible.</summary>
        internal static IReadOnlyList<int> ReadNumbers(string text, int min)
        {
            var result = new List<int>();
            foreach (var part in text?.Split(' ') ?? new string[0])
            {
                if (!SettingsFile.TryNumber(part, min, MaxPixels, out var number))
                    return null;
                result.Add(number);
            }

            return result.Count == 0 ? null : result;
        }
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
        private static readonly byte[] KeyPurpose = Encoding.ASCII.GetBytes("Configurator router key");

        private const string OvenProtocol = "oven";

        private readonly SettingsFile _file;

        private ProgramSettings(SettingsFile file, string path)
        {
            _file = file;
            Agents = new AgentAccessSettings(file, path, Save);
        }

        /// <summary>For the access of agents.</summary>
        public AgentAccessSettings Agents { get; }

        /// <summary>The code of the language, or null to follow the system.</summary>
        public string Language
        {
            get => Get("language");
            set => Set("language", value);
        }

        public WindowPlacement Window
        {
            get => WindowPlacement.TryParse(Get("window"));
            set => Set("window", value?.ToString());
        }

        /// <summary>Widths of the columns from left to right, or null.</summary>
        public IReadOnlyList<int> Columns
        {
            get => WindowPlacement.ReadNumbers(Get("columns"), 1);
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

        /// <summary>The settings of the last connection; the protocol follows only if it is not Modbus.</summary>
        public SerialConnection Connection
        {
            get
            {
                var parts = Get("connection")?.Split(' ');
                var isOven = parts?.Length == 4 && parts[3] == OvenProtocol;
                var frame = parts?.Length == 3 || isOven ? SerialFrame.TryParse(parts[1]) : null;
                if (frame == null || !SettingsFile.TryNumber(parts[0], 1, int.MaxValue, out var baudRate) ||
                    !SettingsFile.TryNumber(parts[2], isOven ? 0 : 1, isOven ? 255 : 247, out var address))
                    return null;
                return isOven ? (SerialConnection)new OvenConnection(baudRate, frame.Value, address) : new ModbusRtuConnection(baudRate, frame.Value, address);
            }
            set => Set("connection", value is OvenConnection ? value + " " + OvenProtocol : value?.ToString());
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

        /// <summary>The way of the last connection, or null for a direct one. <see cref="Port"/> then is a line of the router.</summary>
        public Route Route
        {
            get
            {
                var parts = Get("route")?.Split(' ');
                if (parts == null || parts.Length < 3 || parts.Length > 4 || !VersionNames.Directions.TryGetValue(parts[0], out var direction) ||
                    !VersionNames.RouteKinds.TryGetValue(parts[1], out var kind) || !SettingsFile.TryNumber(parts[2], 1, 65535, out var port))
                    return null;
                var host = parts.Length == 4 ? parts[3] : "";
                return (direction == RouteDirection.Calls ? Route.IsHost(host) : host.Length == 0)
                    ? new Route(direction, host, port, kind, Get("routename"))
                    : null;
            }
            set
            {
                Set("route", value == null ? null : string.Join(" ", VersionNames.Directions.Single(d => d.Value == value.Direction).Key,
                    VersionNames.RouteKinds.Single(k => k.Value == value.Kind).Key, value.Port.ToString(CultureInfo.InvariantCulture), value.Host).TrimEnd());
                Set("routename", ToLine(value?.Name));
            }
        }

        /// <summary>
        /// The key of the router, set only if the user wants it to be kept. It is encrypted for the user of Windows; another user or
        /// another computer finds no key (research R-15 of specs/004-modbus-router).
        /// </summary>
        public RouterKey Key
        {
            get
            {
                try
                {
                    var text = Get("key");
                    if (text == null)
                        return null;
                    var bytes = ProtectedData.Unprotect(Convert.FromBase64String(text), KeyPurpose, DataProtectionScope.CurrentUser);
                    return RouterKey.TryParse(Encoding.ASCII.GetString(bytes), out var key) ? key : null;
                }
                catch (Exception e) when (e is FormatException || e is CryptographicException)
                {
                    return null;
                }
            }
            set
            {
                // The same key looks different each time it is encrypted.
                if (value != null && Key?.Text == value.Text)
                    return;
                try
                {
                    Set("key", value == null ? null : Convert.ToBase64String(
                        ProtectedData.Protect(Encoding.ASCII.GetBytes(value.Text), KeyPurpose, DataProtectionScope.CurrentUser)));
                }
                catch (CryptographicException)
                {
                    // Windows cannot protect it, for example without a loaded profile; then it is not kept.
                    Set("key", null);
                }
            }
        }

        public static ProgramSettings Load(string path)
        {
            var file = SettingsFile.Load(path);
            // Another program, for example one that looks for viruses, can hold the file for a moment.
            for (var i = 0; i < 4 && !file.IsRead; i++)
            {
                Thread.Sleep(50);
                file = SettingsFile.Load(path);
            }

            return new ProgramSettings(file, path);
        }

        /// <summary>Writes the file if something was changed, but never over one that could not be read.</summary>
        /// <returns>Whether the file has all values.</returns>
        public bool Save() => _file.IsRead && _file.Save();

        private static string ToLine(string text) => SettingsFile.ToLine(text);
        private string Get(string key) => _file.Get(key);
        private void Set(string key, string value) => _file.Set(key, value);
    }
}

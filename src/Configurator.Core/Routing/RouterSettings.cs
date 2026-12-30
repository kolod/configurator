using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Resources;
using Configurator.Core.Text;
using Configurator.Core.Workspaces;

namespace Configurator.Core.Routing
{
    /// <summary>
    /// How a <see cref="RouterHost"/> works, and what the router program remembers in a file next to it. Every value of the file is
    /// optional; one that cannot be used counts as missing. The key stands in it as text, because the router has to start without anybody
    /// (research R-15 of specs/004-modbus-router).
    /// </summary>
    public sealed class RouterSettings
    {
        public const string FileName = "ConfiguratorRouter.ini";
        private const string PortPrefix = "COM";
        private const int MaxPortLength = 32;

        /// <summary>Null for settings that are only for one run.</summary>
        private SettingsFile _file;

        /// <summary>The names of the serial ports that the main program may use; no others exist for it.</summary>
        public IReadOnlyList<string> Ports { get; set; } = new string[0];

        /// <summary>Seen from the router: whether it waits for the main program or calls it.</summary>
        public RouteDirection Direction { get; set; } = RouteDirection.Waits;

        /// <summary>The name or address of the main program, needed only for <see cref="RouteDirection.Calls"/>.</summary>
        public string Host { get; set; }

        /// <summary>To wait on for the main program, or that of the main program.</summary>
        public int NetworkPort { get; set; } = Route.DefaultPort;

        public RouterKey Key { get; set; }

        /// <summary>Shown in the main program.</summary>
        public string Name { get; set; } = Environment.MachineName;

        /// <summary>The code of the language, or null to follow the system.</summary>
        public string Language { get; set; }

        public WindowPlacement Window { get; set; }

        /// <summary>Of the router program, shown in the main program. Not in the file.</summary>
        public string Version { get; set; }

        /// <summary>Never throws because of the file.</summary>
        public static RouterSettings Load(string path)
        {
            var file = SettingsFile.Load(path);
            var host = file.Get("host");
            var language = file.Get("language");
            return new RouterSettings
            {
                _file = file,
                Ports = (file.Get("ports") ?? "").Split(',').Select(p => p.Trim()).Where(IsSerialPort).Distinct(StringComparer.OrdinalIgnoreCase).Take(byte.MaxValue).ToList(),
                Direction = VersionNames.Directions.TryGetValue(file.Get("direction") ?? "", out var direction) ? direction : RouteDirection.Waits,
                Host = Route.IsHost(host) ? host : null,
                NetworkPort = SettingsFile.TryNumber(file.Get("port"), 1, 65535, out var port) ? port : Route.DefaultPort,
                Key = RouterKey.TryParse(file.Get("key"), out var key) ? key : null,
                Name = RouteIdentity.Clean(file.Get("name")) ?? Environment.MachineName,
                Language = TextTables.Languages.Contains(language) ? language : null,
                Window = WindowPlacement.TryParse(file.Get("window"))
            };
        }

        /// <summary>Writes the file if something was changed. Without access to it nothing is remembered.</summary>
        public void Save()
        {
            if (_file == null)
                return;
            _file.Set("ports", string.Join(",", Ports));
            _file.Set("direction", VersionNames.Directions.Single(d => d.Value == Direction).Key);
            _file.Set("host", Host);
            _file.Set("port", NetworkPort.ToString(CultureInfo.InvariantCulture));
            _file.Set("key", Key?.Text);
            // The folder can be prepared for another computer, which then has its own name.
            _file.Set("name", Name == Environment.MachineName ? null : SettingsFile.ToLine(Name));
            _file.Set("language", Language);
            _file.Set("window", Window?.ToString());
            _file.Save();
        }

        /// <summary>Keeps the key and leaves everything else in the file as it is.</summary>
        /// <returns>False without access to the file.</returns>
        public static bool SaveKey(string path, RouterKey key)
        {
            var file = SettingsFile.Load(path);
            file.Set("key", key.Text);
            return file.Save();
        }

        private static bool IsSerialPort(string text) =>
            text.Length > PortPrefix.Length && text.Length <= MaxPortLength && text.StartsWith(PortPrefix, StringComparison.OrdinalIgnoreCase) && text.All(char.IsLetterOrDigit);
    }
}

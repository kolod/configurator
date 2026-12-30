using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Configurator.Core.Resources;

namespace Configurator.Core.Routing
{
    public enum RouterCommand
    {
        /// <summary>Work until the user ends it.</summary>
        Run,
        ListPorts,
        NewKey,
        Help
    }

    public enum RouterMistakeKind
    {
        Unknown,

        /// <summary>A key as an argument, which other programs can see (FR-017a).</summary>
        VisibleKey,
        Twice,
        NoValue,
        Missing,

        /// <summary>A command that takes nothing but the language stands beside something else.</summary>
        NotAlone,

        /// <summary>Waiting and calling at the same time.</summary>
        BothWays,
        NoWay,
        WrongPort,
        WrongAddress,
        WrongLanguage
    }

    /// <summary>The first mistake in the arguments.</summary>
    public sealed class RouterMistake
    {
        internal RouterMistake(RouterMistakeKind kind, string text = null) => (Kind, Text) = (kind, text);

        public RouterMistakeKind Kind { get; }

        /// <summary>The argument or the value that is wrong; null if it is a key or nothing has to be named.</summary>
        public string Text { get; }
    }

    /// <summary>The arguments of the router program (specs/004-modbus-router/contracts/router-program.md). Reading them opens nothing.</summary>
    public sealed class RouterCommandLine
    {
        public const string Ports = "--ports";
        public const string Listen = "--listen";
        public const string Call = "--call";
        public const string KeyFileName = "--key-file";
        public const string Name = "--name";
        public const string Language = "--language";
        public const string List = "--list";
        public const string NewKey = "--new-key";
        public const string Help = "--help";

        /// <summary>Is not possible, only recognised.</summary>
        private const string Key = "--key";

        private static readonly IReadOnlyDictionary<string, RouterCommand> Commands = new Dictionary<string, RouterCommand>
        {
            [List] = RouterCommand.ListPorts, [NewKey] = RouterCommand.NewKey, [Help] = RouterCommand.Help
        };

        private readonly Dictionary<string, string> _values = new Dictionary<string, string>();

        private RouterCommandLine()
        {
        }

        public RouterCommand Command { get; private set; }

        /// <summary>Null if the arguments can be used.</summary>
        public RouterMistake Mistake { get; private set; }

        /// <summary>Only for this run, and without a key. The language is also there after a mistake.</summary>
        public RouterSettings Settings { get; } = new RouterSettings();

        /// <summary>The file whose first line is the key, or null.</summary>
        public string KeyFile { get; private set; }

        public static RouterCommandLine Parse(IReadOnlyList<string> arguments)
        {
            var result = new RouterCommandLine();
            result.Mistake = result.Read(arguments) ?? result.Take();
            // A mistake is told in the wanted language, wherever it stands.
            for (var i = 0; i + 1 < arguments.Count; i++)
                if (arguments[i] == Language && result.Settings.Language == null)
                    result.Settings.Language = GetLanguage(arguments[i + 1]);
            return result;
        }

        private static string GetLanguage(string text) => TextTables.Languages.FirstOrDefault(l => l.Equals(text, StringComparison.OrdinalIgnoreCase));

        private RouterMistake Read(IReadOnlyList<string> arguments)
        {
            for (var i = 0; i < arguments.Count; i++)
            {
                var name = arguments[i];
                if (name == Key || name.StartsWith(Key + "=", StringComparison.Ordinal) || RouterKey.TryParse(name, out _))
                    return new RouterMistake(RouterMistakeKind.VisibleKey);
                var isCommand = Commands.ContainsKey(name);
                var needsValue = name == Ports || name == Call || name == KeyFileName || name == Name || name == Language;
                if (!isCommand && !needsValue && name != Listen)
                    return new RouterMistake(RouterMistakeKind.Unknown, name);
                if (_values.ContainsKey(name))
                    return new RouterMistake(RouterMistakeKind.Twice, name);
                var value = !isCommand && i + 1 < arguments.Count && !arguments[i + 1].StartsWith("--", StringComparison.Ordinal) ? arguments[++i] : null;
                if (needsValue && string.IsNullOrWhiteSpace(value))
                    return new RouterMistake(RouterMistakeKind.NoValue, name);
                _values.Add(name, value);
            }

            return null;
        }

        private RouterMistake Take()
        {
            if (_values.TryGetValue(Language, out var language) && (Settings.Language = GetLanguage(language)) == null)
                return new RouterMistake(RouterMistakeKind.WrongLanguage, language);
            var command = _values.Keys.FirstOrDefault(Commands.ContainsKey);
            if (command != null)
            {
                Command = Commands[command];
                return _values.Keys.Any(k => k != command && k != Language) ? new RouterMistake(RouterMistakeKind.NotAlone, command) : null;
            }

            if (!_values.TryGetValue(Ports, out var ports))
                return new RouterMistake(RouterMistakeKind.Missing, Ports);
            Settings.Ports = ports.Split(',').Select(p => p.Trim()).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (Settings.Ports.Count == 0)
                return new RouterMistake(RouterMistakeKind.NoValue, Ports);

            if (_values.TryGetValue(Name, out var name))
            {
                Settings.Name = RouteIdentity.Clean(name);
                if (Settings.Name == null)
                    return new RouterMistake(RouterMistakeKind.NoValue, Name);
            }

            KeyFile = _values.TryGetValue(KeyFileName, out var file) ? file : null;
            return TakeWay();
        }

        private RouterMistake TakeWay()
        {
            var isWaiting = _values.TryGetValue(Listen, out var portText);
            var isCalling = _values.TryGetValue(Call, out var address);
            if (isWaiting == isCalling)
                return new RouterMistake(isWaiting ? RouterMistakeKind.BothWays : RouterMistakeKind.NoWay);
            var port = Route.DefaultPort;
            if (isWaiting)
            {
                if (portText != null && !TryGetPort(portText, out port))
                    return new RouterMistake(RouterMistakeKind.WrongPort, portText);
            }
            else
            {
                if (!TryGetAddress(address, out var host, out port))
                    return new RouterMistake(RouterMistakeKind.WrongAddress, address);
                (Settings.Direction, Settings.Host) = (RouteDirection.Calls, host);
            }

            Settings.NetworkPort = port;
            return null;
        }

        private static bool TryGetPort(string text, out int port) =>
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out port) && Route.IsPort(port);

        /// <summary>A name or address, and perhaps a port after a colon; an IPv6 address with a port has to stand in brackets.</summary>
        private static bool TryGetAddress(string text, out string host, out int port)
        {
            (host, port) = (text, Route.DefaultPort);
            var end = text.LastIndexOf(']');
            var colon = text.IndexOf(':', end + 1);
            // More than one colon without brackets is an IPv6 address.
            if (colon >= 0 && (end >= 0 || colon == text.LastIndexOf(':')))
            {
                host = text.Substring(0, colon);
                if (!TryGetPort(text.Substring(colon + 1), out port))
                    return false;
            }

            if (end < 0)
                return Route.IsHost(host);
            if (host[0] != '[')
                return false;
            // Something after the bracket leaves it inside, and then it is no address.
            host = host.Substring(1, host.Length - 2);
            return host.IndexOf(':') >= 0 && Route.IsHost(host);
        }
    }
}

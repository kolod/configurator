using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Configurator.Core.Resources;
using Configurator.Core.Routing;

namespace Configurator.Core.Bridging
{
    public enum BridgeCommand
    {
        /// <summary>Open both ports and work until the user ends it.</summary>
        Start,

        /// <summary>Write out what an agent needs.</summary>
        AgentSettings,
        ShowKey,
        NewKey,
        NewToken,
        Help
    }

    /// <summary>For which agent settings are written.</summary>
    public enum AgentKind { ClaudeCode, General }

    public enum BridgeMistakeKind
    {
        Unknown,

        /// <summary>A key or token as an argument, which other programs can see.</summary>
        VisibleSecret,
        Twice,
        NoValue,

        /// <summary>A command that takes nothing but the language stands beside something else.</summary>
        NotAlone,

        /// <summary>Starting and writing settings at the same time.</summary>
        BothCommands,
        NoCommand,
        WrongPort,

        /// <summary>The MCP server and the agent need two ports.</summary>
        SamePort,

        /// <summary>None for the agent port; one of the internet neither (FR-021).</summary>
        WrongAddress,
        WrongKind,
        WrongLanguage
    }

    /// <summary>The first mistake in the arguments.</summary>
    public sealed class BridgeMistake
    {
        internal BridgeMistake(BridgeMistakeKind kind, string text = null) => (Kind, Text) = (kind, text);

        public BridgeMistakeKind Kind { get; }

        /// <summary>The argument or the value that is wrong; null if it is a secret or nothing has to be named.</summary>
        public string Text { get; }
    }

    /// <summary>The arguments of the bridge program (specs/007-mcp-bridge/contracts/bridge-program.md). Reading them opens nothing.</summary>
    public sealed class BridgeCommandLine
    {
        public const string Start = "--start";
        public const string Agent = "--agent-settings";
        public const string Port = "--port";
        public const string AgentPort = "--agent-port";
        public const string AgentAddress = "--agent-address";
        public const string Forward = "--forward";
        public const string KeyFileName = "--key-file";
        public const string Name = "--name";
        public const string ShowKey = "--show-key";
        public const string NewKey = "--new-key";
        public const string NewToken = "--new-token";
        public const string Language = "--language";
        public const string Help = "--help";

        /// <summary>The kinds of <see cref="Agent"/>, in the order of <see cref="AgentKind"/>.</summary>
        public static readonly IReadOnlyList<string> Kinds = new[] { "claude-code", "general" };

        /// <summary>Are not possible, only recognised.</summary>
        private static readonly string[] Secrets = { "--key", "--token" };

        private static readonly string[] WithValue = { Agent, Port, AgentPort, AgentAddress, KeyFileName, Name, Language };

        /// <summary>Those that stand alone.</summary>
        private static readonly IReadOnlyDictionary<string, BridgeCommand> Commands = new Dictionary<string, BridgeCommand>
        {
            [ShowKey] = BridgeCommand.ShowKey, [NewKey] = BridgeCommand.NewKey, [NewToken] = BridgeCommand.NewToken, [Help] = BridgeCommand.Help
        };

        private readonly Dictionary<string, string> _values = new Dictionary<string, string>();

        private BridgeCommandLine()
        {
        }

        public BridgeCommand Command { get; private set; }
        public AgentKind AgentKind { get; private set; }

        /// <summary>Null if the arguments can be used.</summary>
        public BridgeMistake Mistake { get; private set; }

        /// <summary>Only for this run, and without key, token and identity. The language is also there after a mistake.</summary>
        public BridgeSettings Settings { get; } = new BridgeSettings();

        /// <summary>The file whose first line is the key, or null for the key of the settings file.</summary>
        public string KeyFile { get; private set; }

        public static BridgeCommandLine Parse(IReadOnlyList<string> arguments)
        {
            var result = new BridgeCommandLine();
            result.Mistake = result.Read(arguments) ?? result.Take();
            // A mistake is told in the wanted language, wherever it stands.
            for (var i = 0; i + 1 < arguments.Count; i++)
                if (arguments[i] == Language && result.Settings.Language == null)
                    result.Settings.Language = GetLanguage(arguments[i + 1]);
            return result;
        }

        private static string GetLanguage(string text) => TextTables.Languages.FirstOrDefault(l => l.Equals(text, StringComparison.OrdinalIgnoreCase));

        private static bool IsSecret(string argument) => Secrets.Any(s => argument == s || argument.StartsWith(s + "=", StringComparison.Ordinal)) ||
                                                         RouterKey.TryParse(argument, out _) || AgentToken.TryParse(argument, out _);

        private BridgeMistake Read(IReadOnlyList<string> arguments)
        {
            // Before anything of them can be repeated in a message.
            if (arguments.Any(IsSecret))
                return new BridgeMistake(BridgeMistakeKind.VisibleSecret);
            for (var i = 0; i < arguments.Count; i++)
            {
                var name = arguments[i];
                var needsValue = WithValue.Contains(name);
                if (!needsValue && name != Start && name != Forward && !Commands.ContainsKey(name))
                    return new BridgeMistake(BridgeMistakeKind.Unknown, name);
                if (_values.ContainsKey(name))
                    return new BridgeMistake(BridgeMistakeKind.Twice, name);
                var value = needsValue && i + 1 < arguments.Count && !arguments[i + 1].StartsWith("--", StringComparison.Ordinal) ? arguments[++i] : null;
                if (needsValue && string.IsNullOrWhiteSpace(value))
                    return new BridgeMistake(BridgeMistakeKind.NoValue, name);
                _values.Add(name, value);
            }

            return null;
        }

        private BridgeMistake Take()
        {
            if (_values.TryGetValue(Language, out var language) && (Settings.Language = GetLanguage(language)) == null)
                return new BridgeMistake(BridgeMistakeKind.WrongLanguage, language);
            var command = _values.Keys.FirstOrDefault(Commands.ContainsKey);
            if (command != null)
            {
                Command = Commands[command];
                return _values.Keys.Any(k => k != command && k != Language) ? new BridgeMistake(BridgeMistakeKind.NotAlone, command) : null;
            }

            var isAgent = _values.TryGetValue(Agent, out var kind);
            if (isAgent == _values.ContainsKey(Start))
                return new BridgeMistake(isAgent ? BridgeMistakeKind.BothCommands : BridgeMistakeKind.NoCommand);
            if (isAgent)
            {
                Command = BridgeCommand.AgentSettings;
                var index = Kinds.ToList().IndexOf(kind);
                if (index < 0)
                    return new BridgeMistake(BridgeMistakeKind.WrongKind, kind);
                AgentKind = (AgentKind)index;
            }

            if (_values.TryGetValue(Name, out var name))
            {
                Settings.Name = RouteIdentity.Clean(name);
                if (Settings.Name == null)
                    return new BridgeMistake(BridgeMistakeKind.NoValue, Name);
            }

            if (_values.TryGetValue(AgentAddress, out var text))
            {
                if (!BridgeSettings.TryParseAddress(text, out var address))
                    return new BridgeMistake(BridgeMistakeKind.WrongAddress, text);
                Settings.AgentAddress = address;
            }

            Settings.IsForwardingWanted = _values.ContainsKey(Forward);
            KeyFile = _values.TryGetValue(KeyFileName, out var file) ? file : null;
            return TakePorts();
        }

        private BridgeMistake TakePorts()
        {
            foreach (var name in new[] { Port, AgentPort })
            {
                if (!_values.TryGetValue(name, out var text))
                    continue;
                if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var port) || !Route.IsPort(port))
                    return new BridgeMistake(BridgeMistakeKind.WrongPort, text);
                if (name == Port)
                    Settings.OuterPort = port;
                else
                    Settings.AgentPort = port;
            }

            return Settings.OuterPort == Settings.AgentPort ? new BridgeMistake(BridgeMistakeKind.SamePort) : null;
        }
    }
}

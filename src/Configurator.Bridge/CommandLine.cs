using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security;
using System.Security.Cryptography;
using System.Threading;
using Configurator.App.Localization;
using Configurator.Core.Bridging;
using Configurator.Core.Resources;
using Configurator.Core.Routing;

namespace Configurator.Bridge
{
    /// <summary>The bridge without a window (specs/007-mcp-bridge/contracts/bridge-program.md).</summary>
    internal sealed class CommandLine
    {
        public const int Success = 0;
        public const int Failure = 1;
        public const int WrongArguments = 2;

        private readonly TextWriter _output;
        private readonly TextWriter _error;
        private readonly string _settingsPath;
        private readonly Func<BridgeSettings, BridgeHost> _create;

        /// <summary>The host reports on its own threads; the lines keep their order.</summary>
        private readonly object _lock = new object();

        /// <summary>
        /// Written by a thread of their own: a console stands still while the user marks something in it, and the bridge must not.
        /// </summary>
        private readonly BlockingCollection<KeyValuePair<TextWriter, string>> _lines = new BlockingCollection<KeyValuePair<TextWriter, string>>();

        private BridgeStatus _shown;

        /// <summary>The last one that was told; whoever tries again and again shall not fill the output.</summary>
        private BridgeRefusal _refusal;

        /// <summary>The last text about the forwarding; a failure is found again every few minutes.</summary>
        private string _forwarding;

        /// <param name="settingsPath">The file of the window, of which only key, token and identity are used.</param>
        public CommandLine(TextWriter output, TextWriter error, string settingsPath, Func<BridgeSettings, BridgeHost> create) =>
            (_output, _error, _settingsPath, _create) = (output, error, settingsPath, create);

        private static string ProgramName => Path.GetFileNameWithoutExtension(Assembly.GetExecutingAssembly().Location);

        /// <param name="end">Set when the user ends the program.</param>
        /// <returns>The exit code.</returns>
        public int Run(string[] arguments, WaitHandle end)
        {
            var commandLine = BridgeCommandLine.Parse(arguments);
            var settings = commandLine.Settings;
            if (settings.Language != null)
                AppText.SetLanguage(settings.Language);
            if (commandLine.Mistake != null)
            {
                _error.WriteLine(Describe(commandLine.Mistake));
                _error.WriteLine(GetUsage());
                return WrongArguments;
            }

            settings.Version = GetVersion();
            switch (commandLine.Command)
            {
                case BridgeCommand.Help:
                    _output.WriteLine(GetName());
                    _output.WriteLine(GetUsage());
                    return Success;
                case BridgeCommand.AgentSettings:
                    return WriteAgentSettings(settings, commandLine.AgentKind);
                case BridgeCommand.ShowKey:
                    var key = BridgeSettings.Load(_settingsPath).Key;
                    return key == null ? Fail(AppText.Format("Key_None", BridgeCommandLine.NewKey)) : WriteSecret(key.Text);
                case BridgeCommand.NewKey:
                    var newKey = RouterKey.Create();
                    return Keep(() => BridgeSettings.SaveKey(_settingsPath, newKey), newKey.Text);
                case BridgeCommand.NewToken:
                    var newToken = AgentToken.Create();
                    return Keep(() => BridgeSettings.SaveToken(_settingsPath, newToken), newToken.Text);
                default:
                    return Start(settings, commandLine.KeyFile, end);
            }
        }

        public static string GetVersion() => typeof(CommandLine).Assembly.GetName().Version.ToString(3);
        private static string GetName() => AppText.Get("AppName") + " " + GetVersion();
        private static string GetUsage() => AppText.Format("Usage", ProgramName, BridgeSettings.FileName);

        private static string Describe(BridgeMistake mistake)
        {
            switch (mistake.Kind)
            {
                case BridgeMistakeKind.VisibleSecret: return AppText.Format("Argument_Secret", BridgeCommandLine.KeyFileName);
                case BridgeMistakeKind.Twice: return AppText.Format("Argument_Twice", mistake.Text);
                case BridgeMistakeKind.NoValue: return AppText.Format("Argument_NoValue", mistake.Text);
                case BridgeMistakeKind.NotAlone: return AppText.Format("Argument_Alone", mistake.Text, BridgeCommandLine.Language);
                case BridgeMistakeKind.BothCommands: return AppText.Format("Argument_Both", BridgeCommandLine.Start, BridgeCommandLine.Agent);
                case BridgeMistakeKind.NoCommand: return AppText.Format("Argument_Way", BridgeCommandLine.Start, BridgeCommandLine.Agent);
                case BridgeMistakeKind.WrongPort: return AppText.Format("Argument_Port", mistake.Text);
                case BridgeMistakeKind.SamePort: return AppText.Format("Argument_SamePort", BridgeCommandLine.Port, BridgeCommandLine.AgentPort);
                case BridgeMistakeKind.WrongAddress: return AppText.Format("Argument_Address", mistake.Text);
                case BridgeMistakeKind.WrongKind: return AppText.Format("Argument_Kind", mistake.Text, string.Join(", ", BridgeCommandLine.Kinds));
                case BridgeMistakeKind.WrongLanguage: return AppText.Format("Argument_Language", mistake.Text, string.Join(", ", TextTables.Languages));
                default: return AppText.Format("Argument_Unknown", mistake.Text);
            }
        }

        /// <summary>Writes nothing but a new key or token, and only one that is kept.</summary>
        private int Keep(Func<bool> save, string secret)
        {
            try
            {
                return save() ? WriteSecret(secret) : Fail(AppText.Format("Settings_NotKept", Path.GetDirectoryName(_settingsPath)));
            }
            catch (CryptographicException e)
            {
                return Fail(AppText.Format("Failure_Other", StatusText.ToText(e.HResult)));
            }
        }

        private int WriteSecret(string secret)
        {
            _output.WriteLine(secret);
            return Success;
        }

        /// <summary>Writes nothing but the settings, so that the output can be used as a file.</summary>
        private int WriteAgentSettings(BridgeSettings settings, AgentKind kind)
        {
            // A new key would be told by nobody.
            if (!settings.Prepare(_settingsPath, false))
                return Fail(AppText.Format("Settings_NotKept", Path.GetDirectoryName(_settingsPath)));
            if (kind == AgentKind.ClaudeCode)
                _output.WriteLine(AgentSettings.CreateClaudeCode(settings).TrimEnd());
            else
                foreach (var value in AgentSettings.GetGeneral(settings))
                    _output.WriteLine(value.Key + ": " + value.Value);
            return Success;
        }

        private int Start(BridgeSettings settings, string keyFile, WaitHandle end)
        {
            RouterKey key = null;
            if (keyFile != null)
            {
                if (!TryReadLine(keyFile, out var line))
                    return Fail(AppText.Format("Key_Unreadable", keyFile));
                if (!RouterKey.TryParse(line, out key))
                    return Fail(AppText.Format("Key_Wrong", keyFile));
            }

            var isKept = settings.Prepare(_settingsPath, key == null);
            settings.Key = key ?? settings.Key;
            _output.WriteLine(GetName());
            if (settings.IsKeyNew)
                _output.WriteLine(AppText.Format("Key_New", settings.Key.Text));
            if (!isKept)
                _error.WriteLine(AppText.Format("Settings_NotKept", Path.GetDirectoryName(_settingsPath)));
            if (settings.Lost != LostValidity.None)
                _error.WriteLine(StatusText.Describe(settings.Lost));

            var addresses = BridgeHost.GetReachableAddresses();
            _output.WriteLine(addresses.Count == 0 ? AppText.Get("Reach_None") : AppText.Format("Reach_Server", string.Join(", ", addresses), StatusText.ToText(settings.OuterPort)));
            // Giving the arguments counts as the consent.
            var isLocal = IPAddress.IsLoopback(settings.AgentAddress);
            if (settings.IsForwardingWanted)
                _error.WriteLine(AppText.Get("Forward_Question"));
            if (!isLocal)
                _error.WriteLine(AppText.Format("AgentAddress_Question", settings.AgentAddress));
            var command = ProgramName + " " + BridgeCommandLine.Agent + " " + BridgeCommandLine.Kinds[0];
            if (settings.AgentPort != BridgeSettings.DefaultAgentPort)
                command += " " + BridgeCommandLine.AgentPort + " " + StatusText.ToText(settings.AgentPort);
            // Otherwise both ports would be the same.
            if (settings.AgentPort == BridgeSettings.DefaultOuterPort)
                command += " " + BridgeCommandLine.Port + " " + StatusText.ToText(settings.OuterPort);
            if (!isLocal)
                command += " " + BridgeCommandLine.AgentAddress + " " + settings.AgentAddress;
            _output.WriteLine(AppText.Format(isLocal ? "Reach_Agent" : "Reach_AgentNetwork", AgentSettings.GetAddress(settings), command));
            _output.WriteLine(AppText.Get("End_Hint"));

            var writing = new Thread(WriteLines) { IsBackground = true };
            writing.Start();
            try
            {
                return Work(settings, end);
            }
            finally
            {
                _lines.CompleteAdding();
                writing.Join();
            }
        }

        private int Work(BridgeSettings settings, WaitHandle end)
        {
            using (var host = _create(settings))
            {
                _shown = host.Status;
                host.Changed += (sender, e) => Show(host, settings.OuterPort);
                var failure = host.Start();
                if (failure != null)
                    return Fail(StatusText.Describe(failure));
                end.WaitOne();
                host.Stop();
                return Success;
            }
        }

        private int Fail(string text)
        {
            _error.WriteLine(text);
            return Failure;
        }

        private static bool TryReadLine(string path, out string line)
        {
            line = null;
            try
            {
                using (var reader = new StreamReader(path))
                    line = reader.ReadLine();
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException || e is SecurityException)
            {
                return false;
            }
        }

        /// <summary>Tells what has changed since the last time.</summary>
        private void Show(BridgeHost host, int port)
        {
            lock (_lock)
            {
                var status = host.Status;
                var before = _shown;
                _shown = status;
                // One MCP server can have taken the place of another one.
                if (status.State != before.State || status.Since != before.Since)
                {
                    _refusal = null;
                    Write(_output, status.State == BridgeState.Connected ? AppText.Format("State_Connected", StatusText.DescribeServer(status))
                        : status.State == BridgeState.Stopped ? AppText.Get("State_Stopped") : AppText.Format("State_Waiting", StatusText.ToText(port)));
                }

                var left = StatusText.Describe(status.Forwarding.Left);
                if (left != null && status.Forwarding.Left != before.Forwarding.Left)
                    Write(_error, left);
                ShowForwarding(status.Forwarding, port);
                if (status.Refusal == null || status.Refusal == before.Refusal || _refusal?.Address == status.Refusal.Address && _refusal.Failure.Kind == status.Refusal.Failure.Kind)
                    return;
                _refusal = status.Refusal;
                Write(_error, StatusText.Describe(_refusal));
            }
        }

        private void ShowForwarding(BridgeForwarding forwarding, int port)
        {
            var address = StatusText.DescribePublicAddress(forwarding);
            var text = address.Length == 0 ? StatusText.Describe(forwarding, port)
                : AppText.Format("Reach_Public", address) + (forwarding.IsUnlimited ? ". " + AppText.Get("Forward_Unlimited") : "");
            if (text == null || text == _forwarding)
                return;
            _forwarding = text;
            Write(address.Length > 0 || forwarding.State == ForwardingState.Searching ? _output : _error, text);
        }

        private void Write(TextWriter writer, string text) =>
            _lines.Add(new KeyValuePair<TextWriter, string>(writer, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ", CultureInfo.InvariantCulture) + text));

        private void WriteLines()
        {
            foreach (var line in _lines.GetConsumingEnumerable())
            {
                try
                {
                    line.Key.WriteLine(line.Value);
                }
                catch (IOException)
                {
                    // For example a full disk behind a redirected output; the bridge goes on without it.
                }
            }
        }
    }
}

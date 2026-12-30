using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security;
using System.Threading;
using Configurator.App.Localization;
using Configurator.Core.Interfaces;
using Configurator.Core.Resources;
using Configurator.Core.Routing;

namespace Configurator.Router
{
    /// <summary>The router without a window (specs/004-modbus-router/contracts/router-program.md).</summary>
    internal sealed class CommandLine
    {
        public const int Success = 0;
        public const int Failure = 1;
        public const int WrongArguments = 2;

        private readonly TextWriter _output;
        private readonly TextWriter _error;
        private readonly string _settingsPath;
        private readonly Func<IReadOnlyList<AdapterInfo>> _getAdapters;
        private readonly Func<RouterSettings, RouterHost> _create;

        /// <summary>The host reports on its own threads; the lines keep their order.</summary>
        private readonly object _lock = new object();

        /// <summary>
        /// Written by a thread of their own: a console stands still while the user marks something in it, and the router must not.
        /// </summary>
        private readonly BlockingCollection<KeyValuePair<TextWriter, string>> _lines = new BlockingCollection<KeyValuePair<TextWriter, string>>();

        private RouterStatus _shown;

        /// <param name="settingsPath">The file of the window, of which only the key is used.</param>
        public CommandLine(TextWriter output, TextWriter error, string settingsPath, Func<IReadOnlyList<AdapterInfo>> getAdapters, Func<RouterSettings, RouterHost> create) =>
            (_output, _error, _settingsPath, _getAdapters, _create) = (output, error, settingsPath, getAdapters, create);

        /// <param name="end">Set when the user ends the program.</param>
        /// <returns>The exit code.</returns>
        public int Run(string[] arguments, WaitHandle end)
        {
            var commandLine = RouterCommandLine.Parse(arguments);
            if (commandLine.Settings.Language != null)
                AppText.SetLanguage(commandLine.Settings.Language);
            if (commandLine.Mistake != null)
            {
                _error.WriteLine(Describe(commandLine.Mistake));
                _error.WriteLine(GetUsage());
                return WrongArguments;
            }

            switch (commandLine.Command)
            {
                case RouterCommand.Help:
                    _output.WriteLine(GetName());
                    _output.WriteLine(GetUsage());
                    return Success;
                case RouterCommand.ListPorts:
                    return ShowPorts();
                case RouterCommand.NewKey:
                    return MakeKey();
                default:
                    return Route(commandLine.Settings, commandLine.KeyFile, end);
            }
        }

        public static string GetVersion() => typeof(CommandLine).Assembly.GetName().Version.ToString(3);
        private static string GetName() => AppText.Get("AppName") + " " + GetVersion();

        private static string GetUsage() =>
            AppText.Format("Usage", Path.GetFileNameWithoutExtension(Assembly.GetExecutingAssembly().Location), RouterSettings.FileName);

        private static string Describe(RouterMistake mistake)
        {
            switch (mistake.Kind)
            {
                case RouterMistakeKind.VisibleKey: return AppText.Format("Argument_Key", RouterCommandLine.KeyFileName);
                case RouterMistakeKind.Twice: return AppText.Format("Argument_Twice", mistake.Text);
                case RouterMistakeKind.NoValue: return AppText.Format("Argument_NoValue", mistake.Text);
                case RouterMistakeKind.Missing: return AppText.Format("Argument_Missing", mistake.Text);
                case RouterMistakeKind.NotAlone: return AppText.Format("Argument_Alone", mistake.Text, RouterCommandLine.Language);
                case RouterMistakeKind.BothWays: return AppText.Format("Argument_Both", RouterCommandLine.Listen, RouterCommandLine.Call);
                case RouterMistakeKind.NoWay: return AppText.Format("Argument_Way", RouterCommandLine.Listen, RouterCommandLine.Call);
                case RouterMistakeKind.WrongPort: return AppText.Format("Argument_Port", mistake.Text);
                case RouterMistakeKind.WrongAddress: return AppText.Format("Argument_Host", mistake.Text);
                case RouterMistakeKind.WrongLanguage: return AppText.Format("Argument_Language", mistake.Text, string.Join(", ", TextTables.Languages));
                default: return AppText.Format("Argument_Unknown", mistake.Text);
            }
        }

        private int ShowPorts()
        {
            var adapters = _getAdapters();
            foreach (var adapter in adapters)
                _output.WriteLine((adapter.Port.PadRight(8) + adapter.Name).TrimEnd());
            if (adapters.Count == 0)
                _error.WriteLine(AppText.Get("Ports_None"));
            return Success;
        }

        /// <summary>Writes nothing but the key, so that the output can be used as the file with the key.</summary>
        private int MakeKey()
        {
            var key = RouterKey.Create();
            if (!RouterSettings.SaveKey(_settingsPath, key))
                return Fail(AppText.Format("Key_NotKept", _settingsPath));
            _output.WriteLine(key.Text);
            return Success;
        }

        private int Route(RouterSettings settings, string keyFile, WaitHandle end)
        {
            settings.Version = GetVersion();
            var adapters = _getAdapters();
            var ports = new List<string>();
            foreach (var port in settings.Ports)
            {
                var adapter = adapters.FirstOrDefault(a => a.Port.Equals(port, StringComparison.OrdinalIgnoreCase));
                if (adapter == null)
                    return Fail(AppText.Format("Ports_Unknown", port));
                ports.Add(adapter.Port);
            }

            settings.Ports = ports;
            if (keyFile == null)
                settings.Key = RouterSettings.Load(_settingsPath).Key;
            else if (!TryReadLine(keyFile, out var text))
                return Fail(AppText.Format("Key_Unreadable", keyFile));
            else if (!RouterKey.TryParse(text, out var key))
                return Fail(AppText.Format("Key_Wrong", keyFile));
            else
                settings.Key = key;

            _output.WriteLine(GetName());
            if (settings.Key == null)
            {
                settings.Key = RouterKey.Create();
                _output.WriteLine(AppText.Format("Key_New", settings.Key.Text));
                if (!RouterSettings.SaveKey(_settingsPath, settings.Key))
                    _error.WriteLine(AppText.Format("Key_NotKept", _settingsPath));
            }

            _output.WriteLine(AppText.Get("End_Hint"));
            var writing = new Thread(WriteLines) { IsBackground = true };
            writing.Start();
            try
            {
                return Route(settings, end);
            }
            finally
            {
                _lines.CompleteAdding();
                writing.Join();
            }
        }

        private int Route(RouterSettings settings, WaitHandle end)
        {
            using (var host = _create(settings))
            {
                _shown = host.Status;
                host.Changed += (sender, e) => Show(host, StatusText.DescribeIdle(settings));
                var failure = host.Start();
                if (failure != null)
                    return Fail(StatusText.Describe(failure, false));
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
        private void Show(RouterHost host, string idle)
        {
            lock (_lock)
            {
                var status = host.Status;
                var before = _shown;
                _shown = status;
                // First what ends, then what begins.
                if (status.State == RouterState.Connected)
                    ShowState(status, before, idle);
                ShowLine(status, before);
                if (status.State != RouterState.Connected)
                    ShowState(status, before, idle);
                if (status.State != RouterState.Stopped && status.Failure != null && status.Failure != before.Failure)
                    Write(_error, StatusText.Describe(status.Failure, status.State == RouterState.Calling));
            }
        }

        private void ShowState(RouterStatus status, RouterStatus before, string idle)
        {
            if (status.State == before.State && status.Address == before.Address)
                return;
            Write(_output, status.State == RouterState.Connected ? AppText.Format("State_Connected", status.Address)
                : status.State == RouterState.Stopped ? AppText.Get("State_Stopped") : idle);
        }

        private void ShowLine(RouterStatus status, RouterStatus before)
        {
            if (before.Port != null && status.Port != before.Port)
                Write(_output, AppText.Format("Line_Released", before.Port));
            if (status.Port != null && (status.Port != before.Port || !Equals(status.Settings, before.Settings)))
                Write(_output, AppText.Format("Line_Open", status.Port, StatusText.ToText(status.Settings.BaudRate), status.Settings.Frame));
            if (status.PortFailure != null && status.PortFailure != before.PortFailure)
                Write(_error, StatusText.DescribePortFailure(status));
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
                    // For example a full disk behind a redirected output; the router goes on without it.
                }
            }
        }
    }
}

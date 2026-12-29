using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security;
using System.Threading;
using Configurator.App.Localization;
using Configurator.Core.Communication;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;

namespace Configurator.Router
{
    /// <summary>The router without a window (specs/004-modbus-router/contracts/router-program.md).</summary>
    internal sealed class CommandLine
    {
        public const int Success = 0;
        public const int Failure = 1;
        public const int WrongArguments = 2;

        private const string Ports = "--ports";
        private const string Listen = "--listen";
        private const string KeyFile = "--key-file";
        private const string List = "--list";

        private readonly TextWriter _output;
        private readonly TextWriter _error;
        private readonly Func<IReadOnlyList<AdapterInfo>> _getAdapters;
        private readonly Func<RouterSettings, RouterHost> _create;

        /// <summary>The host reports on its own threads; the lines keep their order.</summary>
        private readonly object _lock = new object();

        private RouterStatus _shown;

        public CommandLine(TextWriter output, TextWriter error, Func<IReadOnlyList<AdapterInfo>> getAdapters, Func<RouterSettings, RouterHost> create)
        {
            _output = output;
            _error = error;
            _getAdapters = getAdapters;
            _create = create;
        }

        /// <param name="end">Set when the user ends the program.</param>
        /// <returns>The exit code.</returns>
        public int Run(string[] arguments, WaitHandle end)
        {
            if (arguments.Length == 0)
            {
                _output.WriteLine(GetName());
                _output.WriteLine(GetUsage());
                return Success;
            }

            var mistake = Read(arguments, out var values);
            if (mistake != null)
            {
                _error.WriteLine(mistake);
                _error.WriteLine(GetUsage());
                return WrongArguments;
            }

            return values.ContainsKey(List) ? ShowPorts() : Route(values, end);
        }

        private static string GetVersion() => typeof(CommandLine).Assembly.GetName().Version.ToString(3);
        private static string GetName() => AppText.Get("AppName") + " " + GetVersion();
        private static string GetUsage() => AppText.Format("Usage", Path.GetFileNameWithoutExtension(Assembly.GetExecutingAssembly().Location));

        /// <returns>What is wrong, or null.</returns>
        private static string Read(string[] arguments, out Dictionary<string, string> values)
        {
            values = new Dictionary<string, string>();
            for (var i = 0; i < arguments.Length; i++)
            {
                var name = arguments[i];
                if (name != Ports && name != Listen && name != KeyFile && name != List)
                    return AppText.Format("Argument_Unknown", name);
                if (values.ContainsKey(name))
                    return AppText.Format("Argument_Twice", name);
                var value = name != List && i + 1 < arguments.Length && !arguments[i + 1].StartsWith("--", StringComparison.Ordinal) ? arguments[++i] : null;
                if (string.IsNullOrWhiteSpace(value) && (name == Ports || name == KeyFile))
                    return AppText.Format("Argument_NoValue", name);
                values.Add(name, value);
            }

            if (values.ContainsKey(List))
                return values.Count > 1 ? AppText.Format("Argument_Alone", List) : null;
            foreach (var name in new[] { Ports, Listen })
                if (!values.ContainsKey(name))
                    return AppText.Format("Argument_Missing", name);
            if (SplitPorts(values[Ports]).Count == 0)
                return AppText.Format("Argument_NoValue", Ports);
            return values[Listen] == null || TryGetNetworkPort(values[Listen], out _) ? null : AppText.Format("Argument_Port", values[Listen]);
        }

        private static List<string> SplitPorts(string text) =>
            text.Split(',').Select(p => p.Trim()).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        private static bool TryGetNetworkPort(string text, out int port) =>
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port >= 1 && port <= 65535;

        private int ShowPorts()
        {
            var adapters = _getAdapters();
            foreach (var adapter in adapters)
                _output.WriteLine((adapter.Port.PadRight(8) + adapter.Name).TrimEnd());
            if (adapters.Count == 0)
                _error.WriteLine(AppText.Get("Ports_None"));
            return Success;
        }

        private int Route(Dictionary<string, string> values, WaitHandle end)
        {
            var settings = new RouterSettings { Version = GetVersion() };
            var adapters = _getAdapters();
            var ports = new List<string>();
            foreach (var port in SplitPorts(values[Ports]))
            {
                var adapter = adapters.FirstOrDefault(a => a.Port.Equals(port, StringComparison.OrdinalIgnoreCase));
                if (adapter == null)
                    return Fail(AppText.Format("Ports_Unknown", port));
                ports.Add(adapter.Port);
            }

            settings.Ports = ports;
            if (values[Listen] != null && TryGetNetworkPort(values[Listen], out var networkPort))
                settings.NetworkPort = networkPort;
            var waitsOn = settings.NetworkPort;

            var isNew = !values.TryGetValue(KeyFile, out var file);
            if (isNew)
                settings.Key = RouterKey.Create();
            else if (!TryReadLine(file, out var text))
                return Fail(AppText.Format("Key_Unreadable", file));
            else if (!RouterKey.TryParse(text, out var key))
                return Fail(AppText.Format("Key_Wrong", file));
            else
                settings.Key = key;

            using (var host = _create(settings))
            {
                _output.WriteLine(GetName());
                if (isNew)
                    _output.WriteLine(AppText.Format("Key_New", settings.Key.Text));
                _output.WriteLine(AppText.Get("End_Hint"));
                _shown = host.Status;
                host.Changed += (sender, e) => Show(host, waitsOn);
                var failure = host.Start();
                if (failure != null)
                    return Fail(DeviceText.Get(failure, AppText.Language));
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

        /// <summary>Writes what has changed since the last time.</summary>
        private void Show(RouterHost host, int networkPort)
        {
            lock (_lock)
            {
                var status = host.Status;
                var before = _shown;
                _shown = status;
                // First what ends, then what begins.
                if (status.State == RouterState.Connected)
                    ShowState(status, before, networkPort);
                ShowLine(status, before);
                if (status.State != RouterState.Connected)
                    ShowState(status, before, networkPort);
                if (status.State != RouterState.Stopped && status.Failure != null && status.Failure != before.Failure)
                    Write(_error, DeviceText.Get(status.Failure, AppText.Language));
            }
        }

        private void ShowState(RouterStatus status, RouterStatus before, int networkPort)
        {
            if (status.State == before.State && status.Address == before.Address)
                return;
            Write(_output, status.State == RouterState.Connected ? AppText.Format("State_Connected", status.Address)
                : status.State == RouterState.Waiting ? AppText.Format("State_Waiting", networkPort) : AppText.Get("State_Stopped"));
        }

        private void ShowLine(RouterStatus status, RouterStatus before)
        {
            if (before.Port != null && status.Port != before.Port)
                Write(_output, AppText.Format("Line_Released", before.Port));
            if (status.Port != null && (status.Port != before.Port || !Equals(status.Settings, before.Settings)))
                Write(_output, AppText.Format("Line_Open", status.Port, status.Settings.BaudRate.ToString(CultureInfo.InvariantCulture), status.Settings.Frame));
            if (status.PortFailure != null && status.PortFailure != before.PortFailure)
                Write(_error, status.FailedPort + ": " + DeviceText.Get(status.PortFailure, AppText.Language));
        }

        private static void Write(TextWriter writer, string text) =>
            writer.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ", CultureInfo.InvariantCulture) + text);
    }
}

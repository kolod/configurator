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
        private const string Call = "--call";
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
                if (name != Ports && name != Listen && name != Call && name != KeyFile && name != List)
                    return AppText.Format("Argument_Unknown", name);
                if (values.ContainsKey(name))
                    return AppText.Format("Argument_Twice", name);
                var value = name != List && i + 1 < arguments.Length && !arguments[i + 1].StartsWith("--", StringComparison.Ordinal) ? arguments[++i] : null;
                if (string.IsNullOrWhiteSpace(value) && (name == Ports || name == Call || name == KeyFile))
                    return AppText.Format("Argument_NoValue", name);
                values.Add(name, value);
            }

            if (values.ContainsKey(List))
                return values.Count > 1 ? AppText.Format("Argument_Alone", List) : null;
            if (!values.ContainsKey(Ports))
                return AppText.Format("Argument_Missing", Ports);
            if (values.ContainsKey(Listen) == values.ContainsKey(Call))
                return AppText.Format(values.ContainsKey(Call) ? "Argument_Both" : "Argument_Way", Listen, Call);
            if (SplitPorts(values[Ports]).Count == 0)
                return AppText.Format("Argument_NoValue", Ports);
            if (values.TryGetValue(Call, out var address))
                return TryReadAddress(address, out _, out _) ? null : AppText.Format("Argument_Host", address);
            return values[Listen] == null || TryGetNetworkPort(values[Listen], out _) ? null : AppText.Format("Argument_Port", values[Listen]);
        }

        private static List<string> SplitPorts(string text) =>
            text.Split(',').Select(p => p.Trim()).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        private static bool TryGetNetworkPort(string text, out int port) =>
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port >= 1 && port <= 65535;

        /// <summary>A name or address, and perhaps a port after a colon; an IPv6 address with a port has to stand in brackets.</summary>
        private static bool TryReadAddress(string text, out string host, out int port)
        {
            (host, port) = (text, Core.Routing.Route.DefaultPort);
            var end = text.LastIndexOf(']');
            var colon = text.IndexOf(':', end + 1);
            // More than one colon without brackets is an IPv6 address.
            if (colon >= 0 && (end >= 0 || colon == text.LastIndexOf(':')))
            {
                host = text.Substring(0, colon);
                if (!TryGetNetworkPort(text.Substring(colon + 1), out port))
                    return false;
            }

            if (end >= 0)
            {
                if (host[0] != '[' || host[host.Length - 1] != ']')
                    return false;
                host = host.Substring(1, host.Length - 2);
                return host.IndexOf(':') >= 0 && Core.Routing.Route.IsHost(host);
            }

            return Core.Routing.Route.IsHost(host);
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
            if (values.TryGetValue(Call, out var address))
            {
                TryReadAddress(address, out var host, out var port);
                (settings.Direction, settings.Host, settings.NetworkPort) = (RouteDirection.Calls, host, port);
            }
            else if (values[Listen] != null && TryGetNetworkPort(values[Listen], out var port))
            {
                settings.NetworkPort = port;
            }

            // As the user knows it.
            var idle = settings.Direction == RouteDirection.Calls
                ? AppText.Format("State_Calling", settings.Host, settings.NetworkPort)
                : AppText.Format("State_Waiting", settings.NetworkPort);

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
                host.Changed += (sender, e) => Show(host, idle);
                var failure = host.Start();
                if (failure != null)
                    return Fail(Describe(failure));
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
                    Write(_error, status.State == RouterState.Calling ? DescribeCall(status.Failure) : Describe(status.Failure));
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
                Write(_output, AppText.Format("Line_Open", status.Port, status.Settings.BaudRate.ToString(CultureInfo.InvariantCulture), status.Settings.Frame));
            if (status.PortFailure != null && status.PortFailure != before.PortFailure)
                Write(_error, status.FailedPort + ": " + DeviceText.Get(status.PortFailure, AppText.Language));
        }

        private static string Describe(RouteFailure failure) => DeviceText.Get(failure, AppText.Language);

        /// <summary>The common texts are written for the main program; at the router some would point to the wrong side.</summary>
        private static string DescribeCall(RouteFailure failure) => failure.Kind == RouteFailureKind.NotReachable ? AppText.Get("Failure_NotReachable") :
            failure.Kind == RouteFailureKind.NotARouter ? AppText.Get("Failure_NotTheProgram") : Describe(failure);

        private static void Write(TextWriter writer, string text) =>
            writer.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ", CultureInfo.InvariantCulture) + text);
    }
}

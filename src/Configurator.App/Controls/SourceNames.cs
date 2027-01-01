using System;
using System.IO;
using System.Linq;
using Configurator.App.Localization;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;
using Configurator.Core.Workspaces;

namespace Configurator.App.Controls
{
    /// <summary>Names of versions and of the sources of a comparison.</summary>
    internal static class SourceNames
    {
        public const string Separator = " · ";
        private const int MaxFileName = 14;

        /// <summary>Long enough for the greetings of known converters.</summary>
        private const int MaxConverterName = 40;

        /// <summary>Number, time, origin, completeness, device, agent and comment of a version.</summary>
        public static string Describe(ValueVersion version)
        {
            var device = version.Device == null ? "" : string.Join(" ", new[] { version.Device.Model, version.Device.Firmware, version.Device.Serial }.Where(t => !string.IsNullOrWhiteSpace(t)));
            return string.Join(Separator, new[]
            {
                version.Number.ToString(), version.Created.LocalDateTime.ToString("g"), AppText.Get(version.Origin),
                AppText.Get(version.IsComplete ? "Version_Complete" : "Version_Incomplete"), device,
                version.Agent == null ? "" : AppText.Format("Version_Agent", version.Agent),
                string.IsNullOrWhiteSpace(version.Comment) ? "" : "“" + RowText.ToOneLine(version.Comment) + "”"
            }.Where(t => t.Length > 0));
        }

        /// <summary>
        /// The name of a port, with that of its router: two computers can have ports of the same name (FR-006 of feature 004). A converter
        /// has only one, without a name.
        /// </summary>
        /// <param name="route">Null for a port of this computer.</param>
        public static string GetPort(Route route, string port) => route == null ? port : route.IsConverter ? GetConverter(route) : (route.Name ?? (route.Host.Length > 0 ? route.Host : "?")) + " / " + port;

        public static string GetPort(AdapterInfo adapter) => GetPort(adapter.Route, adapter.Port);

        /// <summary>Port, speed, frame and address.</summary>
        public static string Describe(ConnectionAttempt attempt) => Describe(attempt.Adapter.Route, attempt.Adapter.Port, (SerialConnection)attempt.Settings);

        /// <summary>Speed and frame are not known for a converter.</summary>
        public static string Describe(Route route, string port, SerialConnection settings) => route?.IsConverter == true
            ? AppText.Format("Converter_Settings", GetPort(route, port), settings.Address)
            : AppText.Format("Connection_Settings", GetPort(route, port), settings.BaudRate, settings.Frame, settings.Address);

        /// <summary>What a converter tells about itself, which may be nothing, and where it is.</summary>
        public static string Describe(RouteIdentity converter, Route route)
        {
            var address = converter.Address ?? route.Host;
            var name = string.Join(" ", new[] { converter.Manufacturer, converter.Model, converter.Version }.Where(t => !string.IsNullOrWhiteSpace(t)));
            if (name.Length == 0)
                name = converter.Greeting ?? "";
            return string.IsNullOrWhiteSpace(name) ? AppText.Format("Route_UnknownConverter", address) : AppText.Format("Route_Converter", Shorten(name), address);
        }

        /// <summary>One that has called and has not told its name has its address instead.</summary>
        private static string GetConverter(Route route)
        {
            var name = route.Name;
            var host = Uri.CheckHostName(name ?? "");
            var isAddress = host == UriHostNameType.IPv4 || host == UriHostNameType.IPv6;
            return string.IsNullOrWhiteSpace(name) || isAddress ? AppText.Format("Converter_Name", isAddress ? name : route.Host.Length > 0 ? route.Host : "?") : Shorten(name);
        }

        private static string Shorten(string name)
        {
            name = RowText.ToOneLine(name).Trim();
            return name.Length > MaxConverterName ? name.Substring(0, MaxConverterName) + "…" : name;
        }

        /// <summary>The device that a plan is for, with the connection.</summary>
        public static string Describe(ChangePlan plan)
        {
            var device = plan.Description.Device;
            return string.Join(Separator, new[]
            {
                device.Manufacturer + " " + device.Name.Get(AppText.Language), plan.Device.Model, plan.Device.Firmware, plan.Device.Serial,
                Describe(plan.Attempt)
            }.Where(t => !string.IsNullOrWhiteSpace(t)));
        }

        /// <summary>The description comes from an agent, and no person has checked it since.</summary>
        public static bool IsDoubtful(DeviceDescription description) => description.Device.IsFromAgent && !description.Device.IsVerified;

        /// <summary>The same as a sentence, or null. It has to be seen before every write (FR-036d).</summary>
        public static string DescribeDoubt(DeviceDescription description) => IsDoubtful(description) ? AppText.Get("Proposal_FromAgent") : null;

        /// <summary>For a list of sources.</summary>
        public static string Describe(ComparisonSource source, ParameterArchive openFile) => source.IsDevice
            ? AppText.Get("Source_Device")
            : (source.File == openFile ? "" : Path.GetFileName(source.File.Path) + Separator) + Describe(source.Version);

        /// <summary>File and number.</summary>
        public static string GetName(ComparisonSource source) => source.IsDevice
            ? AppText.Get("Source_Device")
            : Path.GetFileName(source.File.Path) + Separator + AppText.Format("Source_Version", source.Version.Number);

        /// <summary>For the header of a column; the file is named only if it is not the open one.</summary>
        public static string GetHeader(ComparisonSource source, ParameterArchive openFile)
        {
            if (source.IsDevice)
                return AppText.Get("Source_Device");
            var version = AppText.Format("Header_Version", source.Version.Number);
            if (source.File == openFile)
                return version;
            var name = Path.GetFileNameWithoutExtension(source.File.Path);
            return (name.Length > MaxFileName ? name.Substring(0, MaxFileName) + "…" : name) + Separator + version;
        }
    }
}

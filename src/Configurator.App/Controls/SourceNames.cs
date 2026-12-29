using System.IO;
using System.Linq;
using Configurator.App.Localization;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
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

        /// <summary>Number, time, origin, completeness, device and comment of a version.</summary>
        public static string Describe(ValueVersion version)
        {
            var device = version.Device == null ? "" : string.Join(" ", new[] { version.Device.Model, version.Device.Firmware, version.Device.Serial }.Where(t => !string.IsNullOrWhiteSpace(t)));
            return string.Join(Separator, new[]
            {
                version.Number.ToString(), version.Created.LocalDateTime.ToString("g"), AppText.Get(version.Origin),
                AppText.Get(version.IsComplete ? "Version_Complete" : "Version_Incomplete"), device,
                string.IsNullOrWhiteSpace(version.Comment) ? "" : "“" + RowText.ToOneLine(version.Comment) + "”"
            }.Where(t => t.Length > 0));
        }

        /// <summary>The name of a port, with that of its router: two computers can have ports of the same name (FR-006 of feature 004).</summary>
        /// <param name="route">Null for a port of this computer.</param>
        public static string GetPort(Route route, string port) => route == null ? port : (route.Name ?? (route.Host.Length > 0 ? route.Host : "?")) + " / " + port;

        public static string GetPort(AdapterInfo adapter) => GetPort(adapter.Route, adapter.Port);

        /// <summary>Port, speed, frame and address.</summary>
        public static string Describe(ConnectionAttempt attempt) => Describe(GetPort(attempt.Adapter), (ModbusRtuConnection)attempt.Settings);

        public static string Describe(string port, ModbusRtuConnection settings) =>
            AppText.Format("Connection_Settings", port, settings.BaudRate, settings.Frame, settings.Address);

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

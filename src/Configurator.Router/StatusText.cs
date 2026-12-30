using System.Globalization;
using Configurator.App.Localization;
using Configurator.Core.Communication;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;

namespace Configurator.Router
{
    /// <summary>What the window and the command line say about the state of the router.</summary>
    internal static class StatusText
    {
        /// <summary>Without a main program.</summary>
        /// <param name="settings">As the user knows them.</param>
        public static string DescribeIdle(RouterSettings settings) => settings.Direction == RouteDirection.Calls
            ? AppText.Format("State_Calling", settings.Host, ToText(settings.NetworkPort))
            : AppText.Format("State_Waiting", ToText(settings.NetworkPort));

        public static string DescribeSpeed(ModbusRtuConnection settings) => ToText(settings.BaudRate) + " " + settings.Frame;

        /// <summary>The common texts are written for the main program; at a router that calls some would point to the wrong side.</summary>
        public static string Describe(RouteFailure failure, bool isCalling) =>
            isCalling && failure.Kind == RouteFailureKind.NotReachable ? AppText.Get("Failure_NotReachable") :
            isCalling && failure.Kind == RouteFailureKind.NotARouter ? AppText.Get("Failure_NotTheProgram") : DeviceText.Get(failure, AppText.Language);

        /// <summary>Null if every serial port works.</summary>
        public static string DescribePortFailure(RouterStatus status) =>
            status.PortFailure == null ? null : status.FailedPort + ": " + DeviceText.Get(status.PortFailure, AppText.Language);

        public static string ToText(int number) => number.ToString(CultureInfo.InvariantCulture);
    }
}

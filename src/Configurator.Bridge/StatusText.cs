using System;
using System.Globalization;
using Configurator.App.Localization;
using Configurator.Core.Bridging;

namespace Configurator.Bridge
{
    /// <summary>What the window and the command line say about the state of the bridge.</summary>
    internal static class StatusText
    {
        /// <summary>Name and address of the MCP server; the name is only what it tells about itself.</summary>
        public static string DescribeServer(BridgeStatus status) => status.ServerName == null ? status.ServerAddress : status.ServerName + " (" + status.ServerAddress + ")";

        public static string Describe(BridgeFailure failure)
        {
            switch (failure.Kind)
            {
                case BridgeFailureKind.OuterPortInUse: return AppText.Get("Failure_OuterPortInUse");
                case BridgeFailureKind.AgentPortInUse: return AppText.Get("Failure_AgentPortInUse");
                case BridgeFailureKind.NotAllowed: return AppText.Get("Failure_NotAllowed");
                case BridgeFailureKind.AddressMissing: return AppText.Get("Failure_AddressMissing");
                case BridgeFailureKind.WrongKey: return AppText.Get("Failure_WrongKey");
                case BridgeFailureKind.WrongVersion: return AppText.Get("Failure_WrongVersion");
                case BridgeFailureKind.InUse: return AppText.Get("Failure_InUse");
                case BridgeFailureKind.NotAServer: return AppText.Get("Failure_NotAServer");
                default: return AppText.Format("Failure_Other", ToText(failure.SystemCode));
            }
        }

        public static string DescribeState(BridgeStatus status, int port) => status.State == BridgeState.Connected
            ? AppText.Format("State_ConnectedSince", DescribeServer(status), ToTime(status.Since)) : AppText.Format("State_Waiting", ToText(port));

        /// <summary>Only numbers and a time; there is nothing else about requests (FR-030).</summary>
        public static string DescribeRequests(BridgeStatus status) =>
            AppText.Format("Window_Counts", status?.Requests ?? 0, status?.Answers ?? 0, status?.Failures ?? 0, ToTime(status?.LastRequest));

        /// <summary>Of many callers only the number and the last one; null if nobody was refused.</summary>
        public static string DescribeRefusals(BridgeStatus status) => status.Refusal == null ? null
            : status.Refusals < 2 ? Describe(status.Refusal) : AppText.Format("State_RefusedMany", status.Refusals, Describe(status.Refusal));

        public static string Describe(BridgeRefusal refusal) => AppText.Format("State_Refused", refusal.Address, Describe(refusal.Failure));

        /// <summary>Null if the settings that an agent has got are still valid.</summary>
        public static string Describe(LostValidity lost)
        {
            switch (lost)
            {
                case LostValidity.Unreadable: return AppText.Get("Lost_Unreadable");
                case LostValidity.OtherAddress: return AppText.Get("Lost_OtherAddress");
                case LostValidity.Moved: return AppText.Get("Lost_Moved");
                default: return null;
            }
        }

        /// <summary>Address and port for whoever calls from the internet, or "" if there is none.</summary>
        public static string DescribePublicAddress(BridgeForwarding forwarding) => forwarding?.State == ForwardingState.Active && forwarding.IsReachable
            ? forwarding.PublicAddress + ":" + ToText(forwarding.PublicPort) : "";

        /// <summary>What there is to know about the forwarding, and what can be done; null if there is nothing.</summary>
        /// <param name="port">The outer port.</param>
        public static string Describe(BridgeForwarding forwarding, int port)
        {
            switch (forwarding.State)
            {
                case ForwardingState.Searching: return AppText.Get("Forward_Searching");
                case ForwardingState.Active:
                    var text = forwarding.IsReachable ? AppText.Get("Forward_Reach")
                        : forwarding.PublicAddress == null ? AppText.Format("Forward_NoAddress", ToText(forwarding.PublicPort)) : AppText.Format("Forward_NotPublic", forwarding.PublicAddress);
                    return forwarding.IsUnlimited ? text + " " + AppText.Get("Forward_Unlimited") : text;
                case ForwardingState.Failed: return Describe(forwarding.Failure, port) + " " + AppText.Format("Forward_ByHand", ToText(port));
                default: return null;
            }
        }

        private static string Describe(ForwardingFailure failure, int port)
        {
            switch (failure.Kind)
            {
                case ForwardingFailureKind.NotFound: return AppText.Get("Forward_NotFound");
                case ForwardingFailureKind.Refused: return AppText.Get("Forward_Refused");
                case ForwardingFailureKind.Taken: return AppText.Format("Forward_Taken", ToText(port));
                case ForwardingFailureKind.CannotBeNoted: return AppText.Get("Forward_CannotBeNoted");
                case ForwardingFailureKind.Unusable: return AppText.Get("Forward_Unusable");
                default: return AppText.Format("Forward_Other", ToText(failure.Code));
            }
        }

        /// <summary>Null if nothing was left.</summary>
        public static string Describe(LeftForwarding left)
        {
            switch (left)
            {
                case LeftForwarding.Removed: return AppText.Get("Forward_LeftRemoved");
                case LeftForwarding.Remaining: return AppText.Format("Forward_LeftRemaining", BridgeForwarding.Description);
                default: return null;
            }
        }

        public static string ToTime(DateTimeOffset? time) => time?.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture) ?? "–";

        public static string ToText(int number) => number.ToString(CultureInfo.InvariantCulture);
    }
}

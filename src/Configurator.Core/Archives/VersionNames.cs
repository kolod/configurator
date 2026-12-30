using System.Collections.Generic;
using Configurator.Core.Routing;

namespace Configurator.Core.Archives
{
    /// <summary>The words of contracts/values-json.md.</summary>
    internal static class VersionNames
    {
        public static readonly IReadOnlyDictionary<string, ValueOrigin> Origins = new Dictionary<string, ValueOrigin>
        {
            ["device"] = ValueOrigin.Device,
            ["manual"] = ValueOrigin.Manual,
            ["before-restore"] = ValueOrigin.BeforeRestore
        };

        public static readonly IReadOnlyDictionary<string, UnreadReason> Reasons = new Dictionary<string, UnreadReason>
        {
            ["timeout"] = UnreadReason.Timeout,
            ["rejected"] = UnreadReason.Rejected,
            ["invalid-response"] = UnreadReason.InvalidResponse,
            ["cancelled"] = UnreadReason.Cancelled,
            ["write-only"] = UnreadReason.WriteOnly,
            ["secret"] = UnreadReason.Secret,
            ["unsupported"] = UnreadReason.Unsupported
        };

        public static readonly IReadOnlyDictionary<string, RouteDirection> Directions = new Dictionary<string, RouteDirection>
        {
            ["calls"] = RouteDirection.Calls,
            ["waits"] = RouteDirection.Waits
        };

        /// <summary>Without <see cref="RouteKind.Unknown"/>, which never belongs to a device that answered.</summary>
        public static readonly IReadOnlyDictionary<string, RouteKind> RouteKinds = new Dictionary<string, RouteKind>
        {
            ["router"] = RouteKind.Router,
            ["translating"] = RouteKind.Translating,
            ["transparent"] = RouteKind.Transparent
        };
    }
}

using System.Collections.Generic;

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
    }
}

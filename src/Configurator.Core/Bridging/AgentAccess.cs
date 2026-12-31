using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using Configurator.Core.Routing;

namespace Configurator.Core.Bridging
{
    /// <summary>What has to be right before anything of a request goes to the MCP server (research R-9), and where the agent port may be.</summary>
    internal static class AgentAccess
    {
        public const string Path = "/mcp";
        public const string Methods = "GET, POST, DELETE";
        private const string Scheme = "Bearer ";

        /// <summary>In the order of contracts/agent-port.md.</summary>
        /// <param name="port">Where the agent port is.</param>
        /// <returns>The status with which the request is refused, or 0.</returns>
        public static int Check(HttpRequest request, IPEndPoint port, AgentToken token)
        {
            // Web pages can let a name of theirs point to this computer, but the browser tells the name.
            if (request.Get("Host") != GetHost(port))
                return 421;
            if (request.Get("Origin") != null)
                return 403;
            if (request.Target != Path)
                return 404;
            var access = request.Get("Authorization");
            if (access == null || !access.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase) || !token.Matches(access.Substring(Scheme.Length).Trim(' ')))
                return 401;
            return request.Method == "GET" || request.Method == "POST" || request.Method == "DELETE" ? 0 : 405;
        }

        public static string GetHost(IPEndPoint port) => port.Address + ":" + port.Port.ToString(CultureInfo.InvariantCulture);

        /// <summary>This computer alone, or an address for local networks; one of the internet is refused (FR-021).</summary>
        public static bool IsAllowed(IPAddress address)
        {
            if (address == null || address.AddressFamily != AddressFamily.InterNetwork)
                return false;
            var bytes = address.GetAddressBytes();
            return address.Equals(IPAddress.Loopback) || bytes[0] == 10 || bytes[0] == 172 && bytes[1] >= 16 && bytes[1] < 32 || bytes[0] == 192 && bytes[1] == 168 ||
                   bytes[0] == 169 && bytes[1] == 254;
        }

        /// <summary>The addresses that can be chosen, this computer alone first.</summary>
        public static IReadOnlyList<IPAddress> GetPossible() =>
            new[] { IPAddress.Loopback }.Concat(ReachableAddresses.Get().Select(IPAddress.Parse).Where(IsAllowed)).ToList();
    }
}

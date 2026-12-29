using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Configurator.Core.Routing
{
    /// <summary>Under which addresses this computer can be reached, for the person at the router. Only looks; nothing is sent.</summary>
    internal static class ReachableAddresses
    {
        /// <summary>Those of the network with a way to others first, and the shorter IPv4 ones before IPv6.</summary>
        public static IReadOnlyList<string> Get()
        {
            try
            {
                return NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                    .Select(n => n.GetIPProperties())
                    .SelectMany(p => p.UnicastAddresses.Select(a => new { a.Address, HasGateway = p.GatewayAddresses.Any(g => !g.Address.Equals(IPAddress.Any)) }))
                    .Where(a => IsUseful(a.Address))
                    .OrderBy(a => a.Address.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).ThenBy(a => a.HasGateway ? 0 : 1)
                    .Select(a => a.Address.ToString()).Distinct().ToList();
            }
            catch (NetworkInformationException)
            {
                return new string[0];
            }
        }

        /// <summary>Link-local addresses need the number of a network card, which is another one on each computer.</summary>
        internal static bool IsUseful(IPAddress address)
        {
            if (IPAddress.IsLoopback(address))
                return false;
            if (address.AddressFamily == AddressFamily.InterNetworkV6)
                return !address.IsIPv6LinkLocal && !address.IsIPv6Multicast && !address.IsIPv6SiteLocal && !address.IsIPv6Teredo;
            var bytes = address.GetAddressBytes();
            // A cable from computer to computer without any setup gives such addresses, and they work.
            return address.AddressFamily == AddressFamily.InterNetwork && bytes[0] != 0;
        }
    }
}

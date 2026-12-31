using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

namespace Configurator.Core.Bridging
{
    /// <summary>The internet router has not done what it was asked for.</summary>
    internal sealed class InternetRouterException : Exception
    {
        // From the specification of WANIPConnection.
        public const int NotAuthorized = 606;
        public const int NoSuchEntry = 714;
        public const int Conflict = 718;
        public const int SamePortsNeeded = 724;
        public const int OnlyUnlimited = 725;

        /// <param name="code">0 if there is no usable answer.</param>
        public InternetRouterException(int code, Exception inner = null) : base("Error of the internet router: " + code.ToString(CultureInfo.InvariantCulture), inner) => Code = code;

        public int Code { get; }
    }

    /// <summary>Where the internet router of the local network is; tests give another place.</summary>
    internal sealed class WayToInternet
    {
        /// <summary>The own address in the network of the internet router.</summary>
        public IPAddress Own { get; set; }

        /// <summary>Only its answers count.</summary>
        public IPAddress Gateway { get; set; }

        /// <summary>To which the search is sent. The second one, because a firewall may not know that an answer belongs to a multicast.</summary>
        public IReadOnlyList<IPEndPoint> Targets { get; set; }

        /// <summary>Only looks; nothing is sent.</summary>
        /// <returns>Null without an internet router.</returns>
        public static WayToInternet Find()
        {
            try
            {
                IPAddress own;
                using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    // For UDP this only lets Windows choose the network card. The address is one of those for documentation.
                    socket.Connect(new IPEndPoint(IPAddress.Parse("203.0.113.1"), 9));
                    own = ((IPEndPoint)socket.LocalEndPoint).Address;
                }

                var gateway = NetworkInterface.GetAllNetworkInterfaces().Select(n => n.GetIPProperties()).Where(p => p.UnicastAddresses.Any(a => a.Address.Equals(own)))
                    .SelectMany(p => p.GatewayAddresses).Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
                return gateway == null ? null : new WayToInternet
                    { Own = own, Gateway = gateway, Targets = new[] { new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900), new IPEndPoint(gateway, 1900) } };
            }
            catch (Exception e) when (e is SocketException || e is NetworkInformationException)
            {
                return null;
            }
        }
    }

    /// <summary>A forwarding as the internet router tells it.</summary>
    internal sealed class ForwardingEntry
    {
        public string Client { get; set; }
        public string Port { get; set; }
        public string Description { get; set; }
    }

    /// <summary>
    /// The internet router by UPnP: search, description and SOAP (research R-6). Its answers are untrusted: only those from the standard gateway
    /// count, no address in them leads to another host, and they are limited in size and time (FR-012).
    /// </summary>
    internal sealed class InternetRouter
    {
        internal const int MaxAnswer = 256 * 1024;
        private const int MaxDescriptions = 4;
        private static readonly Regex Service = new Regex(@"^urn:schemas-upnp-org:service:WAN(IP|PPP)Connection:[12]\z", RegexOptions.CultureInvariant);

        private static readonly string[] Wanted =
        {
            "urn:schemas-upnp-org:device:InternetGatewayDevice:1", "urn:schemas-upnp-org:device:InternetGatewayDevice:2",
            "urn:schemas-upnp-org:service:WANIPConnection:1", "urn:schemas-upnp-org:service:WANPPPConnection:1"
        };

        private readonly Uri _control;
        private readonly string _service;
        private readonly TimeSpan _limit;

        private InternetRouter(Uri control, string service, string id, TimeSpan limit) => (_control, _service, Id, _limit) = (control, service, id, limit);

        /// <summary>By which it is recognised later; without spaces.</summary>
        public string Id { get; }

        /// <param name="cancelled">Ends the search and every request.</param>
        /// <returns>Null if no internet router with UPnP answers.</returns>
        public static InternetRouter Find(WayToInternet way, BridgeTimes times, CancellationToken cancelled)
        {
            var seen = new HashSet<string>();
            InternetRouter idle = null;
            try
            {
                using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    socket.Bind(new IPEndPoint(way.Own, 0));
                    socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 2);
                    socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, way.Own.GetAddressBytes());
                    var watch = Stopwatch.StartNew();
                    var buffer = new byte[4096];
                    // Datagrams can be lost, so everything is asked twice.
                    for (var sent = 0; watch.Elapsed < times.ForwardingSearch && !cancelled.IsCancellationRequested;)
                    {
                        if (sent < 2 && watch.Elapsed.Ticks >= sent * times.ForwardingSearch.Ticks / 4)
                        {
                            Ask(socket, way);
                            sent++;
                        }

                        if (!socket.Poll(50000, SelectMode.SelectRead))
                            continue;
                        var location = Receive(socket, buffer, way.Gateway);
                        if (location == null || seen.Count >= MaxDescriptions || !seen.Add(location.AbsoluteUri))
                            continue;
                        foreach (var router in Describe(location, times.ForwardingAnswer, cancelled))
                        {
                            // A device can have several connections, of which only one is in use.
                            if (router.IsConnected(cancelled))
                                return router;
                            idle = idle ?? router;
                        }
                    }
                }
            }
            catch (SocketException)
            {
                // The network has gone.
            }

            return idle;
        }

        /// <returns>Null if it tells none.</returns>
        /// <exception cref="InternetRouterException"/>
        public IPAddress GetPublicAddress(CancellationToken cancelled) =>
            IPAddress.TryParse(Get(Call("GetExternalIPAddress", cancelled), "NewExternalIPAddress"), out var address) && address.AddressFamily == AddressFamily.InterNetwork &&
            !address.Equals(IPAddress.Any) ? address : null;

        /// <returns>Null if the port is free.</returns>
        /// <exception cref="InternetRouterException"/>
        public ForwardingEntry GetEntry(int port, CancellationToken cancelled)
        {
            try
            {
                var answer = Call("GetSpecificPortMappingEntry", cancelled, GetKey(port));
                return new ForwardingEntry { Client = Get(answer, "NewInternalClient"), Port = Get(answer, "NewInternalPort"), Description = Get(answer, "NewPortMappingDescription") };
            }
            catch (InternetRouterException e) when (e.Code == InternetRouterException.NoSuchEntry)
            {
                return null;
            }
        }

        /// <summary>Also renews. An entry of another program on this computer would be replaced, so it has to be looked for before.</summary>
        /// <param name="seconds">0 for one without an end.</param>
        /// <exception cref="InternetRouterException"/>
        public void Add(int port, IPAddress client, int clientPort, string description, int seconds, CancellationToken cancelled) =>
            Call("AddPortMapping", cancelled, GetKey(port).Concat(new[]
            {
                ("NewInternalPort", ToText(clientPort)), ("NewInternalClient", client.ToString()), ("NewEnabled", "1"), ("NewPortMappingDescription", description),
                ("NewLeaseDuration", ToText(seconds))
            }).ToArray());

        /// <exception cref="InternetRouterException"/>
        public void Remove(int port, CancellationToken cancelled) => Call("DeletePortMapping", cancelled, GetKey(port));

        private static (string, string)[] GetKey(int port) => new[] { ("NewRemoteHost", ""), ("NewExternalPort", ToText(port)), ("NewProtocol", "TCP") };
        private static string ToText(int number) => number.ToString(CultureInfo.InvariantCulture);

        private static void Ask(Socket socket, WayToInternet way)
        {
            foreach (var target in way.Targets)
                foreach (var wanted in Wanted)
                    socket.SendTo(Encoding.ASCII.GetBytes("M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 1\r\nST: " + wanted + "\r\n\r\n"), target);
        }

        /// <returns>Null if it is not an answer that counts.</returns>
        private static Uri Receive(Socket socket, byte[] buffer, IPAddress gateway)
        {
            EndPoint sender = new IPEndPoint(IPAddress.Any, 0);
            int length;
            try
            {
                length = socket.ReceiveFrom(buffer, ref sender);
            }
            catch (SocketException)
            {
                // Too long, or a message that something could not be delivered.
                return null;
            }

            if (!((IPEndPoint)sender).Address.Equals(gateway))
                return null;
            var lines = Encoding.ASCII.GetString(buffer, 0, length).Split(new[] { "\r\n" }, StringSplitOptions.None);
            if (!lines[0].StartsWith("HTTP/1.1 200", StringComparison.OrdinalIgnoreCase))
                return null;
            var location = lines.FirstOrDefault(l => l.StartsWith("LOCATION:", StringComparison.OrdinalIgnoreCase))?.Substring(9).Trim();
            return Uri.TryCreate(location, UriKind.Absolute, out var address) && IsOf(address, gateway) ? address : null;
        }

        /// <summary>A name is refused too: whoever answers for it could give the address of somebody else.</summary>
        private static bool IsOf(Uri address, IPAddress gateway) =>
            address.Scheme == Uri.UriSchemeHttp && address.UserInfo.Length == 0 && IPAddress.TryParse(address.Host, out var host) && host.Equals(gateway);

        private static List<InternetRouter> Describe(Uri location, TimeSpan limit, CancellationToken cancelled)
        {
            var found = new List<InternetRouter>();
            try
            {
                var description = Send(location, null, null, limit, cancelled, out var status);
                if (status != HttpStatusCode.OK)
                    return found;
                var gateway = IPAddress.Parse(location.Host);
                var id = Regex.Replace(Get(description, "UDN"), "[^!-~]", "");
                foreach (var service in description.Descendants().Where(e => e.Name.LocalName == "service"))
                {
                    var type = Get(service, "serviceType");
                    var start = Get(description, "URLBase");
                    if (Service.IsMatch(type) && Uri.TryCreate(Uri.TryCreate(start, UriKind.Absolute, out var given) ? given : location, Get(service, "controlURL"), out var control) && IsOf(control, gateway))
                        found.Add(new InternetRouter(control, type, id.Length == 0 ? "-" : id.Substring(0, Math.Min(id.Length, 100)), limit));
                }
            }
            catch (InternetRouterException)
            {
                // Another description may be better.
            }

            return found;
        }

        private bool IsConnected(CancellationToken cancelled)
        {
            try
            {
                return Get(Call("GetStatusInfo", cancelled), "NewConnectionStatus") == "Connected";
            }
            catch (InternetRouterException)
            {
                return false;
            }
        }

        /// <summary>The text of the first element with this name, or "".</summary>
        private static string Get(XContainer answer, string name) => answer.Descendants().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim() ?? "";

        private XDocument Call(string action, CancellationToken cancelled, params (string Name, string Value)[] arguments)
        {
            var body = "<?xml version=\"1.0\"?>\r\n<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\"><s:Body><u:" +
                       action + " xmlns:u=\"" + _service + "\">" + string.Concat(arguments.Select(a => "<" + a.Name + ">" + SecurityElement.Escape(a.Value) + "</" + a.Name + ">")) +
                       "</u:" + action + "></s:Body></s:Envelope>";
            var answer = Send(_control, "\"" + _service + "#" + action + "\"", body, _limit, cancelled, out var status);
            if (status == HttpStatusCode.OK && answer.Descendants().Any(e => e.Name.LocalName == action + "Response"))
                return answer;
            throw new InternetRouterException(int.TryParse(Get(answer, "errorCode"), NumberStyles.None, CultureInfo.InvariantCulture, out var code) ? code : 0);
        }

        /// <param name="action">Null to get a description.</param>
        /// <exception cref="InternetRouterException">Code 0.</exception>
        private static XDocument Send(Uri address, string action, string body, TimeSpan limit, CancellationToken cancelled, out HttpStatusCode status)
        {
            try
            {
                using (var time = CancellationTokenSource.CreateLinkedTokenSource(cancelled))
                {
                    var request = (HttpWebRequest)WebRequest.Create(address);
                    request.Proxy = null;
                    request.AllowAutoRedirect = false;
                    request.KeepAlive = false;
                    request.ServicePoint.Expect100Continue = false;
                    // The limit is for everything together, also for an answer that comes byte by byte.
                    time.CancelAfter(limit);
                    using (time.Token.Register(request.Abort))
                    {
                        if (action != null)
                        {
                            request.Method = "POST";
                            request.ContentType = "text/xml; charset=\"utf-8\"";
                            request.Headers.Add("SOAPAction", action);
                            var bytes = Encoding.UTF8.GetBytes(body);
                            request.ContentLength = bytes.Length;
                            using (var stream = request.GetRequestStream())
                                stream.Write(bytes, 0, bytes.Length);
                        }

                        using (var response = GetResponse(request))
                        {
                            status = response.StatusCode;
                            using (var stream = response.GetResponseStream())
                                return Read(stream);
                        }
                    }
                }
            }
            catch (Exception e) when (e is WebException || e is IOException || e is XmlException || e is InvalidOperationException || e is NotSupportedException || e is ArgumentException)
            {
                throw new InternetRouterException(0, e);
            }
        }

        private static HttpWebResponse GetResponse(HttpWebRequest request)
        {
            try
            {
                return (HttpWebResponse)request.GetResponse();
            }
            catch (WebException e) when (e.Response is HttpWebResponse refused)
            {
                // The error codes come with status 500.
                return refused;
            }
        }

        private static XDocument Read(Stream stream)
        {
            var content = new MemoryStream();
            var buffer = new byte[8192];
            for (var count = stream.Read(buffer, 0, buffer.Length); count > 0; count = stream.Read(buffer, 0, buffer.Length))
            {
                content.Write(buffer, 0, count);
                if (content.Length > MaxAnswer)
                    throw new IOException("The answer is too long.");
            }

            content.Position = 0;
            using (var reader = XmlReader.Create(content, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                return XDocument.Load(reader);
        }
    }
}

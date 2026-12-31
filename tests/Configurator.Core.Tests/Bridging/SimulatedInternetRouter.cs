using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Configurator.Core.Bridging;

namespace Configurator.Core.Tests.Bridging
{
    /// <summary>An internet router with UPnP on this computer. Its answers are like those of the real one that was tried (research R-6).</summary>
    internal sealed class SimulatedInternetRouter : IDisposable
    {
        public const string Service = "urn:schemas-upnp-org:service:WANIPConnection:1";
        private const string Id = "uuid:5a1c0f7e-0000-4000-8000-000000000001";

        public sealed class Entry
        {
            public string Client, Port, Description, Seconds;
            public override string ToString() => string.Join(" ", Client, Port, Description, Seconds);
        }

        private readonly Socket _search = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        private readonly TcpListener _listener = new TcpListener(IPAddress.Loopback, 0);
        private readonly ConcurrentQueue<TcpClient> _clients = new ConcurrentQueue<TcpClient>();
        private int _searches;
        private int _ways;
        private volatile bool _isClosed;

        public SimulatedInternetRouter()
        {
            _search.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            _listener.Start();
            Location = $"http://127.0.0.1:{Port}/rootDesc.xml";
            Task.Factory.StartNew(AnswerSearches, TaskCreationOptions.LongRunning);
            Task.Factory.StartNew(Accept, TaskCreationOptions.LongRunning);
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        /// <summary>By the outer port.</summary>
        public ConcurrentDictionary<int, Entry> Entries { get; } = new ConcurrentDictionary<int, Entry>();

        /// <summary>All calls, as the action with its arguments.</summary>
        public ConcurrentQueue<string> Calls { get; } = new ConcurrentQueue<string>();

        public int Searches => Volatile.Read(ref _searches);

        // How it behaves; can be changed at any time.
        public volatile bool IsSilent;
        public volatile bool AllowsOnlyUnlimited;
        public volatile string PublicAddress = "203.0.113.7";
        public volatile string Location;
        public volatile string ControlAddress = "/ctl/IPConn";
        public volatile string BaseAddress;
        public volatile string ServiceType = Service;

        /// <summary>Changes the description before it is sent.</summary>
        public Func<string, string> Change { get; set; } = description => description;

        /// <summary>The computer that the answer to a search comes from.</summary>
        public volatile string Sender;

        /// <summary>Gives the error for an action and a port, or 0.</summary>
        public Func<string, int, int> Refuse { get; set; } = (action, port) => 0;

        /// <summary>Takes over a connection after a request, given as its first line, or returns false.</summary>
        public Func<string, Stream, bool> TakeOver { get; set; } = (request, stream) => false;

        /// <summary>The own address of the computer that asks.</summary>
        public volatile IPAddress Own = IPAddress.Loopback;

        /// <summary>For <see cref="LocalBridge.CreateHost(BridgeSettings, int)"/> in another process.</summary>
        public int SearchPort => ((IPEndPoint)_search.LocalEndPoint).Port;

        public WayToInternet GetWay()
        {
            Interlocked.Increment(ref _ways);
            return new WayToInternet { Own = Own, Gateway = IPAddress.Loopback, Targets = new[] { (IPEndPoint)_search.LocalEndPoint } };
        }

        /// <summary>
        /// Until the bridge, whose last call has been seen, waits for its next time: it looks at its own address again and again then. Time that
        /// passes before would not count.
        /// </summary>
        public void WaitForRest()
        {
            var before = Volatile.Read(ref _ways);
            LocalBridge.Wait(() => Volatile.Read(ref _ways) >= before + 2);
        }

        public int Count(string action) => Calls.Count(c => c.StartsWith(action, StringComparison.Ordinal));

        /// <summary>As after a program that was killed: its forwarding without an end is still here and in its settings file.</summary>
        public void LeaveBehind(string settingsPath)
        {
            AllowsOnlyUnlimited = true;
            var settings = BridgeSettings.Load(settingsPath);
            settings.IsForwardingWanted = true;
            settings.Prepare();
            (settings.OuterPort, settings.AgentPort) = (0, 0);
            KeyValuePair<int, Entry> entry;
            string note;
            using (var host = LocalBridge.CreateHost(settings, TimeSpan.Zero, this))
            {
                host.Start();
                LocalBridge.Wait(() => host.Status.Forwarding.State == ForwardingState.Active);
                (entry, note) = (Entries.Single(), settings.ForwardingLeftBehind);
            }

            Entries[entry.Key] = entry.Value;
            settings = BridgeSettings.Load(settingsPath);
            settings.IsForwardingWanted = false;
            settings.NoteForwarding(note);
            settings.Save();
        }

        private void AnswerSearches()
        {
            var buffer = new byte[4096];
            while (!_isClosed)
            {
                try
                {
                    EndPoint sender = new IPEndPoint(IPAddress.Any, 0);
                    var text = Encoding.ASCII.GetString(buffer, 0, _search.ReceiveFrom(buffer, ref sender));
                    Interlocked.Increment(ref _searches);
                    var wanted = text.Split(new[] { "\r\n" }, StringSplitOptions.None).Single(l => l.StartsWith("ST: ")).Substring(4);
                    if (IsSilent || !text.StartsWith("M-SEARCH * HTTP/1.1\r\n") || wanted.Contains("PPP"))
                        continue;
                    var answer = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nCACHE-CONTROL: max-age=120\r\nST: {wanted}\r\nUSN: {Id}::{wanted}\r\nEXT:\r\nSERVER: Simulated\r\nLocation: {Location}\r\n\r\n");
                    if (Sender == null)
                        _search.SendTo(answer, sender);
                    else
                        using (var other = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                        {
                            other.Bind(new IPEndPoint(IPAddress.Parse(Sender), 0));
                            other.SendTo(answer, sender);
                        }
                }
                catch (SocketException) when (!_isClosed)
                {
                    // Whoever asked has gone already.
                }
                catch (Exception e) when (e is SocketException || e is ObjectDisposedException)
                {
                    return;
                }
            }
        }

        private void Accept()
        {
            while (!_isClosed)
            {
                try
                {
                    var client = _listener.AcceptTcpClient();
                    _clients.Enqueue(client);
                    Task.Factory.StartNew(() => Serve(client), TaskCreationOptions.LongRunning);
                }
                catch (Exception e) when (e is SocketException || e is ObjectDisposedException || e is InvalidOperationException)
                {
                    return;
                }
            }
        }

        private void Serve(TcpClient client)
        {
            try
            {
                using (client)
                using (var stream = client.GetStream())
                {
                    var head = "";
                    while (!head.EndsWith("\r\n\r\n"))
                    {
                        var next = stream.ReadByte();
                        if (next < 0)
                            return;
                        head += (char)next;
                    }

                    var lines = head.Split(new[] { "\r\n" }, StringSplitOptions.None);
                    var length = lines.FirstOrDefault(l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
                    var body = new byte[length == null ? 0 : int.Parse(length.Substring(15), CultureInfo.InvariantCulture)];
                    for (var i = 0; i < body.Length;)
                    {
                        var count = stream.Read(body, i, body.Length - i);
                        if (count == 0)
                            return;
                        i += count;
                    }

                    if (TakeOver(lines[0], stream))
                        return;
                    if (lines[0].StartsWith("GET /rootDesc.xml "))
                        Send(stream, "200 OK", Change(Describe()));
                    else if (lines[0].StartsWith("POST /ctl/IPConn "))
                        Call(stream, lines, Encoding.UTF8.GetString(body));
                    else
                        Send(stream, "404 Not Found", "");
                }
            }
            catch (Exception e) when (e is IOException || e is ObjectDisposedException || e is SocketException)
            {
                // The other side has given up.
            }
        }

        public static void Send(Stream stream, string status, string text, string fields = "")
        {
            var body = Encoding.UTF8.GetBytes(text);
            var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/xml; charset=\"utf-8\"\r\n{fields}Connection: close\r\nContent-Length: {body.Length}\r\n\r\n");
            stream.Write(head, 0, head.Length);
            stream.Write(body, 0, body.Length);
        }

        private string Describe() =>
            "<?xml version=\"1.0\"?>\n<root xmlns=\"urn:schemas-upnp-org:device-1-0\">" + (BaseAddress == null ? "" : $"<URLBase>{BaseAddress}</URLBase>") +
            $"<device><deviceType>urn:schemas-upnp-org:device:InternetGatewayDevice:1</deviceType><UDN>{Id}</UDN><serviceList><service>" +
            "<serviceType>urn:schemas-upnp-org:service:Layer3Forwarding:1</serviceType><controlURL>/ctl/L3F</controlURL></service></serviceList><deviceList><device><serviceList><service>" +
            $"<serviceType>{ServiceType}</serviceType><controlURL>{ControlAddress}</controlURL></service></serviceList></device></deviceList></device></root>";

        private void Call(Stream stream, string[] lines, string body)
        {
            var call = XDocument.Parse(body).Descendants().Single(e => e.Name.NamespaceName == Service);
            var action = call.Name.LocalName;
            var values = call.Elements().ToDictionary(e => e.Name.LocalName.Substring(3), e => e.Value);
            if (!lines.Contains($"SOAPAction: \"{Service}#{action}\"") && !lines.Contains($"SOAPACTION: \"{Service}#{action}\""))
            {
                Fail(401);
                return;
            }

            Calls.Enqueue(string.Join(" ", new[] { action }.Concat(values.Select(v => v.Key + "=" + v.Value))));
            var port = values.TryGetValue("ExternalPort", out var text) ? int.Parse(text, CultureInfo.InvariantCulture) : 0;
            var error = Refuse(action, port);
            Entry present = null;
            if (error == 0 && port != 0 && Entries.TryGetValue(port, out present) && action == "AddPortMapping" && present.Client != values["InternalClient"])
                error = 718;
            if (error == 0 && action == "AddPortMapping" && AllowsOnlyUnlimited && values["LeaseDuration"] != "0")
                error = 725;
            if (error == 0 && action == "GetSpecificPortMappingEntry" && present == null)
                error = 714;
            if (error != 0)
            {
                Fail(error);
                return;
            }

            var answer = "";
            switch (action)
            {
                case "GetStatusInfo":
                    answer = "<NewConnectionStatus>Connected</NewConnectionStatus><NewLastConnectionError>ERROR_NONE</NewLastConnectionError><NewUptime>5</NewUptime>";
                    break;
                case "GetExternalIPAddress":
                    answer = $"<NewExternalIPAddress>{PublicAddress}</NewExternalIPAddress>";
                    break;
                case "GetSpecificPortMappingEntry":
                    answer = $"<NewInternalPort>{present.Port}</NewInternalPort><NewInternalClient>{present.Client}</NewInternalClient><NewEnabled>1</NewEnabled>" +
                             $"<NewPortMappingDescription>{present.Description}</NewPortMappingDescription><NewLeaseDuration>{present.Seconds}</NewLeaseDuration>";
                    break;
                case "AddPortMapping":
                    Entries[port] = new Entry { Client = values["InternalClient"], Port = values["InternalPort"], Description = values["PortMappingDescription"], Seconds = values["LeaseDuration"] };
                    break;
                case "DeletePortMapping":
                    Entries.TryRemove(port, out _);
                    break;
                default:
                    Fail(401);
                    return;
            }

            Send(stream, "200 OK", Wrap($"<u:{action}Response xmlns:u=\"{Service}\">{answer}</u:{action}Response>"));

            void Fail(int code) => Send(stream, "500 Internal Server Error", Wrap("<s:Fault><faultcode>s:Client</faultcode><faultstring>UPnPError</faultstring><detail>" +
                $"<UPnPError xmlns=\"urn:schemas-upnp-org:control-1-0\"><errorCode>{code}</errorCode><errorDescription>x</errorDescription></UPnPError></detail></s:Fault>"));
        }

        private static string Wrap(string content) =>
            "<?xml version=\"1.0\"?>\r\n<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\"><s:Body>" + content + "</s:Body></s:Envelope>\r\n";

        public void Dispose()
        {
            _isClosed = true;
            _search.Dispose();
            _listener.Stop();
            foreach (var client in _clients)
                client.Close();
        }
    }
}

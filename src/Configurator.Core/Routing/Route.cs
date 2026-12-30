using System;

namespace Configurator.Core.Routing
{
    /// <summary>Who makes the network connection, seen from the program that has the <see cref="Route"/> or the settings.</summary>
    public enum RouteDirection { Calls, Waits }

    /// <summary>What is at the other end of the network connection.</summary>
    public enum RouteKind
    {
        /// <summary>The router program of this project.</summary>
        Router,

        /// <summary>A converter of another manufacturer that speaks Modbus TCP.</summary>
        Translating,

        /// <summary>A converter of another manufacturer that passes on the bytes of the line.</summary>
        Transparent,

        /// <summary>A converter behind which no device has answered yet.</summary>
        Unknown
    }

    /// <summary>
    /// How a line behind a network is reached (specs/004-modbus-router/data-model.md). Compared by value without the name, which the
    /// other side tells and can change.
    /// </summary>
    public sealed class Route : IEquatable<Route>
    {
        /// <summary>Proposed by both programs.</summary>
        public const int DefaultPort = 47502;

        /// <summary>The usual port of Modbus TCP.</summary>
        public const int ConverterPort = 502;

        private const int MaxHostLength = 255;

        /// <param name="host">A name or address without a port; empty for <see cref="RouteDirection.Waits"/>.</param>
        /// <param name="name">What the other side has told as its name, or null.</param>
        /// <exception cref="ArgumentException">The host or port is not possible.</exception>
        public Route(RouteDirection direction, string host, int port, RouteKind kind, string name = null)
        {
            host = host?.Trim() ?? "";
            if (direction == RouteDirection.Calls ? !IsHost(host) : host.Length > 0)
                throw new ArgumentException("Not a name or address of a computer.", nameof(host));
            if (!IsPort(port))
                throw new ArgumentOutOfRangeException(nameof(port));
            Direction = direction;
            Host = host;
            Port = port;
            Kind = kind;
            Name = RouteIdentity.Clean(name);
        }

        public RouteDirection Direction { get; }
        public string Host { get; }
        public int Port { get; }
        public RouteKind Kind { get; }

        /// <summary>As told by the other side, or null.</summary>
        public string Name { get; }

        /// <summary>The other side is not the router program of this project, and the connection is not protected.</summary>
        public bool IsConverter => Kind != RouteKind.Router;

        internal Route With(RouteKind kind) => new Route(Direction, Host, Port, kind, Name);

        /// <summary>The same place, whatever is there.</summary>
        internal bool IsSameWay(Route other) => other != null && Equals(other.With(Kind));

        public static bool IsHost(string text) =>
            !string.IsNullOrEmpty(text) && text.Length <= MaxHostLength && text[0] != '[' && Uri.CheckHostName(text) != UriHostNameType.Unknown;

        public static bool IsPort(int port) => port >= 1 && port <= 65535;

        public bool Equals(Route other) => other != null && Direction == other.Direction && Port == other.Port && Kind == other.Kind &&
                                           string.Equals(Host, other.Host, StringComparison.OrdinalIgnoreCase);

        public override bool Equals(object obj) => Equals(obj as Route);
        public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Host) * 397 ^ Port;
        public override string ToString() => $"{Kind} {Direction} {(Host.IndexOf(':') < 0 ? Host : "[" + Host + "]")}:{Port}";
    }
}

using System;
using System.Threading;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Communication;

namespace Configurator.Core.Tests.Routing
{
    /// <summary>
    /// What the router program makes from its arguments, but with simulated lines and only for this computer, for the tests of the
    /// program, which do not see the inner parts of the library.
    /// </summary>
    internal sealed class LocalRouter : IDisposable
    {
        private readonly SimulatedLines _lines;
        private readonly RouteTimes _times = TestRouter.CreateTimes();
        private RouterHost _host;
        private IRouteConnection _main;
        private ILine _line;

        public LocalRouter(SimulatedLines lines) => _lines = lines;

        /// <summary>As the program gave them.</summary>
        public RouterSettings Settings { get; private set; }

        /// <summary>Instead of a free one that Windows chooses.</summary>
        public int RealPort { get; set; }

        public RouterHost Create(RouterSettings settings)
        {
            Settings = settings;
            var local = new RouterSettings { Ports = settings.Ports, NetworkPort = RealPort, Key = settings.Key, Name = settings.Name, Version = settings.Version,
                Direction = settings.Direction, Host = settings.Host == null ? null : "127.0.0.1" };
            return _host = new RouterHost(local, new RouterAccess
            {
                OpenLine = _lines.OpenLine, GetAdapters = () => _lines.Adapters, Clock = _lines.Clock, Times = _times, IsLocal = true
            });
        }

        /// <summary>A main program connects.</summary>
        /// <returns>What the router tells about itself.</returns>
        public RouteIdentity Connect(RouterKey key)
        {
            var route = Settings.Direction == RouteDirection.Calls
                ? new Route(RouteDirection.Waits, null, RealPort, RouteKind.Router)
                : new Route(RouteDirection.Calls, "127.0.0.1", _host.Port, RouteKind.Router);
            _main = RouteConnection.Open(route, key, SystemClock.Instance, _times, CancellationToken.None, null, true);
            return _main.Identity;
        }

        /// <summary>Tries it with another key.</summary>
        public RouteFailureKind ConnectWrongly()
        {
            try
            {
                Connect(RouterKey.Create());
                throw new InvalidOperationException("The router took a wrong key.");
            }
            catch (RouteException e)
            {
                return e.Failure.Kind;
            }
        }

        /// <returns>Whether the port could be opened.</returns>
        public bool OpenLine(int index, ModbusRtuConnection settings)
        {
            try
            {
                _line = _main.OpenLine(_main.Adapters[index], settings, false, CancellationToken.None);
                return true;
            }
            catch (PortException)
            {
                return false;
            }
        }

        /// <summary>The main program reads a parameter through the line that it has opened.</summary>
        /// <returns>The number of received bytes.</returns>
        public int Read(int address = 1) => _line.Exchange(TestRouter.Read(address), CancellationToken.None).Received.Length;

        /// <summary>Why the main program has lost the connection, or null.</summary>
        public PortFailureKind? Loss => _main.Failure?.Kind;

        /// <summary>The adapter is gone.</summary>
        public static void PullOut(SimulatedLine line) => line.Failure = PortFailure.FromOpening(2);

        public void Disconnect() => _main?.Dispose();
        public void Dispose() => Disconnect();
    }
}

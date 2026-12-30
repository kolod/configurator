using System;
using System.Collections.Generic;
using System.Threading;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Routing
{
    /// <summary>An open way to a line behind a network: a <see cref="RouteConnection"/> or a <see cref="ConverterConnection"/>.</summary>
    internal interface IRouteConnection : IDisposable
    {
        /// <summary>With what the other side has told. The kind of a converter can become known only later.</summary>
        Route Route { get; }

        RouteIdentity Identity { get; }

        /// <summary>The ports of a router; for a converter one entry for each kind that is still possible.</summary>
        IReadOnlyList<AdapterInfo> Adapters { get; }

        /// <summary>Why the connection has ended; null while it is open, and after it was disposed.</summary>
        PortFailure Failure { get; }

        /// <summary>The connection has ended by itself. On any thread, once.</summary>
        event Action<IRouteConnection> Lost;

        /// <param name="isSearch">Most requests will have no answer.</param>
        /// <param name="token">Ends the waiting for a converter that has to call again.</param>
        /// <exception cref="PortException">The line cannot be used, or the connection has ended.</exception>
        /// <exception cref="OperationCanceledException"/>
        ILine OpenLine(AdapterInfo adapter, ModbusRtuConnection settings, bool isSearch, CancellationToken token);

        /// <summary>A device has answered on this line, so that the kind of a converter is known.</summary>
        void Confirm(AdapterInfo adapter);
    }

    /// <summary>Who is told and asked while a way is opened or in use. On any thread; every part may be null.</summary>
    internal sealed class RouteListener
    {
        /// <summary>While waiting: for everybody who called and was not let in.</summary>
        public Action<RouteRefusal> OnRefused { get; set; }

        /// <summary>
        /// Whether a converter of another manufacturer may be used, although a router was expected if the second value is true. Blocks
        /// until the user has decided. Without this function only a router is accepted.
        /// </summary>
        public Func<RouteIdentity, bool, bool> Consent { get; set; }

        /// <summary>A converter has to call again (true), or that has ended (false).</summary>
        public Action<bool> OnWaiting { get; set; }
    }
}

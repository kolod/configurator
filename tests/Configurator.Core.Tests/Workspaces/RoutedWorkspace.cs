using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Configurator.Core.Communication;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Routing;
using Configurator.Core.Workspaces;

namespace Configurator.Core.Tests.Workspaces
{
    /// <summary>
    /// A workspace and a real router on this computer, for the tests of the windows, which do not see the inner parts of the library.
    /// </summary>
    internal sealed class RoutedWorkspace : IDisposable
    {
        private readonly TestRouter _router;
        private readonly List<Route> _calls = new List<Route>();

        /// <param name="lines">Those of the router.</param>
        /// <param name="local">With the adapters of this computer.</param>
        public RoutedWorkspace(SimulatedLines lines, SimulatedLines local)
        {
            _router = new TestRouter(lines);
            Workspace = new Workspace(new DeviceAccess
            {
                OpenLine = local.OpenLine,
                Clock = local.Clock,
                GetAdapters = () => local.Adapters,
                OpenRoute = (route, key, token) =>
                {
                    lock (_calls)
                        _calls.Add(route);
                    if (IsUnreachable)
                    {
                        token.WaitHandle.WaitOne(TimeSpan.FromSeconds(20));
                        throw new RouteException(token.IsCancellationRequested ? RouteFailureKind.Cancelled : RouteFailureKind.NotReachable);
                    }

                    return RouteConnection.Open(route, key, SystemClock.Instance, _router.Times, token);
                }
            });
        }

        public Workspace Workspace { get; }
        public Route Route => _router.Route;
        public RouterKey Key => TestRouter.Key;

        /// <summary>Calling takes until it is given up.</summary>
        public bool IsUnreachable { get; set; }

        /// <summary>All attempts to connect to a router.</summary>
        public IReadOnlyList<Route> Calls
        {
            get
            {
                lock (_calls)
                    return _calls.ToList();
            }
        }

        /// <summary>No main program is connected to the router.</summary>
        public bool IsRouterFree => _router.Host.Status.State == RouterState.Waiting;

        public void StopRouter() => _router.Host.Stop();

        public void Dispose()
        {
            Workspace.Dispose();
            _router.Dispose();
        }
    }
}

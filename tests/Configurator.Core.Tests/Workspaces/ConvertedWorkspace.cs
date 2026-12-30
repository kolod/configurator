using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Communication;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Routing;
using Configurator.Core.Workspaces;

namespace Configurator.Core.Tests.Workspaces
{
    /// <summary>
    /// A workspace and a converter of another manufacturer on this computer, for the tests of the windows, which do not see the inner
    /// parts of the library.
    /// </summary>
    internal sealed class ConvertedWorkspace : IDisposable
    {
        private readonly DeviceAccess _access;
        private readonly List<Route> _calls = new List<Route>();

        /// <param name="lines">With the line behind the converter.</param>
        /// <param name="statement">What the converter tells about itself, or null.</param>
        public ConvertedWorkspace(SimulatedLines lines, RouteKind kind, RouteDirection direction = RouteDirection.Calls, params string[] statement)
        {
            Converter = new SimulatedConverter(kind, lines.OpenLine, lines.Adapters[0], direction: direction) { Statement = statement.Length > 0 ? statement : null, NoAnswer = null };
            var times = TestRouter.CreateTimes();
            (times.Recognition, times.Network) = (TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(400));
            _access = new DeviceAccess
            {
                OpenLine = (adapter, settings) => throw new InvalidOperationException("A port of this computer was opened."),
                Clock = lines.Clock,
                GetAdapters = () => new AdapterInfo[0],
                GetReachableAddresses = () => new[] { "192.168.1.20", "10.8.0.3" },
                OpenRoute = (route, key, listener, token) =>
                {
                    lock (_calls)
                        _calls.Add(route);
                    return RouteConnection.Open(route, key, new SkippingClock(), times, token, listener, true);
                }
            };
            Workspace = new Workspace(_access);
        }

        public Workspace Workspace { get; private set; }

        /// <summary>Not started yet.</summary>
        public SimulatedConverter Converter { get; }

        /// <summary>All attempts to connect to it.</summary>
        public IReadOnlyList<Route> Calls
        {
            get
            {
                lock (_calls)
                    return _calls.ToList();
            }
        }

        /// <summary>As if the program were started again.</summary>
        public void StartAgain()
        {
            Workspace.Dispose();
            Workspace = new Workspace(_access);
        }

        public void Dispose()
        {
            Workspace.Dispose();
            Converter.Dispose();
        }
    }
}

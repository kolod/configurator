using System;
using System.Collections.Generic;

namespace Configurator.Core.Routing
{
    /// <summary>How a <see cref="RouterHost"/> works.</summary>
    public sealed class RouterSettings
    {
        /// <summary>The names of the serial ports that the main program may use; no others exist for it.</summary>
        public IReadOnlyList<string> Ports { get; set; } = new string[0];

        /// <summary>Seen from the router: whether it waits for the main program or calls it.</summary>
        public RouteDirection Direction { get; set; } = RouteDirection.Waits;

        /// <summary>The name or address of the main program, needed only for <see cref="RouteDirection.Calls"/>.</summary>
        public string Host { get; set; }

        /// <summary>To wait on for the main program, or that of the main program.</summary>
        public int NetworkPort { get; set; } = Route.DefaultPort;

        public RouterKey Key { get; set; }

        /// <summary>Shown in the main program.</summary>
        public string Name { get; set; } = Environment.MachineName;

        /// <summary>Of the router program, shown in the main program.</summary>
        public string Version { get; set; }
    }
}

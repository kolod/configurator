using System;
using System.Collections.Generic;

namespace Configurator.Core.Routing
{
    /// <summary>How a <see cref="RouterHost"/> works.</summary>
    public sealed class RouterSettings
    {
        /// <summary>The names of the serial ports that the main program may use; no others exist for it.</summary>
        public IReadOnlyList<string> Ports { get; set; } = new string[0];

        /// <summary>To wait on for the main program.</summary>
        public int NetworkPort { get; set; } = Route.DefaultPort;

        public RouterKey Key { get; set; }

        /// <summary>Shown in the main program.</summary>
        public string Name { get; set; } = Environment.MachineName;

        /// <summary>Of the router program, shown in the main program.</summary>
        public string Version { get; set; }
    }
}

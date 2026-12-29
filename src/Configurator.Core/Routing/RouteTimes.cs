using System;

namespace Configurator.Core.Routing
{
    /// <summary>The times of the exchange (contracts/router-exchange.md); tests give shorter ones (research R-18).</summary>
    internal sealed class RouteTimes
    {
        public static readonly RouteTimes Default = new RouteTimes();

        /// <summary>From the beginning of a connection until both sides have proved the key.</summary>
        public TimeSpan Protection { get; set; } = TimeSpan.FromSeconds(10);

        /// <summary>How long the answer to a wrong key is held back, to slow down guessing.</summary>
        public TimeSpan WrongKey { get; set; } = TimeSpan.FromSeconds(1);

        /// <summary>For the network connection itself, with all addresses of a name.</summary>
        public TimeSpan Connecting { get; set; } = TimeSpan.FromSeconds(5);

        /// <summary>A router has told by then that it is one.</summary>
        public TimeSpan Recognition { get; set; } = TimeSpan.FromSeconds(2);

        /// <summary>From one sign of life of the main program to the next.</summary>
        public TimeSpan Alive { get; set; } = TimeSpan.FromSeconds(2);

        /// <summary>Without a complete message the connection is lost.</summary>
        public TimeSpan Loss { get; set; } = TimeSpan.FromSeconds(8);

        /// <summary>How long a request is valid, besides the time in which late answers may be awaited before it.</summary>
        public TimeSpan Validity { get; set; } = TimeSpan.FromSeconds(4);

        /// <summary>For the way of an answer through the network, after everything else that it can need.</summary>
        public TimeSpan Network { get; set; } = TimeSpan.FromSeconds(1);

        /// <summary>For opening or releasing a port; the drivers of some adapters are slow.</summary>
        public TimeSpan Port { get; set; } = TimeSpan.FromSeconds(30);

        /// <summary>Before a router calls again, the last one for all further calls. A wrong key needs the user, so it takes the last one at once.</summary>
        public TimeSpan[] CallAgain { get; set; } = { TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10) };

        /// <summary>How long a connection stays after the last message, so that it still arrives.</summary>
        public TimeSpan Farewell { get; set; } = TimeSpan.FromMilliseconds(500);
    }
}

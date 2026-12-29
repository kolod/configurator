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
    }
}

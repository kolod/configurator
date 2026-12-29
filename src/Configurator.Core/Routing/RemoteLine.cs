namespace Configurator.Core.Routing
{
    /// <summary>A serial port that a router offers.</summary>
    internal sealed class RemoteLine
    {
        /// <param name="number">From 1; the router and the main program use it instead of the name.</param>
        public RemoteLine(int number, string port, string name, string serial, string vid, string pid)
        {
            Number = number;
            Port = port;
            Name = name;
            Serial = serial;
            Vid = vid;
            Pid = pid;
        }

        public int Number { get; }
        public string Port { get; }

        // Null if not known.
        public string Name { get; }
        public string Serial { get; }
        public string Vid { get; }
        public string Pid { get; }
    }
}

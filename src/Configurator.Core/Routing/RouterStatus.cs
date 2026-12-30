using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Routing
{
    public enum RouterState
    {
        Stopped,

        /// <summary>For a main program that calls.</summary>
        Waiting,

        /// <summary>The main program, again and again until it answers.</summary>
        Calling,
        Connected
    }

    /// <summary>What a router is doing. It never has the contents of requests or answers (FR-025).</summary>
    public sealed class RouterStatus
    {
        internal RouterStatus(RouterState state, string address = null) => (State, Address) = (state, address);

        private RouterStatus(RouterStatus other) => (State, Address, Port, Settings, Requests, Answers, MissingAnswers, Failure, FailedPort, PortFailure) =
            (other.State, other.Address, other.Port, other.Settings, other.Requests, other.Answers, other.MissingAnswers, other.Failure, other.FailedPort, other.PortFailure);

        public RouterState State { get; }

        /// <summary>Of the main program; null if none is connected.</summary>
        public string Address { get; }

        /// <summary>The open serial port, or null.</summary>
        public string Port { get; private set; }

        /// <summary>Speed and frame of the open port; the address in them means nothing.</summary>
        public ModbusRtuConnection Settings { get; private set; }

        /// <summary>Sent on the lines since the main program connected.</summary>
        public long Requests { get; private set; }

        public long Answers { get; private set; }
        public long MissingAnswers { get; private set; }

        /// <summary>Why the network port cannot be used, the last main program was not let in, or the last call had no success; null if all is well.</summary>
        public RouteFailure Failure { get; private set; }

        /// <summary>The serial port that failed last, until it works again; otherwise null.</summary>
        public string FailedPort { get; private set; }

        public PortFailure PortFailure { get; private set; }

        internal RouterStatus With(RouteFailure failure) => new RouterStatus(this) { Failure = failure };

        internal RouterStatus WithLine(string port, ModbusRtuConnection settings)
        {
            var status = new RouterStatus(this) { Port = port, Settings = settings };
            if (port != null && port == FailedPort)
                (status.FailedPort, status.PortFailure) = (null, null);
            return status;
        }

        internal RouterStatus WithFailedLine(string port, PortFailure failure) =>
            new RouterStatus(this) { Port = null, Settings = null, FailedPort = port, PortFailure = failure };

        internal RouterStatus WithRequest(bool isAnswered) => new RouterStatus(this)
            { Requests = Requests + 1, Answers = Answers + (isAnswered ? 1 : 0), MissingAnswers = MissingAnswers + (isAnswered ? 0 : 1) };
    }
}

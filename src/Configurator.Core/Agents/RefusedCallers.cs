using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

namespace Configurator.Core.Agents
{
    /// <summary>
    /// Counts those who were sent away at the port, so that they cannot fill the log: for each cause at most one line in a time (research R-14).
    /// Used from several threads.
    /// </summary>
    internal sealed class RefusedCallers
    {
        private sealed class Count
        {
            public IPAddress Address { get; set; }
            public long Callers { get; set; }
            public bool IsWaiting { get; set; }
        }

        private readonly Action<string, IPAddress, long> _write;
        private readonly TimeSpan _every;
        private readonly Dictionary<string, Count> _counts = new Dictionary<string, Count>();
        private readonly object _lock = new object();
        private bool _isOver;

        /// <param name="write">Cause, address of the last one, and number since the last line of this cause.</param>
        public RefusedCallers(TimeSpan every, Action<string, IPAddress, long> write) => (_every, _write) = (every, write);

        /// <param name="status">As in <see cref="Bridging.AgentPort.OnRefused"/>.</param>
        public void Add(IPAddress address, int status)
        {
            var cause = GetCause(status);
            lock (_lock)
            {
                if (_isOver)
                    return;
                if (!_counts.TryGetValue(cause, out var count))
                    _counts.Add(cause, count = new Count());
                (count.Address, count.Callers) = (address, count.Callers + 1);
                if (!count.IsWaiting)
                    Write(cause, count);
            }
        }

        /// <summary>Writes what is still counted. Later callers are those that the end of the access itself has sent away.</summary>
        public void End()
        {
            lock (_lock)
            {
                if (_isOver)
                    return;
                _isOver = true;
                foreach (var count in _counts.Where(c => c.Value.Callers > 0))
                    _write(count.Key, count.Value.Address, count.Value.Callers);
            }
        }

        private void Write(string cause, Count count)
        {
            _write(cause, count.Address, count.Callers);
            (count.Callers, count.IsWaiting) = (0, true);
            Task.Delay(_every).ContinueWith(t =>
            {
                lock (_lock)
                {
                    count.IsWaiting = false;
                    if (!_isOver && count.Callers > 0)
                        Write(cause, count);
                }
            }, TaskScheduler.Default);
        }

        private static string GetCause(int status)
        {
            switch (status)
            {
                case 0:
                    return "protection";
                case 401:
                    return "token";
                case 403:
                    return "web-page";
                case 404:
                    return "path";
                case 421:
                    return "host";
                default:
                    return "form";
            }
        }
    }
}

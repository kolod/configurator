using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Configurator.Core.Agents
{
    /// <summary>"AgentSession" in data-model.md: what belongs to one agent from its "initialize" to its end. Used from several threads.</summary>
    internal sealed class McpSession
    {
        /// <summary>So many of the numbers used last are remembered.</summary>
        internal const int MaxIds = 10000;

        internal const int MaxProposals = 100;

        private readonly object _lock = new object();
        private readonly HashSet<string> _ids = new HashSet<string>();
        private readonly Queue<string> _order = new Queue<string>();
        private readonly Dictionary<string, ToolCall> _running = new Dictionary<string, ToolCall>();
        private readonly List<Proposal> _proposals = new List<Proposal>();
        private Action _onEnd;
        private bool _isOver;
        private bool _hasOpenProposal;

        /// <param name="number">For the agent.</param>
        /// <param name="index">For the log, which never has the real number.</param>
        public McpSession(string number, long index, string agentName, string agentVersion, string version) =>
            (Number, Index, AgentName, AgentVersion, Version) = (number, index, agentName, agentVersion, version);

        /// <summary>Held while a line about its beginning or end is written, so that the beginning comes first.</summary>
        public object Noting { get; } = new object();

        public string Number { get; }
        public long Index { get; }

        /// <summary>What it tells about itself, or null.</summary>
        public string AgentName { get; }

        public string AgentVersion { get; }

        /// <summary>Of MCP.</summary>
        public string Version { get; }

        /// <summary>When the last message came, by the clock that never goes back, and by that of the wall.</summary>
        public (TimeSpan Elapsed, DateTimeOffset Now) LastUsed { get; set; }

        public bool IsWorking
        {
            get
            {
                lock (_lock)
                    return _running.Count > 0;
            }
        }

        public bool IsOver
        {
            get
            {
                lock (_lock)
                    return _isOver;
            }
        }

        /// <summary>One of its proposals waits for a decision or is being carried out.</summary>
        public bool HasOpenProposal
        {
            get => Volatile.Read(ref _hasOpenProposal);
            set => Volatile.Write(ref _hasOpenProposal, value);
        }

        /// <summary>Those that came last, with their results; at most <see cref="MaxProposals"/>.</summary>
        public Proposal FindProposal(int number)
        {
            lock (_lock)
                return _proposals.FirstOrDefault(p => p.Number == number);
        }

        /// <param name="onEnd">Called when the session ends, on any thread.</param>
        /// <returns>False if the session has ended already.</returns>
        public bool TryAdd(Proposal proposal, Action onEnd)
        {
            lock (_lock)
            {
                _proposals.Add(proposal);
                if (_proposals.Count > MaxProposals)
                    _proposals.RemoveAt(0);
                if (_isOver)
                    return false;
                (_onEnd, HasOpenProposal) = (onEnd, true);
                return true;
            }
        }

        /// <param name="id">As it stands in JSON.</param>
        /// <returns>False if a request had it already; it must not be carried out again (FR-030).</returns>
        public bool TryUse(string id)
        {
            lock (_lock)
            {
                if (!_ids.Add(id))
                    return false;
                _order.Enqueue(id);
                if (_order.Count > MaxIds)
                    _ids.Remove(_order.Dequeue());
                return true;
            }
        }

        /// <returns>False if the session has ended.</returns>
        public bool TryBegin(string id, ToolCall call)
        {
            lock (_lock)
            {
                if (!_isOver)
                    _running[id] = call;
                return !_isOver;
            }
        }

        public void End(string id)
        {
            lock (_lock)
                _running.Remove(id);
        }

        /// <summary>The agent does not want the answer any more.</summary>
        public void Cancel(string id)
        {
            ToolCall call;
            lock (_lock)
                _running.TryGetValue(id, out call);
            call?.Cancel(CancelCause.Agent);
        }

        /// <summary>Nothing begins any more, and what is running ends.</summary>
        public void End(CancelCause cause)
        {
            List<ToolCall> running;
            Action onEnd;
            lock (_lock)
            {
                _isOver = true;
                running = _running.Values.ToList();
                (onEnd, _onEnd) = (_onEnd, null);
            }

            onEnd?.Invoke();

            running.ForEach(c => c.Cancel(cause));
        }
    }
}

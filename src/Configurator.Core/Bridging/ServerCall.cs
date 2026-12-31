using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Configurator.Core.Bridging
{
    /// <summary>How a call has ended.</summary>
    internal enum CallEnd
    {
        /// <summary>Not yet.</summary>
        None,
        Complete,

        /// <summary>The connection to the MCP server; the result is unknown.</summary>
        Lost,

        /// <summary>By the MCP server, which cannot finish the answer.</summary>
        Cancelled,

        /// <summary>The answer is not one of HTTP, or is too long.</summary>
        Unusable,

        /// <summary>The agent has gone, or takes its answer too slowly.</summary>
        Abandoned
    }

    /// <summary>
    /// One request of an agent at the MCP server ("Calls" in contracts/bridge-exchange.md). The connection puts the parts of the answer in
    /// without waiting; the connection of the agent takes them out.
    /// </summary>
    internal sealed class ServerCall
    {
        /// <summary>Of an answer that waits, for a slow agent or for its end.</summary>
        public const int MaxWaiting = 4 * 1024 * 1024;

        private readonly Action<ServerCall> _onCancelled;
        private readonly Queue<byte[]> _parts = new Queue<byte[]>();
        private int _waiting;

        /// <param name="onCancelled">Called when the MCP server need not go on.</param>
        public ServerCall(uint number, Action<ServerCall> onCancelled) => (Number, _onCancelled) = (number, onCancelled);

        public uint Number { get; }
        public CallEnd End { get; private set; }

        /// <summary>0 until the answer begins.</summary>
        public int Status { get; private set; }

        /// <summary>Only those that an agent may get.</summary>
        public IReadOnlyList<KeyValuePair<string, string>> Fields { get; private set; }

        /// <summary>Waits until the answer begins or cannot come any more.</summary>
        /// <returns>Whether it has begun.</returns>
        public bool WaitForAnswer()
        {
            lock (_parts)
            {
                while (Status == 0 && End == CallEnd.None)
                    Monitor.Wait(_parts);
                return Status != 0;
            }
        }

        /// <summary>The next part, also of an answer that will not be finished; null when <see cref="End"/> tells how it has ended.</summary>
        public byte[] Take()
        {
            lock (_parts)
            {
                while (_parts.Count == 0 && End == CallEnd.None)
                    Monitor.Wait(_parts);
                if (_parts.Count == 0 || End == CallEnd.Abandoned || End == CallEnd.Unusable)
                    return null;
                var part = _parts.Dequeue();
                _waiting -= part.Length;
                return part;
            }
        }

        /// <summary>Ends the call from this side; without an effect if it has ended.</summary>
        public void Cancel(CallEnd reason)
        {
            if (Finish(reason))
                _onCancelled(this);
        }

        /// <summary>The answer cannot be passed on, although it may be complete already.</summary>
        public void Reject()
        {
            bool wasOpen;
            lock (_parts)
            {
                wasOpen = End == CallEnd.None;
                if (wasOpen || End == CallEnd.Complete)
                    End = CallEnd.Unusable;
                Monitor.PulseAll(_parts);
            }

            if (wasOpen)
                _onCancelled(this);
        }

        /// <returns>False if it had ended before.</returns>
        internal bool Finish(CallEnd end)
        {
            lock (_parts)
            {
                if (End != CallEnd.None)
                    return false;
                End = end;
                Monitor.PulseAll(_parts);
                return true;
            }
        }

        /// <summary>A message of the MCP server for this call. Does not wait.</summary>
        /// <exception cref="FormatException">It does not follow the contract.</exception>
        internal void Receive(BridgeMessage message)
        {
            switch (message.Kind)
            {
                case BridgeMessage.Answer:
                    if (Status != 0)
                        throw new FormatException("A second answer.");
                    var (status, fields) = message.ReadAnswer();
                    if (status < 200 || status > 599 || !fields.All(f => HttpRequest.IsName(f.Key) && HttpRequest.IsValue(f.Value)))
                    {
                        Cancel(CallEnd.Unusable);
                        return;
                    }

                    lock (_parts)
                    {
                        Fields = fields.Where(f => IsForAgents(f.Key)).ToList();
                        Status = status;
                        Monitor.PulseAll(_parts);
                    }

                    return;
                case BridgeMessage.Body:
                    CheckBegun();
                    bool isTooMuch;
                    lock (_parts)
                    {
                        if (End != CallEnd.None || message.Data.Length == 0)
                            return;
                        _parts.Enqueue(message.Data);
                        _waiting += message.Data.Length;
                        isTooMuch = _waiting > MaxWaiting;
                        Monitor.PulseAll(_parts);
                    }

                    if (isTooMuch)
                        Cancel(CallEnd.Unusable);
                    return;
                case BridgeMessage.End:
                    CheckBegun();
                    Finish(CallEnd.Complete);
                    return;
                default:
                    Finish(CallEnd.Cancelled);
                    return;
            }
        }

        private void CheckBegun()
        {
            if (Status == 0)
                throw new FormatException("The beginning of the answer is missing.");
        }

        private static bool IsForAgents(string name) => IsOneOf(name, "Content-Type", "Cache-Control", "Allow", "Retry-After") || IsOfMcp(name);

        /// <summary>Whether the field of a request goes on to the MCP server.</summary>
        internal static bool IsForServer(string name) => IsOneOf(name, "Accept", "Content-Type", "Last-Event-ID") || IsOfMcp(name);

        private static bool IsOfMcp(string name) => name.StartsWith("Mcp-", StringComparison.OrdinalIgnoreCase);
        private static bool IsOneOf(string name, params string[] names) => names.Contains(name, StringComparer.OrdinalIgnoreCase);
    }
}

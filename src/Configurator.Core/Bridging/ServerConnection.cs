using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Communication;

namespace Configurator.Core.Bridging
{
    /// <summary>Why a request of an agent cannot become a call; nothing of it has been sent then.</summary>
    internal enum CallRefusal { None, NoServer, TooMany, TooLong }

    /// <summary>The one MCP server that was let in, with its calls ("Calls" in contracts/bridge-exchange.md).</summary>
    internal sealed class ServerConnection : BridgeConnection
    {
        private readonly Dictionary<uint, ServerCall> _calls = new Dictionary<uint, ServerCall>();
        private uint _lastNumber;

        public ServerConnection(BridgeStream stream, BridgeTimes times, IClock clock) : base(stream, times, clock)
        {
        }

        /// <summary>Passes a request on, once. A loss at this moment ends the call as unknown.</summary>
        /// <param name="refusal">Why there is no call.</param>
        public ServerCall Begin(string method, IReadOnlyList<KeyValuePair<string, string>> fields, byte[] body, out CallRefusal refusal)
        {
            ServerCall call;
            BridgeMessage beginning;
            lock (Lock)
            {
                beginning = BridgeMessage.Begin(_lastNumber + 1, method, fields);
                refusal = IsOver ? CallRefusal.NoServer : _calls.Count >= MaxCalls ? CallRefusal.TooMany : beginning == null ? CallRefusal.TooLong : CallRefusal.None;
                if (refusal != CallRefusal.None)
                    return null;
                call = new ServerCall(++_lastNumber, Forget);
                _calls.Add(call.Number, call);
            }

            try
            {
                Write(beginning);
                foreach (var message in BridgeMessage.Send(call.Number, body))
                {
                    if (call.End != CallEnd.None)
                        break;
                    Write(message);
                }
            }
            catch (Exception e) when (IsEnd(e))
            {
                // The reading thread notices it and ends the call.
                Break();
            }

            return call;
        }

        protected override bool ReceiveOfCall(BridgeMessage message)
        {
            switch (message.Kind)
            {
                case BridgeMessage.Answer:
                case BridgeMessage.Body:
                case BridgeMessage.End:
                case BridgeMessage.Cancel:
                    ServerCall call;
                    lock (Lock)
                    {
                        if (message.Number == 0 || message.Number > _lastNumber)
                            throw new FormatException("There was no such call.");
                        // Of a call that has ended, something may still have been under way.
                        if (!_calls.TryGetValue(message.Number, out call))
                            return true;
                    }

                    call.Receive(message);
                    if (call.End != CallEnd.None)
                        lock (Lock)
                            _calls.Remove(call.Number);
                    return true;
                default:
                    return false;
            }
        }

        protected override void EndCalls()
        {
            List<ServerCall> calls;
            lock (Lock)
            {
                calls = _calls.Values.ToList();
                _calls.Clear();
            }

            calls.ForEach(c => c.Finish(CallEnd.Lost));
        }

        /// <summary>The bridge has ended the call.</summary>
        private void Forget(ServerCall call)
        {
            lock (Lock)
                if (_calls.Remove(call.Number))
                    Post(BridgeMessage.Simple(BridgeMessage.Cancel, call.Number));
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

namespace Configurator.Core.Agents
{
    /// <summary>How the use of a tool ended.</summary>
    internal sealed class ToolResult
    {
        public ToolResult(JsonTree value, bool isError) => (Value, IsError) = (value, isError);

        /// <summary>Null after an error of the program itself.</summary>
        public JsonTree Value { get; }

        public bool IsError { get; }
    }

    /// <summary>
    /// The tools that the program has, and the only way to use one: first the function is checked, then the arguments, and the log has a line
    /// before and after (FR-003, FR-004, FR-041).
    /// </summary>
    internal sealed class ToolCatalog
    {
        private readonly IReadOnlyList<Tool> _tools;
        private readonly AgentLog _log;
        private readonly string _connection;
        private readonly string _address;
        private readonly object _lock = new object();
        private readonly List<ToolCall> _running = new List<ToolCall>();
        private AgentFunctions _functions;
        private TaskCompletionSource<bool> _idle;
        private bool _isOn;

        /// <summary>The line that has to come before the next one: "access", "functions" or null.</summary>
        private string _missing = "access";

        /// <param name="connection">"direct" or "bridge", for the log.</param>
        public ToolCatalog(IEnumerable<Tool> tools, AgentLog log, AgentFunctions functions, string connection, string address)
        {
            (_tools, _log, _functions) = (tools.ToList(), log, functions);
            (_connection, _address) = (connection, address);
            if (_tools.Select(t => t.Name).Distinct().Count() != _tools.Count)
                throw new ArgumentException("Two tools have the same name.", nameof(tools));
        }

        /// <summary>On any thread: something began, ended or went on.</summary>
        public event Action Changed;

        public IReadOnlyList<Tool> Tools => _tools;

        /// <summary>Takes effect for the next request, and ends those that are not permitted any more (FR-005).</summary>
        public AgentFunctions Functions
        {
            get
            {
                lock (_lock)
                    return _functions;
            }
            set
            {
                List<ToolCall> running;
                lock (_lock)
                {
                    if (_functions != value)
                    {
                        _functions = value;
                        _missing = _missing ?? "functions";
                        if (_isOn)
                            WriteMissing();
                    }

                    running = _running.Where(c => !c.Tool.IsPermitted(value)).ToList();
                }

                running.ForEach(c => c.Cancel(CancelCause.Permission));
            }
        }

        /// <summary>That which began last, or null.</summary>
        public ToolCall Present
        {
            get
            {
                lock (_lock)
                    return _running.LastOrDefault();
            }
        }

        /// <summary>All tools, whatever is permitted (research R-10).</summary>
        public JsonTree CreateListing() => JsonTree.List(_tools.Select(t => t.CreateListing()));

        /// <summary>
        /// Agents can come from now on. The line comes before all others of this access, also if it cannot be written at once: the numbers of
        /// requests and sessions begin again with it.
        /// </summary>
        public void NoteOn() => WriteMissing();

        /// <summary>The access has ended, if agents could come at all.</summary>
        public void NoteOff(string cause)
        {
            bool isOn;
            lock (_lock)
                (isOn, _isOn) = (_isOn, false);
            if (isOn)
                Write("access", new JsonTree { { "state", "off" }, { "cause", cause } });
        }

        /// <param name="cause">Null at the beginning.</param>
        public void NoteSession(McpSession session, string cause)
        {
            var fields = new JsonTree { { "session", session.Index }, { "state", cause == null ? "begin" : "end" } };
            if (cause != null)
                fields.Add("cause", cause);
            else
            {
                if (session.AgentName != null)
                    fields.Add("agent", session.AgentName);
                if (session.AgentVersion != null)
                    fields.Add("version", session.AgentVersion);
            }

            Write("session", fields);
        }

        /// <param name="count">Callers with this cause since the last line.</param>
        public void NoteRefusedCallers(string cause, IPAddress address, long count)
        {
            var fields = new JsonTree { { "cause", cause } };
            // The caller can be gone before it was asked for.
            if (!address.Equals(IPAddress.None))
                fields.Add("address", address.ToString());
            fields.Add("count", count);
            Write("refused", fields);
        }

        /// <param name="isSafe">It has to be on the disk before the next step.</param>
        /// <returns>False if it could not be written.</returns>
        public bool Write(string kind, JsonTree fields, bool isSafe = false)
        {
            WriteMissing();
            return _log.Write(kind, fields, isSafe);
        }

        /// <param name="missing">What the person has to permit, by name.</param>
        internal static ToolException CreateNotPermitted(string missing) =>
            new ToolException("not-permitted", $"The person at the computer has to permit this function first: {missing}.", ("function", JsonTree.Of(missing)));

        internal static ToolException CreateNoLog() =>
            new ToolException("no-log", "The log cannot be written, so nothing can be changed. The person at the computer has to see to it.");

        private void WriteMissing()
        {
            lock (_lock)
            {
                _isOn = true;
                if (_missing == null)
                    return;
                var fields = _missing == "access" ? new JsonTree { { "state", "on" }, { "connection", _connection }, { "address", _address } } : new JsonTree();
                fields.Add("functions", JsonTree.List(FunctionNames.Get(_functions)));
                if (_log.Write(_missing, fields))
                    _missing = null;
            }
        }

        private long? BeginRequest(McpSession session, string tool, JsonTree arguments, string reason, int? length = null)
        {
            WriteMissing();
            return _log.BeginRequest(session?.Index, tool, arguments, reason, length);
        }

        /// <summary>What must not be in the log is taken out of the arguments first.</summary>
        private long? BeginRequest(ToolCall call, string reason) =>
            BeginRequest(call.Session, call.Tool.Name, call.Tool.ForLog?.Invoke(call.Arguments) ?? call.Arguments, reason);

        /// <summary>A message that is not carried out (contracts/agent-log.md).</summary>
        public void NoteRefused(McpSession session, string tool, string reason, int length)
        {
            if (BeginRequest(session, tool, null, reason, length) is long number)
                _log.EndRequest(number, false, null, TimeSpan.Zero);
        }

        /// <param name="arguments">An object.</param>
        /// <returns>The use of the tool and its end, which never fails.</returns>
        public (ToolCall Call, Task<ToolResult> Result) Begin(McpSession session, Tool tool, JsonTree arguments)
        {
            var call = new ToolCall(session, tool, arguments, () => Changed?.Invoke());
            var watch = Stopwatch.StartNew();
            AgentFunctions functions;
            bool isPermitted;
            lock (_lock)
            {
                // Together, so that a function that is taken away now ends it.
                functions = _functions;
                isPermitted = tool.IsPermitted(functions);
                if (isPermitted)
                    _running.Add(call);
            }

            if (!isPermitted)
            {
                var refused = BeginRequest(call, "not-permitted");
                var missing = tool.GetMissing(functions);
                var error = CreateError(CreateNotPermitted(missing));
                End(refused, tool, error, watch);
                return (call, Task.FromResult(error));
            }

            return (call, Run(call, watch));
        }

        /// <summary>Ends when nothing is running any more.</summary>
        public Task WhenIdle()
        {
            lock (_lock)
                return _running.Count == 0 ? Task.CompletedTask : (_idle = _idle ?? new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
        }

        private async Task<ToolResult> Run(ToolCall call, Stopwatch watch)
        {
            // Without a log nothing can be changed, but reading goes on (FR-043).
            long? number = null;
            ToolResult result;
            var isPermitted = false;
            try
            {
                call.Tool.Check(call.Arguments);
                isPermitted = true;
                number = BeginRequest(call, null);
                call.Request = number ?? 0;
                if (number == null && !call.Tool.IsReadOnly)
                    throw CreateNoLog();
                Changed?.Invoke();
                call.Token.ThrowIfCancellationRequested();
                result = new ToolResult(await call.Tool.Run(call).ConfigureAwait(false), false);
            }
            catch (ToolException e)
            {
                if (!isPermitted)
                    number = BeginRequest(call, e.Code);
                result = CreateError(e);
            }
            catch (OperationCanceledException) when (call.Cause != CancelCause.None)
            {
                result = CreateError(CreateCancelled(call.Cause));
            }
            catch (Exception e)
            {
                // The agent gets an error of the protocol; the log tells the kind, so that it can be found.
                if (number != null)
                    _log.EndRequest(number.Value, false, new JsonTree { { "error", "internal" }, { "message", e.GetType().FullName } }, watch.Elapsed);
                number = null;
                result = new ToolResult(null, true);
            }

            End(number, call.Tool, result, watch);
            TaskCompletionSource<bool> idle = null;
            lock (_lock)
            {
                _running.Remove(call);
                if (_running.Count == 0)
                    (idle, _idle) = (_idle, null);
            }

            idle?.SetResult(true);
            Changed?.Invoke();
            return result;
        }

        private void End(long? number, Tool tool, ToolResult result, Stopwatch watch)
        {
            if (number != null)
                _log.EndRequest(number.Value, !result.IsError, result.IsError || tool.ResultForLog == null ? result.Value : tool.ResultForLog(result.Value), watch.Elapsed);
        }

        internal static ToolException CreateCancelled(CancelCause cause, params (string Name, JsonTree Value)[] details) => new ToolException("cancelled",
            cause == CancelCause.Person ? "The person at the computer has ended this work, or needs the device." :
            cause == CancelCause.Permission ? "The person at the computer has taken away the permission." :
            cause == CancelCause.Access ? "The access has ended." : "The request was cancelled.", new[] { ("cause", JsonTree.Of(cause.ToString().ToLowerInvariant())) }.Concat(details).ToArray());

        private static ToolResult CreateError(ToolException error)
        {
            var value = new JsonTree { { "error", error.Code }, { "message", error.Message } };
            foreach (var (name, detail) in error.Details)
                value.Add(name, detail);
            return new ToolResult(value, true);
        }
    }
}

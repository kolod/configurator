using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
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
        private readonly object _lock = new object();
        private readonly List<ToolCall> _running = new List<ToolCall>();
        private AgentFunctions _functions;
        private TaskCompletionSource<bool> _idle;

        public ToolCatalog(IEnumerable<Tool> tools, AgentLog log, AgentFunctions functions)
        {
            (_tools, _log, _functions) = (tools.ToList(), log, functions);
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
                    _functions = value;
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

        /// <summary>A message that is not carried out (contracts/agent-log.md).</summary>
        public void NoteRefused(McpSession session, string tool, string reason, int length)
        {
            if (_log.BeginRequest(session?.Index, tool, null, reason, length) is long number)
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
                var refused = _log.BeginRequest(session.Index, tool.Name, arguments, "not-permitted");
                var missing = tool.GetMissing(functions);
                var error = CreateError(new ToolException("not-permitted", $"The person at the computer has to permit this function first: {missing}.", ("function", JsonTree.Of(missing))));
                End(refused, error, watch);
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
                number = _log.BeginRequest(call.Session.Index, call.Tool.Name, call.Arguments, null);
                Changed?.Invoke();
                call.Token.ThrowIfCancellationRequested();
                result = new ToolResult(await call.Tool.Run(call).ConfigureAwait(false), false);
            }
            catch (ToolException e)
            {
                if (!isPermitted)
                    number = _log.BeginRequest(call.Session.Index, call.Tool.Name, call.Arguments, e.Code);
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

            End(number, result, watch);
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

        private void End(long? number, ToolResult result, Stopwatch watch)
        {
            if (number != null)
                _log.EndRequest(number.Value, !result.IsError, result.Value, watch.Elapsed);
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

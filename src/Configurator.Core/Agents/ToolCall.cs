using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Configurator.Core.Agents
{
    /// <summary>Why a tool ended early; told to the agent as "cause".</summary>
    internal enum CancelCause
    {
        None,

        /// <summary>It has cancelled the request or gone away.</summary>
        Agent,

        /// <summary>The person needs the device, or has cancelled the work.</summary>
        Person,

        /// <summary>The function was taken away.</summary>
        Permission,

        /// <summary>The session or the access has ended.</summary>
        Access
    }

    /// <summary>A mistake that is told to the agent as the result of a tool ("Results" in contracts/mcp-tools.md).</summary>
    internal sealed class ToolException : Exception
    {
        public ToolException(string code, string message, params (string Name, JsonTree Value)[] details) : base(message) => (Code, Details) = (code, details);

        public string Code { get; }
        public IReadOnlyList<(string Name, JsonTree Value)> Details { get; }

        public static ToolException Argument(string name, string message) => new ToolException("invalid-argument", message, ("argument", JsonTree.Of(name)));
    }

    /// <summary>One use of a tool: its arguments, already checked, and its cancellation and progress. Used from several threads.</summary>
    internal sealed class ToolCall
    {
        private readonly CancellationTokenSource _cancellation = new CancellationTokenSource();
        private readonly object _lock = new object();
        private CancelCause _cause;
        private (double Done, double? Total) _progress;

        public ToolCall(McpSession session, Tool tool, JsonTree arguments, Action onProgress)
        {
            (Session, Tool, Arguments) = (session, tool, arguments);
            OnProgress = onProgress;
        }

        public McpSession Session { get; }
        public Tool Tool { get; }
        public JsonTree Arguments { get; }

        /// <summary>Its number in the log; 0 if it could not be written.</summary>
        public long Request { get; set; }

        public CancellationToken Token => _cancellation.Token;
        private Action OnProgress { get; }

        /// <summary>The first one; None while it goes on.</summary>
        public CancelCause Cause
        {
            get
            {
                lock (_lock)
                    return _cause;
            }
        }

        public (double Done, double? Total) Progress
        {
            get
            {
                lock (_lock)
                    return _progress;
            }
        }

        public void Cancel(CancelCause cause)
        {
            lock (_lock)
                if (_cause == CancelCause.None)
                    _cause = cause;
            _cancellation.Cancel();
        }

        public void Report(double done, double? total)
        {
            lock (_lock)
            {
                if (_progress == (done, total))
                    return;
                _progress = (done, total);
            }

            OnProgress();
        }

        public bool Has(string name) => Find(name) != null;

        /// <summary>Null if it was not given.</summary>
        public string GetText(string name) => Find(name)?.Text;

        /// <summary>The objects of a list, already checked.</summary>
        public IReadOnlyList<JsonTree> GetObjects(string name) => Find(name)?.Items;

        /// <summary>Null if it was not given.</summary>
        public int? GetInteger(string name) => Find(name) is JsonTree value ? int.Parse(value.Text, System.Globalization.CultureInfo.InvariantCulture) : (int?)null;

        public bool GetBoolean(string name, bool usual) => Find(name)?.IsTrue ?? usual;

        /// <summary>Null if it was not given.</summary>
        public IReadOnlyList<string> GetTexts(string name) => Find(name)?.Items.Select(i => i.Text).ToList();

        private JsonTree Find(string name) => Arguments[name] is JsonTree value && value.Kind != JsonKind.Null ? value : null;
    }
}

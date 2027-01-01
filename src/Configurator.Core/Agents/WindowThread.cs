using System;
using System.Threading;
using System.Threading.Tasks;

namespace Configurator.Core.Agents
{
    /// <summary>The thread of the window, on which alone the workspace is used.</summary>
    internal sealed class WindowThread
    {
        private readonly SynchronizationContext _context;

        /// <summary>To be called on this thread.</summary>
        public WindowThread() => _context = SynchronizationContext.Current ?? throw new InvalidOperationException("A thread that processes messages is needed.");

        public void Post(Action action) => _context.Post(state => action(), null);

        /// <summary>What follows an "await" in the action stays on the thread too. Exceptions belong to the task.</summary>
        public Task<T> Run<T>(Func<Task<T>> action)
        {
            var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            Post(async () =>
            {
                try
                {
                    result.SetResult(await action());
                }
                catch (OperationCanceledException)
                {
                    result.SetCanceled();
                }
                catch (Exception e)
                {
                    result.SetException(e);
                }
            });
            return result.Task;
        }

        public Task<T> Run<T>(Func<T> action) => Run(() => Task.FromResult(action()));
    }
}

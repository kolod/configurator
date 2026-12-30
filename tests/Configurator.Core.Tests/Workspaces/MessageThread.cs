using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Configurator.Core.Tests.Workspaces
{
    /// <summary>A thread that processes messages like that of the window.</summary>
    internal sealed class MessageThread : SynchronizationContext
    {
        private readonly BlockingCollection<Action> _messages = new BlockingCollection<Action>();

        public override void Post(SendOrPostCallback d, object state) => _messages.Add(() => d(state));

        /// <summary>Runs a test on a thread of its own; everything that it awaits continues there.</summary>
        public static Task Run(Func<Task> test) => Task.Factory.StartNew(() =>
        {
            var context = new MessageThread();
            SetSynchronizationContext(context);
            var task = test();
            context.Pump(() => task.IsCompleted, 60);
            task.GetAwaiter().GetResult();
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        /// <summary>Lets the test wait for something that nobody announces.</summary>
        public static async Task Until(Func<bool> condition)
        {
            for (var i = 0; !condition(); i++)
            {
                Assert.True(i < 2000, "nothing happens");
                await Task.Delay(10);
            }
        }

        private void Pump(Func<bool> isDone, int seconds)
        {
            while (!isDone())
            {
                Assert.True(_messages.TryTake(out var message, TimeSpan.FromSeconds(seconds)), "nothing happens");
                message();
            }
        }
    }
}

using System;
using System.Drawing;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;

namespace Configurator.App.Tests
{
    /// <summary>These tests share the language of the program, so they run one after the other.</summary>
    [CollectionDefinition(nameof(WindowTests), DisableParallelization = true)]
    public sealed class WindowTests
    {
    }

    /// <summary>Runs tests on a thread that can have windows, and processes the messages of the windows.</summary>
    internal static class WindowThread
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

        private static readonly Lazy<string> Obstacle = new Lazy<string>(() =>
        {
            try
            {
                Run(() =>
                {
                    using (var form = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-10000, -10000) })
                        form.Show();
                });
                return null;
            }
            catch (Exception e)
            {
                return "No windows can be created here: " + e.Message;
            }
        });

        static WindowThread()
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, false);
            // As in the program; otherwise texts would be measured and drawn in another way.
            Application.SetCompatibleTextRenderingDefault(false);
        }

        /// <summary>Why no windows can be created on this computer, or null.</summary>
        public static string FindObstacle() => Obstacle.Value;

        public static void Run(Action action) => Run(() =>
        {
            action();
            return Task.CompletedTask;
        });

        public static void Run(Func<Task> action)
        {
            Exception error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    // Otherwise processing messages takes it away again.
                    WindowsFormsSynchronizationContext.AutoInstall = false;
                    SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                    var task = action();
                    var end = DateTime.UtcNow + Timeout;
                    while (!task.IsCompleted)
                    {
                        if (DateTime.UtcNow > end)
                            throw new TimeoutException();
                        Application.DoEvents();
                        Thread.Sleep(1);
                    }

                    task.GetAwaiter().GetResult();
                }
                catch (Exception e)
                {
                    error = e;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (error != null)
                ExceptionDispatchInfo.Capture(error).Throw();
        }
    }

    public sealed class WindowFactAttribute : FactAttribute
    {
        public WindowFactAttribute() => Skip = WindowThread.FindObstacle();
    }

    public sealed class WindowTheoryAttribute : TheoryAttribute
    {
        public WindowTheoryAttribute() => Skip = WindowThread.FindObstacle();
    }
}

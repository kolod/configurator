using System;
using System.Diagnostics;
using System.Threading;

namespace Configurator.Core.Communication
{
    /// <summary>Time that tests can replace.</summary>
    internal interface IClock
    {
        /// <summary>The time of day, for the user.</summary>
        DateTimeOffset Now { get; }

        /// <summary>For measuring; not changed by setting the time of day.</summary>
        TimeSpan Elapsed { get; }

        void Wait(TimeSpan time);
    }

    internal static class Milliseconds
    {
        /// <summary>TimeSpan.FromMilliseconds rounds to whole milliseconds in .NET Framework.</summary>
        public static TimeSpan ToTime(double milliseconds) =>
            TimeSpan.FromTicks((long)Math.Ceiling(milliseconds * TimeSpan.TicksPerMillisecond));
    }

    internal sealed class SystemClock : IClock
    {
        public static readonly IClock Instance = new SystemClock();

        private readonly Stopwatch _watch = Stopwatch.StartNew();

        public DateTimeOffset Now => DateTimeOffset.Now;
        public TimeSpan Elapsed => _watch.Elapsed;

        // Rounded up: a pause may be longer than asked for, never shorter.
        public void Wait(TimeSpan time) => Thread.Sleep((int)Math.Ceiling(time.TotalMilliseconds));
    }
}

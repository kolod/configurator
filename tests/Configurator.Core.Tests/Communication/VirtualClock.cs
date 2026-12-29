using System;
using System.Threading;
using Configurator.Core.Communication;

namespace Configurator.Core.Tests.Communication
{
    /// <summary>Time that passes only when somebody waits, on any thread.</summary>
    internal sealed class VirtualClock : IClock
    {
        private static readonly DateTimeOffset Start = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);

        public DateTimeOffset Now => Start + Elapsed;
        private long _ticks;

        public TimeSpan Elapsed => TimeSpan.FromTicks(Interlocked.Read(ref _ticks));

        public void Wait(TimeSpan time) => Interlocked.Add(ref _ticks, time.Ticks);

        public void WaitUntil(TimeSpan time)
        {
            if (time > Elapsed)
                Interlocked.Exchange(ref _ticks, time.Ticks);
        }
    }
}

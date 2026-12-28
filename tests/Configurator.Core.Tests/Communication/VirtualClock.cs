using System;
using Configurator.Core.Communication;

namespace Configurator.Core.Tests.Communication
{
    /// <summary>Time that passes only when somebody waits.</summary>
    internal sealed class VirtualClock : IClock
    {
        private static readonly DateTimeOffset Start = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);

        public DateTimeOffset Now => Start + Elapsed;
        public TimeSpan Elapsed { get; private set; }

        public void Wait(TimeSpan time) => Elapsed += time;

        public void WaitUntil(TimeSpan time)
        {
            if (time > Elapsed)
                Elapsed = time;
        }
    }
}

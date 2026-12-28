using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;

namespace Configurator.Core.Communication
{
    /// <summary>Reads devices. Nothing here can write.</summary>
    public static class DeviceReader
    {
        /// <summary>
        /// Reads everything that belongs in a backup. An early end also gives a version, with a reason for every
        /// missing value.
        /// </summary>
        /// <param name="created">The time to save.</param>
        /// <param name="program">Version of the program.</param>
        public static ReadOutcome ReadAll(DeviceSession session, DateTimeOffset created, string program,
            IProgress<OperationProgress> progress = null, CancellationToken token = default(CancellationToken))
        {
            if (session == null)
                throw new ArgumentNullException(nameof(session));
            if (program == null)
                throw new ArgumentNullException(nameof(program));
            using (session.Enter())
            {
                var description = session.Description;
                var items = GetKept(description);
                var total = items.Union(session.GetIdentificationItems()).Count();
                var reading = session.StartReading(token, progress, total);
                // The device may have been exchanged since the session was opened.
                session.Identify(reading);
                reading.Read(items);

                var result = reading.GetResult();
                var version = CreateVersion(session, result, created, ValueOrigin.Device, program);
                return new ReadOutcome(version, result.End, result.PortFailure,
                    version.Unread.Values.Count(r => r == UnreadReason.Unsupported));
            }
        }

        /// <summary>The items that belong in a backup.</summary>
        internal static IReadOnlyList<Item> GetKept(DeviceDescription description) =>
            description.Items.Where(i => !i.Flags.HasFlag(ItemFlags.Volatile)).ToList();

        /// <summary>A draft of what was read, without items that do not belong in a backup.</summary>
        internal static ValueVersion CreateVersion(DeviceSession session, ItemValues read, DateTimeOffset created, ValueOrigin origin,
            string program)
        {
            var kept = new HashSet<ItemKey>(GetKept(session.Description).Select(i => i.Key));
            return new ValueVersion(session.Description, created, origin, program,
                read.Values.Where(v => kept.Contains(v.Key)).ToDictionary(v => v.Key, v => v.Value),
                read.Unread.Where(u => kept.Contains(u.Key)).ToDictionary(u => u.Key, u => u.Value),
                device: session.Identity, connection: session.GetConnection());
        }

        /// <summary>Reads some items of the description, also volatile ones.</summary>
        public static ItemValues Read(DeviceSession session, IEnumerable<Item> items, IProgress<OperationProgress> progress = null,
            CancellationToken token = default(CancellationToken))
        {
            if (session == null)
                throw new ArgumentNullException(nameof(session));
            var list = items.Distinct().ToList();
            using (session.Enter())
            {
                var reading = session.StartReading(token, progress, list.Count);
                reading.Read(list);
                return reading.GetResult();
            }
        }
    }
}

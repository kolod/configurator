using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;

namespace Configurator.Core.Interfaces
{
    /// <summary>Which connections to try and in what order ("Selection" in contracts/values-json.md).</summary>
    public static class ConnectionPlanner
    {
        /// <summary>
        /// The saved connection, if it can be recognized, then the search by the description: interfaces in file
        /// order, adapters in the given order. There can be thousands of attempts, so they are produced one by one.
        /// </summary>
        /// <param name="saved">The connection of a version, or null.</param>
        /// <param name="adapters">The present adapters, or only those that the user allows to be searched.</param>
        public static IEnumerable<ConnectionAttempt> GetCandidates(DeviceDescription description, ConnectionData saved,
            IReadOnlyList<AdapterInfo> adapters)
        {
            if (description == null)
                throw new ArgumentNullException(nameof(description));
            if (adapters == null)
                throw new ArgumentNullException(nameof(adapters));
            return Enumerate(description, FindSaved(description, saved, adapters), adapters);
        }

        private static IEnumerable<ConnectionAttempt> Enumerate(DeviceDescription description, ConnectionAttempt first,
            IReadOnlyList<AdapterInfo> adapters)
        {
            if (first != null)
                yield return first;
            foreach (var definition in description.Interfaces.Where(i => i.IsSupported))
            {
                foreach (var adapter in definition.Type.UsesAdapter ? adapters : new AdapterInfo[] { null })
                {
                    var isFirst = first != null && first.Interface == definition && first.Adapter == adapter;
                    foreach (var settings in SearchPlan.GetAttempts(description, definition))
                    {
                        if (!isFirst || !settings.Equals(first.Settings))
                            yield return new ConnectionAttempt(definition, settings, adapter, false);
                    }
                }
            }
        }

        /// <summary>Null when it is not certain that the connection is the saved one.</summary>
        private static ConnectionAttempt FindSaved(DeviceDescription description, ConnectionData saved,
            IReadOnlyList<AdapterInfo> adapters)
        {
            var definition = saved?.Settings == null
                ? null
                : description.Interfaces.FirstOrDefault(i => i.IsSupported && i.Id == saved.InterfaceId && i.TypeName == saved.TypeName);
            if (definition == null)
                return null;
            if (!definition.Type.UsesAdapter)
                return new ConnectionAttempt(definition, saved.Settings, null, true);
            var matches = adapters.Where(a => a.IsSameAs(saved.Adapter)).Take(2).ToList();
            return matches.Count == 1 ? new ConnectionAttempt(definition, saved.Settings, matches[0], true) : null;
        }
    }
}

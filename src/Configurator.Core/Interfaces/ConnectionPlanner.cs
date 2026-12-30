using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;

namespace Configurator.Core.Interfaces
{
    /// <summary>Whether a saved connection can be used again ("Selection" in contracts/values-json.md).</summary>
    public static class ConnectionPlanner
    {
        /// <summary>The saved connection on its adapter; null when it is not certain which adapter it was.</summary>
        /// <param name="saved">The connection of a version, or null.</param>
        /// <param name="adapters">The present adapters.</param>
        public static ConnectionAttempt FindSaved(DeviceDescription description, ConnectionData saved, IReadOnlyList<AdapterInfo> adapters)
        {
            if (description == null)
                throw new ArgumentNullException(nameof(description));
            if (adapters == null)
                throw new ArgumentNullException(nameof(adapters));
            var definition = saved?.Settings == null
                ? null
                : description.Interfaces.FirstOrDefault(i => i.IsSupported && i.Id == saved.InterfaceId && i.TypeName == saved.TypeName);
            if (definition == null || !definition.Accepts(saved.Settings))
                return null;
            if (!definition.Type.UsesAdapter)
                return new ConnectionAttempt(definition, saved.Settings, null, true);
            var matches = adapters.Where(a => definition.Accepts(a) && (a.IsConverter ? a.Route.Equals(saved.Route) : a.IsSameAs(saved.Adapter))).Take(2).ToList();
            return matches.Count == 1 ? new ConnectionAttempt(definition, saved.Settings, matches[0], true) : null;
        }
    }
}

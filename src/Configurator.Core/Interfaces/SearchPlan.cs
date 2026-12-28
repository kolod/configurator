using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Descriptions;

namespace Configurator.Core.Interfaces
{
    /// <summary>The order in which a device is searched on an interface (FR-006).</summary>
    public static class SearchPlan
    {
        /// <summary>Empty when the description names nothing that may be read during a search.</summary>
        public static IEnumerable<ConnectionSettings> GetAttempts(DeviceDescription description,
            InterfaceDefinition definition) =>
            description.Identification.IsSearchable && definition.IsSupported
                ? definition.Type.GetSearchAttempts(definition.Settings)
                : Enumerable.Empty<ConnectionSettings>();
    }
}

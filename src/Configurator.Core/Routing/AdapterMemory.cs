using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Routing
{
    /// <summary>
    /// Finds the adapters of chosen serial ports again. Plugged in elsewhere, an adapter can get another name; it is recognised by its
    /// serial number, if it has one and no other adapter has the same.
    /// </summary>
    public sealed class AdapterMemory
    {
        private readonly object _lock = new object();
        private readonly Dictionary<string, AdapterIdentity> _known = new Dictionary<string, AdapterIdentity>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The adapter of a port that was chosen under this name, perhaps with another name now, or null if it is missing.</summary>
        public AdapterInfo Find(string port, IReadOnlyList<AdapterInfo> present)
        {
            lock (_lock)
            {
                if (_known.TryGetValue(port, out var identity) && FindOnly(present, identity) is AdapterInfo same)
                    return same;
                var named = present.FirstOrDefault(a => string.Equals(a.Port, port, StringComparison.OrdinalIgnoreCase));
                // The name may have gone over to the adapter of another chosen port.
                if (named == null || _known.Any(k => !string.Equals(k.Key, port, StringComparison.OrdinalIgnoreCase) && named.IsSameAs(k.Value)))
                    return null;
                if (FindOnly(present, named.ToIdentity()) != null)
                    _known[port] = named.ToIdentity();
                else
                    _known.Remove(port);
                return named;
            }
        }

        /// <summary>The port is not chosen any more.</summary>
        public void Forget(string port)
        {
            lock (_lock)
                _known.Remove(port);
        }

        /// <summary>Adapters with several ports have one serial number for all of them; then only the name tells them apart.</summary>
        private static AdapterInfo FindOnly(IReadOnlyList<AdapterInfo> present, AdapterIdentity identity)
        {
            var same = present.Where(a => a.IsSameAs(identity)).Take(2).ToList();
            return same.Count == 1 ? same[0] : null;
        }
    }
}

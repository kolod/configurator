using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using Configurator.Core.Communication;

namespace Configurator.Core.Bridging
{
    /// <summary>
    /// The connections at a port that have proved nothing yet. A new one always gets a place, if necessary that of another one, so nobody can
    /// keep all of them (research R-7).
    /// </summary>
    internal sealed class CallerPlaces
    {
        private readonly int _max;
        private readonly int _maxOfOne;
        private readonly TimeSpan _safe;
        private readonly IClock _clock;
        private readonly Random _random = new Random();
        private readonly List<Place> _places = new List<Place>();

        /// <param name="maxOfOne">Of one address.</param>
        /// <param name="safe">For this time a place is not taken away while an older one is there.</param>
        public CallerPlaces(int max, int maxOfOne, TimeSpan safe, IClock clock) => (_max, _maxOfOne, _safe, _clock) = (max, maxOfOne, safe, clock);

        public int Count
        {
            get
            {
                lock (_places)
                    return _places.Count;
            }
        }

        public void Add(TcpClient caller, IPAddress address)
        {
            Place victim = null;
            var source = GetSource(address);
            lock (_places)
            {
                var same = _places.Where(p => p.Source == source).ToList();
                if (same.Count >= _maxOfOne)
                    victim = Choose(same);
                else if (_places.Count >= _max)
                    victim = Choose(_places);
                _places.Remove(victim);
                _places.Add(new Place { Caller = caller, Source = source, Since = _clock.Elapsed });
            }

            victim?.Caller.Close();
        }

        /// <summary>It has proved itself, or it has gone.</summary>
        /// <returns>False if its place was taken away.</returns>
        public bool Remove(TcpClient caller)
        {
            lock (_places)
                return _places.RemoveAll(p => p.Caller == caller) > 0;
        }

        public void CloseAll()
        {
            List<Place> places;
            lock (_places)
            {
                places = _places.ToList();
                _places.Clear();
            }

            places.ForEach(p => p.Caller.Close());
        }

        // They stand in the order in which they came.
        private Place Choose(IReadOnlyList<Place> places) => _clock.Elapsed - places[0].Since > _safe ? places[0] : places[_random.Next(places.Count)];

        /// <summary>One user of IPv6 has at least 2^64 addresses.</summary>
        private static string GetSource(IPAddress address)
        {
            if (address.IsIPv4MappedToIPv6)
                address = address.MapToIPv4();
            return address.AddressFamily == AddressFamily.InterNetworkV6 ? BitConverter.ToString(address.GetAddressBytes(), 0, 8) : address.ToString();
        }

        private sealed class Place
        {
            public TcpClient Caller;
            public string Source;
            public TimeSpan Since;
        }
    }
}

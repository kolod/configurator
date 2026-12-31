using System;
using System.Globalization;
using System.Net;
using System.Threading;

namespace Configurator.Core.Bridging
{
    /// <summary>
    /// Keeps the forwarding for the outer port while the bridge waits, on a thread of its own (FR-007 to FR-011, research R-6). It changes only
    /// entries that it recognises as its own, and nothing that goes wrong here ends the waiting.
    /// </summary>
    internal sealed class PortForwarding : IDisposable
    {
        internal const string Description = BridgeForwarding.Description;

        /// <summary>If the bridge does not end properly, the forwarding ends by itself.</summary>
        internal const int Seconds = 3600;

        /// <summary>That are tried one after the other.</summary>
        internal const int Ports = 5;

        /// <summary>An entry of this run, or one that an earlier run has noted.</summary>
        private sealed class Mapping
        {
            /// <summary>The internet router that has it.</summary>
            public string Router;

            public int Port;
            public IPAddress Client;
            public int ClientPort;

            public bool Is(ForwardingEntry entry) => entry.Description == Description && entry.Client == Client.ToString() && entry.Port == ToText(ClientPort);
            public override string ToString() => string.Join(" ", Router, ToText(Port), Client, ToText(ClientPort));

            /// <returns>Null if the note cannot be used.</returns>
            public static Mapping TryParse(string note)
            {
                var parts = note.Split(' ');
                return parts.Length == 4 && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var port) && IPAddress.TryParse(parts[2], out var client) &&
                       int.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out var clientPort)
                    ? new Mapping { Router = parts[0], Port = port, Client = client, ClientPort = clientPort } : null;
            }
        }

        private readonly BridgeSettings _settings;
        private readonly BridgeAccess _access;
        private readonly int _outerPort;
        private readonly Action<Func<BridgeForwarding, BridgeForwarding>> _report;
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();
        private readonly Thread _thread;

        /// <summary>What may stand in the internet router, from just before it is asked for; with its router.</summary>
        private Mapping _mapping;

        private InternetRouter _router;

        /// <summary>By the clock of the bridge.</summary>
        private TimeSpan _end;

        /// <param name="report">On any thread.</param>
        private PortForwarding(BridgeSettings settings, BridgeAccess access, int outerPort, Action<Func<BridgeForwarding, BridgeForwarding>> report)
        {
            (_settings, _access, _outerPort, _report) = (settings, access, outerPort, report);
            _thread = new Thread(Work) { IsBackground = true, Name = "Bridge forwarding" };
            _thread.Start(settings.IsForwardingWanted);
        }

        /// <returns>Null if there is nothing to do; then nothing is sent (SC-009).</returns>
        public static PortForwarding TryStart(BridgeSettings settings, BridgeAccess access, int outerPort, Action<Func<BridgeForwarding, BridgeForwarding>> report) =>
            settings.IsForwardingWanted || settings.ForwardingLeftBehind != null ? new PortForwarding(settings, access, outerPort, report) : null;

        /// <summary>Begins to remove the forwarding; <see cref="Dispose"/> waits for it.</summary>
        public void BeginStop() => _stop.Cancel();

        public void Dispose()
        {
            BeginStop();
            _thread.Join();
        }

        private static string ToText(int number) => number.ToString(CultureInfo.InvariantCulture);

        private void Work(object isWanted)
        {
            var left = RemoveLeft(_settings, _access, _stop.Token);
            if (left != LeftForwarding.None && !_stop.IsCancellationRequested)
                _report(f => f.With(left));
            if ((bool)isWanted)
            {
                _report(f => f.Search());
                while (!_stop.IsCancellationRequested)
                {
                    var isDone = TrySetUp(out var own);
                    Wait(isDone ? _access.Times.ForwardingRenewal : _access.Times.ForwardingRetry, own);
                }
            }

            if (_mapping != null)
                using (var time = new CancellationTokenSource(_access.Times.ForwardingRemoval))
                    TryRemove(_settings, _router, _mapping, time.Token);
        }

        /// <summary>Until the time is over, the own address is another one, or the bridge stops. Time in which the computer sleeps counts.</summary>
        private void Wait(TimeSpan time, IPAddress own)
        {
            var end = _access.Clock.Elapsed + time;
            while (!_stop.Token.WaitHandle.WaitOne(_access.Times.ForwardingCheck))
            {
                if (_access.Clock.Elapsed >= end)
                    return;
                var now = _access.FindWay()?.Own;
                if (now != null && !now.Equals(own))
                    return;
            }
        }

        /// <summary>The forwarding without an end of an earlier run, also if none is wanted now (FR-009).</summary>
        public static LeftForwarding RemoveLeft(BridgeSettings settings, BridgeAccess access, CancellationToken cancelled)
        {
            var note = settings.ForwardingLeftBehind;
            if (note == null)
                return LeftForwarding.None;
            var left = Mapping.TryParse(note);
            if (left == null)
            {
                settings.NoteForwarding(null);
                return LeftForwarding.None;
            }

            var way = access.FindWay();
            var router = way == null ? null : InternetRouter.Find(way, access.Times, cancelled);
            // The computer may be in another network now.
            return router != null && router.Id == left.Router && TryRemove(settings, router, left, cancelled) ? LeftForwarding.Removed : LeftForwarding.Remaining;
        }

        /// <summary>Finds the internet router and makes or renews the forwarding.</summary>
        /// <param name="own">The address of this computer that was used, or null.</param>
        private bool TrySetUp(out IPAddress own)
        {
            own = null;
            var failure = new ForwardingFailure(ForwardingFailureKind.NotFound);
            try
            {
                var way = _access.FindWay();
                own = way?.Own;
                var router = way == null ? null : InternetRouter.Find(way, _access.Times, _stop.Token);
                if (router != null)
                {
                    // Of the former address, or of an internet router that was replaced.
                    if (_mapping != null && (!_mapping.Client.Equals(own) || _mapping.Router != router.Id) && (_mapping.Router != router.Id || TryRemove(_settings, _router, _mapping, _stop.Token)))
                        _mapping = null;
                    _router = router;
                    failure = SetUp(router, own);
                    if (failure == null)
                        return true;
                }
            }
            catch (InternetRouterException e)
            {
                failure = Describe(e);
            }

            // A renewal that has failed changes nothing until the time is over.
            if (!_stop.IsCancellationRequested && (_mapping == null || _end <= _access.Clock.Elapsed))
                _report(f => f.Fail(failure));
            return false;
        }

        /// <returns>Null if the forwarding is there.</returns>
        /// <exception cref="InternetRouterException"/>
        private ForwardingFailure SetUp(InternetRouter router, IPAddress own)
        {
            var first = _mapping?.Port ?? _outerPort;
            for (var i = -1; i < Ports; i++)
            {
                var port = i < 0 ? first : _outerPort + i;
                if (port > 65535 || i >= 0 && port == first)
                    continue;
                var wanted = new Mapping { Router = router.Id, Port = port, Client = own, ClientPort = _outerPort };
                // Without this look the entry of another program on this computer would be replaced (FR-010).
                var entry = router.GetEntry(port, _stop.Token);
                if (entry != null && !wanted.Is(entry))
                {
                    if (_mapping?.Port == port)
                        _mapping = null;
                    continue;
                }

                var isUnlimited = false;
                try
                {
                    _mapping = wanted;
                    var start = _access.Clock.Elapsed;
                    try
                    {
                        router.Add(port, own, _outerPort, Description, Seconds, _stop.Token);
                        _end = start + TimeSpan.FromSeconds(Seconds);
                    }
                    catch (InternetRouterException e) when (e.Code == InternetRouterException.OnlyUnlimited)
                    {
                        // Before it exists: the program can end at any moment.
                        if (!_settings.NoteForwarding(wanted.ToString()))
                        {
                            _settings.NoteForwarding(null);
                            _mapping = null;
                            return new ForwardingFailure(ForwardingFailureKind.CannotBeNoted);
                        }

                        isUnlimited = true;
                        router.Add(port, own, _outerPort, Description, 0, _stop.Token);
                        _end = TimeSpan.MaxValue;
                    }
                }
                catch (InternetRouterException e) when (e.Code != 0)
                {
                    // One that could only not be renewed is still there, and has to be removed at the end.
                    if (entry == null)
                    {
                        _mapping = null;
                        if (isUnlimited)
                            _settings.NoteForwarding(null);
                    }

                    // Where both ports have to be the same, another one does not help.
                    if (e.Code == InternetRouterException.Conflict || e.Code == InternetRouterException.SamePortsNeeded && port != _outerPort)
                        continue;
                    throw;
                }

                var address = GetPublicAddress(router);
                var end = isUnlimited ? (DateTimeOffset?)null : _access.Clock.Now + (_end - _access.Clock.Elapsed);
                _report(f => f.Become(address?.ToString(), address != null && IsPublic(address), port, end));
                return null;
            }

            return new ForwardingFailure(ForwardingFailureKind.Taken);
        }

        /// <summary>The forwarding is useful without it: the user may know the address.</summary>
        private IPAddress GetPublicAddress(InternetRouter router)
        {
            try
            {
                return router.GetPublicAddress(_stop.Token);
            }
            catch (InternetRouterException)
            {
                return null;
            }
        }

        private static ForwardingFailure Describe(InternetRouterException error) => new ForwardingFailure(
            error.Code == 0 ? ForwardingFailureKind.Unusable : error.Code == InternetRouterException.NotAuthorized ? ForwardingFailureKind.Refused : ForwardingFailureKind.Other, error.Code);

        /// <summary>Removes the entry if it is still there and still the own one.</summary>
        /// <returns>Whether it is gone.</returns>
        private static bool TryRemove(BridgeSettings settings, InternetRouter router, Mapping mapping, CancellationToken cancelled)
        {
            try
            {
                var entry = router.GetEntry(mapping.Port, cancelled);
                if (entry != null && mapping.Is(entry))
                    router.Remove(mapping.Port, cancelled);
            }
            catch (InternetRouterException e) when (e.Code != InternetRouterException.NoSuchEntry)
            {
                return false;
            }
            catch (InternetRouterException)
            {
                // Gone in between.
            }

            if (settings.ForwardingLeftBehind == mapping.ToString())
                settings.NoteForwarding(null);
            return true;
        }

        /// <summary>Whether somebody on the internet can call the address. Providers with too few addresses give 100.64.0.0/10.</summary>
        internal static bool IsPublic(IPAddress address)
        {
            var bytes = address.GetAddressBytes();
            return !(bytes[0] == 0 || bytes[0] == 10 || bytes[0] == 127 || bytes[0] >= 224 || bytes[0] == 100 && (bytes[1] & 0xC0) == 64 || bytes[0] == 169 && bytes[1] == 254 ||
                     bytes[0] == 172 && (bytes[1] & 0xF0) == 16 || bytes[0] == 192 && (bytes[1] == 168 || bytes[1] == 0 && bytes[2] == 0));
        }
    }
}

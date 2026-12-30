using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Routing
{
    /// <summary>
    /// The way through a converter of another manufacturer, which has no protection (research R-9 to R-11 of specs/004-modbus-router). As long as
    /// no device has answered, it is two lines, one of each kind. The network connection can be made anew: if the kind changes, after a
    /// missing answer, and if the converter has ended it at rest. If the converter calls, only it can do that.
    /// </summary>
    internal sealed class ConverterConnection : IRouteConnection
    {
        private static readonly TimeSpan BeforeAgain = TimeSpan.FromMilliseconds(200);

        private readonly IClock _clock;
        private readonly RouteTimes _times;
        private readonly RouteListener _listener;
        private readonly bool _isLocal;
        private readonly CancellationTokenSource _cancellation = new CancellationTokenSource();

        /// <summary>For everything below.</summary>
        private readonly object _lock = new object();

        /// <summary>Null while it is being made anew.</summary>
        private ConverterStream _stream;

        /// <summary>In which form requests were sent on the present network connection; <see cref="RouteKind.Unknown"/> at first.</summary>
        private RouteKind _used = RouteKind.Unknown;

        private ushort _transaction;
        private bool _isDisposed;

        /// <param name="route">As it was entered; its kind is the one of the previous session.</param>
        /// <param name="identity">With the kind, if the recognition has shown it.</param>
        /// <param name="client">Belongs to the connection from now on.</param>
        public ConverterConnection(Route route, RouteIdentity identity, TcpClient client, IClock clock, RouteTimes times, RouteListener listener, bool isLocal)
        {
            _clock = clock;
            _times = times;
            _listener = listener;
            _isLocal = isLocal;
            Identity = identity;
            // One that has called has no address that the user knows.
            var name = string.Join(" ", new[] { identity.Manufacturer, identity.Model }.Where(t => t != null));
            Route = new Route(route.Direction, route.Host, route.Port, identity.Kind, name.Length > 0 ? name : identity.Greeting ?? identity.Address);
            var kinds = identity.Kind != RouteKind.Unknown ? new[] { identity.Kind } : new[] { RouteKind.Translating, RouteKind.Transparent };
            var first = route.Kind == RouteKind.Translating || route.Kind == RouteKind.Transparent ? route.Kind :
                route.Port == Route.ConverterPort ? RouteKind.Translating : RouteKind.Transparent;
            Adapters = kinds.OrderBy(k => k == first ? 0 : 1).Select(k => new AdapterInfo("", null, null, null, null, Route.With(k))).ToList();
            _stream = new ConverterStream(client, OnEnd);
        }

        public Route Route { get; private set; }
        public RouteIdentity Identity { get; private set; }
        public IReadOnlyList<AdapterInfo> Adapters { get; private set; }
        public PortFailure Failure { get; private set; }
        public event Action<IRouteConnection> Lost;

        private bool CanCall => Route.Direction == RouteDirection.Calls;

        public ILine OpenLine(AdapterInfo adapter, ModbusRtuConnection settings, bool isSearch, CancellationToken token)
        {
            var kind = adapter.Route?.Kind;
            if (kind != RouteKind.Translating && kind != RouteKind.Transparent)
                throw new PortException(new PortFailure(PortFailureKind.NotFound, 0));
            bool isNew;
            lock (_lock)
                isNew = _used != RouteKind.Unknown && _used != kind || _stream == null;
            // What one kind has begun would confuse the other one. There is none if the last waiting was cancelled.
            if (isNew)
                Renew(token);
            lock (_lock)
                _used = kind.Value;
            // Many new connections, one after the other, are too much for a small device (research R-11).
            var renew = CanCall && !isSearch ? () => Renew(CancellationToken.None) : (Action)null;
            return kind == RouteKind.Translating
                ? (ILine)new ConverterLine(this, _clock, settings, _times.Network)
                : new SerialLine(new NetworkChannel(this), _clock, settings, _times.Network, renew);
        }

        public void Confirm(AdapterInfo adapter) => Confirm(adapter.Route.Kind);

        /// <summary>Something has shown the kind; nothing changes it afterwards.</summary>
        internal void Confirm(RouteKind kind)
        {
            lock (_lock)
            {
                if (Route.Kind != RouteKind.Unknown)
                    return;
                Adapters = Adapters.Where(a => a.Route.Kind == kind).ToList();
                Identity = Identity.With(kind);
                Route = Route.With(kind);
            }
        }

        /// <summary>A request in the form of a translating converter.</summary>
        internal byte[] CreateMessage(byte[] frame, out ushort transaction)
        {
            lock (_lock)
            {
                var message = ModbusTcp.FromFrame(ref _transaction, frame);
                transaction = _transaction;
                return message;
            }
        }

        /// <summary>
        /// Before a request: forgets what has come, and makes a connection anew that has ended at rest. Nothing was under way in it.
        /// </summary>
        /// <exception cref="PortException">The connection has ended.</exception>
        internal void Prepare()
        {
            bool isOpen;
            lock (_lock)
                isOpen = _stream?.IsOpen == true;
            if (!isOpen && CanCall)
                Renew(CancellationToken.None);
            GetStream().Discard();
        }

        /// <exception cref="PortException">The connection has ended.</exception>
        internal void Write(byte[] data) => GetStream().Write(data);

        /// <exception cref="PortException">The connection has ended.</exception>
        internal int Read(byte[] buffer, TimeSpan wait) => GetStream().Read(buffer, wait);

        public void Dispose()
        {
            ConverterStream stream;
            lock (_lock)
            {
                _isDisposed = true;
                stream = _stream;
            }

            _cancellation.Cancel();
            stream?.Dispose();
        }

        private static PortException CreateLost() => new PortException(new PortFailure(PortFailureKind.ConnectionLost, 0));

        private ConverterStream GetStream()
        {
            lock (_lock)
                return _isDisposed || Failure != null || _stream == null ? throw CreateLost() : _stream;
        }

        /// <summary>Ends the network connection and makes another one, or waits until the converter does.</summary>
        private void Renew(CancellationToken token)
        {
            lock (_lock)
            {
                if (_isDisposed || Failure != null)
                    throw CreateLost();
                _stream?.Dispose();
                _stream = null;
            }

            using (var both = CancellationTokenSource.CreateLinkedTokenSource(token, _cancellation.Token))
            {
                TcpClient client;
                try
                {
                    client = CanCall ? Call(both.Token) : WaitForCall(both.Token);
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    throw CreateLost();
                }
                catch (Exception e) when (e is RouteException || e is SocketException || e is ObjectDisposedException || e is InvalidOperationException || e is IOException)
                {
                    End();
                    throw CreateLost();
                }

                lock (_lock)
                {
                    if (!_isDisposed)
                    {
                        _stream = new ConverterStream(client, OnEnd);
                        return;
                    }
                }

                client.Close();
                throw CreateLost();
            }
        }

        /// <summary>Some converters have only one connection at a time and need a moment to notice that the last one has ended.</summary>
        private TcpClient Call(CancellationToken token)
        {
            var end = SystemClock.Instance.Elapsed + _times.Connecting;
            while (true)
            {
                try
                {
                    return RouteCaller.Call(Route.Host, Route.Port, _times, token);
                }
                catch (RouteException) when (SystemClock.Instance.Elapsed < end)
                {
                    token.WaitHandle.WaitOne(BeforeAgain);
                    token.ThrowIfCancellationRequested();
                }
            }
        }

        /// <summary>The user has agreed to one converter, so nobody else is accepted.</summary>
        private TcpClient WaitForCall(CancellationToken token)
        {
            TcpClient accepted = null;
            var calls = new object();
            var isOver = false;
            _listener?.OnWaiting?.Invoke(true);
            try
            {
                using (OpenPort(Accept, token))
                using (token.Register(Wake))
                    lock (calls)
                    {
                        while (accepted == null && !token.IsCancellationRequested)
                            Monitor.Wait(calls);
                        isOver = true;
                    }
            }
            finally
            {
                _listener?.OnWaiting?.Invoke(false);
            }

            if (accepted == null)
                throw new OperationCanceledException(token);
            accepted.NoDelay = true;
            return accepted;

            void Wake()
            {
                lock (calls)
                    Monitor.PulseAll(calls);
            }

            void Accept(TcpClient caller)
            {
                var address = ((IPEndPoint)caller.Client.RemoteEndPoint).Address.ToString();
                lock (calls)
                {
                    if (address == Identity.Address && accepted == null && !isOver)
                    {
                        accepted = caller;
                        Monitor.PulseAll(calls);
                        return;
                    }
                }

                caller.Close();
                if (address != Identity.Address)
                    _listener?.OnRefused?.Invoke(new RouteRefusal(address, new RouteFailure(RouteFailureKind.OtherCaller)));
            }
        }

        /// <summary>Windows may need a moment to free it.</summary>
        private RouteWaiter OpenPort(Action<TcpClient> onCaller, CancellationToken token)
        {
            var end = SystemClock.Instance.Elapsed + _times.Connecting;
            while (true)
            {
                try
                {
                    return new RouteWaiter(Route.Port, _isLocal, onCaller);
                }
                catch (SocketException e) when (e.SocketErrorCode == SocketError.AddressAlreadyInUse && SystemClock.Instance.Elapsed < end)
                {
                    token.WaitHandle.WaitOne(BeforeAgain);
                    token.ThrowIfCancellationRequested();
                }
            }
        }

        /// <summary>One that the program has called may end a connection at rest; it is called again with the next request.</summary>
        private void OnEnd(ConverterStream stream)
        {
            lock (_lock)
                if (CanCall || stream != _stream)
                    return;
            End();
        }

        private void End()
        {
            lock (_lock)
            {
                if (_isDisposed || Failure != null)
                    return;
                Failure = new PortFailure(PortFailureKind.ConnectionLost, 0);
                _stream?.Dispose();
            }

            Lost?.Invoke(this);
        }
    }
}

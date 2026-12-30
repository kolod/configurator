using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Modbus;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Communication;
using Xunit;
using LineRequest = Configurator.Core.Communication.LineRequest;

namespace Configurator.Core.Tests.Routing
{
    /// <summary>Real time, but whoever waits skips it.</summary>
    internal sealed class SkippingClock : IClock
    {
        private long _skipped;

        public DateTimeOffset Now => DateTimeOffset.Now;
        public TimeSpan Elapsed => SystemClock.Instance.Elapsed + TimeSpan.FromTicks(Interlocked.Read(ref _skipped));
        public void Wait(TimeSpan time) => Interlocked.Add(ref _skipped, time.Ticks);
    }

    /// <summary>A router on this computer with simulated lines. Nothing here can be reached from outside, so no firewall asks.</summary>
    internal sealed class TestRouter : IDisposable
    {
        private readonly List<IDisposable> _open = new List<IDisposable>();

        /// <summary>Long enough for a busy computer, with signs of life more often than usual.</summary>
        public static RouteTimes CreateTimes() => new RouteTimes { Protection = TimeSpan.FromSeconds(30), Recognition = TimeSpan.FromSeconds(20),
            Connecting = TimeSpan.FromSeconds(20), WrongKey = TimeSpan.FromMilliseconds(50), Alive = TimeSpan.FromMilliseconds(200),
            CallAgain = new[] { TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(100) } };

        /// <param name="direction">Seen from the main program; the router does the opposite.</param>
        /// <param name="hasNetwork">Between them stands <see cref="Network"/>.</param>
        public TestRouter(Func<AdapterInfo, ModbusRtuConnection, ILine> openLine, IReadOnlyList<AdapterInfo> adapters, IClock clock, RouteTimes times = null,
            IReadOnlyList<string> ports = null, RouteDirection direction = RouteDirection.Calls, bool hasNetwork = false)
        {
            Times = times ?? CreateTimes();
            Settings = new RouterSettings { Ports = ports ?? adapters.Select(a => a.Port).ToList(), NetworkPort = 0, Key = Key, Name = "Hall 3", Version = "1.0" };
            Access = new RouterAccess { OpenLine = openLine, GetAdapters = () => adapters, Clock = clock, Times = Times, IsLocal = true };
            if (direction == RouteDirection.Waits)
            {
                var port = GetFreePort();
                Network = hasNetwork ? new SimulatedNetwork(port) { IsMainTarget = true } : null;
                (Settings.Direction, Settings.Host, Settings.NetworkPort) = (RouteDirection.Calls, "127.0.0.1", Network?.Port ?? port);
                Route = new Route(RouteDirection.Waits, null, port, RouteKind.Router);
            }

            Host = new RouterHost(Settings, Access);
            Assert.Null(Host.Start());
            if (direction == RouteDirection.Waits)
                return;
            // Started again, it is found at the same place.
            Settings.NetworkPort = Host.Port;
            Network = hasNetwork ? new SimulatedNetwork(Host.Port) : null;
            Route = new Route(RouteDirection.Calls, "127.0.0.1", Network?.Port ?? Host.Port, RouteKind.Router);
        }

        public TestRouter(SimulatedLines lines, RouteTimes times = null, IReadOnlyList<string> ports = null, RouteDirection direction = RouteDirection.Calls, bool hasNetwork = false)
            : this(lines.OpenLine, lines.Adapters, lines.Clock, times, ports, direction, hasNetwork)
        {
        }

        /// <summary>Test processes that run at the same time have neighbouring numbers, all divisible by 4; their ports must lie far apart.</summary>
        private static int _lastPort = 20000 + System.Diagnostics.Process.GetCurrentProcess().Id / 4 * 997 % 20000;

        /// <summary>Tell other test processes which ports are taken, also while nobody listens on them.</summary>
        private static readonly List<Mutex> Reserved = new List<Mutex>();

        /// <summary>
        /// To wait on, for the main program; the port has to be known before. Outside of those that Windows gives to outgoing connections, so
        /// that no other test gets it meanwhile.
        /// </summary>
        public static int GetFreePort()
        {
            while (true)
            {
                var port = Interlocked.Increment(ref _lastPort);
                var mutex = new Mutex(false, "Configurator.Tests.Port." + port, out var isNew);
                if (!isNew)
                {
                    mutex.Dispose();
                    continue;
                }

                lock (Reserved)
                    Reserved.Add(mutex);
                try
                {
                    new RouteWaiter(port, true, c => c.Close()).Dispose();
                    return port;
                }
                catch (SocketException)
                {
                }
            }
        }

        public static RouterKey Key { get; } = RouterKey.Create();
        public RouteTimes Times { get; }
        public RouterSettings Settings { get; }
        public RouterAccess Access { get; }
        public RouterHost Host { get; }

        /// <summary>Between the two programs, or null.</summary>
        public SimulatedNetwork Network { get; }

        /// <summary>Of the main program. As at the beginning, also after the router was stopped.</summary>
        public Route Route { get; }

        /// <summary>No main program is connected.</summary>
        public bool IsFree => Host.Status.State == RouterState.Waiting || Host.Status.State == RouterState.Calling;

        /// <summary>A main program.</summary>
        public RouteConnection Connect(RouterKey key = null, RouteTimes times = null, CancellationToken token = default(CancellationToken), Action<RouteRefusal> onRefused = null)
        {
            var connection = (RouteConnection)RouteConnection.Open(Route, key ?? Key, SystemClock.Instance, times ?? Times, token, new RouteListener { OnRefused = onRefused }, true);
            _open.Add(connection);
            return connection;
        }

        /// <summary>A main program that sends messages as the test wants, without signs of life.</summary>
        public ProtectedStream OpenRaw()
        {
            var client = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
            _open.Add(client);
            client.Connect(IPAddress.Loopback, Host.Port);
            return ProtectedStream.Open(client.GetStream(), Key, Times);
        }

        public static RouterMessage Ask(ProtectedStream stream, RouterMessage request)
        {
            stream.Write(request);
            var answer = stream.Read();
            Assert.Equal(request.Transaction, answer.Transaction);
            return answer;
        }

        /// <summary>The router has noticed the end of the connection and has released everything.</summary>
        public void WaitForEnd(TimeSpan? limit = null) => Wait(() => IsFree, limit);

        public static void Wait(Func<bool> condition, TimeSpan? limit = null) =>
            Assert.True(SpinWait.SpinUntil(condition, limit ?? TimeSpan.FromSeconds(20)));

        /// <summary>On a thread of its own: the pool grows too slowly for many tests that block.</summary>
        public static Task<T> Run<T>(Func<T> action) => Task.Factory.StartNew(action, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        /// <summary>Of a parameter that the simulated drive has.</summary>
        public static LineRequest Read(int address = 1) => Request(ModbusFrame.Read(address, DriveFixtures.Address(DriveFixtures.Drive.Find("F0.00")).Register, 1));

        public static LineRequest Request(byte[] frame) => new LineRequest(frame, EchoMode.Unknown, TimeSpan.FromMilliseconds(300), TimeSpan.Zero, ModbusFrame.GetAnswerLength(frame));

        /// <summary>Waits until the other side ends the connection.</summary>
        public static bool HasEnded(ProtectedStream stream)
        {
            try
            {
                while (stream.Read() != null)
                {
                }

                return true;
            }
            catch (Exception e) when (e is IOException || e is ObjectDisposedException || e is InvalidOperationException)
            {
                return true;
            }
        }

        public void Dispose()
        {
            _open.ForEach(o => o.Dispose());
            Host.Dispose();
            Network?.Dispose();
        }
    }

    /// <summary>A line that is busy until the test lets it go on.</summary>
    internal sealed class BusyLine : ILine
    {
        public static readonly byte[] Answer = SimulatedDevice.Seal(new byte[] { 1, 3, 2, 0, 5 });

        public ManualResetEventSlim IsAsked { get; } = new ManualResetEventSlim();
        public ManualResetEventSlim CanAnswer { get; } = new ManualResetEventSlim();

        /// <summary>The frame has left already, so it cannot be withdrawn.</summary>
        public bool IsSent { get; set; } = true;

        public bool IsOpen { get; private set; } = true;
        public int Exchanges { get; private set; }

        public LineResult Exchange(LineRequest request, CancellationToken token)
        {
            Exchanges++;
            IsAsked.Set();
            if (!IsSent && WaitHandle.WaitAny(new[] { token.WaitHandle, CanAnswer.WaitHandle }) == 0)
                return new LineResult(LineStatus.Withdrawn);
            CanAnswer.Wait();
            return new LineResult(LineStatus.Done, Answer, TimeSpan.Zero, TimeSpan.Zero);
        }

        public void Configure(ModbusRtuConnection settings)
        {
        }

        public void Dispose() => IsOpen = false;
    }
}

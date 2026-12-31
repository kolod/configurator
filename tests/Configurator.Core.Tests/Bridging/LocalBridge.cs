using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Bridging;
using Configurator.Core.Communication;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Routing;
using Xunit;

namespace Configurator.Core.Tests.Bridging
{
    /// <summary>A bridge on this computer with what calls it. Nothing here can be reached from outside, so no firewall asks.</summary>
    internal sealed class LocalBridge : IDisposable
    {
        private static readonly Lazy<BridgeIdentity> SharedIdentity = new Lazy<BridgeIdentity>(() => BridgeIdentity.Create(IPAddress.Loopback));
        private readonly List<IDisposable> _open = new List<IDisposable>();

        /// <summary>Long enough for a busy computer, with signs of life more often than usual.</summary>
        public static BridgeTimes CreateTimes() => new BridgeTimes
        {
            Protection = TimeSpan.FromSeconds(30), WrongSecret = TimeSpan.FromMilliseconds(50), Alive = TimeSpan.FromMilliseconds(200), Loss = TimeSpan.FromSeconds(30),
            Head = TimeSpan.FromSeconds(30), Body = TimeSpan.FromSeconds(30), Farewell = TimeSpan.FromMilliseconds(300)
        };

        public static BridgeSettings CreateSettings() => new BridgeSettings
            { OuterPort = 0, AgentPort = 0, Key = RouterKey.Create(), Token = AgentToken.Create(), Identity = SharedIdentity.Value, Name = "Office", Version = "4.5.6" };

        /// <param name="hasServerNetwork">Between the MCP server and the bridge stands <see cref="ServerNetwork"/>.</param>
        /// <param name="hasAgentNetwork">Between agents and the bridge stands <see cref="AgentNetwork"/>.</param>
        public LocalBridge(BridgeTimes times = null, IClock clock = null, bool hasServerNetwork = false, bool hasAgentNetwork = false, BridgeSettings settings = null,
            Func<WayToInternet> findWay = null)
        {
            Settings = settings ?? CreateSettings();
            Times = times ?? CreateTimes();
            Host = new BridgeHost(Settings, new BridgeAccess { Times = Times, Clock = clock ?? SystemClock.Instance, IsLocal = true, FindWay = findWay ?? NoWay });
            Assert.Null(Host.Start());
            ServerNetwork = hasServerNetwork ? new SimulatedNetwork(Host.OuterPort) : null;
            AgentNetwork = hasAgentNetwork ? new SimulatedNetwork(Host.AgentPort) : null;
        }

        public BridgeSettings Settings { get; }
        public BridgeTimes Times { get; }
        public BridgeHost Host { get; }
        public SimulatedNetwork ServerNetwork { get; }
        public SimulatedNetwork AgentNetwork { get; }
        public Uri Address => new Uri($"https://127.0.0.1:{Host.AgentPort}/mcp");

        /// <summary>An MCP server that was let in, and that the bridge shows.</summary>
        public SimulatedServer Serve(Action<SimulatedCall> handle = null, string name = "Hall 3", int alive = 200)
        {
            var server = new SimulatedServer(ServerNetwork?.Port ?? Host.OuterPort, Settings.Key, handle, name, alive: alive);
            _open.Add(server);
            Wait(() => Host.Status.State == BridgeState.Connected && Host.Status.ServerName == name);
            return server;
        }

        public SimulatedAgent Connect(string token = null)
        {
            var agent = new SimulatedAgent(Address, token ?? Settings.Token.Text, Settings.Identity.Certificate, AgentNetwork?.Port ?? 0);
            _open.Add(agent);
            return agent;
        }

        /// <summary>For the program: a bridge that only this computer can reach.</summary>
        public static BridgeHost CreateHost(BridgeSettings settings) => CreateHost(settings, new BridgeTimes().AgentPresence);

        /// <param name="agentPresence">How long an agent counts as connected after its last connection.</param>
        /// <param name="router">Null without any. The real one is never asked.</param>
        public static BridgeHost CreateHost(BridgeSettings settings, TimeSpan agentPresence, SimulatedInternetRouter router = null)
        {
            var times = CreateTimes();
            times.AgentPresence = agentPresence;
            return new BridgeHost(settings, new BridgeAccess { Times = times, IsLocal = true, FindWay = router == null ? NoWay : (Func<WayToInternet>)router.GetWay });
        }

        /// <param name="searchPort"><see cref="SimulatedInternetRouter.SearchPort"/> of another process.</param>
        public static BridgeHost CreateHost(BridgeSettings settings, int searchPort)
        {
            var way = new WayToInternet { Own = IPAddress.Loopback, Gateway = IPAddress.Loopback, Targets = new[] { new IPEndPoint(IPAddress.Loopback, searchPort) } };
            return new BridgeHost(settings, new BridgeAccess { Times = CreateTimes(), IsLocal = true, FindWay = () => way });
        }

        /// <summary>The containers of keys that a process has made for a bridge and not removed.</summary>
        public static int CountKeys(int process) => KeyContainer.GetContainers(ServerReceiver.KeyPrefix + process + "-").Count;

        /// <summary>No test may ask the real internet router.</summary>
        private static WayToInternet NoWay() => null;

        public void WaitForLoss(TimeSpan? limit = null) => Wait(() => Host.Status.State == BridgeState.Waiting, limit);

        public static void Wait(Func<bool> condition, TimeSpan? limit = null) => TestRouter.Wait(condition, limit);
        public static Task<T> Run<T>(Func<T> action) => TestRouter.Run(action);

        public static Task Run(Action action) => TestRouter.Run(() =>
        {
            action();
            return 0;
        });

        public void Dispose()
        {
            _open.ForEach(o => o.Dispose());
            Host.Dispose();
            ServerNetwork?.Dispose();
            AgentNetwork?.Dispose();
        }
    }
}

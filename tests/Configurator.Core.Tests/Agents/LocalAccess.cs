using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Agents;
using Configurator.Core.Bridging;
using Configurator.Core.Tests.Bridging;
using Configurator.Core.Tests.Routing;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.Core.Tests.Agents
{
    /// <summary>
    /// The program without its window: a workspace and the access of agents on a thread of their own, which processes messages. The test is the agent and the
    /// person. Only this computer can reach it.
    /// </summary>
    internal sealed class LocalAccess : IDisposable
    {
        /// <summary>Making a key takes longer than most tests.</summary>
        private static readonly Lazy<string> SharedSettings = new Lazy<string>(CreateSettings);

        private readonly List<IDisposable> _open = new List<IDisposable>();
        private readonly LocalBridge _bridge;
        private readonly Loop _loop = new Loop();
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "configurator-tests-" + Guid.NewGuid().ToString("N"));

        /// <param name="createWorkspace">Called on the thread of the window; without it there is no device.</param>
        /// <param name="isStarted">False to start later.</param>
        /// <param name="bridge">Agents come through it; null for the direct connection.</param>
        public LocalAccess(AgentFunctions functions = AgentFunctions.None, Func<Workspace> createWorkspace = null, IReadOnlyList<DescriptionEntry> descriptions = null, bool isStarted = true,
            AgentAccessParts parts = null, LocalBridge bridge = null)
        {
            _bridge = bridge;
            Directory.CreateDirectory(_folder);
            File.WriteAllText(SettingsPath, SharedSettings.Value);
            Settings = ProgramSettings.Load(SettingsPath);
            Settings.Agents.Port = TestRouter.GetFreePort();
            Settings.Agents.Functions = functions;
            if (bridge != null)
            {
                Settings.Agents.Kind = AgentConnectionKind.Bridge;
                (Settings.Agents.BridgeHost, Settings.Agents.BridgePort, Settings.Agents.BridgeKey) =
                    ("127.0.0.1", bridge.ServerNetwork?.Port ?? bridge.Host.OuterPort, bridge.Settings.Key);
            }

            Parts = parts ?? CreateParts();
            Do(() =>
            {
                Workspace = createWorkspace?.Invoke() ?? new Workspace(new DeviceAccess { GetAdapters = () => new Configurator.Core.Interfaces.AdapterInfo[0] });
                Server = new AgentServer(Workspace, Settings.Agents, () => descriptions ?? new DescriptionEntry[0], "1.2.3", Parts);
            });
            if (isStarted)
                Start();
        }

        public AgentAccessParts Parts { get; }
        public ProgramSettings Settings { get; }
        public Workspace Workspace { get; private set; }
        public AgentServer Server { get; private set; }
        public string SettingsPath => Path.Combine(_folder, ProgramSettings.FileName);
        public string LogFolder => Settings.Agents.LogFolder;
        public AccessStatus Status => Do(() => Server.Status);
        public Uri Address => new Uri(AgentSettings.GetAddress(Settings.Agents));

        /// <summary>Long enough for a busy computer, with signs of life more often than usual.</summary>
        public static AgentAccessParts CreateParts() => new AgentAccessParts
        {
            PortTimes = LocalBridge.CreateTimes(),
            CallTimes = TestRouter.CreateTimes(),
            Times = new McpTimes { Progress = TimeSpan.FromMilliseconds(20), Alive = TimeSpan.FromMilliseconds(100) }
        };

        /// <summary>For the thread of a real window that calls it, with the times of the tests.</summary>
        public static AgentServer CreateServer(Workspace workspace, AgentAccessSettings settings) =>
            new AgentServer(workspace, settings, () => new DescriptionEntry[0], "1.0", CreateParts());

        public void Start()
        {
            Do(() => Server.Start());
            Wait(() => Status.State == AccessState.Waiting && !Status.IsCalling);
        }

        /// <summary>A place for files of the test that is deleted in the end.</summary>
        public string GetPath(string name) => Path.Combine(_folder, name);

        /// <summary>The person opens a file of <see cref="GetPath"/>.</summary>
        public OpenResult Open(string name) => Do(() => Workspace.Open(GetPath(name), true, true));

        /// <summary>The file of <see cref="WorkspaceFixtures.WritePanelFile"/>, opened.</summary>
        public void OpenPanel()
        {
            WorkspaceFixtures.WritePanelFile(GetPath("Panel.dpar"));
            Assert.True(Open("Panel.dpar").Succeeded);
        }

        /// <summary>One connection of an agent.</summary>
        public SimulatedAgent Connect(string token = null)
        {
            if (_bridge != null)
                return _bridge.Connect(token);
            var agent = new SimulatedAgent(Address, token ?? Settings.Agents.Token.Text, SimulatedAgent.FromPem(File.ReadAllText(Settings.Agents.CertificatePath)));
            lock (_open)
                _open.Add(agent);
            return agent;
        }

        /// <summary>An agent with a session.</summary>
        public SimulatedMcpAgent CreateAgent(string name = "Test agent")
        {
            var agent = new SimulatedMcpAgent(() => Connect());
            agent.Initialize(name);
            return agent;
        }

        /// <summary>All lines of the log, the oldest first.</summary>
        public List<Dictionary<string, object>> ReadLog() => Directory.Exists(LogFolder)
            ? Directory.GetFiles(LogFolder).OrderBy(f => f, StringComparer.Ordinal).Where(HasLine).SelectMany(AgentLogTests.Read).ToList()
            : new List<Dictionary<string, object>>();

        /// <summary>A new file is empty for a moment.</summary>
        private static bool HasLine(string path)
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                return file.Length > 0;
        }

        public string ReadLogText() => string.Concat(Directory.GetFiles(LogFolder).Select(f =>
        {
            using (var reader = new StreamReader(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
                return reader.ReadToEnd();
        }));

        /// <summary>On the thread of the window.</summary>
        public T Do<T>(Func<T> action) => Do(() => Task.FromResult(action()));

        public void Do(Action action) => Do(() =>
        {
            action();
            return 0;
        });

        /// <summary>Waits for the end; the thread of the window goes on meanwhile.</summary>
        public T Do<T>(Func<Task<T>> action)
        {
            var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            _loop.Post(async state =>
            {
                try
                {
                    result.SetResult(await action());
                }
                catch (Exception e)
                {
                    result.SetException(e);
                }
            }, null);
            Assert.True(result.Task.ContinueWith(t => { }).Wait(TimeSpan.FromSeconds(60)), "nothing happens");
            return result.Task.GetAwaiter().GetResult();
        }

        public static void Wait(Func<bool> condition) => TestRouter.Wait(condition);

        public void Dispose()
        {
            Do(() => Server.Dispose());
            lock (_open)
                _open.ForEach(o => o.Dispose());
            Do(() => Workspace.Dispose());
            // The end goes on for a moment and still writes the log.
            for (var i = 0;; i++)
            {
                try
                {
                    Directory.Delete(_folder, true);
                    break;
                }
                catch (IOException) when (i < 500)
                {
                    Thread.Sleep(20);
                }
            }

            _loop.Dispose();
        }

        private static string CreateSettings()
        {
            var folder = Path.Combine(Path.GetTempPath(), "configurator-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var path = Path.Combine(folder, ProgramSettings.FileName);
                Assert.True(ProgramSettings.Load(path).Agents.Prepare());
                return File.ReadAllText(path);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        private sealed class Loop : SynchronizationContext, IDisposable
        {
            private readonly BlockingCollection<Action> _messages = new BlockingCollection<Action>();
            private readonly Thread _thread;
            private ExceptionDispatchInfo _error;

            public Loop()
            {
                _thread = new Thread(Run) { IsBackground = true, Name = "Window" };
                _thread.Start();
            }

            public override void Post(SendOrPostCallback d, object state)
            {
                try
                {
                    _messages.Add(() => d(state));
                }
                catch (InvalidOperationException)
                {
                    // The window has gone.
                }
            }

            public void Dispose()
            {
                _messages.CompleteAdding();
                _thread.Join();
                _error?.Throw();
            }

            private void Run()
            {
                SetSynchronizationContext(this);
                foreach (var message in _messages.GetConsumingEnumerable())
                {
                    try
                    {
                        message();
                    }
                    catch (Exception e)
                    {
                        // As an unexpected error in the window.
                        _error = _error ?? ExceptionDispatchInfo.Capture(e);
                    }
                }
            }
        }
    }
}

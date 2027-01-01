using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using Configurator.Core.Bridging;
using Configurator.Core.Routing;
using Configurator.Core.Text;
using Configurator.Core.Workspaces;

namespace Configurator.Core.Agents
{
    /// <summary>
    /// How agents reach the program and what they may do, from <see cref="ProgramSettings.Agents"/>. A value of the file that cannot be used counts
    /// as missing. Whether access was on is not kept (FR-001).
    /// </summary>
    public sealed class AgentAccessSettings : IAgentPortSettings
    {
        /// <summary>Those before it belong to the router and the bridge, which can run on the same computer.</summary>
        public const int DefaultPort = 47505;

        private const string Direct = "direct";
        private const string Bridge = "bridge";
        private static readonly SealedLines Secrets = new SealedLines("Configurator agents");

        private readonly SettingsFile _file;
        private readonly Func<bool> _save;

        /// <summary>Of the program.</summary>
        private readonly string _home;

        private AgentToken _token;
        private BridgeIdentity _identity;
        private RouterKey _bridgeKey;

        /// <param name="path">Of the file.</param>
        internal AgentAccessSettings(SettingsFile file, string path, Func<bool> save)
        {
            (_file, _save) = (file, save);
            _home = GetHome(path);
            _token = AgentToken.TryParse(OpenText("agent-token"), out var token) ? token : null;
            _identity = BridgeIdentity.TryParse(Secrets.Open(file, "agent-identity"));
            _bridgeKey = RouterKey.TryParse(OpenText("agent-bridge-key"), out var key) ? key : null;
            KeepsBridgeKey = _bridgeKey != null;
        }

        public AgentFunctions Functions
        {
            get => FunctionNames.Parse(_file.Get("agent-functions"));
            set => _file.Set("agent-functions", string.Join(" ", FunctionNames.Get(value)));
        }

        public AgentConnectionKind Kind
        {
            get => _file.Get("agent-kind") == Bridge ? AgentConnectionKind.Bridge : AgentConnectionKind.Direct;
            set => _file.Set("agent-kind", value == AgentConnectionKind.Bridge ? Bridge : Direct);
        }

        /// <summary>Of the port for agents: this computer alone, or one of its addresses in a local network.</summary>
        internal IPAddress Address
        {
            get => TryParseAddress(_file.Get("agent-address"), out var address) ? address : IPAddress.Loopback;
            set => _file.Set("agent-address", AgentAccess.IsAllowed(value) ? value.ToString() : throw new ArgumentException("Not an address for agents.", nameof(value)));
        }

        /// <summary><see cref="Address"/> for the window, which has nothing to do with the network itself.</summary>
        public string AddressText
        {
            get => Address.ToString();
            set => Address = TryParseAddress(value, out var address) ? address : throw new ArgumentException("Not an address for agents.", nameof(value));
        }

        /// <summary>Only agents on this computer can connect.</summary>
        public const string ThisComputer = "127.0.0.1";

        /// <summary>The addresses that can be chosen, <see cref="ThisComputer"/> first.</summary>
        public static IReadOnlyList<string> GetAddresses() => AgentAccess.GetPossible().Select(a => a.ToString()).ToList();

        public int Port
        {
            get => GetPort("agent-port", DefaultPort);
            set => SetPort("agent-port", value);
        }

        /// <summary>The key of the agents; null before <see cref="Prepare"/>.</summary>
        public AgentToken Token
        {
            get => _token;
            internal set => _token = value;
        }

        /// <summary>By which agents recognise the program.</summary>
        internal BridgeIdentity Identity => _identity;

        /// <summary>A name or an address, or null.</summary>
        public string BridgeHost
        {
            get => Route.IsHost(_file.Get("agent-bridge-host")) ? _file.Get("agent-bridge-host") : null;
            set => _file.Set("agent-bridge-host", value == null || Route.IsHost(value) ? value : throw new ArgumentException("Not a name or address of a computer.", nameof(value)));
        }

        public int BridgePort
        {
            get => GetPort("agent-bridge-port", BridgeSettings.DefaultOuterPort);
            set => SetPort("agent-bridge-port", value);
        }

        /// <summary>That the bridge shows. It is written to the file only with <see cref="KeepsBridgeKey"/>.</summary>
        public RouterKey BridgeKey
        {
            get => _bridgeKey;
            set => _bridgeKey = value;
        }

        /// <summary>The person wants to find the key here the next time.</summary>
        public bool KeepsBridgeKey { get; set; }

        /// <summary>For the files that agents create, and for backups.</summary>
        public string Folder
        {
            get => IsFolderAllowed(_file.Get("agent-folder")) ? _file.Get("agent-folder") : Path.Combine(_home, "agent");
            set => _file.Set("agent-folder", IsFolderAllowed(value) ? value : throw new ArgumentException("Not a folder for agents.", nameof(value)));
        }

        public string LogFolder
        {
            get => TryGetFull(_file.Get("agent-log-folder")) != null ? _file.Get("agent-log-folder") : Path.Combine(_home, "agent-log");
            set => _file.Set("agent-log-folder", TryGetFull(value) != null ? value : throw new ArgumentException("Not a folder.", nameof(value)));
        }

        /// <summary>The person knows that agents pass on what they read (FR-048).</summary>
        public bool IsNoticeAccepted
        {
            get => _file.Get("agent-notice") == "yes";
            set => _file.Set("agent-notice", value ? "yes" : null);
        }

        /// <summary>The public part of the identity, for the agents.</summary>
        public string CertificatePath => Path.Combine(_home, "ConfiguratorAgent.pem");

        IPAddress IAgentPortSettings.AgentAddress => Address;
        int IAgentPortSettings.AgentPort => Port;
        string IAgentPortSettings.Fingerprint => Identity.Fingerprint;

        /// <summary>An address that <see cref="Address"/> can be. Only the usual way to write it.</summary>
        internal static bool TryParseAddress(string text, out IPAddress address) => BridgeSettings.TryParseAddress(text, out address);

        /// <summary>
        /// A complete path that is not that of the folder of descriptions, and neither in it nor above it: an agent must not be able to change one
        /// (FR-036b).
        /// </summary>
        public bool IsFolderAllowed(string folder)
        {
            var path = TryGetFull(folder);
            if (path == null)
                return false;
            var descriptions = End(Path.Combine(_home, DescriptionCatalog.FolderName));
            path = End(path);
            return !path.StartsWith(descriptions, StringComparison.OrdinalIgnoreCase) && !descriptions.StartsWith(path, StringComparison.OrdinalIgnoreCase);

            string End(string text) => text.TrimEnd('\\') + "\\";
        }

        /// <summary>Makes the token and the identity where they are missing, and keeps everything.</summary>
        /// <returns>False if it cannot be kept, so that the settings of the agent are only valid for this run.</returns>
        /// <exception cref="CryptographicException">Windows cannot make them.</exception>
        public bool Prepare()
        {
            _token = _token ?? AgentToken.Create();
            // With the usual address too, so that going back to it does not need another one.
            if (_identity?.Addresses.Contains(Address) != true)
                _identity = BridgeIdentity.Create(IPAddress.Loopback, Address);
            return Save();
        }

        /// <summary>Writes the files if something was changed.</summary>
        /// <returns>False without access to them.</returns>
        public bool Save()
        {
            // Otherwise new secrets would take the place of those that could not be read.
            if (!_file.IsRead)
                return false;
            try
            {
                Secrets.Seal(_file, "agent-token", GetBytes(_token?.Text));
                Secrets.Seal(_file, "agent-identity", _identity?.ToBytes());
                Secrets.Seal(_file, "agent-bridge-key", GetBytes(KeepsBridgeKey ? _bridgeKey?.Text : null));
            }
            catch (CryptographicException)
            {
                return false;
            }

            return _save() && (_identity == null || WriteCertificate());
        }

        private bool WriteCertificate()
        {
            try
            {
                if (!File.Exists(CertificatePath) || File.ReadAllText(CertificatePath) != _identity.Pem)
                    File.WriteAllText(CertificatePath, _identity.Pem, new UTF8Encoding(false));
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is SecurityException)
            {
                return false;
            }
        }

        /// <summary>Null if it is no complete path.</summary>
        private static string TryGetFull(string path)
        {
            try
            {
                // One like "C:x" or "\x" depends on where the program is just working.
                return SettingsFile.ToLine(path) == path && Path.IsPathRooted(path) && Path.GetPathRoot(path).Length > 2 ? Path.GetFullPath(path) : null;
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is IOException || e is SecurityException)
            {
                return null;
            }
        }

        /// <summary>A path that is not possible has no file; then the defaults are beside the program.</summary>
        private static string GetHome(string path)
        {
            try
            {
                return Path.GetDirectoryName(Path.GetFullPath(path)) ?? AppDomain.CurrentDomain.BaseDirectory;
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is IOException || e is SecurityException)
            {
                return AppDomain.CurrentDomain.BaseDirectory;
            }
        }

        private int GetPort(string name, int usual) => SettingsFile.TryNumber(_file.Get(name), 1, 65535, out var port) ? port : usual;

        private void SetPort(string name, int port) =>
            _file.Set(name, Route.IsPort(port) ? port.ToString(CultureInfo.InvariantCulture) : throw new ArgumentOutOfRangeException(nameof(port)));

        private static byte[] GetBytes(string text) => text == null ? null : Encoding.UTF8.GetBytes(text);

        private string OpenText(string name)
        {
            var bytes = Secrets.Open(_file, name);
            return bytes == null ? null : Encoding.UTF8.GetString(bytes);
        }
    }
}

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Configurator.Core.Resources;
using Configurator.Core.Routing;
using Configurator.Core.Text;
using Configurator.Core.Workspaces;

namespace Configurator.Core.Bridging
{
    /// <summary>Why settings that an agent has got before do not work any more, without the user having replaced anything (FR-028).</summary>
    public enum LostValidity
    {
        None,

        /// <summary>Key, token and identity belong to another user of Windows or computer, or are damaged.</summary>
        Unreadable,

        /// <summary>The identity was not made for the address that is wanted now.</summary>
        OtherAddress,

        /// <summary>The certificate file is in another folder than before.</summary>
        Moved
    }

    /// <summary>
    /// How a <see cref="BridgeHost"/> works, and what the bridge program remembers in a file next to it. Every value of the file is optional; one
    /// that cannot be used counts as missing. Key, token and identity are encrypted for the user of Windows (research R-2).
    /// </summary>
    public sealed class BridgeSettings
    {
        public const string FileName = "ConfiguratorBridge.ini";

        // Proposed (research R-10).
        public const int DefaultOuterPort = 47503;
        public const int DefaultAgentPort = 47504;

        /// <summary>Null for settings that are only for one run.</summary>
        private SettingsFile _file;

        /// <summary>That of <see cref="Prepare(string, bool)"/>; a forwarding is noted there too.</summary>
        private string _secretsPath;

        /// <summary>The forwarding is noted on another thread than everything else.</summary>
        private readonly object _saving = new object();

        private string _knownCertificatePath;

        /// <summary>Shown at the MCP server.</summary>
        public string Name { get; set; } = Environment.MachineName;

        /// <summary>On which the MCP server calls.</summary>
        public int OuterPort { get; set; } = DefaultOuterPort;

        /// <summary>This computer alone, or one of its addresses in a local network.</summary>
        public IPAddress AgentAddress { get; set; } = IPAddress.Loopback;

        public int AgentPort { get; set; } = DefaultAgentPort;

        /// <summary>Whether the internet router shall be asked to forward the outer port. Never without the user.</summary>
        public bool IsForwardingWanted { get; set; }

        /// <summary>For the MCP server.</summary>
        public RouterKey Key { get; set; }

        /// <summary>For the agents.</summary>
        public AgentToken Token { get; set; }

        /// <summary>By which agents recognise the bridge.</summary>
        internal BridgeIdentity Identity { get; set; }

        /// <summary>A forwarding without an end that exists or was not removed yet, or null. For <see cref="PortForwarding"/> alone.</summary>
        public string ForwardingLeftBehind { get; internal set; }

        /// <summary>The code of the language, or null to follow the system.</summary>
        public string Language { get; set; }

        public WindowPlacement Window { get; set; }

        /// <summary>Of the bridge program, shown at the MCP server. Not in the file.</summary>
        public string Version { get; set; }

        /// <summary>The public part of the identity, for the agents; null without a file.</summary>
        public string CertificatePath { get; private set; }

        /// <summary>Until <see cref="Prepare"/> only what the file shows.</summary>
        public LostValidity Lost { get; private set; }

        /// <summary>There was none before <see cref="Prepare"/>.</summary>
        public bool IsKeyNew { get; private set; }

        /// <summary>Never throws because of the file.</summary>
        public static BridgeSettings Load(string path)
        {
            SettingsFile file = null;
            Try(() => (file = SettingsFile.Load(path)).IsRead);
            var language = file.Get("language");
            var (outerPort, agentPort) = (ReadPort(file, "port", DefaultOuterPort), ReadPort(file, "agent-port", DefaultAgentPort));
            if (outerPort == agentPort)
                (outerPort, agentPort) = (DefaultOuterPort, DefaultAgentPort);
            var key = Open(file, "key");
            var token = Open(file, "token");
            var result = new BridgeSettings
            {
                _file = file,
                CertificatePath = Path.ChangeExtension(path, ".pem"),
                Name = RouteIdentity.Clean(file.Get("name")) ?? Environment.MachineName,
                OuterPort = outerPort,
                AgentPort = agentPort,
                AgentAddress = TryParseAddress(file.Get("agent-address"), out var address) ? address : IPAddress.Loopback,
                IsForwardingWanted = file.Get("forward") == "yes",
                Key = key != null && RouterKey.TryParse(Encoding.UTF8.GetString(key), out var routerKey) ? routerKey : null,
                Token = token != null && AgentToken.TryParse(Encoding.UTF8.GetString(token), out var agentToken) ? agentToken : null,
                Identity = BridgeIdentity.TryParse(Open(file, "identity")),
                ForwardingLeftBehind = file.Get("forwarding-left"),
                Language = TextTables.Languages.Contains(language) ? language : null,
                Window = WindowPlacement.TryParse(file.Get("window")),
                _knownCertificatePath = file.Get("certificate-path")
            };
            if (result.Token == null && file.Get("token") != null || result.Identity == null && file.Get("identity") != null)
                result.Lost = LostValidity.Unreadable;
            else if (result._knownCertificatePath != null && !result._knownCertificatePath.Equals(result.CertificatePath, StringComparison.OrdinalIgnoreCase))
                result.Lost = LostValidity.Moved;
            return result;
        }

        /// <summary>An address that the agent port may have. Only the usual way to write it.</summary>
        public static bool TryParseAddress(string text, out IPAddress address) =>
            IPAddress.TryParse(text ?? "", out address) && address.ToString() == text && AgentAccess.IsAllowed(address);

        /// <summary>Makes the key, the token and the identity where they are missing, and keeps them.</summary>
        /// <returns>False if they cannot be kept, so that the settings for the agent are only valid for this run.</returns>
        /// <exception cref="CryptographicException">Windows cannot make them.</exception>
        public bool Prepare()
        {
            MakeMissing(true);
            return Save();
        }

        /// <summary>
        /// The same for settings of one run: key, token and identity are those of the file. Nothing else in the file is used or changed.
        /// </summary>
        /// <param name="needsKey">Whether a missing key is made; otherwise somebody has to be told later that there is none.</param>
        /// <inheritdoc cref="Prepare()"/>
        public bool Prepare(string path, bool needsKey)
        {
            var stored = Load(path);
            (Key, Token, Identity, Lost, CertificatePath) = (stored.Key, stored.Token, stored.Identity, stored.Lost, stored.CertificatePath);
            (_secretsPath, ForwardingLeftBehind) = (path, stored.ForwardingLeftBehind);
            MakeMissing(needsKey);
            lock (_saving)
                return SaveSecrets(stored._file);
        }

        /// <summary>Keeps another key and leaves everything else in the file as it is. A bridge that is running keeps the former one.</summary>
        /// <returns>False without access to the file.</returns>
        /// <exception cref="CryptographicException">Windows cannot encrypt it.</exception>
        public static bool SaveKey(string path, RouterKey key) => SaveSecret(path, "key", key.Text);

        /// <summary>The same for the token.</summary>
        /// <inheritdoc cref="SaveKey"/>
        public static bool SaveToken(string path, AgentToken token) => SaveSecret(path, "token", token.Text);

        private static bool SaveSecret(string path, string name, string text) => Change(path, f => Seal(f, name, Encoding.UTF8.GetBytes(text)));

        /// <summary>Changes only one value of a file that others write too.</summary>
        private static bool Change(string path, Action<SettingsFile> change) => Try(() =>
        {
            var file = SettingsFile.Load(path);
            if (!file.IsRead)
                return false;
            change(file);
            return file.Save();
        });

        /// <summary>Another program, for example one that looks for viruses, can hold the file for a moment.</summary>
        private static bool Try(Func<bool> save)
        {
            for (var i = 0; i < 5; i++)
            {
                if (save())
                    return true;
                Thread.Sleep(50);
            }

            return false;
        }

        /// <summary>The user is taking the settings for the agent over again.</summary>
        public void ForgetLost() => Lost = LostValidity.None;

        private void MakeMissing(bool needsKey)
        {
            if (Key == null && needsKey)
                (Key, IsKeyNew) = (RouterKey.Create(), true);
            if (Token == null)
                Token = AgentToken.Create();
            if (Identity != null && !Identity.Addresses.Contains(AgentAddress))
            {
                Lost = LostValidity.OtherAddress;
                Identity = null;
            }

            // With the usual address too, so that going back to it does not need another one.
            if (Identity == null)
                Identity = BridgeIdentity.Create(IPAddress.Loopback, AgentAddress);
        }

        /// <summary>Writes the files if something was changed.</summary>
        /// <returns>False without access to them.</returns>
        public bool Save()
        {
            if (_file == null)
                return false;
            lock (_saving)
                return SaveAll();
        }

        /// <summary>Remembers a forwarding that the next start has to remove, or forgets it.</summary>
        /// <returns>False if this cannot be written.</returns>
        internal bool NoteForwarding(string note)
        {
            lock (_saving)
            {
                ForwardingLeftBehind = note;
                if (_file == null && _secretsPath == null)
                    return false;
                if (_file == null)
                    return Change(_secretsPath, f => f.Set("forwarding-left", note));
                _file.Set("forwarding-left", note);
                return Try(_file.Save);
            }
        }

        private bool SaveAll()
        {
            // The folder can be prepared for another computer, which then has its own name.
            _file.Set("name", Name == Environment.MachineName ? null : SettingsFile.ToLine(Name));
            _file.Set("port", OuterPort.ToString(CultureInfo.InvariantCulture));
            _file.Set("agent-address", AgentAddress.ToString());
            _file.Set("agent-port", AgentPort.ToString(CultureInfo.InvariantCulture));
            _file.Set("forward", IsForwardingWanted ? "yes" : null);
            _file.Set("forwarding-left", ForwardingLeftBehind);
            _file.Set("language", Language);
            _file.Set("window", Window?.ToString());
            return SaveSecrets(_file);
        }

        /// <summary>Only what the settings of an agent and of the MCP server depend on.</summary>
        private bool SaveSecrets(SettingsFile file)
        {
            // Otherwise the new secrets would take the place of those that could not be read.
            if (!file.IsRead)
                return false;
            try
            {
                Seal(file, "key", Key == null ? null : Encoding.UTF8.GetBytes(Key.Text));
                Seal(file, "token", Token == null ? null : Encoding.UTF8.GetBytes(Token.Text));
                Seal(file, "identity", Identity?.ToBytes());
            }
            catch (CryptographicException)
            {
                return false;
            }

            var isWritten = Identity == null || WriteCertificate();
            if (isWritten && Identity != null)
                file.Set("certificate-path", CertificatePath);
            return file.Save() && isWritten;
        }

        private bool WriteCertificate()
        {
            try
            {
                if (!File.Exists(CertificatePath) || File.ReadAllText(CertificatePath) != Identity.Pem)
                    File.WriteAllText(CertificatePath, Identity.Pem, new UTF8Encoding(false));
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is SecurityException || e is NotSupportedException || e is ArgumentException)
            {
                return false;
            }
        }

        private static int ReadPort(SettingsFile file, string name, int usual) => SettingsFile.TryNumber(file.Get(name), 1, 65535, out var port) ? port : usual;

        /// <summary>One secret cannot be put in the place of another one.</summary>
        private static byte[] GetPurpose(string name) => Encoding.ASCII.GetBytes("Configurator bridge " + name);

        /// <summary>Null if it is missing or cannot be read by this user.</summary>
        private static byte[] Open(SettingsFile file, string name)
        {
            try
            {
                var text = file.Get(name);
                return text == null ? null : ProtectedData.Unprotect(Convert.FromBase64String(text), GetPurpose(name), DataProtectionScope.CurrentUser);
            }
            catch (Exception e) when (e is FormatException || e is CryptographicException)
            {
                return null;
            }
        }

        /// <summary>The same secret is not written again, although it would look different.</summary>
        private static void Seal(SettingsFile file, string name, byte[] secret)
        {
            var present = Open(file, name);
            if (secret == null)
                file.Set(name, null);
            else if (present == null || !present.SequenceEqual(secret))
                file.Set(name, Convert.ToBase64String(ProtectedData.Protect(secret, GetPurpose(name), DataProtectionScope.CurrentUser)));
        }
    }
}

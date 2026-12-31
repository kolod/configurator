using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Configurator.App.Forms;
using Configurator.App.Localization;
using Configurator.Core.Bridging;
using Configurator.Core.Routing;
using Configurator.Core.Workspaces;
using Configurator.Router;
using Timer = System.Windows.Forms.Timer;

namespace Configurator.Bridge
{
    /// <summary>The window of the bridge (specs/007-mcp-bridge/contracts/bridge-program.md). Nothing is open before "Start", and nothing is sent, except to
    /// remove a forwarding without an end that an earlier run has left.</summary>
    internal sealed class BridgeForm : LocalizedForm
    {
        private const int MaxPort = 65535;

        /// <summary>An agent counts as connected for a while, and nothing tells when that is over.</summary>
        private const int RefreshMs = 1000;

        private enum Phase { Stopped, Starting, Running, Stopping }

        private readonly BridgeSettings _settings;
        private readonly Func<IReadOnlyList<string>> _getAddresses;
        private readonly Func<IReadOnlyList<IPAddress>> _getAgentAddresses;
        private readonly Func<BridgeSettings, BridgeHost> _create;
        private readonly Timer _refresh = new Timer { Interval = RefreshMs };

        private readonly TableLayoutPanel _layout = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2 };
        private readonly List<KeyValuePair<Label, string>> _labels = new List<KeyValuePair<Label, string>>();
        private readonly List<Label> _groups = new List<Label>();
        private readonly ComboBox _language = CreateList();
        private readonly TextBox _port = new TextBox { MaxLength = 5 };

        /// <summary>To be told to whoever starts the MCP server.</summary>
        private readonly ComboBox _addresses = CreateList();

        private readonly Button _copyAddress = CreateButton();
        private readonly TextBox _key = new TextBox { ReadOnly = true };
        private readonly Button _copyKey = CreateButton();
        private readonly Button _newKey = CreateButton();
        private readonly CheckBox _forward = new CheckBox { AutoSize = true };
        private readonly TextBox _publicAddress = new TextBox { ReadOnly = true };
        private readonly Button _copyPublicAddress = CreateButton();
        private readonly Label _state = CreateLabel();
        private readonly ComboBox _agentAddress = CreateList();
        private readonly TextBox _agentPort = new TextBox { MaxLength = 5 };
        private readonly Button _agentSettings = CreateButton();
        private readonly Button _newToken = CreateButton();
        private readonly Label _agentState = CreateLabel();
        private readonly Label _counts = CreateLabel();
        private readonly Label _hint = CreateLabel();
        private readonly Button _start = CreateButton();
        private readonly Button _close = CreateButton();

        /// <summary>Those of the list, in its order.</summary>
        private List<IPAddress> _agentAddresses = new List<IPAddress>();

        private Phase _phase;
        private BridgeHost _bridge;

        /// <summary>Why the last start was not possible, or null.</summary>
        private string _failure;

        /// <summary>The settings could be written.</summary>
        private bool _isKept;

        private bool _isCopyFailed;
        private bool _isFilling;
        private bool _isReplacing;

        /// <summary>Since then nobody has connected with it.</summary>
        private bool _isKeyReplaced;

        /// <summary>Since then the settings for the agent were not opened.</summary>
        private bool _isTokenReplaced;

        /// <summary>The MCP server that was connected last since the start, and when it was found gone.</summary>
        private string _server;

        private DateTimeOffset? _serverGone;

        /// <summary>What an earlier run has left in the internet router, until the next start.</summary>
        private LeftForwarding _left;

        /// <summary>The removal of it.</summary>
        private Task _removal = Task.CompletedTask;

        private readonly CancellationTokenSource _removalEnd = new CancellationTokenSource();

        /// <summary>The window closes as soon as the bridge has stopped.</summary>
        private bool _isClosing;

        /// <summary>1 while a change of the state waits to be shown.</summary>
        private int _isChangePending;

        /// <param name="settings">What was remembered, and where to keep it.</param>
        public BridgeForm(BridgeSettings settings, Func<IReadOnlyList<string>> getAddresses, Func<IReadOnlyList<IPAddress>> getAgentAddresses, Func<BridgeSettings, BridgeHost> create)
        {
            (_settings, _getAddresses, _getAgentAddresses, _create) = (settings, getAddresses, getAgentAddresses, create);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Icon = SystemIcons.Application;
            AddRows();

            // Key and token are ready before anything is open.
            Prepare();
            _isFilling = true;
            _language.Items.AddRange(AppText.Languages.Select(l => (object)l.Value).ToArray());
            _port.Text = StatusText.ToText(settings.OuterPort);
            _agentPort.Text = StatusText.ToText(settings.AgentPort);
            _forward.Checked = settings.IsForwardingWanted;
            _isFilling = false;

            _language.SelectedIndexChanged += (sender, e) =>
            {
                if (_isFilling)
                    return;
                _settings.Language = AppText.Languages[_language.SelectedIndex].Key;
                AppText.SetLanguage(_settings.Language);
            };
            _agentAddress.SelectedIndexChanged += (sender, e) => OnAgentAddressChosen();
            _forward.CheckedChanged += (sender, e) => OnForwardChosen();
            _copyPublicAddress.Click += (sender, e) => Copy(_publicAddress.Text);
            foreach (var field in new[] { _port, _agentPort })
                field.TextChanged += (sender, e) => OnEdited();
            _copyAddress.Click += (sender, e) => Copy(_addresses.Text);
            _copyKey.Click += (sender, e) => Copy(_key.Text);
            _newKey.Click += async (sender, e) => await ReplaceKey();
            _newToken.Click += async (sender, e) => await ReplaceToken();
            _agentSettings.Click += (sender, e) => OpenAgentSettings();
            _start.Click += async (sender, e) =>
            {
                if (_phase == Phase.Stopped)
                    await Start();
                else
                    await Stop();
            };
            _close.Click += (sender, e) => Close();
            _refresh.Tick += (sender, e) => ShowState();
            Activated += (sender, e) => ShowAddresses();

            ApplyLanguage();
            Place();
        }

        /// <summary>For tests, which answer instead of the user.</summary>
        internal Func<QuestionForm, DialogResult> ShowQuestion { get; set; }

        /// <summary>For tests, instead of a dialog that waits.</summary>
        internal Action<AgentSettingsForm> ShowAgentSettings { get; set; }

        /// <summary>Tests leave the clipboard of the user alone.</summary>
        internal Func<string, bool> SetClipboard { get; set; } = ClipboardText.TrySet;

        internal ComboBox LanguageList => _language;
        internal TextBox PortField => _port;
        internal ComboBox AddressList => _addresses;
        internal Button CopyAddressButton => _copyAddress;
        internal TextBox KeyField => _key;
        internal Button CopyKeyButton => _copyKey;
        internal Button NewKeyButton => _newKey;
        internal CheckBox ForwardChoice => _forward;
        internal TextBox PublicAddressField => _publicAddress;
        internal Button CopyPublicAddressButton => _copyPublicAddress;
        internal ComboBox AgentAddressList => _agentAddress;
        internal TextBox AgentPortField => _agentPort;
        internal Button AgentSettingsButton => _agentSettings;
        internal Button NewTokenButton => _newToken;
        internal Button StartButton => _start;
        internal Button CloseButton => _close;
        internal string StateText => _state.Text;
        internal string AgentStateText => _agentState.Text;
        internal string CountsText => _counts.Text;
        internal string HintText => _hint.Text;

        protected override void ApplyTexts()
        {
            Text = AppText.Get("AppName");
            foreach (var label in _labels)
            {
                label.Key.Text = AppText.Get(label.Value);
                label.Key.Margin = new Padding(0, 0, Em(0.5), 0);
            }

            foreach (var group in _groups)
                group.Margin = new Padding(0, Em(0.75), 0, Em(0.25));
            foreach (var wide in new[] { _counts, _hint })
                wide.Margin = new Padding(0, Em(0.5), 0, 0);

            _isFilling = true;
            _language.SelectedIndex = AppText.Languages.ToList().FindIndex(l => l.Key == AppText.Language);
            _isFilling = false;
            _copyAddress.Text = _copyKey.Text = _copyPublicAddress.Text = AppText.Get("Button_Copy");
            _forward.Text = AppText.Get("Window_Forward");
            _newKey.Text = AppText.Get("Button_NewKey");
            _newToken.Text = AppText.Get("Button_NewToken");
            _agentSettings.Text = AppText.Get("Button_AgentSettings");
            _close.Text = AppText.Get("Button_Close");
            _agentPort.AccessibleName = AppText.Get("Window_Port");

            _layout.Padding = new Padding(Em(0.5));
            foreach (var list in new[] { _language, _addresses, _agentAddress })
                list.Size = new Size(Em(16), list.PreferredSize.Height);
            _key.Size = new Size(Em(18), _key.PreferredSize.Height);
            _publicAddress.Size = new Size(Em(16), _publicAddress.PreferredSize.Height);
            foreach (var port in new[] { _port, _agentPort })
                port.Size = new Size(Em(4), port.PreferredSize.Height);
            foreach (var button in new[] { _copyAddress, _copyKey, _newKey, _copyPublicAddress, _newToken, _agentSettings, _start, _close })
                button.Padding = new Padding(Em(0.5), 0, Em(0.5), 0);

            // The places of all texts stay free, so that nothing moves while the bridge works.
            Reserve(_state, 32, 2);
            Reserve(_agentState, 32, 1);
            Reserve(_counts, 42, 1);
            Reserve(_hint, 42, 10);
            ShowAddresses();
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (_settings.ForwardingLeftBehind == null || _failure != null)
                return;
            var removal = Task.Run(() =>
            {
                using (var bridge = _create(_settings))
                    return bridge.RemoveLeftForwarding(_removalEnd.Token);
            });
            _removal = removal;
            var left = await removal;
            if (IsDisposed)
                return;
            _left = left;
            ShowState();
        }

        protected override async void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.Cancel)
                return;
            Keep();
            if (_phase == Phase.Stopped)
                return;
            if (e.CloseReason == CloseReason.WindowsShutDown || e.CloseReason == CloseReason.TaskManagerClosing)
            {
                // There is no time for questions.
                _bridge?.Stop();
                return;
            }

            e.Cancel = true;
            // The question is open already, or everything is ending.
            if (_isClosing)
                return;
            _isClosing = true;
            if (_phase != Phase.Running)
                return;
            if ((_bridge.Status.State == BridgeState.Connected || _bridge.IsAgentConnected) && !Ask("Close_Question", "Button_Close"))
                _isClosing = false;
            else if (_phase == Phase.Running)
                await Stop();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _refresh.Dispose();
                _removalEnd.Cancel();
                _bridge?.Dispose();
            }

            base.Dispose(disposing);
        }

        private static Button CreateButton() => new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        private static Label CreateLabel() => new Label { AutoSize = true, UseMnemonic = false };
        private static ComboBox CreateList() => new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };

        private void AddRows()
        {
            AddRow("Window_Language", _language);
            AddGroup("Group_Server");
            AddRow("Window_Port", _port);
            AddRow("Window_Addresses", CreatePanel(_addresses, _copyAddress));
            AddRow("Window_Key", CreatePanel(_key, _copyKey, _newKey));
            AddWide(_forward);
            AddRow("Window_PublicAddress", CreatePanel(_publicAddress, _copyPublicAddress));
            AddRow("Window_State", _state);
            AddGroup("Group_Agent");
            AddRow("Window_AgentAddress", CreatePanel(_agentAddress, _agentPort));
            AddWide(CreateEnds(_agentSettings, _newToken));
            AddRow("Window_State", _agentState);
            foreach (var wide in new Control[] { _counts, _hint, CreateEnds(_start, _close) })
                AddWide(wide);
            Controls.Add(_layout);
        }

        private void AddGroup(string key)
        {
            var label = CreateLabel();
            label.ForeColor = SystemColors.HotTrack;
            _groups.Add(label);
            _labels.Add(new KeyValuePair<Label, string>(label, key));
            AddWide(label);
        }

        private void AddWide(Control control)
        {
            _layout.Controls.Add(control);
            _layout.SetColumnSpan(control, 2);
        }

        /// <summary>One button at each side.</summary>
        private static TableLayoutPanel CreateEnds(Control left, Control right)
        {
            var panel = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Margin = Padding.Empty, Anchor = AnchorStyles.Left | AnchorStyles.Right };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            panel.ColumnStyles.Add(new ColumnStyle());
            panel.Controls.Add(left);
            panel.Controls.Add(right);
            return panel;
        }

        private static FlowLayoutPanel CreatePanel(params Control[] controls)
        {
            var panel = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
            foreach (var control in controls)
                control.Anchor = AnchorStyles.Left;
            panel.Controls.AddRange(controls);
            return panel;
        }

        private void AddRow(string key, Control control)
        {
            // A text over several lines begins beside its label.
            var label = new Label { AutoSize = true, Anchor = control is Label ? AnchorStyles.Left | AnchorStyles.Top : AnchorStyles.Left, UseMnemonic = false };
            _labels.Add(new KeyValuePair<Label, string>(label, key));
            _layout.Controls.Add(label);
            _layout.Controls.Add(control);
        }

        private void Reserve(Label label, int width, int lines)
        {
            label.MaximumSize = new Size(Em(width), 0);
            label.MinimumSize = new Size(Em(width), lines * Font.Height);
        }

        /// <summary>The position of the last time, if there is still a monitor. The size follows the content.</summary>
        private void Place()
        {
            var saved = _settings.Window;
            if (saved == null || !Screen.AllScreens.Any(s => s.WorkingArea.Contains(saved.Left + Em(2), saved.Top + Em(0.5))))
                return;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(saved.Left, saved.Top);
        }

        private bool Ask(string question, string accept, params object[] arguments)
        {
            using (var dialog = new QuestionForm(question, accept, arguments))
                return (ShowQuestion?.Invoke(dialog) ?? dialog.ShowDialog(this)) == DialogResult.OK;
        }

        private void OnEdited()
        {
            // What was wrong the last time may be right now.
            (_failure, _isCopyFailed) = (null, false);
            if (!_isFilling)
                ShowState();
        }

        private void OnAgentAddressChosen()
        {
            if (_isFilling)
                return;
            var address = _agentAddresses[_agentAddress.SelectedIndex];
            if (address.Equals(_settings.AgentAddress))
                return;
            if (IPAddress.IsLoopback(address) || Ask("AgentAddress_Question", "Button_UseAddress", address))
                _settings.AgentAddress = address;
            ShowAddresses();
            OnEdited();
        }

        private void OnForwardChosen()
        {
            if (_isFilling)
                return;
            if (_forward.Checked && !Ask("Forward_Question", "Button_Forward"))
            {
                _isFilling = true;
                _forward.Checked = false;
                _isFilling = false;
            }

            _settings.IsForwardingWanted = _forward.Checked;
            OnEdited();
        }

        private void Copy(string text)
        {
            _isCopyFailed = !SetClipboard(text);
            ShowState();
        }

        /// <summary>The addresses can change while the program is open.</summary>
        private void ShowAddresses()
        {
            _isFilling = true;
            var chosen = _addresses.Text;
            Fill(_addresses, _getAddresses(), chosen);
            _agentAddresses = _getAgentAddresses().ToList();
            // One that is missing now is not replaced silently; the start tells it.
            if (!_agentAddresses.Contains(_settings.AgentAddress))
                _agentAddresses.Add(_settings.AgentAddress);
            Fill(_agentAddress, _agentAddresses.Select(a => IPAddress.IsLoopback(a) ? AppText.Get("Agent_ThisComputer") : a.ToString()).ToList(), null);
            _agentAddress.SelectedIndex = _agentAddresses.IndexOf(_settings.AgentAddress);
            _isFilling = false;
            ShowState();
        }

        private static void Fill(ComboBox list, IReadOnlyList<string> texts, string chosen)
        {
            if (!list.Items.Cast<string>().SequenceEqual(texts))
            {
                list.BeginUpdate();
                list.Items.Clear();
                list.Items.AddRange(texts.Cast<object>().ToArray());
                list.EndUpdate();
            }

            if (texts.Count > 0)
                list.SelectedIndex = Math.Max(0, texts.ToList().IndexOf(chosen));
        }

        /// <summary>What is wrong, or null.</summary>
        private string FindMistake() =>
            !TryGetPort(_port, out var port) || !TryGetPort(_agentPort, out var agentPort) ? AppText.Format("Hint_Port", 1, StatusText.ToText(MaxPort)) :
            port == agentPort ? AppText.Get("Hint_SamePort") : null;

        private static bool TryGetPort(TextBox field, out int port) =>
            int.TryParse(field.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port) && port >= 1 && port <= MaxPort;

        /// <summary>Everything that depends on the state of the bridge and on what is entered.</summary>
        private void ShowState()
        {
            var status = _bridge?.Status;
            var isStopped = _phase == Phase.Stopped;
            var isReady = _settings.Key != null && _settings.Token != null;
            foreach (var control in new Control[] { _port, _forward, _agentAddress, _agentPort })
                control.Enabled = isStopped;
            var mistake = isStopped ? FindMistake() : null;
            _start.Text = AppText.Get(isStopped || _phase == Phase.Starting ? "Button_Start" : "Button_Stop");
            _start.Enabled = _phase == Phase.Running || isStopped && mistake == null;
            _newKey.Enabled = _newToken.Enabled = isReady && !_isReplacing && (isStopped || _phase == Phase.Running);
            _agentSettings.Enabled = isReady && !_isReplacing && (_phase == Phase.Running || isStopped && mistake == null);
            _copyAddress.Enabled = _addresses.Items.Count > 0;
            _copyKey.Enabled = isReady;
            _publicAddress.Text = StatusText.DescribePublicAddress(status?.Forwarding);
            _copyPublicAddress.Enabled = _publicAddress.Text.Length > 0;
            _key.Text = _settings.Key?.Text ?? "";

            if (_phase == Phase.Running)
                Follow(status);
            _state.Text = _phase == Phase.Starting ? AppText.Get("State_Starting") :
                _phase == Phase.Stopping ? AppText.Get("State_Stopping") :
                isStopped ? AppText.Get("State_Off") : StatusText.DescribeState(status, _settings.OuterPort);
            var isAgent = _phase == Phase.Running && _bridge.IsAgentConnected;
            _agentState.Text = AppText.Get(isAgent ? "Agent_Connected" : "Agent_None");
            _counts.Text = StatusText.DescribeRequests(status);
            _hint.Text = string.Join(Environment.NewLine, GetHints(status, mistake).Where(h => h != null));
        }

        /// <summary>Remembers when the MCP server has gone.</summary>
        private void Follow(BridgeStatus status)
        {
            if (status.State == BridgeState.Connected)
                // While the key is being replaced, the one with the former key is still there.
                (_server, _serverGone, _isKeyReplaced) = (StatusText.DescribeServer(status), null, _isKeyReplaced && _isReplacing);
            else if (_server != null && _serverGone == null)
                _serverGone = DateTimeOffset.Now;
        }

        private IEnumerable<string> GetHints(BridgeStatus status, string mistake)
        {
            if (_isCopyFailed)
                yield return AppText.Get("Copy_Failed");
            if (_failure != null)
                yield return _failure;
            else if (!_isKept)
                yield return AppText.Format("Settings_NotKept", Path.GetDirectoryName(_settings.CertificatePath));
            if (_settings.Lost != LostValidity.None)
                yield return StatusText.Describe(_settings.Lost);
            else if (_isTokenReplaced)
                yield return AppText.Get("Hint_TokenReplaced");
            if (_isKeyReplaced)
                yield return AppText.Get("Hint_KeyReplaced");
            yield return StatusText.Describe(status == null || status.Forwarding.Left == LeftForwarding.None ? _left : status.Forwarding.Left);
            if (_phase == Phase.Stopped)
            {
                if (_failure != null)
                    yield break;
                yield return mistake ?? AppText.Format("Hint_Start", AppText.Get("Button_Start"));
                // Before the firewall asks.
                if (mistake == null)
                    yield return AppText.Get("Hint_Firewall");
                yield break;
            }

            if (_phase != Phase.Running)
                yield break;
            if (_serverGone != null)
                yield return AppText.Format("Hint_ServerGone", _server, StatusText.ToTime(_serverGone));
            yield return StatusText.DescribeRefusals(status);
            // Whoever has come needs no way any more.
            if (status.State == BridgeState.Waiting)
                yield return StatusText.Describe(status.Forwarding, _settings.OuterPort);
            if (status.State == BridgeState.Waiting)
            {
                yield return AppText.Get(_addresses.Items.Count == 0 ? "Reach_None" : "Hint_Waiting");
                // As long as nobody has come through it.
                if (_server == null)
                    yield return AppText.Get("Hint_Firewall");
            }
            else if (status.LastRequest == null && !_bridge.IsAgentConnected)
                yield return AppText.Format("Hint_Agent", AppText.Get("Button_AgentSettings"));
        }

        /// <summary>Makes what is missing, also for another address, and writes the files.</summary>
        private bool Prepare()
        {
            try
            {
                _isKept = _settings.Prepare();
                return true;
            }
            catch (CryptographicException e)
            {
                _failure = AppText.Format("Failure_Other", StatusText.ToText(e.HResult));
                return false;
            }
        }

        /// <summary>Takes over what is entered, as far as it is valid.</summary>
        private void TakeOver()
        {
            if (FindMistake() == null && TryGetPort(_port, out var port) && TryGetPort(_agentPort, out var agentPort))
                (_settings.OuterPort, _settings.AgentPort) = (port, agentPort);
            var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            _settings.Window = new WindowPlacement(bounds.Left, bounds.Top, bounds.Width, bounds.Height, false);
        }

        private void Keep()
        {
            TakeOver();
            _isKept = _settings.Save();
        }

        private void OpenAgentSettings()
        {
            if (_phase == Phase.Stopped)
            {
                TakeOver();
                if (!Prepare())
                {
                    ShowState();
                    return;
                }
            }

            using (var dialog = new AgentSettingsForm(_settings) { SetClipboard = SetClipboard })
            {
                if (ShowAgentSettings != null)
                    ShowAgentSettings(dialog);
                else
                    dialog.ShowDialog(this);
            }

            _settings.ForgetLost();
            _isTokenReplaced = false;
            ShowState();
        }

        private async Task ReplaceKey()
        {
            var status = _bridge?.Status;
            if (status?.State == BridgeState.Connected && !Ask("NewKey_Question", "Button_NewKey", StatusText.DescribeServer(status)))
                return;
            var key = RouterKey.Create();
            _settings.Key = key;
            _isKeyReplaced = true;
            await Replace(b => b.ReplaceKey(key));
        }

        private async Task ReplaceToken()
        {
            if (_bridge?.IsAgentConnected == true && !Ask("NewToken_Question", "Button_NewToken"))
                return;
            var token = AgentToken.Create();
            _settings.Token = token;
            _isTokenReplaced = true;
            await Replace(b => b.ReplaceToken(token));
        }

        private async Task Replace(Action<BridgeHost> replace)
        {
            _isKept = _settings.Save();
            _isReplacing = true;
            ShowState();
            try
            {
                var bridge = _bridge;
                // Telling it to the other side takes a moment.
                if (bridge != null)
                    await Task.Run(() => replace(bridge));
            }
            finally
            {
                _isReplacing = false;
            }

            if (!IsDisposed)
                ShowState();
        }

        private async Task Start()
        {
            (_failure, _isCopyFailed, _server, _serverGone) = (null, false, null, null);
            _left = LeftForwarding.None;
            TakeOver();
            if (!Prepare())
            {
                ShowState();
                return;
            }

            _phase = Phase.Starting;
            ShowState();
            await _removal;
            var bridge = _create(_settings);
            bridge.Changed += OnBridgeChanged;
            _bridge = bridge;
            var isStarted = false;
            try
            {
                // Making the certificate takes a moment.
                var failure = await Task.Run(() => bridge.Start());
                isStarted = failure == null;
                _failure = isStarted ? null : StatusText.Describe(failure);
            }
            finally
            {
                _phase = Phase.Running;
                if (!isStarted)
                    Release();
            }

            _refresh.Enabled = isStarted;
            await EndPhase();
        }

        /// <summary>At once and without a question (FR-034). Both connections have ended and both ports are free afterwards.</summary>
        private async Task Stop()
        {
            _phase = Phase.Stopping;
            _refresh.Stop();
            ShowState();
            var bridge = _bridge;
            try
            {
                await Task.Run(() => bridge.Stop());
            }
            finally
            {
                Release();
            }

            // One without an end, if the internet router did not answer any more.
            if (_settings.ForwardingLeftBehind != null)
                _left = LeftForwarding.Remaining;
            await EndPhase();
        }

        private void Release()
        {
            _bridge.Changed -= OnBridgeChanged;
            _bridge.Dispose();
            _bridge = null;
            _phase = Phase.Stopped;
        }

        private async Task EndPhase()
        {
            ShowState();
            if (!_isClosing)
                return;
            // Closed while the bridge was only about to start: nobody can be connected yet who has to be asked for.
            if (_phase == Phase.Running)
                await Stop();
            else
                Close();
        }

        /// <summary>On threads of the bridge, perhaps often.</summary>
        private void OnBridgeChanged(object sender, EventArgs e)
        {
            if (Interlocked.Exchange(ref _isChangePending, 1) != 0)
                return;
            try
            {
                BeginInvoke((Action)(() =>
                {
                    Interlocked.Exchange(ref _isChangePending, 0);
                    ShowState();
                }));
            }
            catch (InvalidOperationException)
            {
                // The window is closed.
            }
        }
    }
}

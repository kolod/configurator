using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Windows.Forms;
using Configurator.App.Controls;
using Configurator.App.Localization;
using Configurator.Bridge;
using Configurator.Core.Agents;
using Configurator.Core.Routing;
using Configurator.Router;

namespace Configurator.App.Forms
{
    /// <summary>
    /// What agents may do, how they connect, and the start and the end of their access (contracts/screens.md of specs/008-mcp-server). There is
    /// nothing to accept: everything takes effect at once.
    /// </summary>
    internal sealed class AgentAccessDialog : LocalizedForm
    {
        private const int MaxPort = 65535;

        private static readonly AgentFunctions[] Functions =
            { AgentFunctions.Interfaces, AgentFunctions.Files, AgentFunctions.Search, AgentFunctions.Read, AgentFunctions.Write, AgentFunctions.ChangeFiles };

        private readonly AgentServer _server;
        private readonly AgentAccessSettings _settings;
        private readonly Func<IReadOnlyList<string>> _getAddresses;

        private readonly List<(Label Label, string Key)> _labels = new List<(Label, string)>();
        private readonly List<Label> _groups = new List<Label>();
        private readonly TableLayoutPanel _layout = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2 };
        private readonly List<WrappingCheckBox> _functions = Functions.Select(f => new WrappingCheckBox { Tag = f, Margin = Padding.Empty }).ToList();
        private readonly Label _always = CreateLabel();
        private readonly ComboBox _kind = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly ComboBox _address = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly TextBox _port = new TextBox { MaxLength = 5 };
        private readonly Button _newToken = CreateButton();
        private readonly Button _agentSettings = CreateButton();
        private readonly TextBox _bridgeHost = new TextBox();
        private readonly TextBox _bridgePort = new TextBox { MaxLength = 5 };
        private readonly TextBox _key = new TextBox { UseSystemPasswordChar = true };
        private readonly Button _showKey = CreateButton();
        private readonly WrappingCheckBox _keepKey = new WrappingCheckBox();
        private readonly TextBox _folder = new TextBox { ReadOnly = true };
        private readonly Button _chooseFolder = CreateButton();
        private readonly TextBox _logFolder = new TextBox { ReadOnly = true };
        private readonly Button _chooseLogFolder = CreateButton();
        private readonly Label _state = CreateLabel();
        private readonly Label _hint = CreateLabel();
        private readonly Button _start = CreateButton();
        private readonly Button _close = CreateButton();

        /// <summary>What is only shown with the direct connection, and only with the bridge.</summary>
        private readonly List<Control> _directFields, _bridgeFields;

        /// <summary>Those of the list, in its order.</summary>
        private List<string> _addresses = new List<string>();

        /// <summary>Gives what has to be said after the last action, in the present language; null for nothing.</summary>
        private Func<string> _getHint;

        private bool _isFilling;

        public AgentAccessDialog(AgentServer server, AgentAccessSettings settings, Func<IReadOnlyList<string>> getAddresses)
        {
            (_server, _settings, _getAddresses) = (server, settings, getAddresses);
            AddGroup("AgentAccess_Functions");
            AddWide(_always);
            _functions.ForEach(AddWide);
            _groups.Add(AddRow("AgentAccess_Connection", _kind).OfType<Label>().First());
            _directFields = AddRow("AgentAccess_Address", CreatePanel(_address, _port)).Concat(AddRow(null, CreatePanel(_agentSettings, _newToken))).ToList();
            _bridgeFields = AddRow("AgentAccess_BridgeAddress", CreatePanel(_bridgeHost, _bridgePort)).Concat(AddRow("Route_Key", CreatePanel(_key, _showKey))).Concat(AddRow(null, _keepKey)).ToList();
            AddGroup("AgentAccess_Folders");
            AddRow("AgentAccess_Folder", CreatePanel(_folder, _chooseFolder));
            AddRow("AgentAccess_LogFolder", CreatePanel(_logFolder, _chooseLogFolder));
            AddWide(_state);
            AddWide(_hint);
            var ends = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Margin = Padding.Empty, Anchor = AnchorStyles.Left | AnchorStyles.Right };
            ends.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            ends.ColumnStyles.Add(new ColumnStyle());
            ends.Controls.Add(_start);
            ends.Controls.Add(_close);
            AddWide(ends);
            Controls.Add(_layout);
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            _close.DialogResult = DialogResult.Cancel;
            CancelButton = _close;
            ActiveControl = _close;

            _isFilling = true;
            foreach (var box in _functions)
                box.Checked = settings.Functions.HasFlag((AgentFunctions)box.Tag);
            _port.Text = ToText(settings.Port);
            _kind.Items.AddRange(new object[] { "", "" });
            _kind.SelectedIndex = settings.Kind == AgentConnectionKind.Bridge ? 1 : 0;
            (_bridgeHost.Text, _bridgePort.Text) = (settings.BridgeHost ?? "", ToText(settings.BridgePort));
            (_key.Text, _keepKey.Checked) = (settings.BridgeKey?.Text ?? "", settings.KeepsBridgeKey);
            _isFilling = false;

            foreach (var box in _functions)
                box.CheckedChanged += (sender, e) => PermitChosen();
            _address.SelectedIndexChanged += (sender, e) => OnAddressChosen();
            _kind.SelectedIndexChanged += (sender, e) => OnKindChosen();
            foreach (var field in new[] { _port, _bridgeHost, _bridgePort, _key })
                field.TextChanged += (sender, e) => OnEntered();
            _keepKey.CheckedChanged += (sender, e) =>
            {
                _settings.KeepsBridgeKey = _keepKey.Checked;
                _settings.Save();
            };
            _showKey.Click += (sender, e) =>
            {
                _key.UseSystemPasswordChar = !_key.UseSystemPasswordChar;
                ShowKeyButton();
            };
            _newToken.Click += (sender, e) => ReplaceToken();
            _agentSettings.Click += (sender, e) => OpenAgentSettings();
            _chooseFolder.Click += (sender, e) => ChooseFolder(_settings.Folder, _settings.IsFolderAllowed, path => _settings.Folder = path);
            _chooseLogFolder.Click += (sender, e) => ChooseFolder(_settings.LogFolder, path => true, path => _settings.LogFolder = path);
            _start.Click += (sender, e) =>
            {
                if (_server.Status.State == AccessState.Off)
                    Start();
                else
                    _server.Stop();
            };
            _server.Changed += OnServerChanged;
            ApplyLanguage();
        }

        /// <summary>For tests, which answer instead of the user.</summary>
        internal Func<QuestionForm, DialogResult> ShowQuestion { get; set; }

        /// <summary>For tests, instead of a dialog that waits.</summary>
        internal Action<AgentSettingsForm> ShowAgentSettings { get; set; }

        /// <summary>For tests: gives a folder for the present one, or null.</summary>
        internal Func<string, string> ChoosePath { get; set; }

        internal IReadOnlyList<CheckBox> FunctionChoices => _functions;
        internal ComboBox KindList => _kind;
        internal ComboBox AddressList => _address;
        internal TextBox PortField => _port;
        internal Button NewTokenButton => _newToken;
        internal Button AgentSettingsButton => _agentSettings;
        internal TextBox BridgeHostField => _bridgeHost;
        internal TextBox BridgePortField => _bridgePort;
        internal TextBox KeyField => _key;
        internal Button RevealButton => _showKey;
        internal CheckBox KeepKeyField => _keepKey;
        internal TextBox FolderField => _folder;
        internal Button FolderButton => _chooseFolder;
        internal TextBox LogFolderField => _logFolder;
        internal Button LogFolderButton => _chooseLogFolder;
        internal Button StartButton => _start;
        internal Button CloseButton => _close;
        internal Label StateLabel => _state;
        internal string StateText => _state.Text;
        internal string HintText => _hint.Text;

        protected override void ApplyTexts()
        {
            Text = AppText.Get("AgentAccess_Title");
            foreach (var (label, key) in _labels)
            {
                label.Text = AppText.Get(key);
                label.Margin = new Padding(0, 0, Em(0.5), 0);
            }

            foreach (var group in _groups)
            {
                group.ForeColor = SystemColors.HotTrack;
                group.Margin = new Padding(0, Em(0.5), 0, Em(0.25));
            }

            _kind.Margin = new Padding(_kind.Margin.Left, Em(0.5), _kind.Margin.Right, _kind.Margin.Bottom);
            _kind.AccessibleName = AppText.Get("AgentAccess_Connection");
            _always.Text = AppText.Get("AgentAccess_Always");
            foreach (var box in _functions)
            {
                box.MaximumSize = new Size(Em(42), 0);
                box.Text = AppText.Get((AgentFunctions)box.Tag);
            }

            _port.AccessibleName = _address.AccessibleName = AppText.Get("AgentAccess_Address");
            _bridgeHost.AccessibleName = _bridgePort.AccessibleName = AppText.Get("AgentAccess_BridgeAddress");
            _key.AccessibleName = AppText.Get("Route_Key");
            _keepKey.Text = AppText.Get("Route_KeepKey");
            _isFilling = true;
            _kind.Items[0] = AppText.Get("AgentAccess_Direct");
            _kind.Items[1] = AppText.Get("AgentAccess_Bridge");
            _isFilling = false;
            _folder.AccessibleName = _chooseFolder.AccessibleName = AppText.Get("AgentAccess_Folder");
            _logFolder.AccessibleName = _chooseLogFolder.AccessibleName = AppText.Get("AgentAccess_LogFolder");
            _newToken.Text = AppText.Get("AgentAccess_NewToken");
            _agentSettings.Text = AppText.Get("AgentAccess_Settings");
            _chooseFolder.Text = _chooseLogFolder.Text = AppText.Get("AgentAccess_Choose");
            _close.Text = AppText.Get("Button_Close");
            foreach (var button in new[] { _newToken, _agentSettings, _showKey, _chooseFolder, _chooseLogFolder, _start, _close })
                button.Padding = new Padding(Em(0.5), 0, Em(0.5), 0);
            _layout.Padding = new Padding(Em(0.5));
            _address.Size = new Size(Em(16), _address.PreferredSize.Height);
            _kind.Size = new Size(Em(20), _kind.PreferredSize.Height);
            foreach (var port in new[] { _port, _bridgePort })
                port.Size = new Size(Em(4), port.PreferredSize.Height);
            foreach (var field in new[] { _bridgeHost, _key })
                field.Size = new Size(Em(16), field.PreferredSize.Height);
            _keepKey.MaximumSize = new Size(Em(30), 0);
            foreach (var folder in new[] { _folder, _logFolder })
                folder.Size = new Size(Em(22), folder.PreferredSize.Height);

            // The places stay free, so that nothing moves while agents come and go.
            foreach (var (wide, lines) in new[] { (_always, 1), (_state, 2), (_hint, 3) })
            {
                wide.MaximumSize = new Size(Em(42), 0);
                wide.MinimumSize = new Size(Em(42), lines * Font.Height);
                wide.Margin = new Padding(0, Em(0.25), 0, Em(0.25));
            }

            FillAddresses();
            ShowFolders();
            ShowKeyButton();
            ShowFields();
            ShowState();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            _settings.Save();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _server.Changed -= OnServerChanged;
            base.Dispose(disposing);
        }

        private static Button CreateButton() => new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        private static Label CreateLabel() => new Label { AutoSize = true, UseMnemonic = false };
        private static string ToText(int number) => number.ToString(CultureInfo.InvariantCulture);

        private static FlowLayoutPanel CreatePanel(params Control[] controls)
        {
            var panel = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
            foreach (var control in controls)
                control.Anchor = AnchorStyles.Left;
            panel.Controls.AddRange(controls);
            return panel;
        }

        private void AddGroup(string key)
        {
            var label = CreateLabel();
            _groups.Add(label);
            _labels.Add((label, key));
            AddWide(label);
        }

        private void AddWide(Control control)
        {
            _layout.Controls.Add(control);
            _layout.SetColumnSpan(control, 2);
        }

        /// <param name="key">Null for a row without a name.</param>
        /// <returns>Both parts of the row.</returns>
        private IEnumerable<Control> AddRow(string key, Control control)
        {
            var label = CreateLabel();
            label.Anchor = AnchorStyles.Left;
            if (key != null)
                _labels.Add((label, key));
            _layout.Controls.Add(label);
            _layout.Controls.Add(control);
            return new[] { label, control };
        }

        private bool Ask(string question, string accept, params object[] arguments)
        {
            using (var dialog = new QuestionForm(question, accept, arguments))
                return (ShowQuestion?.Invoke(dialog) ?? dialog.ShowDialog(this)) == DialogResult.OK;
        }

        private void OnServerChanged(object sender, EventArgs e) => ShowState();

        private void PermitChosen()
        {
            if (!_isFilling)
                _server.SetFunctions(_functions.Where(b => b.Checked).Aggregate(AgentFunctions.None, (all, b) => all | (AgentFunctions)b.Tag));
        }

        private void FillAddresses()
        {
            _isFilling = true;
            _addresses = _getAddresses().ToList();
            // One that is missing now is not replaced silently; the start tells it.
            if (!_addresses.Contains(_settings.AddressText))
                _addresses.Add(_settings.AddressText);
            _address.Items.Clear();
            _address.Items.AddRange(_addresses.Select(a => (object)(a == AgentAccessSettings.ThisComputer ? AppText.Get("AgentAccess_ThisComputer") : a)).ToArray());
            _address.SelectedIndex = _addresses.IndexOf(_settings.AddressText);
            _isFilling = false;
        }

        private void OnAddressChosen()
        {
            if (_isFilling)
                return;
            var address = _addresses[_address.SelectedIndex];
            if (address == _settings.AddressText)
                return;
            if (address == AgentAccessSettings.ThisComputer || Ask("AgentAccess_AddressQuestion", "AgentAccess_UseAddress", address))
                _settings.AddressText = address;
            FillAddresses();
            Hint(null);
        }

        private static bool TryReadPort(TextBox field, out int port) =>
            int.TryParse(field.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port) && Route.IsPort(port);

        private bool IsBridge => _kind.SelectedIndex == 1;

        /// <summary>The settings of the other kind stay (FR-008).</summary>
        private void OnKindChosen()
        {
            if (_isFilling)
                return;
            _settings.Kind = IsBridge ? AgentConnectionKind.Bridge : AgentConnectionKind.Direct;
            ShowFields();
            Hint(null);
        }

        private void ShowFields()
        {
            _layout.SuspendLayout();
            _directFields.ForEach(c => c.Visible = !IsBridge);
            _bridgeFields.ForEach(c => c.Visible = IsBridge);
            _layout.ResumeLayout();
        }

        private void ShowKeyButton() => _showKey.Text = AppText.Get(_key.UseSystemPasswordChar ? "Button_ShowKey" : "Button_HideKey");

        /// <summary>Takes what can be used, and tells what cannot.</summary>
        private void OnEntered()
        {
            if (_isFilling)
                return;
            if (TryReadPort(_port, out var port))
                _settings.Port = port;
            if (TryReadPort(_bridgePort, out var bridgePort))
                _settings.BridgePort = bridgePort;
            var host = _bridgeHost.Text.Trim();
            if (host.Length == 0 || Route.IsHost(host))
                _settings.BridgeHost = host.Length == 0 ? null : host;
            // One with a mistake does not leave the former one in its place.
            _settings.BridgeKey = RouterKey.TryParse(_key.Text, out var key) ? key : null;
            var (field, getText) = FindMistake();
            // What is only missing is told at the start.
            Hint(field == null || field.Text.Trim().Length == 0 && field != _port && field != _bridgePort ? null : getText);
        }

        /// <summary>The first field of the chosen kind that is missing or wrong, and what to say about it; or null.</summary>
        private (TextBox Field, Func<string> GetText) FindMistake()
        {
            string WrongPort() => AppText.Format("AgentAccess_WrongPort", 1, ToText(MaxPort));
            if (!IsBridge)
                return TryReadPort(_port, out _) ? (null, null) : (_port, (Func<string>)WrongPort);
            var host = _bridgeHost.Text.Trim();
            if (!Route.IsHost(host))
                return (_bridgeHost, () => AppText.Get(host.Length == 0 ? "AgentAccess_EnterBridge" : "Route_WrongHost"));
            if (!TryReadPort(_bridgePort, out _))
                return (_bridgePort, WrongPort);
            if (_settings.BridgeKey == null)
                return (_key, () => AppText.Get(_key.Text.Trim().Length == 0 ? "AgentAccess_EnterKey" : "Route_WrongKey"));
            return (null, null);
        }

        /// <returns>False after telling what is missing or wrong.</returns>
        private bool CheckFields()
        {
            var (field, getText) = FindMistake();
            if (field == null)
                return true;
            Hint(getText);
            field.Focus();
            return false;
        }

        /// <summary>Makes token and certificate where they are missing. False after telling why it is not possible.</summary>
        private bool Prepare()
        {
            try
            {
                var isKept = _settings.Prepare();
                Hint(isKept ? null : (Func<string>)(() => AppText.Format("AgentAccess_NotKept", Path.GetDirectoryName(_settings.CertificatePath))));
                return true;
            }
            catch (CryptographicException e)
            {
                Hint(() => AppText.Format("AccessFailureKind_Other", ToText(e.HResult)));
                return false;
            }
        }

        private void Start()
        {
            if (!CheckFields())
                return;

            if (!_settings.IsNoticeAccepted)
            {
                if (!Ask("AgentAccess_NoticeQuestion", "AgentAccess_Start"))
                    return;
                _settings.IsNoticeAccepted = true;
            }

            // The bridge has a token and a certificate of its own.
            if (IsBridge)
                _settings.Save();
            else if (!Prepare())
                return;
            _server.Start();
        }

        private void ReplaceToken()
        {
            if (_server.Status.Agents.Count > 0 && !Ask("AgentAccess_NewTokenQuestion", "AgentAccess_NewToken"))
                return;
            if (!Prepare())
                return;
            var getHint = _getHint;
            _server.ReplaceToken();
            Hint(getHint ?? (() => AppText.Get("AgentAccess_TokenReplaced")));
        }

        private void OpenAgentSettings()
        {
            if (!CheckFields() || !Prepare())
                return;
            using (var dialog = new AgentSettingsForm(_settings))
            {
                if (ShowAgentSettings == null)
                    dialog.ShowDialog(this);
                else
                    ShowAgentSettings(dialog);
            }
        }

        private void ChooseFolder(string present, Func<string, bool> isAllowed, Action<string> set)
        {
            var path = ChoosePath == null ? AskPath(present) : ChoosePath(present);
            if (path == null)
                return;
            if (isAllowed(path))
            {
                set(path);
                _settings.Save();
                Hint(null);
            }
            else
                Hint(() => AppText.Format("AgentAccess_WrongFolder", path));

            ShowFolders();
        }

        private string AskPath(string present)
        {
            using (var dialog = new FolderBrowserDialog { SelectedPath = Directory.Exists(present) ? present : "" })
                return dialog.ShowDialog(this) == DialogResult.OK ? dialog.SelectedPath : null;
        }

        private void ShowFolders() => (_folder.Text, _logFolder.Text) = (_settings.Folder, _settings.LogFolder);

        private void Hint(Func<string> getHint)
        {
            _getHint = getHint;
            ShowState();
        }

        private void ShowState()
        {
            var status = _server.Status;
            var isOff = status.State == AccessState.Off;
            _state.Text = AgentText.Describe(status);
            _hint.Text = _getHint?.Invoke() ?? "";
            _start.Text = AppText.Get(isOff ? "AgentAccess_Start" : "AgentAccess_Stop");
            foreach (var field in new Control[] { _kind, _address, _port, _bridgeHost, _bridgePort, _key, _keepKey, _chooseFolder, _chooseLogFolder })
                field.Enabled = isOff;
        }
    }
}

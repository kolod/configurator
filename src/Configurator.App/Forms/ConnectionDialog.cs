using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Configurator.App.Controls;
using Configurator.App.Localization;
using Configurator.Core.Communication;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;
using Configurator.Core.Workspaces;

namespace Configurator.App.Forms
{
    /// <summary>What was entered in the dialog, for the next time that it comes.</summary>
    internal sealed class ConnectionEntry
    {
        public ConnectionEntry(SearchRequest search, Route route, RouterKey key, bool keepsKey)
        {
            Search = search;
            Route = route;
            Key = key;
            KeepsKey = keepsKey;
        }

        /// <summary>Null while something was not valid.</summary>
        public SearchRequest Search { get; }

        /// <summary>Null for a direct connection.</summary>
        public Route Route { get; }

        public RouterKey Key { get; }
        public bool KeepsKey { get; }
    }

    /// <summary>
    /// Looks for devices and lets the user choose one of them (FR-014 to FR-015c). Nothing is sent before the user starts
    /// the search, and no router is called before the user wants it. Connecting is done by the main window, after the search has ended
    /// and the port is free; the connection to the router stays for it.
    /// </summary>
    internal sealed class ConnectionDialog : LocalizedForm
    {
        private const int MaxPort = 65535;

        /// <summary>Instead of speed and frame of a converter; the list of ports has room for words.</summary>
        private const string SetElsewhere = "–";

        /// <summary>Shown in the status line; the field has all of them.</summary>
        private const int MaxAddresses = 4;

        private const int MinBaudRate = 50;
        private const int MaxBaudRate = 4000000;

        private readonly Workspace _workspace;
        private readonly ConnectionProposal _proposal;
        private IReadOnlyList<AdapterInfo> _adapters = new AdapterInfo[0];

        /// <summary>The text of the first entry of the four lists; it changes with the language.</summary>
        private string _any;

        private SearchResult _result;
        private RouteFailure _routeFailure;

        /// <summary>A converter has answered that cannot be used with this protocol; or null.</summary>
        private InterfaceDefinition _declinedFor;

        /// <summary>Port, speed and frame are set in a converter; what was entered before comes back without it.</summary>
        private bool _isConverter;

        private string _enteredSpeed;
        private string _enteredFrame;

        /// <summary>What to connect again without another decision; null as soon as the user wants something else.</summary>
        private ConnectionRequest _lost;

        /// <summary>The router has called again.</summary>
        private bool _isRouterBack;
        private bool _isFilling;

        /// <summary>How the dialog ends as soon as what is running has ended.</summary>
        private DialogResult _end;

        private readonly TableLayoutPanel _layout = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2 };
        private readonly Label _device = new Label { AutoSize = true, UseMnemonic = false };
        private readonly DeviceList _list = new DeviceList { Dock = DockStyle.Fill };
        private readonly Label _details = new Label { AutoSize = true, UseMnemonic = false };
        private readonly RoutePanel _route = new RoutePanel();
        private readonly TableLayoutPanel _protocolPanel = CreatePanel();
        private readonly ComboBox _protocol = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly GroupBox _group = new GroupBox { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        private readonly TableLayoutPanel _settings = CreatePanel(4);
        private readonly ComboBox _port = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly ComboBox _baudRate = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown };
        private readonly ComboBox _frame = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly ComboBox _address = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown };
        private readonly NumericUpDown _timeout = new NumericUpDown { Minimum = SessionOptions.MinTimeoutMs, Maximum = SessionOptions.MaxTimeoutMs, Increment = 50 };
        private readonly NumericUpDown _repetitions = new NumericUpDown { Minimum = 0, Maximum = SessionOptions.MaxRepetitions };
        private readonly Label _status = new Label { AutoSize = true, UseMnemonic = false };
        private readonly ProgressBar _progress = new ProgressBar { Anchor = AnchorStyles.Left | AnchorStyles.Right };
        private readonly Button _scan = CreateButton();
        private readonly Button _connect = CreateButton();
        private readonly Button _close = CreateButton();
        private readonly List<KeyValuePair<Label, string>> _labels = new List<KeyValuePair<Label, string>>();

        /// <param name="proposal">Must have an interface.</param>
        /// <param name="entry">What was entered before, if the dialog comes again; otherwise null.</param>
        /// <param name="lost">
        /// A connection through a router that calls. The dialog waits for the router at once, and goes on by itself as soon as it has called.
        /// </param>
        public ConnectionDialog(Workspace workspace, ConnectionProposal proposal, ConnectionEntry entry = null, ConnectionRequest lost = null)
        {
            _lost = lost;
            AskConverter = ShowConverter;
            var settings = entry?.Search;
            _workspace = workspace;
            _proposal = proposal;

            AddField(_protocolPanel, "Connection_Protocol", _protocol);
            AddField(_settings, "Connection_Port", _port, 3);
            AddField(_settings, "Connection_Speed", _baudRate);
            AddField(_settings, "Connection_Frame", _frame);
            AddField(_settings, "Connection_Address", _address, 3);
            AddField(_settings, "Connection_Timeout", _timeout);
            AddField(_settings, "Connection_Repetitions", _repetitions);
            _group.Controls.Add(_settings);

            var left = CreatePanel(1);
            left.Dock = DockStyle.Fill;
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            left.RowStyles.Add(new RowStyle());
            left.Controls.Add(_list);
            left.Controls.Add(_details);
            var right = CreatePanel(1);
            right.Dock = DockStyle.Fill;
            right.Controls.Add(_route);
            right.Controls.Add(_protocolPanel);
            right.Controls.Add(_group);
            var buttons = CreatePanel(3);
            buttons.Dock = DockStyle.Fill;
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            buttons.ColumnStyles.Add(new ColumnStyle());
            buttons.ColumnStyles.Add(new ColumnStyle());
            buttons.Controls.AddRange(new Control[] { _scan, _connect, _close });
            AddWide(_device);
            _layout.Controls.Add(left);
            _layout.Controls.Add(right);
            AddWide(_status);
            AddWide(_progress);
            AddWide(buttons);
            Controls.Add(_layout);

            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            CancelButton = _close;

            _protocol.Items.AddRange(proposal.Interfaces.Select(i => (object)i.Id).ToArray());
            _protocol.SelectedIndex = proposal.Interfaces.ToList().IndexOf(settings?.Interface ?? proposal.Interface);
            var options = settings?.Options ?? proposal.Options;
            _timeout.Value = options.TimeoutMs ?? DefaultTimeout;
            _repetitions.Value = options.Repetitions;
            // One that is open already counts before everything else.
            var isOpen = workspace.RouteState == RouteState.Open;
            var route = isOpen ? workspace.Route : lost != null ? lost.Attempt.Adapter.Route : entry != null ? entry.Route : proposal.Route;
            _route.GetAddresses = workspace.GetReachableAddresses;
            _route.SetEntry(route, (isOpen || lost != null ? workspace.FindKey(route) : null) ?? entry?.Key ?? proposal.Key, entry?.KeepsKey ?? proposal.KeepsKey);
            ApplyLanguage();
            if (settings != null)
                Restore(settings);

            _protocol.SelectedIndexChanged += (sender, e) =>
            {
                if (_isFilling)
                    return;
                _timeout.Value = DefaultTimeout;
                ShowInterface();
                ShowState();
            };
            foreach (var list in new[] { _port, _baudRate, _frame, _address })
            {
                list.SelectedIndexChanged += (sender, e) => ShowState();
                list.TextChanged += (sender, e) => ShowState();
            }

            _route.Edited += (sender, e) =>
            {
                _routeFailure = null;
                _result = null;
                _lost = null;
                ShowAdapters();
                ShowState();
            };
            _route.OpenClicked += async (sender, e) => await ToggleRoute();
            _list.SelectedIndexChanged += (sender, e) => ShowState();
            _list.ItemActivate += (sender, e) => End(DialogResult.OK);
            _scan.Click += async (sender, e) => await ToggleSearch();
            _connect.Click += (sender, e) => End(DialogResult.OK);
            _close.Click += (sender, e) => End(DialogResult.Cancel);
            DevicesChanged += (sender, e) =>
            {
                // While searching a port that disappears stays chosen; the search itself notices it.
                if (IsRunning)
                    return;
                ShowAdapters();
                ShowState();
            };
            _workspace.Changed += OnWorkspaceChanged;
        }

        /// <summary>The chosen device; null without one.</summary>
        public ConnectionRequest Request => _isRouterBack ? _lost : _list.Chosen == null ? null : ConnectionRequest.Direct(_proposal.Description, _list.Chosen.Attempt, Options);

        /// <summary>What was entered for the search; null while something is not valid.</summary>
        public SearchRequest Settings
        {
            get
            {
                if (IsRouteImpossible || !TryGetSpeed(out var baudRate) || !TryGetAddress(out var address))
                    return null;
                var adapters = _port.SelectedIndex > 0 ? new[] { _adapters[_port.SelectedIndex - 1] } : _adapters;
                return new SearchRequest(_proposal, Interface, adapters, baudRate, !_isConverter && _frame.SelectedIndex > 0 ? SerialFrame.TryParse((string)_frame.SelectedItem) : null, address, Options);
            }
        }

        public ConnectionEntry Entry => new ConnectionEntry(Settings, _route.Route, _route.Key, _route.KeepsKey);

        /// <summary>Whether a converter may be used, although a router was expected if the second value is true.</summary>
        internal Func<RouteIdentity, bool, bool> AskConverter { get; set; }

        internal RoutePanel Route => _route;
        internal DeviceList List => _list;
        internal ComboBox Protocol => _protocol;
        internal ComboBox Port => _port;
        internal ComboBox BaudRate => _baudRate;
        internal ComboBox Frame => _frame;
        internal ComboBox Address => _address;
        internal NumericUpDown AnswerTime => _timeout;
        internal NumericUpDown Repetitions => _repetitions;
        internal Button Scan => _scan;
        internal Button Connect => _connect;
        internal new Button Close => _close;
        internal string DetailsText => _details.Text;
        internal string StatusText => _status.Text;

        private bool IsSearching => _workspace.Operation == WorkspaceOperation.Searching;
        private bool IsOpeningRoute => _workspace.Operation == WorkspaceOperation.OpeningRoute;
        private bool IsRunning => IsSearching || IsOpeningRoute;

        /// <summary>The ports to search are those of a router, and there is no connection to it.</summary>
        private bool IsRouterMissing => _route.IsRouter && _workspace.RouteState != RouteState.Open;

        /// <summary>The protocol does not work through the converter that is connected.</summary>
        private bool IsRouteImpossible => _route.IsRouter && _workspace.RouteState == RouteState.Open && !Interface.CanUseRoute(_workspace.Route.Kind);

        private InterfaceDefinition Interface => _proposal.Interfaces[_protocol.SelectedIndex];
        private int DefaultTimeout => Math.Max(SessionOptions.MinTimeoutMs, SerialSettings.TimeoutMs);
        private SerialSettings SerialSettings => (SerialSettings)Interface.Settings;

        /// <summary>The time of the description is used by every kind of request unless the user wants another one.</summary>
        private SessionOptions Options => new SessionOptions((int)_timeout.Value == DefaultTimeout ? (int?)null : (int)_timeout.Value, (int)_repetitions.Value);

        protected override void ApplyTexts()
        {
            Text = AppText.Get("Connection_Title");
            var device = _proposal.Description.Description.Device;
            _device.Text = device.Manufacturer + " " + device.Name.Get(AppText.Language);
            _group.Text = AppText.Get("Connection_Parameters");
            foreach (var label in _labels)
            {
                label.Key.Text = AppText.Get(label.Value);
                label.Key.Margin = new Padding(0, 0, Em(0.5), 0);
            }

            _connect.Text = AppText.Get("Button_Connect");
            _close.Text = AppText.Get("Button_Close");

            _layout.Padding = new Padding(Em(0.5));
            _scan.Padding = _connect.Padding = _close.Padding = new Padding(Em(0.5), 0, Em(0.5), 0);
            _group.Padding = new Padding(Em(0.5));
            _settings.Location = new Point(Em(0.5), Em(1.25));
            foreach (var control in new Control[] { _protocol, _port, _baudRate, _frame, _address, _timeout, _repetitions })
            {
                // The height too: a list grows with the font by itself, but without telling the panel around it.
                control.Size = new Size(Em(control == _protocol || control == _port ? 14 : 6), control.PreferredSize.Height);
            }

            _route.ApplyTexts(Em(1));
            _device.MaximumSize = new Size(Em(48), 0);
            _device.Margin = _details.Margin = _status.Margin = new Padding(Em(0.25));
            _list.MinimumSize = new Size(Em(25), Em(16));
            _list.ApplyTexts(Em(2.75));
            // Room for the longest text from the beginning, so that the window does not jump while devices are chosen.
            Reserve(_details, 25, new string('\n', 3), AppText.Get("Connection_NotIdentified"), AppText.Get("Connection_OtherType"));
            Reserve(_status, 48, "", GetSearchHint(), AppText.Get("Connection_NoConverter"), AppText.Get("Connection_NothingFound"), DeviceText.Get(RouteFailureKind.NotReachable, AppText.Language),
                AppText.Get("Converter_NothingFound"), DescribeWaiting("Route_Waiting", MaxPort, AppText.Get("Route_Firewall")), DescribeWaiting("Route_WaitingAgain", MaxPort, AppText.Format("Route_Refused", "192.168.100.100", DeviceText.Get(RouteFailureKind.WrongKey, AppText.Language))));

            _isFilling = true;
            var protocol = _protocol.SelectedIndex;
            _protocol.Items.Clear();
            _protocol.Items.AddRange(_proposal.Interfaces.Select(i =>
                (object)(AppText.Get(i.Settings is OvenSettings ? "Connection_Oven" : "Connection_ModbusRtu") + (_proposal.Interfaces.Count > 1 ? $" ({i.Id})" : ""))).ToArray());
            _protocol.SelectedIndex = protocol;
            _isFilling = false;
            ShowInterface();
            ShowAdapters();
            _any = AppText.Get("Connection_Any");
            ShowDevices();
        }

        private void Reserve(Label label, int width, string first, params string[] texts)
        {
            var size = new Size(Em(width), 0);
            label.MaximumSize = size;
            label.MinimumSize = new Size(size.Width, texts.Max(t => TextRenderer.MeasureText(first + t, Font, size, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height));
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (_lost != null)
                await ToggleRoute();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.Cancel || !IsRunning)
                return;
            // The port must be free before anything else happens.
            e.Cancel = true;
            End(DialogResult.Cancel);
        }

        /// <summary>Without a device the connection to the router has no use (research R-17).</summary>
        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            if (DialogResult != DialogResult.OK && _workspace.CanDo(WorkspaceCommand.Connect) == MissingStep.None)
                _workspace.CloseRoute();
        }

        /// <summary>Esc ends the search, or calling or waiting for the router, first.</summary>
        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData != Keys.Escape || !IsRunning)
                return base.ProcessDialogKey(keyData);
            Stop();
            return true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _workspace.Changed -= OnWorkspaceChanged;
            base.Dispose(disposing);
        }

        private static TableLayoutPanel CreatePanel(int columns = 2) =>
            new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = columns, Margin = Padding.Empty };

        private static Button CreateButton() => new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };

        private void AddWide(Control control)
        {
            _layout.Controls.Add(control);
            _layout.SetColumnSpan(control, 2);
        }

        private void AddField(TableLayoutPanel panel, string key, Control control, int columns = 1)
        {
            var label = new Label { AutoSize = true, Anchor = AnchorStyles.Left };
            _labels.Add(new KeyValuePair<Label, string>(label, key));
            panel.Controls.Add(label);
            panel.Controls.Add(control);
            panel.SetColumnSpan(control, columns);
        }

        private void Restore(SearchRequest settings)
        {
            var port = settings.Adapters.Count == 1 ? _adapters.ToList().FindIndex(a => a.Port == settings.Adapters[0].Port) : -1;
            // With one adapter "any" and this one are the same.
            _port.SelectedIndex = _adapters.Count > 1 ? port + 1 : 0;
            if (settings.BaudRate != null)
                Enter(_baudRate, settings.BaudRate.Value);
            _frame.SelectedIndex = Math.Max(0, _frame.Items.IndexOf(settings.Frame?.ToString() ?? ""));
            if (settings.Address != null)
                Enter(_address, settings.Address.Value);
            ShowState();

            void Enter(ComboBox list, int value)
            {
                // Otherwise the list shows the chosen entry again as soon as it becomes visible.
                list.SelectedIndex = -1;
                list.Text = value.ToString(CultureInfo.InvariantCulture);
            }
        }

        private bool IsAny(string text) => text.Length == 0 || text == _any;

        /// <summary>False if there is no number in the limits; null means any.</summary>
        private bool TryGetNumber(ComboBox list, int min, int max, out int? number)
        {
            number = null;
            var text = list.Text.Trim();
            if (IsAny(text))
                return true;
            if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value < min || value > max)
                return false;
            number = value;
            return true;
        }

        private bool TryGetSpeed(out int? baudRate)
        {
            baudRate = null;
            return _isConverter || TryGetNumber(_baudRate, MinBaudRate, MaxBaudRate, out baudRate);
        }

        private bool TryGetAddress(out int? address) =>
            TryGetNumber(_address, SerialSettings.LowestAddress, SerialSettings.HighestAddress, out address) && (address == null || SerialSettings.IsPossible(address.Value));

        /// <summary>Which addresses are possible.</summary>
        private string DescribeAddresses()
        {
            var (settings, step) = (SerialSettings, SerialSettings.AddressStep);
            return step == 1
                ? AppText.Format("Connection_WrongAddress", settings.LowestAddress, settings.HighestAddress)
                : AppText.Format("Connection_WrongBaseAddress", step, settings.LowestAddress, settings.LowestAddress + step, settings.HighestAddress);
        }

        /// <summary>The speeds, frames and addresses of the description; what was entered stays.</summary>
        private void ShowInterface()
        {
            var settings = SerialSettings;
            _isFilling = true;
            Fill(_baudRate, settings.BaudRates.OrderByDescending(b => b), _enteredSpeed);
            Fill(_frame, settings.Frames.Select(f => f.ToString()), _enteredFrame);
            Fill(_address, Enumerable.Range(settings.AddressMin, settings.AddressMax - settings.AddressMin + 1).Where(settings.IsPossible), null);
            _enteredSpeed = _isConverter ? _baudRate.Text : null;
            _enteredFrame = _isConverter ? _frame.Text : null;
            foreach (var list in new[] { _baudRate, _frame }.Where(l => _isConverter))
            {
                list.Items.Clear();
                list.Items.Add(SetElsewhere);
                list.SelectedIndex = 0;
            }

            _port.Enabled = _baudRate.Enabled = _frame.Enabled = !_isConverter;
            _isFilling = false;

            void Fill<T>(ComboBox list, IEnumerable<T> values, string entered)
            {
                var text = entered ?? list.Text;
                var any = AppText.Get("Connection_Any");
                list.BeginUpdate();
                list.Items.Clear();
                list.Items.Add(any);
                list.Items.AddRange(values.Select(v => (object)Convert.ToString(v, CultureInfo.InvariantCulture)).ToArray());
                if (IsAny(text) || list.DropDownStyle == ComboBoxStyle.DropDownList && !list.Items.Contains(text))
                    list.SelectedIndex = 0;
                else
                    list.Text = text;
                list.EndUpdate();
            }
        }

        /// <summary>The adapters that are plugged in now; a chosen one that has gone becomes "any".</summary>
        private void ShowAdapters()
        {
            var chosen = _port.SelectedIndex > 0 ? _adapters[_port.SelectedIndex - 1].Port : null;
            if (!IsSearching)
                _adapters = IsRouterMissing ? new AdapterInfo[0] : _workspace.GetAdapters();
            var isConverter = _adapters.Any(a => a.IsConverter);
            if (isConverter != _isConverter)
            {
                (_enteredSpeed, _enteredFrame) = isConverter ? (_baudRate.Text, _frame.Text) : (_enteredSpeed, _enteredFrame);
                _isConverter = isConverter;
                ShowInterface();
            }

            _isFilling = true;
            _port.BeginUpdate();
            _port.Items.Clear();
            _port.Items.Add(AppText.Get(_isConverter ? "Converter_SetThere" : "Connection_Any"));
            if (!_isConverter)
                _port.Items.AddRange(_adapters.Select(a => (object)Describe(a)).ToArray());
            _port.SelectedIndex = _isConverter ? 0 : _adapters.ToList().FindIndex(a => a.Port == chosen) + 1;
            _port.EndUpdate();
            _isFilling = false;
        }

        /// <summary>Windows often puts the port into the name as well.</summary>
        private static string Describe(AdapterInfo adapter)
        {
            var name = adapter.Name?.Replace("(" + adapter.Port + ")", "").Trim();
            return string.IsNullOrEmpty(name) ? adapter.Port : adapter.Port + " – " + name;
        }

        private void OnWorkspaceChanged(object sender, WorkspaceChangedEventArgs e)
        {
            if (e.Change.HasFlag(WorkspaceChange.Devices))
                ShowDevices();
            else if (e.Change.HasFlag(WorkspaceChange.Connection))
            {
                // The connection to the router was made or has ended, perhaps by itself.
                ShowAdapters();
                ShowState();
            }
            else if ((e.Change & (WorkspaceChange.State | WorkspaceChange.Progress)) != 0)
                ShowState();
        }

        private void ShowDevices()
        {
            _list.ShowDevices(_workspace.FoundDevices);
            ShowState();
        }

        /// <summary>Connects to the router or waits for it, gives that up, or disconnects.</summary>
        private async Task ToggleRoute()
        {
            if (IsOpeningRoute)
            {
                Stop();
                return;
            }

            if (_workspace.CanDo(WorkspaceCommand.Connect) != MissingStep.None)
                return;
            _result = null;
            _routeFailure = null;
            _declinedFor = null;
            if (_workspace.RouteState == RouteState.Open)
            {
                _workspace.CloseRoute();
                return;
            }

            if (_route.FindMistake() != null)
                return;
            try
            {
                var result = await _workspace.OpenRoute(_route.Route, _route.Key, AcceptsConverter);
                _routeFailure = result.IsCancelled ? null : result.Failure;
                _isRouterBack = _lost != null && result.Succeeded && _end == DialogResult.None;
                if (_isRouterBack)
                    _end = DialogResult.OK;
                else
                    _lost = null;
            }
            finally
            {
                EndRunning();
            }
        }

        /// <summary>The user is asked only if the protocol can go through the converter.</summary>
        private bool AcceptsConverter(RouteIdentity identity, bool isRouterExpected)
        {
            _declinedFor = Interface.CanUseRoute(identity.Kind) ? null : Interface;
            return _declinedFor == null && AskConverter(identity, isRouterExpected);
        }

        private bool ShowConverter(RouteIdentity identity, bool isRouterExpected)
        {
            using (var dialog = new ConverterDialog(identity, _workspace.Route, isRouterExpected))
                return dialog.ShowDialog(this) == DialogResult.OK;
        }

        private void EndRunning()
        {
            if (IsDisposed)
                return;
            // Ports may have come or gone meanwhile.
            ShowAdapters();
            ShowState();
            if (_end != DialogResult.None)
                End(_end);
        }

        private async Task ToggleSearch()
        {
            if (IsSearching)
            {
                Stop();
                return;
            }

            var settings = Settings;
            if (settings == null || _workspace.CanDo(WorkspaceCommand.Connect) != MissingStep.None)
                return;
            _result = null;
            try
            {
                _result = await _workspace.Search(settings);
            }
            finally
            {
                EndRunning();
            }
        }

        private void Stop()
        {
            if (_workspace.CanDo(WorkspaceCommand.Cancel) == MissingStep.None)
                _workspace.Cancel();
        }

        /// <summary>Closes the window, after the search has released the port.</summary>
        private void End(DialogResult result)
        {
            if (result == DialogResult.OK && Request == null || _end != DialogResult.None && IsRunning)
                return;
            _end = result;
            if (IsRunning)
            {
                Stop();
                ShowState();
                return;
            }

            DialogResult = result;
            base.Close();
        }

        /// <summary>Everything that depends on what was entered, found and chosen.</summary>
        private void ShowState()
        {
            if (_isFilling)
                return;
            var isSearching = IsSearching;
            var isEnding = isSearching && _workspace.CanDo(WorkspaceCommand.Cancel) != MissingStep.None;
            _protocolPanel.Enabled = _settings.Enabled = !isSearching;
            _route.ShowState(_workspace.RouteState, _workspace.Route, _workspace.RouteIdentity,
                isSearching || _end != DialogResult.None || IsOpeningRoute && _workspace.CanDo(WorkspaceCommand.Cancel) != MissingStep.None);
            var chosen = _list.Chosen;
            _details.Text = chosen != null ? Describe(chosen) : _workspace.FoundDevices.Count > 0 ? AppText.Get("Connection_ChooseDevice") : "";

            var progress = isSearching ? _workspace.Progress : null;
            _status.Text = isSearching && _workspace.IsConverterAwaited ? DescribeWaiting("Route_WaitingAgain", _workspace.Route.Port, DescribeRefusal()) :
                isSearching ? DescribeProgress(progress) :
                IsRouteImpossible ? AppText.Get("Connection_NoConverter") :
                IsRouterMissing ? DescribeRoute() :
                !TryGetSpeed(out _) ? AppText.Format("Connection_WrongSpeed", MinBaudRate, MaxBaudRate) :
                !TryGetAddress(out _) ? DescribeAddresses() :
                _result != null ? Describe(_result) : GetHint();
            // Its place stays, so that nothing jumps.
            _progress.Maximum = progress?.Total ?? 1;
            _progress.Value = Math.Min(progress?.Done ?? 0, _progress.Maximum);
            _progress.Enabled = isSearching;

            _scan.Text = AppText.Get(isSearching ? "Button_Stop" : "Button_Scan");
            _scan.Enabled = isSearching ? !isEnding : !IsOpeningRoute && _adapters.Count > 0 && Settings != null;
            _connect.Enabled = chosen != null && _end == DialogResult.None;
            _close.Enabled = _end == DialogResult.None;
            // Enter must not end a search by accident.
            AcceptButton = chosen != null ? _connect : isSearching || IsOpeningRoute ? null : IsRouterMissing ? _route.OpenButton : _scan;
        }

        private string GetHint() => _adapters.Count == 0 ? AppText.Get(_route.IsRouter ? "Route_NoPorts" : "Connection_NoPorts") :
            _isConverter ? AppText.Get(_workspace.Route.Kind) + Environment.NewLine + AppText.Get("Connection_OnlyReads") : GetSearchHint();

        /// <summary>Why the ports of the router cannot be searched now.</summary>
        private string DescribeRoute() => IsOpeningRoute && _route.IsWaiting ? DescribeWaiting("Route_Waiting", _workspace.Route.Port, DescribeRefusal() ?? AppText.Get("Route_Firewall")) :
            IsOpeningRoute ? AppText.Get(WorkspaceOperation.OpeningRoute) :
            _routeFailure != null ? _declinedFor == Interface ? AppText.Get("Connection_NoConverter") : Describe(_routeFailure) :
            _route.FindMistake() ??
            (_workspace.RouteLoss != null ? DeviceText.Get(_workspace.RouteLoss, AppText.Language) :
            _route.IsWaiting ? AppText.Format("Route_WaitFirst", AppText.Get("Button_Wait"), _route.Route.Port) + Environment.NewLine + AppText.Get("Route_Firewall") :
            AppText.Get("Route_First"));

        /// <summary>Who was not let in the last time, or null.</summary>
        private string DescribeRefusal() => _workspace.RouteRefusal == null ? null :
            AppText.Format("Route_Refused", _workspace.RouteRefusal.Address, Describe(_workspace.RouteRefusal.Failure));

        /// <summary>Without a key it is not a wrong one that is the matter.</summary>
        private string Describe(RouteFailure failure) => failure.Kind == RouteFailureKind.WrongKey && !_route.HasKey
            ? AppText.Get("Route_EnterKey")
            : DeviceText.Get(failure, AppText.Language);

        /// <summary>What to do at the other side. As soon as somebody has called, the firewall is no question any more.</summary>
        /// <param name="more">The firewall, or who was not let in; or null.</param>
        private string DescribeWaiting(string key, int port, string more)
        {
            var addresses = _workspace.GetReachableAddresses().Take(MaxAddresses).ToList();
            return (addresses.Count == 0 ? AppText.Get("Route_NoNetwork") : AppText.Format(key, string.Join(", ", addresses), port)) +
                (more == null ? "" : Environment.NewLine + more);
        }

        /// <summary>What the search will do, told before it starts.</summary>
        private string GetSearchHint()
        {
            var saved = _proposal.Saved?.InterfaceId == Interface.Id ? _proposal.Saved.Settings as SerialConnection : null;
            var first = saved == null
                ? AppText.Get("Connection_FirstFactory")
                : AppText.Format("Connection_FirstSaved", SourceNames.Describe(_proposal.Saved.Route, _proposal.Saved.Adapter?.LastPort ?? "?", saved));
            return first + Environment.NewLine + AppText.Get("Connection_OnlyReads");
        }

        private static string DescribeProgress(OperationProgress progress) => progress?.Attempt == null
            ? AppText.Get(WorkspaceOperation.Searching)
            : AppText.Format("Connection_Rest", SourceNames.Describe(progress.Attempt), Math.Ceiling(progress.LongestRest.GetValueOrDefault().TotalMinutes));

        private string Describe(SearchResult result)
        {
            var end = DeviceText.Get(result.End, AppText.Language);
            var text = result.End == SearchEnd.Finished && result.DeviceCount == 0 ? AppText.Get(_isConverter ? "Converter_NothingFound" : "Connection_NothingFound") :
                result.End == SearchEnd.Finished || result.End == SearchEnd.Cancelled ? AppText.Format("Connection_Count", end, result.DeviceCount) : end;
            return string.Join(Environment.NewLine, new[] { text }
                .Concat(result.UnusablePorts.Select(p => SourceNames.GetPort(p.Adapter) + ": " + DeviceText.Get(p.Failure, AppText.Language))));
        }

        private static string Describe(FoundDevice device)
        {
            var lines = new List<string> { SourceNames.Describe(device.Attempt) };
            var identity = string.Join(SourceNames.Separator, new[]
            {
                Name(IdentityProperty.Model, device.Identity.Model), Name(IdentityProperty.Firmware, device.Identity.Firmware), Name(IdentityProperty.Serial, device.Identity.Serial)
            }.Where(t => t != null));
            if (identity.Length > 0)
                lines.Add(identity);
            if (device.Kind == DeviceKind.NotIdentified)
                lines.Add(AppText.Get("Connection_NotIdentified"));
            else if (device.Kind == DeviceKind.OtherType)
                lines.Add(AppText.Get("Connection_OtherType"));
            return string.Join(Environment.NewLine, lines);

            string Name(IdentityProperty property, string value) =>
                string.IsNullOrWhiteSpace(value) ? null : AppText.Format("Detail_Line", AppText.Get(property), RowText.ToOneLine(value));
        }
    }
}

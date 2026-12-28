using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Configurator.App.Localization;
using Configurator.Core.Communication;
using Configurator.Core.Interfaces;
using Configurator.Core.Workspaces;

namespace Configurator.App.Forms
{
    /// <summary>
    /// How to connect: the connection of the file, settings entered by hand, or a search (FR-014). The dialog only
    /// asks; connecting is done and shown by the main window.
    /// </summary>
    internal sealed class ConnectionDialog : LocalizedForm
    {
        private static readonly string[] Frames = { "8N1", "8E1", "8O1", "8N2", "8E2", "8O2" };
        private const int MinBaudRate = 50;
        private const int MaxBaudRate = 4000000;

        private readonly ConnectionProposal _proposal;
        private readonly Func<IReadOnlyList<AdapterInfo>> _getAdapters;
        private IReadOnlyList<AdapterInfo> _adapters = new AdapterInfo[0];
        private ConnectionAttempt _savedAttempt;

        private readonly TableLayoutPanel _layout = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2 };
        private readonly Label _device = new Label { AutoSize = true, UseMnemonic = false };
        private readonly RadioButton _saved = new RadioButton { AutoSize = true };
        private readonly Label _savedText = new Label { AutoSize = true, UseMnemonic = false };
        private readonly RadioButton _manual = new RadioButton { AutoSize = true };
        private readonly ComboBox _interface = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly ComboBox _port = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly ComboBox _baudRate = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown };
        private readonly ComboBox _frame = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly NumericUpDown _address = new NumericUpDown { Minimum = 1, Maximum = 247 };
        private readonly RadioButton _search = new RadioButton { AutoSize = true };
        private readonly ComboBox _searchPort = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly NumericUpDown _timeout = new NumericUpDown { Minimum = SessionOptions.MinTimeoutMs, Maximum = SessionOptions.MaxTimeoutMs, Increment = 50 };
        private readonly NumericUpDown _repetitions = new NumericUpDown { Minimum = 0, Maximum = SessionOptions.MaxRepetitions };
        private readonly Label _hint = new Label { AutoSize = true, UseMnemonic = false };
        private readonly Button _connect = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, DialogResult = DialogResult.OK };
        private readonly Button _cancel = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, DialogResult = DialogResult.Cancel };
        private readonly List<KeyValuePair<Label, string>> _labels = new List<KeyValuePair<Label, string>>();

        /// <param name="proposal">Must have an interface.</param>
        public ConnectionDialog(ConnectionProposal proposal, Func<IReadOnlyList<AdapterInfo>> getAdapters)
        {
            _proposal = proposal;
            _getAdapters = getAdapters;

            AddWide(_device);
            AddWide(_saved);
            AddWide(_savedText);
            AddWide(_manual);
            if (proposal.Interfaces.Count > 1)
                AddField("Connection_Interface", _interface);
            AddField("Connection_Port", _port);
            AddField("Connection_Speed", _baudRate);
            AddField("Connection_Frame", _frame);
            AddField("Connection_Address", _address);
            AddWide(_search);
            AddField("Connection_SearchPort", _searchPort);
            AddField("Connection_Timeout", _timeout);
            AddField("Connection_Repetitions", _repetitions);
            AddWide(_hint);
            var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            buttons.Controls.AddRange(new Control[] { _cancel, _connect });
            AddWide(buttons);
            Controls.Add(_layout);

            _frame.Items.AddRange(Frames);
            _interface.Items.AddRange(proposal.Interfaces.Select(i => (object)i.Id).ToArray());
            _interface.SelectedIndex = proposal.Interfaces.ToList().IndexOf(proposal.Interface);
            ShowInterface();
            _baudRate.Text = proposal.Settings.BaudRate.ToString(CultureInfo.InvariantCulture);
            _frame.SelectedItem = proposal.Settings.Frame.ToString();
            _address.Value = proposal.Settings.Address;
            _timeout.Value = proposal.Options.TimeoutMs ?? DefaultTimeout;
            _repetitions.Value = proposal.Options.Repetitions;

            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AcceptButton = _connect;
            CancelButton = _cancel;

            ApplyLanguage();
            ShowAdapters();
            (_savedAttempt != null && !proposal.IsRepeated ? _saved : _manual).Checked = true;
            UpdateState();

            _interface.SelectedIndexChanged += (sender, e) => ShowInterface();
            foreach (var choice in new[] { _saved, _manual, _search })
                choice.CheckedChanged += (sender, e) => UpdateState();
            foreach (var list in new[] { _port, _searchPort, _baudRate })
                list.SelectedIndexChanged += (sender, e) => UpdateState();
            _baudRate.TextChanged += (sender, e) => UpdateState();
            DevicesChanged += (sender, e) => ShowAdapters();
        }

        /// <summary>What the user entered; null while something is missing.</summary>
        public ConnectionRequest Request
        {
            get
            {
                var timeout = (int)_timeout.Value;
                // The time of the description is used by both kinds of requests unless the user wants another one.
                var options = new SessionOptions(timeout == DefaultTimeout ? (int?)null : timeout, (int)_repetitions.Value);
                if (_saved.Checked)
                    return _savedAttempt == null ? null : ConnectionRequest.Direct(_proposal.Description, _savedAttempt, options);
                if (_search.Checked)
                {
                    var chosen = _searchPort.SelectedIndex == _adapters.Count ? _adapters : _adapters.Skip(_searchPort.SelectedIndex).Take(1).ToList();
                    return _searchPort.SelectedIndex < 0 || chosen.Count == 0 ? null : ConnectionRequest.Search(_proposal.Description, _proposal.Saved, chosen, options);
                }

                if (_port.SelectedIndex < 0 || !TryGetBaudRate(out var baudRate))
                    return null;
                var settings = new ModbusRtuConnection(baudRate, SerialFrame.TryParse((string)_frame.SelectedItem).Value, (int)_address.Value);
                return ConnectionRequest.Direct(_proposal.Description, ConnectionAttempt.Manual(Interface, settings, _adapters[_port.SelectedIndex]), options);
            }
        }

        internal RadioButton Saved => _saved;
        internal RadioButton Manual => _manual;
        internal RadioButton Search => _search;
        internal ComboBox Port => _port;
        internal ComboBox SearchPort => _searchPort;
        internal ComboBox BaudRate => _baudRate;
        internal ComboBox Frame => _frame;
        internal NumericUpDown Address => _address;
        internal NumericUpDown AnswerTime => _timeout;
        internal NumericUpDown Repetitions => _repetitions;
        internal Button Connect => _connect;
        internal string HintText => _hint.Text;
        internal string SavedText => _savedText.Text;

        private InterfaceDefinition Interface => _proposal.Interfaces[_interface.SelectedIndex];

        private int DefaultTimeout => Math.Max(SessionOptions.MinTimeoutMs, ((ModbusRtuSettings)Interface.Settings).TimeoutMs);

        protected override void ApplyTexts()
        {
            Text = AppText.Get("Connection_Title");
            var device = _proposal.Description.Description.Device;
            _device.Text = device.Manufacturer + " " + device.Name.Get(AppText.Language);
            _saved.Text = AppText.Get("Connection_Saved");
            _manual.Text = AppText.Get("Connection_Manual");
            _search.Text = AppText.Get("Connection_Search");
            foreach (var label in _labels)
                label.Key.Text = AppText.Get(label.Value);
            _connect.Text = AppText.Get("Button_Connect");
            _cancel.Text = AppText.Get("Button_Cancel");

            _layout.Padding = new Padding(Em(0.5));
            _connect.Padding = _cancel.Padding = new Padding(Em(0.5), 0, Em(0.5), 0);
            _device.MaximumSize = _savedText.MaximumSize = _hint.MaximumSize = new Size(Em(30), 0);
            _device.Margin = _hint.Margin = new Padding(Em(0.25));
            _savedText.Margin = new Padding(Em(1.5), 0, 0, Em(0.5));
            foreach (var control in new Control[] { _interface, _port, _searchPort })
                control.Width = Em(18);
            foreach (var control in new Control[] { _baudRate, _frame, _address, _timeout, _repetitions })
                control.Width = Em(7);
            ShowAdapters();
        }

        private void AddWide(Control control)
        {
            _layout.Controls.Add(control);
            _layout.SetColumnSpan(control, 2);
        }

        private void AddField(string key, Control control)
        {
            var label = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(Em(1.5), 0, Em(0.5), 0) };
            _labels.Add(new KeyValuePair<Label, string>(label, key));
            _layout.Controls.Add(label);
            _layout.Controls.Add(control);
        }

        private bool TryGetBaudRate(out int baudRate) =>
            int.TryParse(_baudRate.Text, NumberStyles.None, CultureInfo.InvariantCulture, out baudRate) && baudRate >= MinBaudRate && baudRate <= MaxBaudRate;

        private void ShowInterface()
        {
            var text = _baudRate.Text;
            _baudRate.Items.Clear();
            _baudRate.Items.AddRange(((ModbusRtuSettings)Interface.Settings).BaudRates.OrderBy(b => b).Select(b => (object)b.ToString(CultureInfo.InvariantCulture)).ToArray());
            _baudRate.Text = text;
        }

        /// <summary>The adapters that are plugged in now; what was chosen stays chosen if it is still there.</summary>
        private void ShowAdapters()
        {
            var isFirst = _port.Items.Count == 0 && _searchPort.Items.Count == 0;
            var chosen = Find(_port.SelectedIndex) ?? (isFirst ? _proposal.Port : null);
            var isAll = !isFirst && _searchPort.SelectedIndex == _adapters.Count;
            var searched = Find(_searchPort.SelectedIndex) ?? (isFirst ? _proposal.Port : null);
            _adapters = _getAdapters();
            Fill(_port, chosen, false);
            Fill(_searchPort, searched, true);
            if (isAll)
                _searchPort.SelectedIndex = _adapters.Count;

            _savedAttempt = _proposal.FindSaved(_adapters);
            var saved = _proposal.Saved?.Settings as ModbusRtuConnection;
            _saved.Enabled = _savedAttempt != null;
            _savedText.Text = saved == null ? AppText.Get("Connection_NoSaved") :
                _savedAttempt != null ? AppText.Format("Connection_Settings", _savedAttempt.Adapter.Port, saved.BaudRate, saved.Frame, saved.Address) :
                AppText.Format("Connection_NotRecognised", _proposal.Saved.Adapter?.LastPort ?? "?");
            if (_savedAttempt == null && _saved.Checked)
                _manual.Checked = true;
            _search.Enabled = _proposal.Description.Description.Identification.IsSearchable;
            UpdateState();

            string Find(int index) => index >= 0 && index < _adapters.Count ? _adapters[index].Port : null;

            void Fill(ComboBox list, string port, bool withAll)
            {
                list.BeginUpdate();
                list.Items.Clear();
                list.Items.AddRange(_adapters.Select(a => (object)Describe(a)).ToArray());
                if (withAll && _adapters.Count > 1)
                    list.Items.Add(AppText.Get("Connection_AllPorts"));
                // With one adapter there is nothing to confuse.
                list.SelectedIndex = _adapters.Count == 1 ? 0 : _adapters.ToList().FindIndex(a => a.Port == port);
                list.EndUpdate();
            }
        }

        /// <summary>Windows often puts the port into the name as well.</summary>
        private static string Describe(AdapterInfo adapter)
        {
            var name = adapter.Name?.Replace("(" + adapter.Port + ")", "").Trim();
            return string.IsNullOrEmpty(name) ? adapter.Port : adapter.Port + " – " + name;
        }

        private void UpdateState()
        {
            foreach (var control in new Control[] { _interface, _port, _baudRate, _frame, _address })
                control.Enabled = _manual.Checked;
            _searchPort.Enabled = _search.Checked;
            _hint.Text = _adapters.Count == 0 ? AppText.Get("Connection_NoPorts") :
                _manual.Checked && _port.SelectedIndex < 0 || _search.Checked && _searchPort.SelectedIndex < 0 ? AppText.Get("Connection_ChoosePort") :
                _manual.Checked && !TryGetBaudRate(out _) ? AppText.Format("Connection_WrongSpeed", MinBaudRate, MaxBaudRate) :
                _search.Checked ? AppText.Get("Connection_SearchHint") : "";
            _connect.Enabled = Request != null;
        }
    }
}

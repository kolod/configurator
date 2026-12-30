using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Configurator.App.Localization;
using Configurator.Core.Routing;
using Configurator.Core.Workspaces;

namespace Configurator.App.Controls
{
    /// <summary>
    /// How the line is reached: directly, or through a router or converter that is called or that calls, with address and key (specs/004-modbus-router/contracts/screens.md).
    /// It only takes what is entered; the dialog around it connects.
    /// </summary>
    internal sealed class RoutePanel : TableLayoutPanel
    {
        private const int MaxPort = 65535;
        private const int Calls = 1;
        private const int Waits = 2;

        private readonly ComboBox _mode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly TextBox _host = new TextBox();

        /// <summary>Instead of the host while this program waits; they can be copied.</summary>
        private readonly TextBox _addresses = new TextBox { ReadOnly = true };

        private readonly ComboBox _port = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown };
        private readonly TextBox _key = new TextBox { UseSystemPasswordChar = true };
        private readonly Button _show = CreateButton();
        private readonly WrappingCheckBox _keep = new WrappingCheckBox();
        private readonly Button _open = CreateButton();
        private readonly Label _identity = new Label { AutoSize = true, UseMnemonic = false };
        private readonly List<KeyValuePair<Label, string>> _labels = new List<KeyValuePair<Label, string>>();

        /// <summary>Everything that belongs to a router.</summary>
        private readonly List<Control> _details = new List<Control>();

        private bool _isFilling;

        /// <summary>From <see cref="SetEntry"/>, with the kind that was found there before; or null.</summary>
        private Route _known;

        /// <summary>One line for the name of the router or the hint about the key.</summary>
        private bool _isIdentified;

        public RoutePanel()
        {
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            ColumnCount = 3;
            Margin = Padding.Empty;

            AddField("Route_Mode", _mode, null);
            AddField("Route_Host", _host, _port);
            AddField("Route_Key", _key, _show);
            _keep.Anchor = AnchorStyles.Left;
            _open.Anchor = AnchorStyles.Right;
            var bottom = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Margin = Padding.Empty, Dock = DockStyle.Fill };
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bottom.ColumnStyles.Add(new ColumnStyle());
            bottom.Controls.Add(_keep);
            bottom.Controls.Add(_open);
            foreach (var wide in new Control[] { bottom, _identity })
            {
                Controls.Add(wide);
                SetColumnSpan(wide, 3);
                _details.Add(wide);
            }

            _port.Items.AddRange(new object[] { ToText(Route.DefaultPort), ToText(Route.ConverterPort) });
            _port.SelectedIndex = 0;
            _mode.Items.AddRange(new object[] { "", "", "" });
            _mode.SelectedIndex = 0;
            _mode.SelectedIndexChanged += (sender, e) => OnEdited(true);
            _port.SelectedIndexChanged += (sender, e) => OnEdited(false);
            foreach (var field in new Control[] { _host, _port, _key })
                field.TextChanged += (sender, e) => OnEdited(false);
            _key.TextChanged += (sender, e) => ShowKeyHint();
            _show.Click += (sender, e) =>
            {
                _key.UseSystemPasswordChar = !_key.UseSystemPasswordChar;
                ShowKeyButton();
            };
            _open.Click += (sender, e) => OpenClicked?.Invoke(this, EventArgs.Empty);
            ShowDetails();
        }

        /// <summary>Something else was entered; nothing is connected by this.</summary>
        public event EventHandler Edited;

        /// <summary>The button to connect, to give up or to disconnect.</summary>
        public event EventHandler OpenClicked;

        public bool IsRouter => _mode.SelectedIndex > 0;

        /// <summary>The router calls, and this program waits.</summary>
        public bool IsWaiting => _mode.SelectedIndex == Waits;

        /// <summary>The addresses of this computer.</summary>
        public Func<IReadOnlyList<string>> GetAddresses { get; set; } = () => new string[0];

        /// <summary>Null for a direct connection, and while something is not valid.</summary>
        public Route Route
        {
            get
            {
                if (!IsRouter || !IsWaiting && !Route.IsHost(HostText) || !TryGetPort(out var port))
                    return null;
                var (direction, host) = IsWaiting ? (RouteDirection.Waits, null) : (RouteDirection.Calls, HostText);
                // What was there before is expected there again.
                return new[] { RouteKind.Router, RouteKind.Translating, RouteKind.Transparent }.Select(k => new Route(direction, host, port, k)).FirstOrDefault(r => r.Equals(_known)) ??
                    new Route(direction, host, port, HasKey ? RouteKind.Router : RouteKind.Unknown);
            }
        }

        /// <summary>Something was entered; a converter has no key.</summary>
        public bool HasKey => _key.Text.Trim().Length > 0;

        /// <summary>Null while it is missing or has a mistake.</summary>
        public RouterKey Key => RouterKey.TryParse(_key.Text, out var key) ? key : null;

        /// <summary>The user wants to find the key here the next time.</summary>
        public bool KeepsKey => _keep.Checked;

        internal ComboBox Mode => _mode;
        internal TextBox HostField => _host;
        internal TextBox AddressesField => _addresses;
        internal ComboBox PortField => _port;
        internal TextBox KeyField => _key;
        internal CheckBox KeepField => _keep;
        internal Button ShowButton => _show;
        internal Button OpenButton => _open;
        internal string IdentityText => _identity.Text;

        private string HostText => _host.Text.Trim();

        /// <param name="route">Null for a direct connection.</param>
        public void SetEntry(Route route, RouterKey key, bool keepsKey)
        {
            _isFilling = true;
            _known = route;
            _mode.SelectedIndex = route == null ? 0 : route.Direction == RouteDirection.Waits ? Waits : Calls;
            if (route != null)
            {
                _host.Text = route.Host;
                // Otherwise the list shows its first entry again as soon as it becomes visible.
                _port.SelectedIndex = _port.Items.IndexOf(ToText(route.Port));
                _port.Text = ToText(route.Port);
            }

            _key.Text = key?.Text ?? "";
            _keep.Checked = keepsKey;
            _isFilling = false;
            ShowDetails();
        }

        /// <summary>What is missing or wrong, or null.</summary>
        public string FindMistake()
        {
            if (!IsRouter)
                return null;
            return !IsWaiting && HostText.Length == 0 ? AppText.Get("Route_EnterHost") :
                !IsWaiting && !Route.IsHost(HostText) ? AppText.Get("Route_WrongHost") :
                !TryGetPort(out _) ? AppText.Format("Route_WrongPort", 1, MaxPort) :
                HasKey && Key == null ? AppText.Get("Route_WrongKey") : null;
        }

        /// <param name="isBusy">Something else is running, or the dialog is about to close.</param>
        public void ShowState(RouteState state, Route route, RouteIdentity identity, bool isBusy)
        {
            var isClosed = state == RouteState.Closed || state == RouteState.Lost;
            foreach (var control in new Control[] { _mode, _host, _port, _key, _keep })
                control.Enabled = isClosed && !isBusy;
            _open.Text = AppText.Get(state == RouteState.Opening ? "Button_Cancel" : state == RouteState.Open ? "Button_CloseRoute" : IsWaiting ? "Button_Wait" : "Button_OpenRoute");
            _open.Enabled = !isBusy && (!isClosed || FindMistake() == null);
            _isIdentified = identity != null;
            _identity.Text = identity == null ? "" : identity.Kind != RouteKind.Router ? SourceNames.Describe(identity, route) : identity.Address == null
                ? AppText.Format("Route_Identity", identity.Name ?? route.Host, identity.Version ?? "?")
                : AppText.Format("Route_IdentityCalled", identity.Name ?? "?", identity.Version ?? "?", identity.Address);
            ShowKeyHint();
        }

        /// <param name="em">The height of the font.</param>
        public void ApplyTexts(int em)
        {
            foreach (var label in _labels)
            {
                label.Key.Text = AppText.Get(label.Value);
                label.Key.Margin = new Padding(0, 0, em / 2, 0);
            }

            _isFilling = true;
            var mode = _mode.SelectedIndex;
            _mode.Items[0] = AppText.Get("Route_Direct");
            _mode.Items[Calls] = AppText.Get("Route_Call");
            _mode.Items[Waits] = AppText.Get("Route_Wait");
            _mode.SelectedIndex = mode;
            _isFilling = false;
            _keep.Text = AppText.Get("Route_KeepKey");
            _key.AccessibleName = AppText.Get("Route_Key");
            _port.AccessibleName = AppText.Get("Route_Port");
            foreach (var field in new Control[] { _host, _addresses, _key })
                field.Size = new Size(14 * em, field.PreferredSize.Height);
            // As wide as the two fields below it.
            _mode.Size = new Size(19 * em, _mode.PreferredSize.Height);
            _port.Size = new Size(5 * em, _port.PreferredSize.Height);
            _open.Padding = _show.Padding = new Padding(em / 2, 0, em / 2, 0);
            _keep.MaximumSize = new Size(15 * em, 0);
            // Its lines stay free, so that nothing moves when a key is entered or the router tells its name.
            var size = new Size(26 * em, 0);
            _identity.MaximumSize = size;
            _identity.MinimumSize = new Size(0, TextRenderer.MeasureText(AppText.Get("Route_NoKey"), _identity.Font, size, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height);
            ShowKeyButton();
            ShowKeyHint();
        }

        private static Button CreateButton() => new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };

        private static string ToText(int number) => number.ToString(CultureInfo.InvariantCulture);

        private bool TryGetPort(out int port) =>
            int.TryParse(_port.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port) && Route.IsPort(port);

        /// <param name="second">Beside the field; null for the field that is always there.</param>
        private void AddField(string key, Control control, Control second)
        {
            var label = new Label { AutoSize = true, Anchor = AnchorStyles.Left };
            _labels.Add(new KeyValuePair<Label, string>(label, key));
            Controls.Add(label);
            Controls.Add(control);
            // One of the two is shown.
            if (control == _host)
                Controls.Add(_addresses);
            if (second == null)
            {
                SetColumnSpan(control, 2);
                return;
            }

            Controls.Add(second);
            _details.AddRange(new[] { label, control, second });
        }

        private void OnEdited(bool isMode)
        {
            if (_isFilling)
                return;
            if (isMode)
                ShowDetails();
            Edited?.Invoke(this, EventArgs.Empty);
        }

        private void ShowDetails()
        {
            _details.ForEach(c => c.Visible = IsRouter && (c != _host || !IsWaiting));
            _addresses.Visible = IsWaiting;
            if (IsWaiting)
                _addresses.Text = string.Join(", ", GetAddresses());
        }

        private void ShowKeyHint()
        {
            if (!_isIdentified)
                _identity.Text = HasKey ? "" : AppText.Get("Route_NoKey");
        }

        private void ShowKeyButton() => _show.Text = AppText.Get(_key.UseSystemPasswordChar ? "Button_ShowKey" : "Button_HideKey");
    }
}

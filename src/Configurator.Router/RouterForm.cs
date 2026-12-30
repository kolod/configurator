using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Configurator.App.Forms;
using Configurator.App.Localization;
using Configurator.Core.Communication;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;
using Configurator.Core.Workspaces;

namespace Configurator.Router
{
    /// <summary>The window of the router (specs/004-modbus-router/contracts/router-program.md). Nothing is open before "Start".</summary>
    internal sealed class RouterForm : LocalizedForm
    {
        private const int MaxPort = 65535;
        private const int MaxName = 100;
        private const int MaxHost = 255;

        private enum Phase { Stopped, Starting, Running, Stopping }

        /// <summary>A line of the list.</summary>
        private sealed class PortEntry
        {
            public string Port;

            /// <summary>Null if it is missing. Its name differs from <see cref="Port"/> if it was plugged in elsewhere while the router runs.</summary>
            public AdapterInfo Adapter;

            public bool IsChosen;

            public override string ToString()
            {
                if (Adapter == null)
                    return AppText.Format("Port_Missing", Port);
                // Windows adds the name of the port itself.
                var name = (Adapter.Name ?? "").Replace("(" + Adapter.Port + ")", "").Trim();
                return ((Adapter.Port == Port ? Port : AppText.Format("Port_Moved", Port, Adapter.Port)) + "  " + name).TrimEnd();
            }
        }

        private readonly RouterSettings _settings;
        private readonly Func<IReadOnlyList<AdapterInfo>> _getAdapters;
        private readonly Func<IReadOnlyList<string>> _getAddresses;
        private readonly Func<RouterSettings, RouterHost> _create;
        private readonly AdapterMemory _adapters = new AdapterMemory();
        private readonly List<PortEntry> _entries = new List<PortEntry>();

        private readonly TableLayoutPanel _layout = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 3 };
        private readonly List<KeyValuePair<Label, string>> _labels = new List<KeyValuePair<Label, string>>();
        private readonly TextBox _name = new TextBox { MaxLength = MaxName };
        private readonly ComboBox _language = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly CheckedListBox _ports = new CheckedListBox { CheckOnClick = true, HorizontalScrollbar = true, IntegralHeight = false };
        private readonly RadioButton _wait = new RadioButton { AutoSize = true, UseMnemonic = false };
        private readonly RadioButton _call = new RadioButton { AutoSize = true, UseMnemonic = false };
        private readonly TextBox _host = new TextBox { MaxLength = MaxHost };

        /// <summary>Instead of the host while the router waits; they can be copied.</summary>
        private readonly TextBox _addresses = new TextBox { ReadOnly = true };

        private readonly TextBox _port = new TextBox { MaxLength = 5 };
        private readonly TextBox _key = new TextBox { MaxLength = MaxName };
        private readonly Button _copy = CreateButton();
        private readonly Button _newKey = CreateButton();
        private readonly Label _state = CreateLabel();
        private readonly Label _line = CreateLabel();
        private readonly Label _counts = CreateLabel();
        private readonly Label _hint = CreateLabel();
        private readonly Button _start = CreateButton();
        private readonly Button _close = CreateButton();

        private Phase _phase;
        private RouterHost _router;
        private RouteFailure _failure;
        private bool _isCopyFailed;
        private bool _isFilling;

        /// <summary>The window closes as soon as the router has stopped.</summary>
        private bool _isClosing;

        /// <summary>1 while a change of the state waits to be shown.</summary>
        private int _isChangePending;

        /// <param name="settings">What was remembered, and where to keep it.</param>
        public RouterForm(RouterSettings settings, Func<IReadOnlyList<AdapterInfo>> getAdapters, Func<IReadOnlyList<string>> getAddresses, Func<RouterSettings, RouterHost> create)
        {
            (_settings, _getAdapters, _getAddresses, _create) = (settings, getAdapters, getAddresses, create);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Icon = SystemIcons.Application;
            AddRows();

            _isFilling = true;
            _name.Text = settings.Name;
            _language.Items.AddRange(AppText.Languages.Select(l => (object)l.Value).ToArray());
            _wait.Checked = settings.Direction == RouteDirection.Waits;
            _call.Checked = !_wait.Checked;
            _host.Text = settings.Host ?? "";
            _port.Text = StatusText.ToText(settings.NetworkPort);
            _key.Text = (settings.Key ?? RouterKey.Create()).Text;
            _isFilling = false;

            var present = _getAdapters();
            _entries.AddRange(settings.Ports.Select(p => new PortEntry { Port = p, IsChosen = true }));
            // Whoever has only one adapter has nothing to choose.
            if (_entries.Count == 0 && present.Count == 1)
                _entries.Add(new PortEntry { Port = present[0].Port, IsChosen = true });
            ShowPorts(present);

            _ports.ItemCheck += (sender, e) =>
            {
                if (_isFilling)
                    return;
                Choose(_entries[e.Index], e.NewValue == CheckState.Checked);
                ShowState();
            };
            _language.SelectedIndexChanged += (sender, e) =>
            {
                if (_isFilling)
                    return;
                _settings.Language = AppText.Languages[_language.SelectedIndex].Key;
                AppText.SetLanguage(_settings.Language);
            };
            _wait.CheckedChanged += (sender, e) => OnDirectionChanged();
            foreach (var field in new[] { _name, _host, _port, _key })
                field.TextChanged += (sender, e) => OnEdited();
            _copy.Click += (sender, e) => CopyKey();
            _newKey.Click += (sender, e) =>
            {
                if (Ask("NewKey_Question", "Button_NewKey"))
                    _key.Text = RouterKey.Create().Text;
            };
            _start.Click += async (sender, e) =>
            {
                if (_phase == Phase.Stopped)
                    await Start();
                else
                    await Stop();
            };
            _close.Click += (sender, e) => Close();
            DevicesChanged += (sender, e) => ShowPorts(_getAdapters());
            Activated += (sender, e) => ShowAddresses();

            ShowAddresses();
            ApplyLanguage();
            Place();
        }

        /// <summary>For tests, which answer instead of the user.</summary>
        internal Func<QuestionForm, DialogResult> ShowQuestion { get; set; }

        internal TextBox NameField => _name;
        internal ComboBox LanguageList => _language;
        internal CheckedListBox PortList => _ports;
        internal RadioButton WaitChoice => _wait;
        internal RadioButton CallChoice => _call;
        internal TextBox HostField => _host;
        internal TextBox AddressesField => _addresses;
        internal TextBox PortField => _port;
        internal TextBox KeyField => _key;
        internal Button NewKeyButton => _newKey;
        internal Button StartButton => _start;
        internal Button CloseButton => _close;
        internal string StateText => _state.Text;
        internal string LineText => _line.Text;
        internal string CountsText => _counts.Text;
        internal string HintText => _hint.Text;

        private bool IsWaiting => _wait.Checked;
        private string HostText => _host.Text.Trim();

        protected override void ApplyTexts()
        {
            Text = AppText.Get("AppName");
            foreach (var label in _labels)
            {
                label.Key.Text = AppText.Get(label.Value);
                label.Key.Margin = new Padding(0, 0, Em(0.5), 0);
            }

            foreach (var wide in new[] { _counts, _hint })
                wide.Margin = new Padding(0, Em(0.5), 0, 0);

            _isFilling = true;
            _language.SelectedIndex = AppText.Languages.ToList().FindIndex(l => l.Key == AppText.Language);
            _isFilling = false;
            _wait.Text = AppText.Get("Router_Wait");
            _call.Text = AppText.Get("Router_Call");
            _copy.Text = AppText.Get("Button_Copy");
            _newKey.Text = AppText.Get("Button_NewKey");
            _close.Text = AppText.Get("Button_Close");
            _port.AccessibleName = AppText.Get("Router_Port");
            _ports.AccessibleName = AppText.Get("Router_Ports");

            _layout.Padding = new Padding(Em(0.5));
            foreach (var field in new Control[] { _name, _host, _addresses, _key })
                field.Size = new Size(Em(18), field.PreferredSize.Height);
            _language.Size = new Size(Em(13), _language.PreferredSize.Height);
            _ports.Size = new Size(Em(18), Em(5));
            _port.Size = new Size(Em(4), _port.PreferredSize.Height);
            foreach (var button in new[] { _copy, _newKey, _start, _close })
                button.Padding = new Padding(Em(0.5), 0, Em(0.5), 0);

            // The places of all texts stay free, so that nothing moves while the router works.
            Reserve(_state, 30, 2);
            Reserve(_line, 30, 1);
            Reserve(_counts, 38, 1);
            Reserve(_hint, 38, 7);
            ShowPorts(null);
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
                _router?.Stop();
                return;
            }

            e.Cancel = true;
            _isClosing = true;
            if (_phase == Phase.Running)
                await Stop();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _router?.Dispose();
            base.Dispose(disposing);
        }

        private static Button CreateButton() => new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        private static Label CreateLabel() => new Label { AutoSize = true, UseMnemonic = false };

        private void AddRows()
        {
            AddRow("Router_Name", _name);
            AddRow("Router_Language", _language);
            AddRow("Router_Ports", _ports);
            AddRow(null, _wait);
            AddRow(null, _call);
            var address = CreatePanel(_host, _addresses, _port);
            AddRow("Router_Address", address);
            AddRow("Router_Key", CreatePanel(_key, _copy, _newKey));
            AddRow("Router_State", _state);
            AddRow("Router_Line", _line);
            foreach (var wide in new Control[] { _counts, _hint })
            {
                _layout.Controls.Add(wide);
                _layout.SetColumnSpan(wide, 2);
            }

            var buttons = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Margin = Padding.Empty, Anchor = AnchorStyles.Left | AnchorStyles.Right };
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            buttons.ColumnStyles.Add(new ColumnStyle());
            buttons.Controls.Add(_start);
            buttons.Controls.Add(_close);
            _layout.Controls.Add(buttons);
            _layout.SetColumnSpan(buttons, 2);
            _layout.ColumnCount = 2;
            Controls.Add(_layout);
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
            if (key != null)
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

        private void OnDirectionChanged()
        {
            ShowAddresses();
            OnEdited();
        }

        private void OnEdited()
        {
            // What was wrong the last time may be right now.
            (_failure, _isCopyFailed) = (null, false);
            if (!_isFilling)
                ShowState();
        }

        private void CopyKey()
        {
            _isCopyFailed = false;
            try
            {
                if (_key.Text.Length > 0)
                    Clipboard.SetDataObject(_key.Text, true, 5, 100);
            }
            catch (ExternalException)
            {
                _isCopyFailed = true;
            }

            ShowState();
        }

        private void Choose(PortEntry entry, bool isChosen)
        {
            entry.IsChosen = isChosen;
            _failure = null;
            if (isChosen && entry.Adapter != null)
                _adapters.Find(entry.Port, _entries.Where(e => e.Adapter != null).Select(e => e.Adapter).ToList());
            else
                _adapters.Forget(entry.Port);
        }

        /// <summary>Those that are present, and the chosen ones that are missing.</summary>
        /// <param name="present">Null to write the same entries again.</param>
        private void ShowPorts(IReadOnlyList<AdapterInfo> present)
        {
            if (present != null)
                FindPorts(present);
            _isFilling = true;
            _ports.BeginUpdate();
            _ports.Items.Clear();
            foreach (var entry in _entries)
                _ports.Items.Add(entry.ToString(), entry.IsChosen);
            _ports.EndUpdate();
            _isFilling = false;
            if (present != null)
                ShowState();
        }

        private void FindPorts(IReadOnlyList<AdapterInfo> present)
        {
            var chosen = _entries.Where(e => e.IsChosen).ToList();
            foreach (var entry in chosen)
                entry.Adapter = _adapters.Find(entry.Port, present);
            // While the router runs, the main program knows the port by its former name.
            foreach (var entry in chosen.Where(e => _phase == Phase.Stopped && e.Adapter != null && e.Adapter.Port != e.Port).ToList())
            {
                if (chosen.Any(e => e != entry && e.Port == entry.Adapter.Port))
                    continue;
                _adapters.Forget(entry.Port);
                entry.Port = entry.Adapter.Port;
                _adapters.Find(entry.Port, present);
            }

            _entries.Clear();
            _entries.AddRange(chosen.Concat(present.Where(a => chosen.All(e => e.Adapter != a)).Select(a => new PortEntry { Port = a.Port, Adapter = a }))
                .OrderBy(e => e.Port.Length).ThenBy(e => e.Port, StringComparer.OrdinalIgnoreCase));
        }

        private void ShowAddresses()
        {
            _addresses.Text = string.Join(", ", _getAddresses());
            _addresses.Visible = IsWaiting;
            _host.Visible = !IsWaiting;
        }

        /// <summary>What is missing or wrong, or null.</summary>
        private string FindMistake() =>
            _entries.Count == 0 ? AppText.Get("Hint_NoPorts") :
            !_entries.Any(e => e.IsChosen && e.Adapter != null) ? AppText.Get("Hint_ChoosePort") :
            !IsWaiting && !Route.IsHost(HostText) ? AppText.Get("Hint_Host") :
            !TryGetPort(out _) ? AppText.Format("Hint_Port", 1, StatusText.ToText(MaxPort)) :
            !RouterKey.TryParse(_key.Text, out _) ? AppText.Format("Hint_Key", AppText.Get("Button_NewKey")) : null;

        private bool TryGetPort(out int port) =>
            int.TryParse(_port.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port) && Route.IsPort(port);

        /// <summary>Everything that depends on the state of the router and on what is entered.</summary>
        private void ShowState()
        {
            var status = _router?.Status;
            var isStopped = _phase == Phase.Stopped;
            foreach (var control in new Control[] { _name, _ports, _wait, _call, _host, _port, _key, _newKey })
                control.Enabled = isStopped;
            var mistake = isStopped ? FindMistake() : null;
            _start.Text = AppText.Get(isStopped || _phase == Phase.Starting ? "Button_Start" : "Button_Stop");
            _start.Enabled = _phase == Phase.Running || isStopped && mistake == null;

            var isConnected = status?.State == RouterState.Connected;
            _state.Text = _phase == Phase.Starting ? AppText.Get("State_Starting") :
                _phase == Phase.Stopping ? AppText.Get("State_Stopping") :
                isStopped || status == null ? AppText.Get("State_Off") :
                isConnected ? AppText.Format("State_Connected", status.Address) : StatusText.DescribeIdle(_settings);
            _line.Text = status?.Port == null ? AppText.Get("Line_None") : status.Port + ", " + StatusText.DescribeSpeed(status.Settings);
            _counts.Text = AppText.Format("Router_Counts", status?.Requests ?? 0, status?.Answers ?? 0, status?.MissingAnswers ?? 0);
            _hint.Text = string.Join(Environment.NewLine, GetHints(status, mistake).Where(h => h != null));
        }

        private IEnumerable<string> GetHints(RouterStatus status, string mistake)
        {
            if (_isCopyFailed)
                yield return AppText.Get("Copy_Failed");
            var failure = _phase == Phase.Stopped ? _failure : status?.Failure;
            if (failure != null)
                yield return StatusText.Describe(failure, !IsWaiting);
            if (status != null)
                yield return StatusText.DescribePortFailure(status);
            if (_phase == Phase.Stopped && failure == null)
                yield return mistake ?? AppText.Format("Hint_Start", AppText.Get("Button_Start"));
            // Before the firewall asks, and as long as nobody has come through it.
            if (!IsWaiting || mistake != null || failure != null || _phase != Phase.Stopped && status?.State != RouterState.Waiting)
                yield break;
            if (_phase == Phase.Running)
                yield return AppText.Get(_addresses.TextLength == 0 ? "Hint_NoNetwork" : "Hint_Waiting");
            yield return AppText.Get("Hint_Firewall");
        }

        /// <summary>Takes over what is entered, as far as it is valid, and writes the file.</summary>
        private void Keep()
        {
            _settings.Name = _name.Text.Trim().Length == 0 ? Environment.MachineName : _name.Text.Trim();
            _settings.Ports = _entries.Where(e => e.IsChosen).Select(e => e.Port).ToList();
            _settings.Direction = IsWaiting ? RouteDirection.Waits : RouteDirection.Calls;
            _settings.Host = Route.IsHost(HostText) ? HostText : null;
            if (TryGetPort(out var port))
                _settings.NetworkPort = port;
            if (RouterKey.TryParse(_key.Text, out var key))
                _settings.Key = key;
            var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            _settings.Window = new WindowPlacement(bounds.Left, bounds.Top, bounds.Width, bounds.Height, false);
            _settings.Save();
        }

        private async Task Start()
        {
            Keep();
            (_failure, _isCopyFailed) = (null, false);
            _phase = Phase.Starting;
            ShowState();
            var router = _create(_settings);
            router.Changed += OnRouterChanged;
            _router = router;
            var isStarted = false;
            try
            {
                // Making the certificate takes a moment.
                _failure = await Task.Run(() => router.Start());
                isStarted = _failure == null;
            }
            finally
            {
                _phase = Phase.Running;
                if (!isStarted)
                    Release();
            }

            EndPhase();
        }

        /// <summary>Asks first if a main program is connected. The present request is finished, and all ports are free afterwards.</summary>
        private async Task Stop()
        {
            var router = _router;
            if (router.Status.State == RouterState.Connected && !Ask("Stop_Question", "Button_Stop", router.Status.Address))
            {
                _isClosing = false;
                return;
            }

            _phase = Phase.Stopping;
            ShowState();
            try
            {
                await Task.Run(() => router.Stop());
            }
            finally
            {
                Release();
            }

            EndPhase();
        }

        private void Release()
        {
            _router.Changed -= OnRouterChanged;
            _router.Dispose();
            _router = null;
            _phase = Phase.Stopped;
        }

        private void EndPhase()
        {
            // An adapter may have got another name meanwhile.
            ShowPorts(_getAdapters());
            if (_isClosing)
                Close();
        }

        /// <summary>On threads of the router, perhaps often.</summary>
        private void OnRouterChanged(object sender, EventArgs e)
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

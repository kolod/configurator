using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using System.Windows.Forms;
using Configurator.App.Forms;
using Configurator.App.Localization;
using Configurator.Core.Agents;
using Configurator.Core.Bridging;
using Configurator.Router;

namespace Configurator.Bridge
{
    /// <summary>The settings for an agent, to be copied or saved (FR-026, FR-027). The token is hidden until it is asked for.</summary>
    internal sealed class AgentSettingsForm : LocalizedForm
    {
        private const string Hidden = "••••••••";

        /// <summary>In the order of <see cref="AgentSettings.GetGeneral"/>, whose names are for the command line.</summary>
        private static readonly string[] GeneralNames =
            { "General_Address", "General_HeaderField", "General_HeaderValue", "General_Token", "General_Certificate", "General_Fingerprint" };

        /// <summary>A text that can be copied, with its field.</summary>
        private sealed class Part
        {
            public string Text;
            public TextBox Field;
            public Label Name;
            public Button Copy;
        }

        private readonly IAgentPortSettings _settings;
        private readonly Label _secret = CreateLabel();
        private readonly RadioButton _claudeCode = new RadioButton { AutoSize = true, UseMnemonic = false, Checked = true };
        private readonly RadioButton _general = new RadioButton { AutoSize = true, UseMnemonic = false };
        private readonly TableLayoutPanel _claudeCodePanel = CreateTable(2);
        private readonly TableLayoutPanel _generalPanel = CreateTable(3);
        private readonly Part _serverPart;
        private readonly Part _environmentPart;
        private readonly List<Part> _values;
        private readonly Button _saveServer = CreateButton();
        private readonly Button _saveEnvironment = CreateButton();
        private readonly Button _saveValues = CreateButton();
        private readonly Label _notes = CreateLabel();
        private readonly Label _result = CreateLabel();
        private readonly Button _show = CreateButton();
        private readonly Button _close = CreateButton();
        private bool _isShown;

        /// <param name="settings">Of the bridge or of the main program, complete.</param>
        public AgentSettingsForm(IAgentPortSettings settings)
        {
            _settings = settings;
            _serverPart = CreatePart(AgentSettings.CreateServerPart(settings), true);
            _environmentPart = CreatePart(AgentSettings.CreateEnvironmentPart(settings), true);
            _values = AgentSettings.GetGeneral(settings).Select(v => CreatePart(v.Value, false)).ToList();

            foreach (var (part, save) in new[] { (_serverPart, _saveServer), (_environmentPart, _saveEnvironment) })
            {
                _claudeCodePanel.Controls.Add(part.Name);
                _claudeCodePanel.SetColumnSpan(part.Name, 2);
                _claudeCodePanel.Controls.Add(part.Field);
                var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
                buttons.Controls.AddRange(new Control[] { part.Copy, save });
                _claudeCodePanel.Controls.Add(buttons);
            }

            foreach (var value in _values)
            {
                value.Name.Anchor = AnchorStyles.Left;
                _generalPanel.Controls.AddRange(new Control[] { value.Name, value.Field, value.Copy });
            }

            _generalPanel.Controls.Add(_saveValues, 2, _values.Count);

            var kinds = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
            kinds.Controls.AddRange(new Control[] { _claudeCode, _general });
            var ends = CreateTable(2);
            ends.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            ends.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            ends.ColumnStyles.Add(new ColumnStyle());
            ends.Controls.Add(_show);
            ends.Controls.Add(_close);
            var layout = CreateTable(1);
            layout.Padding = new Padding(Em(0.5));
            layout.Controls.AddRange(new Control[] { _secret, kinds, _claudeCodePanel, _generalPanel, _notes, _result, ends });
            Controls.Add(layout);
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            _close.DialogResult = DialogResult.Cancel;
            CancelButton = _close;
            ActiveControl = _close;

            foreach (var part in _values.Concat(new[] { _serverPart, _environmentPart }))
                part.Copy.Click += (sender, e) => ShowResult(SetClipboard(part.Text) ? "" : AppText.Get("Copy_Failed"));
            _saveServer.Click += (sender, e) => Save(AgentSettings.ServerFile, _serverPart.Text);
            _saveEnvironment.Click += (sender, e) => Save(AgentSettings.EnvironmentFile, _environmentPart.Text);
            _saveValues.Click += (sender, e) => Save("", string.Concat(AgentSettings.GetGeneral(settings).Select(v => v.Key + ": " + v.Value + Environment.NewLine)));
            _claudeCode.CheckedChanged += (sender, e) => ShowKind();
            _show.Click += (sender, e) =>
            {
                _isShown = !_isShown;
                ShowParts();
            };
            ApplyLanguage();
        }

        /// <summary>For tests, which answer instead of the user.</summary>
        internal Func<QuestionForm, DialogResult> ShowQuestion { get; set; }

        /// <summary>For tests: gives the path for a proposed name, or null.</summary>
        internal Func<string, string> ChoosePath { get; set; }

        internal Func<string, bool> SetClipboard { get; set; } = ClipboardText.TrySet;

        internal RadioButton GeneralChoice => _general;
        internal Button ShowButton => _show;
        internal TextBox ServerField => _serverPart.Field;
        internal TextBox EnvironmentField => _environmentPart.Field;
        internal IReadOnlyList<TextBox> ValueFields => _values.Select(v => v.Field).ToList();
        internal Button CopyServerButton => _serverPart.Copy;
        internal Button CopyEnvironmentButton => _environmentPart.Copy;
        internal IReadOnlyList<Button> CopyValueButtons => _values.Select(v => v.Copy).ToList();
        internal Button SaveServerButton => _saveServer;
        internal Button SaveEnvironmentButton => _saveEnvironment;
        internal Button SaveValuesButton => _saveValues;
        internal string SecretText => _secret.Text;
        internal string ResultText => _result.Text;

        protected override void ApplyTexts()
        {
            Text = AppText.Get("Agent_Title");
            _secret.Text = AppText.Get("Agent_Secret");
            _claudeCode.Text = AppText.Get("Kind_ClaudeCode");
            _general.Text = AppText.Get("Kind_General");
            _serverPart.Name.Text = AppText.Format("Agent_ServerPart", AgentSettings.ServerFile);
            _environmentPart.Name.Text = AppText.Format("Agent_EnvironmentPart", AgentSettings.EnvironmentFile);
            for (var i = 0; i < _values.Count; i++)
                _values[i].Name.Text = AppText.Get(GeneralNames[i]);
            foreach (var part in _values.Concat(new[] { _serverPart, _environmentPart }))
            {
                part.Copy.Text = AppText.Get("Button_Copy");
                part.Copy.AccessibleName = part.Field.AccessibleName = part.Name.Text;
            }

            _saveServer.Text = _saveEnvironment.Text = _saveValues.Text = AppText.Get("Button_Save");
            _close.Text = AppText.Get("Button_Close");
            foreach (var button in _values.Select(v => v.Copy).Concat(new[] { _serverPart.Copy, _environmentPart.Copy, _saveServer, _saveEnvironment, _saveValues, _show, _close }))
                button.Padding = new Padding(Em(0.5), 0, Em(0.5), 0);

            // Low enough for enlarged text; the longer part can be scrolled.
            _serverPart.Field.Size = new Size(Em(34), Em(8));
            _environmentPart.Field.Size = new Size(Em(34), Em(5.5));
            foreach (var value in _values)
                value.Field.Size = new Size(Em(26), value.Field.PreferredSize.Height);
            foreach (var wide in new[] { _secret, _notes, _result })
            {
                wide.MaximumSize = new Size(Em(42), 0);
                wide.MinimumSize = new Size(Em(42), 0);
                wide.Margin = new Padding(Em(0.25));
            }

            _result.MinimumSize = new Size(Em(42), Font.Height);
            ShowKind();
            ShowParts();
        }

        private static Button CreateButton() => new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        private static Label CreateLabel() => new Label { AutoSize = true, UseMnemonic = false };
        private static TableLayoutPanel CreateTable(int columns) =>
            new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = columns, Margin = Padding.Empty };

        private static Part CreatePart(string text, bool isLong) => new Part
            { Text = text, Field = new TextBox { ReadOnly = true, Multiline = isLong, ScrollBars = isLong ? ScrollBars.Vertical : ScrollBars.None, BackColor = SystemColors.Window }, Name = CreateLabel(), Copy = CreateButton() };

        private void ShowKind()
        {
            _claudeCodePanel.Visible = _claudeCode.Checked;
            _generalPanel.Visible = !_claudeCode.Checked;
            _notes.Text = _claudeCode.Checked ? AppText.Format("Agent_Notes", Path.GetFileName(_settings.CertificatePath)) : AppText.Get("Agent_NotesGeneral");
            ShowResult("");
        }

        private void ShowParts()
        {
            foreach (var part in _values.Concat(new[] { _serverPart, _environmentPart }))
                part.Field.Text = _isShown ? part.Text : part.Text.Replace(_settings.Token.Text, Hidden);
            _show.Text = AppText.Get(_isShown ? "Button_Hide" : "Button_Show");
        }

        private void ShowResult(string text) => _result.Text = text;

        private void Save(string name, string text)
        {
            ShowResult("");
            var path = ChoosePath == null ? AskPath(name) : ChoosePath(name);
            // The other settings of an agent are often in the same file.
            if (path == null || File.Exists(path) && !Ask("Save_Question", "Button_Replace", path))
                return;
            try
            {
                File.WriteAllText(path, text, new UTF8Encoding(false));
                ShowResult(AppText.Format("Save_Done", path));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is SecurityException || e is NotSupportedException || e is ArgumentException)
            {
                ShowResult(AppText.Format("Save_Failed", path));
            }
        }

        private string AskPath(string name)
        {
            // The question about a file that exists says more than that of Windows.
            using (var dialog = new SaveFileDialog { FileName = name, OverwritePrompt = false })
                return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
        }

        private bool Ask(string question, string accept, params object[] arguments)
        {
            using (var dialog = new QuestionForm(question, accept, arguments))
                return (ShowQuestion?.Invoke(dialog) ?? dialog.ShowDialog(this)) == DialogResult.OK;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Configurator.App.Localization;
using Configurator.Core.Workspaces;

namespace Configurator.App.Forms
{
    /// <summary>What the user chose for saving.</summary>
    internal sealed class SaveChoice
    {
        public SaveChoice(SaveTarget target, string path = null, string comment = null, bool includesSecrets = false)
        {
            Target = target;
            Path = path;
            Comment = comment;
            IncludesSecrets = includesSecrets;
        }

        public SaveTarget Target { get; }

        /// <summary>Of a new file; null if it has still to be chosen.</summary>
        public string Path { get; }

        public string Comment { get; }
        public bool IncludesSecrets { get; }
    }

    /// <summary>Where to save, with a comment and the consent for secret values (FR-003, FR-025).</summary>
    internal sealed class SaveDialog : LocalizedForm
    {
        private const int MaxComment = 500;

        private readonly SaveOffer _offer;
        private readonly string _path;

        private readonly TableLayoutPanel _layout = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1 };
        private readonly Dictionary<SaveTarget, RadioButton> _targets = new Dictionary<SaveTarget, RadioButton>();
        private readonly Label _commentLabel = new Label { AutoSize = true };
        private readonly TextBox _comment = new TextBox { MaxLength = MaxComment };
        private readonly CheckBox _secrets = new CheckBox { AutoSize = true };
        private readonly Label _hint = new Label { AutoSize = true, UseMnemonic = false };
        private readonly Button _accept = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, DialogResult = DialogResult.OK };
        private readonly Button _cancel = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, DialogResult = DialogResult.Cancel };

        /// <param name="start">What was chosen before, or null.</param>
        public SaveDialog(SaveOffer offer, SaveChoice start)
        {
            _offer = offer;
            _path = start?.Path;
            foreach (var target in offer.Targets)
            {
                var button = new RadioButton { AutoSize = true, UseMnemonic = false };
                button.CheckedChanged += (sender, e) => ShowHint();
                _targets.Add(target, button);
                _layout.Controls.Add(button);
            }

            var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            buttons.Controls.AddRange(new Control[] { _cancel, _accept });
            _layout.Controls.AddRange(new Control[] { _commentLabel, _comment, _secrets, _hint, buttons });
            Controls.Add(_layout);

            _targets[start != null && _targets.ContainsKey(start.Target) ? start.Target : offer.Targets[0]].Checked = true;
            _comment.Text = start?.Comment ?? "";
            _secrets.Visible = offer.HasSecrets;
            // The consent is for one saving, so it is kept only while this one is repeated.
            _secrets.Checked = start?.IncludesSecrets == true;
            _secrets.CheckedChanged += (sender, e) => ShowHint();

            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AcceptButton = _accept;
            CancelButton = _cancel;
            ApplyLanguage();
        }

        public SaveChoice Choice => new SaveChoice(Target, Target == SaveTarget.NewFile ? _path : null, _comment.Text, _secrets.Visible && _secrets.Checked);

        internal IReadOnlyDictionary<SaveTarget, RadioButton> Targets => _targets;
        internal TextBox Comment => _comment;
        internal CheckBox Secrets => _secrets;
        internal string HintText => _hint.Text;

        private SaveTarget Target => _targets.Single(t => t.Value.Checked).Key;

        protected override void ApplyTexts()
        {
            Text = AppText.Get("Save_Title");
            foreach (var target in _targets)
                target.Value.Text = target.Key == SaveTarget.NewFile && _path != null ? AppText.Format("Save_File", Path.GetFileName(_path)) : AppText.Get(target.Key);
            _commentLabel.Text = AppText.Get("Save_Comment");
            _secrets.Text = AppText.Get("Save_Secrets");
            _accept.Text = AppText.Get("Unsaved_Save");
            _cancel.Text = AppText.Get("Button_Cancel");

            _layout.Padding = new Padding(Em(0.5));
            _accept.Padding = _cancel.Padding = new Padding(Em(0.5), 0, Em(0.5), 0);
            _comment.Width = Em(28);
            _commentLabel.Margin = new Padding(Em(0.25), Em(0.5), 0, 0);
            _hint.MaximumSize = new Size(Em(28), 0);
            _hint.Margin = new Padding(Em(0.25));
            ShowHint();
        }

        private void ShowHint()
        {
            // While the buttons are switched there is a moment without a choice.
            if (_targets.Count(t => t.Value.Checked) != 1)
                return;
            var isLost = Target == SaveTarget.UpdateLast && _offer.GetLostSecrets(Choice.IncludesSecrets).Count > 0;
            var hint = isLost ? AppText.Get("Save_SecretsLost") : _offer.HasSecrets && !_secrets.Checked ? AppText.Get("Save_WithoutSecrets") : "";
            var unknown = _offer.LeftOut.Count == 0 ? "" : AppText.Format("Save_Unknown", string.Join(", ", _offer.LeftOut));
            var measured = _offer.MissingMeasured.Count == 0 ? "" : AppText.Format("Save_MissingMeasured", _offer.MissingMeasured.Count);
            _hint.Text = string.Join(Environment.NewLine, new[] { hint, measured, unknown }.Where(t => t.Length > 0));
        }
    }
}

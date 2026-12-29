using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Configurator.App.Controls;
using Configurator.App.Localization;
using Configurator.Core.Archives;
using Configurator.Core.Workspaces;

namespace Configurator.App.Forms
{
    /// <summary>The two sides of a comparison (FR-026).</summary>
    internal sealed class CompareDialog : LocalizedForm
    {
        private readonly ComparisonOffer _offer;
        private readonly Func<IWin32Window, Task<ParameterArchive>> _openOther;
        private ParameterArchive _other;
        private IReadOnlyList<ComparisonSource> _sources;
        private bool _isFilling;

        private readonly TableLayoutPanel _layout = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1 };
        private readonly Label _firstLabel = new Label { AutoSize = true };
        private readonly ComboBox _first = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly Label _secondLabel = new Label { AutoSize = true };
        private readonly ComboBox _second = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly Label _hint = new Label { AutoSize = true, UseMnemonic = false };
        private readonly Button _file = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        private readonly Button _accept = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, DialogResult = DialogResult.OK };
        private readonly Button _cancel = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, DialogResult = DialogResult.Cancel };

        /// <param name="openOther">Lets the user choose a second file and gives it, or null; tells about problems itself.</param>
        public CompareDialog(ComparisonOffer offer, Func<IWin32Window, Task<ParameterArchive>> openOther)
        {
            _offer = offer;
            _openOther = openOther;
            _other = offer.Other;
            var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            buttons.Controls.AddRange(new Control[] { _cancel, _accept });
            _layout.Controls.AddRange(new Control[] { _firstLabel, _first, _secondLabel, _second, _file, _hint, buttons });
            Controls.Add(_layout);

            _first.SelectedIndexChanged += (sender, e) => ShowState();
            _second.SelectedIndexChanged += (sender, e) => ShowState();
            _file.Click += async (sender, e) => await AddFile();
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AcceptButton = _accept;
            CancelButton = _cancel;
            _sources = offer.GetSources(_other);
            ApplyLanguage();
            Choose(offer.First, offer.Second);
        }

        /// <summary>Null while nothing is chosen.</summary>
        public ComparisonSource First => _first.SelectedIndex < 0 ? null : _sources[_first.SelectedIndex];

        /// <summary>Null while nothing is chosen.</summary>
        public ComparisonSource Second => _second.SelectedIndex < 0 ? null : _sources[_second.SelectedIndex];

        internal ComboBox FirstList => _first;
        internal ComboBox SecondList => _second;
        internal Button Accept => _accept;
        internal string HintText => _hint.Text;

        /// <summary>The last version of the second file is then the second side.</summary>
        internal async Task AddFile()
        {
            _layout.Enabled = false;
            var other = await _openOther(this);
            if (IsDisposed)
                return;
            _layout.Enabled = true;
            if (other == null)
                return;
            _other = other;
            var first = First;
            _sources = _offer.GetSources(other);
            Fill();
            // The first side may have been a version of the second file before.
            Choose(_sources.Any(s => s.IsSame(first)) ? first : _offer.First, _sources.First(s => s.File == other));
        }

        protected override void ApplyTexts()
        {
            Text = AppText.Get("Compare_Title");
            _firstLabel.Text = AppText.Get("Compare_First");
            _secondLabel.Text = AppText.Get("Compare_Second");
            _file.Text = AppText.Get("Compare_File");
            _accept.Text = AppText.Get("Compare_Accept");
            _cancel.Text = AppText.Get("Button_Cancel");
            _layout.Padding = new Padding(Em(0.5));
            _file.Padding = _accept.Padding = _cancel.Padding = new Padding(Em(0.5), 0, Em(0.5), 0);
            // The height too: a list grows with the font by itself, but without telling the panel around it.
            _first.Size = _second.Size = new Size(Em(32), _first.PreferredSize.Height);
            _firstLabel.Margin = _secondLabel.Margin = _hint.Margin = new Padding(Em(0.25), Em(0.5), 0, 0);
            _hint.MaximumSize = new Size(Em(32), 0);
            var (first, second) = (First, Second);
            Fill();
            Choose(first, second);
        }

        private void Fill()
        {
            var texts = _sources.Select(s => SourceNames.Describe(s, _offer.File)).ToArray<object>();
            var width = texts.Max(t => TextRenderer.MeasureText((string)t, Font).Width) + SystemInformation.VerticalScrollBarWidth + Em(0.5);
            _isFilling = true;
            foreach (var list in new[] { _first, _second })
            {
                list.Items.Clear();
                list.Items.AddRange(texts);
                list.DropDownWidth = Math.Max(list.Width, Math.Min(Screen.FromControl(this).WorkingArea.Width / 2, width));
            }

            _isFilling = false;
        }

        private void Choose(ComparisonSource first, ComparisonSource second)
        {
            var sources = _sources.ToList();
            _isFilling = true;
            _first.SelectedIndex = first == null ? -1 : sources.FindIndex(first.IsSame);
            _second.SelectedIndex = second == null ? -1 : sources.FindIndex(second.IsSame);
            _isFilling = false;
            ShowState();
        }

        private void ShowState()
        {
            if (_isFilling)
                return;
            var isSame = First != null && First.IsSame(Second);
            _accept.Enabled = First != null && Second != null && !isSame;
            _hint.Text = isSame ? AppText.Get("Compare_Same") :
                _offer.HasOtherDescription(First) || _offer.HasOtherDescription(Second) ? AppText.Get("Compare_OtherDescription") : "";
        }
    }
}

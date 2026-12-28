using System;
using System.Linq;
using System.Windows.Forms;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;

namespace Configurator.App.Controls
{
    /// <summary>
    /// The list of the options of a parameter. If it only has some special values, a number can be entered as well.
    /// </summary>
    internal sealed class OptionEditor : DataGridViewComboBoxEditingControl
    {
        private EntryOffer _offer;

        /// <summary>What was chosen from the list, or null.</summary>
        public RawValue Chosen
        {
            get
            {
                var index = DropDownStyle == ComboBoxStyle.DropDownList ? SelectedIndex : _offer.Choices.ToList().FindIndex(c => c.Text == Text);
                return index < 0 ? null : _offer.Choices[index].Value;
            }
        }

        public void Start(EntryOffer offer)
        {
            _offer = offer;
            DropDownStyle = offer.IsTextPossible ? ComboBoxStyle.DropDown : ComboBoxStyle.DropDownList;
            Items.Clear();
            Items.AddRange(offer.Choices.Select(c => (object)c.Text).ToArray());
            SelectedIndex = offer.Chosen;
            if (offer.IsTextPossible)
            {
                Text = offer.Text;
                SelectAll();
            }

            DropDownWidth = Math.Max(Width, Items.Cast<string>().Max(t => TextRenderer.MeasureText(t, Font).Width) + SystemInformation.VerticalScrollBarWidth);
        }

        /// <summary>Chooses the first option that begins with a letter.</summary>
        public void Find(string text)
        {
            var index = FindString(text);
            if (index >= 0)
                SelectedIndex = index;
        }

        public override bool EditingControlWantsInputKey(Keys keyData, bool dataGridViewWantsInputKey)
        {
            switch (keyData & Keys.KeyCode)
            {
                // Within the text, as in a text box.
                case Keys.Left:
                case Keys.Right:
                case Keys.Home:
                case Keys.End:
                case Keys.Delete:
                case Keys.PageUp:
                case Keys.PageDown:
                    return true;
                default:
                    return base.EditingControlWantsInputKey(keyData, dataGridViewWantsInputKey);
            }
        }
    }
}

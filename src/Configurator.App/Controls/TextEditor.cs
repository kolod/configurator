using System;
using System.Windows.Forms;
using Configurator.Core.Workspaces;

namespace Configurator.App.Controls
{
    /// <summary>The text box of the table. The grid uses one for all rows, so nothing of a secret may stay in it.</summary>
    internal sealed class TextEditor : DataGridViewTextBoxEditingControl
    {
        private bool _isForgetting;

        public void Start(EntryOffer offer)
        {
            // First, so that a secret is never shown.
            UseSystemPasswordChar = offer.IsSecret;
            Text = offer.Text;
            SelectAll();
        }

        public void Forget()
        {
            _isForgetting = true;
            Text = "";
            ClearUndo();
            UseSystemPasswordChar = false;
            _isForgetting = false;
        }

        /// <summary>The grid must not take it for an entry when the text is removed.</summary>
        protected override void OnTextChanged(EventArgs e)
        {
            if (!_isForgetting)
                base.OnTextChanged(e);
        }
    }
}

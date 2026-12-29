using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Configurator.App.Localization;
using Configurator.Core.Problems;
using Configurator.Core.Workspaces;

namespace Configurator.App.Forms
{
    /// <summary>Which device will be connected, when no file tells it (FR-015).</summary>
    internal sealed class ChooseDescriptionDialog : LocalizedForm
    {
        private static readonly string[] ColumnKeys = { "Column_Name", "Description_Manufacturer", "Description_Revision", "Description_Verified", "Description_Place" };

        private readonly Func<IWin32Window, string> _chooseFile;
        private readonly List<DescriptionEntry> _entries;

        private readonly Label _heading = new Label { AutoSize = true, Dock = DockStyle.Fill, UseMnemonic = false };
        private readonly ListView _list = new ListView { View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, Dock = DockStyle.Fill };
        private readonly TextBox _problems = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BackColor = SystemColors.Window };
        private readonly Button _other = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        private readonly Button _accept = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, DialogResult = DialogResult.OK };
        private readonly Button _cancel = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, DialogResult = DialogResult.Cancel };

        /// <param name="chooseFile">Gives the path of a further description, or null.</param>
        public ChooseDescriptionDialog(IEnumerable<DescriptionEntry> entries, Func<IWin32Window, string> chooseFile)
        {
            _entries = entries.ToList();
            _chooseFile = chooseFile;
            foreach (var _ in ColumnKeys)
                _list.Columns.Add("");
            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            buttons.Controls.AddRange(new Control[] { _cancel, _accept, _other });
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(Em(0.5)) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 65));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 35));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(_heading, 0, 0);
            layout.Controls.Add(_list, 0, 1);
            layout.Controls.Add(_problems, 0, 2);
            layout.Controls.Add(buttons, 0, 3);
            Controls.Add(layout);

            _list.SelectedIndexChanged += (sender, e) => ShowChosen();
            _list.ItemActivate += (sender, e) =>
            {
                if (_accept.Enabled)
                    DialogResult = DialogResult.OK;
            };
            _other.Click += (sender, e) => AddFile();
            AcceptButton = _accept;
            CancelButton = _cancel;
            ClientSize = new Size(Em(48), Em(26));
            MinimumSize = new Size(Em(30), Em(18));
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ApplyLanguage();
            Select(_entries.FindIndex(e => e.Description != null));
        }

        /// <summary>The chosen description that can be used, or null.</summary>
        public DescriptionEntry Chosen
        {
            get
            {
                var entry = Selected;
                return entry?.Description == null ? null : entry;
            }
        }

        internal ListView List => _list;
        internal Button Accept => _accept;
        internal string ProblemsText => _problems.Text;
        internal string HeadingText => _heading.Text;

        private DescriptionEntry Selected => _list.SelectedIndices.Count == 0 ? null : _entries[_list.SelectedIndices[0]];

        /// <summary>A file of the user; it is listed also if it cannot be used, with its problems.</summary>
        internal void AddFile()
        {
            var path = _chooseFile(this);
            if (path == null)
                return;
            _entries.Add(DescriptionCatalog.Read(path));
            Fill();
            Select(_entries.Count - 1);
        }

        protected override void ApplyTexts()
        {
            Text = AppText.Get("Description_Title");
            _other.Text = AppText.Get("Description_Other");
            _accept.Text = AppText.Get("Button_Next");
            _cancel.Text = AppText.Get("Button_Cancel");
            _other.Padding = _accept.Padding = _cancel.Padding = new Padding(Em(0.5), 0, Em(0.5), 0);
            _heading.Margin = _list.Margin = _problems.Margin = new Padding(Em(0.25));
            _list.Font = Font;
            var selected = _list.SelectedIndices.Count == 0 ? -1 : _list.SelectedIndices[0];
            Fill();
            Select(selected);
        }

        private void Fill()
        {
            _heading.Text = AppText.Get(_entries.Count == 0 ? "Description_None" : "Description_Heading");
            _list.BeginUpdate();
            _list.Items.Clear();
            _list.Items.AddRange(_entries.Select(e => new ListViewItem(Describe(e))).ToArray());
            for (var i = 0; i < ColumnKeys.Length; i++)
            {
                _list.Columns[i].Text = AppText.Get(ColumnKeys[i]);
                var texts = _entries.Select(e => Describe(e)[i]).Concat(new[] { _list.Columns[i].Text });
                _list.Columns[i].Width = Math.Min(Em(20), texts.Max(t => TextRenderer.MeasureText(t, Font).Width) + Em(1));
            }

            _list.EndUpdate();
            ShowChosen();
        }

        private static string[] Describe(DescriptionEntry entry)
        {
            var device = entry.Description?.Device;
            var place = entry.Place == DescriptionPlace.Shipped ? AppText.Get(entry.Place) : entry.Name;
            return device == null
                ? new[] { entry.Name.Split('\\', '/').Last(), "", "", AppText.Get("Description_Damaged"), place }
                : new[] { device.Name.Get(AppText.Language), device.Manufacturer, device.Revision.ToString(), AppText.Get(device.IsVerified ? "Description_IsVerified" : "Description_IsNotVerified"), place };
        }

        private void Select(int index)
        {
            if (index < 0)
                return;
            _list.Items[index].Selected = true;
            _list.Items[index].Focused = true;
            // Without a window the list tells about the choice only later.
            ShowChosen();
        }

        private void ShowChosen()
        {
            var entry = Selected;
            _accept.Enabled = Chosen != null;
            _problems.Text = entry == null ? "" : entry.Error?.Message ??
                string.Join(Environment.NewLine, entry.Problems.Select(p => ProblemText.Format(p, AppText.Language)));
        }
    }
}

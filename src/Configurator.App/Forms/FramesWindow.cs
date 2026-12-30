using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Configurator.App.Controls;
using Configurator.App.Localization;
using Configurator.Core.Communication;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;

namespace Configurator.App.Forms
{
    /// <summary>What was exchanged with the device, for finding the cause of problems (FR-020). It does not block the program.</summary>
    internal sealed class FramesWindow : LocalizedForm
    {
        private const int RefreshMs = 300;
        private const string TimeFormat = "HH:mm:ss.fff";

        private readonly Func<FrameRecord> _getRecord;
        private readonly Func<AdapterInfo> _getAdapter;
        private readonly ListView _list = new ListView { View = View.Details, VirtualMode = true, FullRowSelect = true, HideSelection = false, Dock = DockStyle.Fill };
        private readonly Label _remark = new Label { AutoSize = true, UseMnemonic = false, Dock = DockStyle.Fill };
        private readonly Button _copy = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        private readonly Button _close = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        private readonly Timer _timer = new Timer { Interval = RefreshMs };
        private IReadOnlyList<ExchangedFrame> _frames = new ExchangedFrame[0];

        /// <param name="getRecord">The present record, or null.</param>
        /// <param name="getAdapter">That of the present connection, or null.</param>
        public FramesWindow(Func<FrameRecord> getRecord, Func<AdapterInfo> getAdapter)
        {
            _getRecord = getRecord;
            _getAdapter = getAdapter;
            for (var i = 0; i < 3; i++)
                _list.Columns.Add("");
            _list.RetrieveVirtualItem += (sender, e) => e.Item = new ListViewItem(Describe(_frames[e.ItemIndex]));
            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            buttons.Controls.AddRange(new Control[] { _close, _copy });
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(Em(0.5)) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(_remark, 0, 0);
            layout.Controls.Add(_list, 0, 1);
            layout.Controls.Add(buttons, 0, 2);
            Controls.Add(layout);

            _copy.Click += (sender, e) => Copy();
            _close.Click += (sender, e) => Close();
            _timer.Tick += (sender, e) => ShowNew();
            CancelButton = _close;
            ClientSize = new Size(Em(45), Em(25));
            MinimumSize = new Size(Em(25), Em(15));
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ApplyLanguage();
            ShowNew();
            _timer.Start();
        }

        internal ListView List => _list;
        internal Label Remark => _remark;

        /// <summary>The chosen frames, or all of them if none or one is chosen.</summary>
        internal string GetText()
        {
            var chosen = _list.SelectedIndices.Cast<int>().ToList();
            var frames = chosen.Count > 1 ? chosen.Select(i => _frames[i]) : _frames;
            return string.Join(Environment.NewLine, frames.Select(f => string.Join("\t", Describe(f))));
        }

        /// <summary>Takes over what has come since the last time.</summary>
        internal void ShowNew()
        {
            ShowTitle();
            var frames = _getRecord()?.GetFrames() ?? new ExchangedFrame[0];
            // The oldest ones are dropped from a full record, so the number alone does not tell.
            if (frames.Count == _frames.Count && frames.LastOrDefault() == _frames.LastOrDefault())
                return;
            var isAtEnd = _frames.Count == 0 || _list.IsHandleCreated && _list.ClientRectangle.Contains(_list.GetItemRect(_frames.Count - 1).Location);
            _frames = frames;
            _list.VirtualListSize = frames.Count;
            _list.Invalidate();
            if (isAtEnd && frames.Count > 0)
                _list.EnsureVisible(frames.Count - 1);
        }

        protected override void ApplyTexts()
        {
            ShowTitle();
            _list.Font = Font;
            _remark.Text = AppText.Get("Frames_Translated");
            _remark.Margin = new Padding(Em(0.25));
            _list.Columns[0].Text = AppText.Get("Frames_Time");
            _list.Columns[1].Text = AppText.Get("Frames_Direction");
            _list.Columns[2].Text = AppText.Get("Frames_Bytes");
            _copy.Text = AppText.Get("Button_Copy");
            _close.Text = AppText.Get("Button_Close");
            _copy.Padding = _close.Padding = new Padding(Em(0.5), 0, Em(0.5), 0);
            _list.Columns[0].Width = Measure(_list.Columns[0].Text, DateTime.Today.ToString(TimeFormat));
            _list.Columns[1].Width = Measure(_list.Columns[1].Text, AppText.Get("Frames_Sent"), AppText.Get("Frames_Received"));
            _list.Columns[2].Width = Em(40);
            _list.Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _timer.Dispose();
            base.Dispose(disposing);
        }

        private void ShowTitle()
        {
            var adapter = _getAdapter();
            var title = AppText.Get("Frames_Title") + (adapter == null ? "" : " – " + SourceNames.GetPort(adapter));
            if (title != Text)
                Text = title;
            _remark.Visible = adapter?.Route?.Kind == RouteKind.Translating;
        }

        private int Measure(params string[] texts) => texts.Max(t => TextRenderer.MeasureText(t, Font).Width) + Em(1);

        private static string[] Describe(ExchangedFrame frame) => new[]
        {
            frame.Time.ToString(TimeFormat), AppText.Get(frame.IsSent ? "Frames_Sent" : "Frames_Received"), frame.ToString().Substring(2)
        };

        private void Copy()
        {
            var text = GetText();
            if (text.Length == 0)
                return;
            try
            {
                Clipboard.SetDataObject(text, true, 5, 100);
            }
            catch (ExternalException)
            {
                MessageBox.Show(this, AppText.Get("Copy_Failed"), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}

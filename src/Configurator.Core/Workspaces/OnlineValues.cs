using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Values;

namespace Configurator.Core.Workspaces
{
    /// <summary>What is known about the values of the connected device. Used only on the thread of the window.</summary>
    internal sealed class OnlineValues : IRowSource
    {
        private readonly Dictionary<ItemKey, RawValue> _values = new Dictionary<ItemKey, RawValue>();
        private readonly Dictionary<ItemKey, UnreadReason> _unread = new Dictionary<ItemKey, UnreadReason>();

        /// <summary>Read, with or without success, since the connection was made or reading again was asked for.</summary>
        private readonly HashSet<ItemKey> _isRead = new HashSet<ItemKey>();

        private readonly HashSet<ItemKey> _old = new HashSet<ItemKey>();

        /// <summary>
        /// Changed singly in the device and not loaded since, in the order of the changes. Without write-only items, because
        /// loading cannot save them.
        /// </summary>
        private readonly List<Item> _changed = new List<Item>();

        /// <summary>What became of the last single change of an item, until it is read again by a command.</summary>
        private readonly Dictionary<ItemKey, ChangeReport> _reports = new Dictionary<ItemKey, ChangeReport>();

        private HashSet<ItemKey> _visible = new HashSet<ItemKey>();
        private bool _isConnected;

        /// <summary>The rows to read, from top to bottom.</summary>
        public IReadOnlyList<ItemKey> Visible { get; private set; } = new ItemKey[0];

        public IReadOnlyList<Item> Changed => _changed;

        public IReadOnlyDictionary<ItemKey, RawValue> Known => _values;
        public IReadOnlyDictionary<ItemKey, UnreadReason> Unread => _unread;

        /// <summary>Of the last single change of the item, or null.</summary>
        public ChangeReport FindReport(ItemKey key) => _reports.TryGetValue(key, out var report) ? report : null;

        public RawValue Find(ItemKey key) => _values.TryGetValue(key, out var value) ? value : null;
        public UnreadReason? FindUnread(ItemKey key) => _unread.TryGetValue(key, out var reason) ? reason : (UnreadReason?)null;
        public bool IsWaiting(ItemKey key) => _isConnected && _visible.Contains(key) && !_isRead.Contains(key);
        public bool IsOld(ItemKey key) => _old.Contains(key);
        public bool IsEdited(ItemKey key) => false;
        public bool IsUnread(ItemKey key) => !_values.ContainsKey(key) || IsWaiting(key);

        /// <summary>It was read, with or without success, and not asked for again since.</summary>
        public bool IsRead(ItemKey key) => _isRead.Contains(key);

        public void SetVisible(IReadOnlyList<ItemKey> keys)
        {
            Visible = keys;
            _visible = new HashSet<ItemKey>(keys);
        }

        /// <summary>Everything has to be read again; values that are known already stay, marked as old.</summary>
        /// <param name="isOtherDevice">They belong to another device and are forgotten.</param>
        public void Connect(bool isOtherDevice)
        {
            if (isOtherDevice)
            {
                _values.Clear();
                _old.Clear();
                _changed.Clear();
                _reports.Clear();
            }

            _unread.Clear();
            _isRead.Clear();
            _isConnected = true;
        }

        public void Lose()
        {
            _isConnected = false;
            _old.UnionWith(_values.Keys);
        }

        public void Set(ItemValues read) => Set(read.Values, read.Unread);

        public void Set(IReadOnlyDictionary<ItemKey, RawValue> values, IReadOnlyDictionary<ItemKey, UnreadReason> unread)
        {
            foreach (var value in values)
            {
                _values[value.Key] = value.Value;
                _unread.Remove(value.Key);
            }

            foreach (var reason in unread)
            {
                _unread[reason.Key] = reason.Value;
                _values.Remove(reason.Key);
            }

            foreach (var key in values.Keys.Concat(unread.Keys))
            {
                _isRead.Add(key);
                _old.Remove(key);
            }
        }

        /// <summary>One value was written, or not. What depends on it has to be read again (FR-017).</summary>
        /// <param name="depending">With the item itself.</param>
        public void ApplyChange(ChangeReport report, IEnumerable<Item> depending)
        {
            var result = report.Results.Single();
            var item = result.Write.Item;
            _reports[item.Key] = report;
            var isUnchanged = result.State == WriteState.NotAttempted || result.State == WriteState.Refused ||
                              result.ReadBack != null && result.ReadBack.Equals(result.Write.Present);
            if (!isUnchanged && item.Access != Access.Write && !_changed.Contains(item))
                _changed.Add(item);
            if (result.ReadBack != null)
                _values[item.Key] = result.ReadBack;
            else if (!isUnchanged)
                _values.Remove(item.Key);
            foreach (var key in depending.Select(i => i.Key))
            {
                _isRead.Remove(key);
                _unread.Remove(key);
            }
        }

        /// <summary>The values were loaded from the device, so they are no longer known only here.</summary>
        /// <param name="version">Null for all.</param>
        public void ForgetChanged(ValueVersion version = null) => _changed.RemoveAll(i => version == null || version.Find(i.Key) != null);

        /// <summary>
        /// The device was written to, so everything has to be read again. Until then a written item has the value that
        /// was read back, or none.
        /// </summary>
        public void ForgetAfter(ChangeReport report)
        {
            _isRead.Clear();
            _unread.Clear();
            _reports.Clear();
            // These are those of the file now.
            if (report.IsCompared)
                _changed.RemoveAll(i => report.Plan.Compared.Contains(i) && report.Differences.All(d => d.Item != i));
            foreach (var result in report.Results.Where(r => r.State != WriteState.NotAttempted))
            {
                _old.Remove(result.Write.Item.Key);
                if (result.ReadBack != null)
                    _values[result.Write.Item.Key] = result.ReadBack;
                else
                    _values.Remove(result.Write.Item.Key);
            }
        }

        /// <summary>The same after changes of an agent. They are not in the version that is shown, so they are only in the device (FR-038 of feature 003).</summary>
        public void ForgetAfterProposal(ChangeReport report)
        {
            ForgetAfter(report);
            foreach (var result in report.Results.Where(r => r.State != WriteState.NotAttempted && r.State != WriteState.Refused))
                if (!Equals(result.ReadBack, result.Write.Present) && result.Write.Item.Access != Access.Write && !_changed.Contains(result.Write.Item))
                    _changed.Add(result.Write.Item);
        }

        /// <summary>The visible rows wait for their values again.</summary>
        public void ReadAgain()
        {
            _isRead.ExceptWith(_visible);
            foreach (var key in _visible)
                _reports.Remove(key);
        }
    }
}

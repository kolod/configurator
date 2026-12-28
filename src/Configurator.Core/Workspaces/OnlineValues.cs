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
        private HashSet<ItemKey> _visible = new HashSet<ItemKey>();
        private bool _isConnected;

        /// <summary>The rows to read, from top to bottom.</summary>
        public IReadOnlyList<ItemKey> Visible { get; private set; } = new ItemKey[0];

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

        /// <summary>
        /// The device was written to, so everything has to be read again. Until then a written item has the value that
        /// was read back, or none.
        /// </summary>
        public void ForgetAfter(ChangeReport report)
        {
            _isRead.Clear();
            _unread.Clear();
            foreach (var result in report.Results.Where(r => r.State != WriteState.NotAttempted))
            {
                _old.Remove(result.Write.Item.Key);
                if (result.ReadBack != null)
                    _values[result.Write.Item.Key] = result.ReadBack;
                else
                    _values.Remove(result.Write.Item.Key);
            }
        }

        /// <summary>The visible rows wait for their values again.</summary>
        public void ReadAgain() => _isRead.ExceptWith(_visible);
    }
}

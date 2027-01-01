using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Values;

namespace Configurator.Core.Workspaces
{
    /// <summary>A version with the changes that are not saved yet. The version itself stays as it is.</summary>
    internal sealed class OfflineEdits : IRowSource
    {
        private readonly VersionSource _source;
        private readonly Dictionary<ItemKey, RawValue> _values = new Dictionary<ItemKey, RawValue>();
        private readonly List<ItemKey> _order = new List<ItemKey>();

        public OfflineEdits(ValueVersion version)
        {
            _source = new VersionSource(version);
            Version = version;
        }

        public ValueVersion Version { get; }

        public int Count => _values.Count;

        /// <summary>What was changed last, or null.</summary>
        public ItemKey Last => _order.LastOrDefault();

        public RawValue Find(ItemKey key) => _values.TryGetValue(key, out var value) ? value : Version.Find(key);
        public UnreadReason? FindUnread(ItemKey key) => IsEdited(key) ? null : _source.FindUnread(key);
        public bool IsUnread(ItemKey key) => !IsEdited(key) && _source.IsUnread(key);
        public bool IsWaiting(ItemKey key) => false;
        public bool IsOld(ItemKey key) => false;
        public bool IsEdited(ItemKey key) => _values.ContainsKey(key);

        /// <param name="value">A valid one. That of the version takes the change back.</param>
        public void Set(ItemKey key, RawValue value)
        {
            Undo(key);
            if (value.Equals(Version.Find(key)))
                return;
            _values.Add(key, value);
            _order.Add(key);
        }

        public void Undo(ItemKey key)
        {
            if (_values.Remove(key))
                _order.Remove(key);
        }

        public void UndoAll()
        {
            _values.Clear();
            _order.Clear();
        }

        /// <summary>
        /// What is to be saved, without parameters that the description does not have, because no file with them can be
        /// written. Without changes it is a copy of the version.
        /// </summary>
        public ValueVersion CreateDraft(DeviceDescription description, DateTimeOffset now, string program)
        {
            var values = Version.Values.Where(v => !IsEdited(v.Key)).Concat(_values)
                .Where(v => description.Find(v.Key) != null).ToDictionary(v => v.Key, v => v.Value);
            var unread = Version.Unread.Where(u => !IsEdited(u.Key) && description.Find(u.Key) != null).ToDictionary(u => u.Key, u => u.Value);
            return Count == 0
                ? new ValueVersion(description, Version.Created, Version.Origin, Version.Program, values, unread, Version.Comment, Version.Author, Version.Device, Version.Connection, Version.Agent)
                : new ValueVersion(description, now, ValueOrigin.Manual, program, values, unread, device: Version.Device, connection: Version.Connection);
        }
    }
}

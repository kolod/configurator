using System;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Values;

namespace Configurator.Core.Workspaces
{
    /// <summary>A set of values for the table, and what is known about those that are missing.</summary>
    public interface IRowSource : IValueLookup
    {
        /// <summary>Why there is no value, or null when no reason is known.</summary>
        UnreadReason? FindUnread(ItemKey key);

        /// <summary>There may be a value that was not read, so nothing can be said about it.</summary>
        bool IsUnread(ItemKey key);

        /// <summary>The value has been asked for and will come.</summary>
        bool IsWaiting(ItemKey key);

        /// <summary>Read before the connection was lost.</summary>
        bool IsOld(ItemKey key);

        /// <summary>Changed by the user and not saved.</summary>
        bool IsEdited(ItemKey key);
    }

    /// <summary>The values of a version.</summary>
    internal sealed class VersionSource : IRowSource
    {
        private readonly ValueVersion _version;
        private readonly bool _isSaved;

        /// <param name="isSaved">False for values that were loaded from a device and are in no file yet.</param>
        public VersionSource(ValueVersion version, bool isSaved = true)
        {
            _version = version ?? throw new ArgumentNullException(nameof(version));
            _isSaved = isSaved;
        }

        public RawValue Find(ItemKey key) => _version.Find(key);
        public UnreadReason? FindUnread(ItemKey key) => _version.Unread.TryGetValue(key, out var reason) ? reason : (UnreadReason?)null;
        public bool IsUnread(ItemKey key) => _version.Unread.ContainsKey(key);
        public bool IsWaiting(ItemKey key) => false;
        public bool IsOld(ItemKey key) => false;
        public bool IsEdited(ItemKey key) => !_isSaved && _version.Find(key) != null;
    }
}

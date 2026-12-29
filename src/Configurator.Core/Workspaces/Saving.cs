using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Problems;

namespace Configurator.Core.Workspaces
{
    /// <summary>What would be lost by leaving the present state; see "Leaving a state" in data-model.md.</summary>
    [Flags]
    public enum PendingLoss
    {
        None = 0,

        /// <summary>Read from the device, but not saved.</summary>
        LoadedValues = 1,

        /// <summary>Changes of the chosen version that are not saved.</summary>
        OfflineEdits = 2,

        /// <summary>Values that were changed singly in the device and not loaded since.</summary>
        ChangedInDevice = 4
    }

    public enum SaveTarget
    {
        NewVersion,

        /// <summary>The last version is deleted in the same step.</summary>
        UpdateLast,
        NewFile
    }

    /// <summary>What can be chosen for saving, and what the user has to know before; see "Saving" in data-model.md.</summary>
    public sealed class SaveOffer
    {
        /// <param name="leftOut">What the version has, but the description does not.</param>
        internal SaveOffer(ValueVersion version, DeviceDescription description, ParameterArchive file, IReadOnlyList<SaveTarget> targets, IReadOnlyList<ItemKey> leftOut)
        {
            Version = version;
            Description = description;
            Targets = targets;
            LeftOut = leftOut;
            LastVersion = file?.Versions.Last();
            HasSecrets = GetSecrets(version, description).Any();
            var missing = description.Items.Where(i => version.Find(i.Key) == null)
                .Select(i => new KeyValuePair<Item, UnreadReason?>(i, version.Unread.TryGetValue(i.Key, out var reason) ? reason : (UnreadReason?)null))
                .Where(m => m.Value != UnreadReason.WriteOnly && m.Value != UnreadReason.Secret)
                .ToLookup(m => m.Key.Flags.HasFlag(ItemFlags.Volatile));
            Missing = missing[false].ToList();
            MissingMeasured = missing[true].ToList();
        }

        /// <summary>The draft to save.</summary>
        public ValueVersion Version { get; }

        public DeviceDescription Description { get; }

        /// <summary>The first one is to be preselected.</summary>
        public IReadOnlyList<SaveTarget> Targets { get; }

        /// <summary>The one that <see cref="SaveTarget.UpdateLast"/> would delete; null without a file.</summary>
        public ValueVersion LastVersion { get; }

        /// <summary>Parameters of the changed version that the description does not have, so that they cannot be saved again.</summary>
        public IReadOnlyList<ItemKey> LeftOut { get; }

        /// <summary>There are secret values; they are saved only with consent.</summary>
        public bool HasSecrets { get; }

        /// <summary>What a complete version would have, with the reasons if they are known (FR-024).</summary>
        public IReadOnlyList<KeyValuePair<Item, UnreadReason?>> Missing { get; }

        /// <summary>The measured parameters without a value, with the reasons if they are known. The version is complete without them.</summary>
        public IReadOnlyList<KeyValuePair<Item, UnreadReason?>> MissingMeasured { get; }

        /// <summary>The secrets of the last version that an update deletes without saving them again (FR-025).</summary>
        public IReadOnlyList<Item> GetLostSecrets(bool includeSecrets) => LastVersion == null
            ? new Item[0]
            : (IReadOnlyList<Item>)GetSecrets(LastVersion, Description).Where(i => !includeSecrets || Version.Find(i.Key) == null).ToList();

        private static IEnumerable<Item> GetSecrets(ValueVersion version, DeviceDescription description) =>
            description.Items.Where(i => i.Flags.HasFlag(ItemFlags.Secret) && version.Find(i.Key) != null);
    }

    /// <summary>How saving ended. After a failure the values are still there.</summary>
    public sealed class SaveResult
    {
        internal SaveResult(string path, IReadOnlyList<Problem> problems, Exception error)
        {
            Path = path;
            Problems = problems;
            Error = error;
        }

        public string Path { get; }
        public bool Succeeded => Error == null && Problems.All(p => p.Severity != Severity.Error);
        public IReadOnlyList<Problem> Problems { get; }

        /// <summary>The file could not be written; null otherwise.</summary>
        public Exception Error { get; }

        /// <summary>Why nothing was saved; empty after success.</summary>
        public string GetText(string language) => Succeeded ? "" : Error != null ? DeviceText.Get(Error, language) :
            string.Join(Environment.NewLine, Problems.Where(p => p.Severity == Severity.Error).Select(p => ProblemText.Format(p, language)));
    }
}

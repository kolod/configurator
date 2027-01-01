using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Problems;
using Configurator.Core.Routing;
using Configurator.Core.Text;
using Configurator.Core.Values;

namespace Configurator.Core.Workspaces
{
    public enum FileChangeKind { Values, Description }

    /// <summary>Why a change of the open file is not possible.</summary>
    public enum FileObstacle
    {
        NoFile,

        /// <summary>A command is running.</summary>
        Busy,

        /// <summary>The window has values or changes that are in no file yet.</summary>
        UnsavedChanges,

        /// <summary>The connection belongs to the old description.</summary>
        Connected,
        UnknownVersion,

        /// <summary>An item that the description does not have, that a person could not change either, or that is secret.</summary>
        InvalidItem,
        InvalidDescription,

        /// <summary>It is for another kind of device.</summary>
        OtherDevice,

        /// <summary>It does not say that it comes from an agent and is not verified.</summary>
        NotMarked,

        /// <summary>A value in the file could no longer be found, or would not fit any more.</summary>
        ValueLost,
        NoDifference
    }

    /// <summary>A change of the open file is not possible.</summary>
    public sealed class FileChangeException : Exception
    {
        internal FileChangeException(FileObstacle obstacle, string message, IReadOnlyList<Problem> problems = null) : base(message) =>
            (Obstacle, Problems) = (obstacle, problems ?? new Problem[0]);

        public FileObstacle Obstacle { get; }

        /// <summary>Of an invalid description.</summary>
        public IReadOnlyList<Problem> Problems { get; }
    }

    /// <summary>One changed value of a new version.</summary>
    public sealed class ValueChange
    {
        internal ValueChange(Item item, RawValue before, RawValue after) => (Item, Before, After) = (item, before, after);

        public Item Item { get; }

        /// <summary>Null if the version has none.</summary>
        public RawValue Before { get; }

        public RawValue After { get; }
    }

    /// <summary>What the person has ticked.</summary>
    public sealed class FileDecisions
    {
        /// <summary>Each of <see cref="FileChangePlan.Losses"/> by itself.</summary>
        public IReadOnlyCollection<ProtectionLoss> AcceptedLosses { get; set; } = new ProtectionLoss[0];

        /// <summary>That the new version will not have <see cref="FileChangePlan.Missing"/>.</summary>
        public bool MissingAccepted { get; set; }
    }

    /// <summary>
    /// What an agent wants to change in the open file, complete as it will be saved ("FileChangePlan" in data-model.md of specs/008-mcp-server). Nothing is
    /// changed without the <see cref="FileConfirmation"/> of a person.
    /// </summary>
    public sealed class FileChangePlan
    {
        internal const int MaxValues = 200;

        private FileChangePlan(FileChangeKind kind, ParameterArchive file) => (Kind, File) = (kind, file);

        public FileChangeKind Kind { get; }
        public string Path => File.Path;

        /// <summary>That of the new description, or the one that stays.</summary>
        public DeviceDescription Description { get; private set; }

        /// <summary>From which a new version is made; null for a description.</summary>
        public ValueVersion BaseVersion { get; private set; }

        /// <summary>The new version with all its values, which can be the scale of one another; null for a description.</summary>
        public IValueLookup NewValues => NewVersion;

        /// <summary>Empty for a description.</summary>
        public IReadOnlyList<ValueChange> Values { get; private set; } = new ValueChange[0];

        /// <summary>Empty for values.</summary>
        public IReadOnlyList<ChangedLine> Lines { get; private set; } = new ChangedLine[0];

        /// <summary>Empty for values.</summary>
        public IReadOnlyList<ProtectionLoss> Losses { get; private set; } = new ProtectionLoss[0];

        /// <summary>Values of the base version that the new one will not have: secret ones, and those of items that the description does not have.</summary>
        public IReadOnlyList<ItemKey> Missing { get; private set; } = new ItemKey[0];

        /// <summary>The file as it was when this was made.</summary>
        internal ParameterArchive File { get; }

        internal ValueVersion NewVersion { get; private set; }
        internal byte[] DescriptionBytes { get; private set; }

        /// <summary>Whether the file on the disk is still the one that this was made for. On any thread.</summary>
        internal bool IsFileUnchanged()
        {
            try
            {
                File.ReadBytes();
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <returns>Null while a decision is missing.</returns>
        public FileConfirmation Confirm(FileDecisions decisions) =>
            Losses.All(l => decisions?.AcceptedLosses?.Contains(l) == true) && (Missing.Count == 0 || decisions?.MissingAccepted == true) ? new FileConfirmation(this) : null;

        /// <exception cref="FileChangeException">It is not possible.</exception>
        internal static FileChangePlan ForValues(ParameterArchive file, int version, IReadOnlyDictionary<ItemKey, RawValue> values, DateTimeOffset now, string program, string agent, string comment)
        {
            var (description, old) = (file.Description, file.Versions.FirstOrDefault(v => v.Number == version));
            if (old == null)
                throw new FileChangeException(FileObstacle.UnknownVersion, "The open file has no such version.");
            if (values.Count > MaxValues)
                throw new ArgumentException("These are too many changes.", nameof(values));
            foreach (var value in values)
            {
                var item = description.Find(value.Key);
                if (item == null || item.IsDiagnostic || item.Access == Access.Write || item.Flags.HasFlag(ItemFlags.Secret) || !value.Value.Fits(item.Representation.Type, item.Representation.Length))
                    throw new FileChangeException(FileObstacle.InvalidItem, $"{value.Key} cannot be changed in the file.");
            }

            var changes = description.Items.Where(i => values.ContainsKey(i.Key)).Select(i => new ValueChange(i, old.Find(i.Key), values[i.Key])).Where(c => !c.After.Equals(c.Before)).ToList();
            if (changes.Count == 0)
                throw new FileChangeException(FileObstacle.NoDifference, "The version already has these values.");
            var missing = old.Values.Keys.Where(k => IsMissing(description.Find(k))).ToList();
            var all = old.Values.Where(v => !values.ContainsKey(v.Key) && !IsMissing(description.Find(v.Key))).Concat(values).ToDictionary(v => v.Key, v => v.Value);
            var unread = old.Unread.Where(u => !all.ContainsKey(u.Key) && description.Find(u.Key) != null)
                .Concat(missing.Where(k => description.Find(k) != null).Select(k => new KeyValuePair<ItemKey, UnreadReason>(k, UnreadReason.Secret))).ToDictionary(u => u.Key, u => u.Value);
            return new FileChangePlan(FileChangeKind.Values, file)
            {
                Description = description, BaseVersion = old, Values = changes, Missing = missing,
                NewVersion = new ValueVersion(description, now, ValueOrigin.Manual, program, all, unread, string.IsNullOrWhiteSpace(comment) ? null : comment.Trim(), null, old.Device, old.Connection, GetAgent(agent))
            };

            bool IsMissing(Item item) => item == null || item.Flags.HasFlag(ItemFlags.Secret);
        }

        /// <summary>It reads and compares everything, which can take a moment.</summary>
        /// <exception cref="FileChangeException">It is not possible.</exception>
        /// <exception cref="IOException">The file cannot be read, or is not the one that was opened.</exception>
        internal static FileChangePlan ForDescription(ParameterArchive file, byte[] descriptionBytes, DateTimeOffset now)
        {
            var read = DescriptionReader.Read(descriptionBytes, SafeZipReader.DescriptionName);
            if (read.Value == null)
                throw new FileChangeException(FileObstacle.InvalidDescription, "The description has mistakes.", read.Problems);
            RequireMarks(read.Value);
            if (read.Value.Device.Id != file.Description.Device.Id)
                throw new FileChangeException(FileObstacle.OtherDevice, $"The id of the device has to stay \"{file.Description.Device.Id}\".");
            var lines = LineDifference.Compare(GetText(file.DescriptionBytes), GetText(descriptionBytes));
            if (lines.Count == 0)
                throw new FileChangeException(FileObstacle.NoDifference, "The file already has this description.");

            // Whether a stored value would fit tells something about it, so it does not matter here whether there is one.
            foreach (var old in file.Description.Items.Where(i => i.Flags.HasFlag(ItemFlags.Secret)))
            {
                var item = read.Value.Find(old.Key);
                if (item == null || item.Representation.Type != old.Representation.Type || item.Representation.Length != old.Representation.Length)
                    throw new FileChangeException(FileObstacle.ValueLost, $"{old.Key} is secret, so it has to stay, with its type.");
            }

            foreach (var version in file.Versions)
            {
                foreach (var value in version.Values)
                {
                    var (old, item) = (file.Description.Find(value.Key), read.Value.Find(value.Key));
                    if (old == null || !value.Value.Fits(old.Representation.Type, old.Representation.Length))
                        continue;
                    if (item == null || !value.Value.Fits(item.Representation.Type, item.Representation.Length))
                        throw new FileChangeException(FileObstacle.ValueLost, $"Version {version.Number} has a value of {value.Key} that " +
                                                                              (item == null ? "the new description does not have." : "would not fit the new type."));
                }
            }

            var tried = file.TryDescription(descriptionBytes, now);
            if (tried.Value == null)
                throw new FileChangeException(FileObstacle.ValueLost, "A version could no longer be read: " + string.Join(" ", tried.Problems.Where(p => p.Severity == Severity.Error).Take(5).Select(p => ProblemText.Format(p, "en"))));
            return new FileChangePlan(FileChangeKind.Description, file)
            {
                Description = read.Value, DescriptionBytes = (byte[])descriptionBytes.Clone(), Lines = lines, Losses = ProtectionComparer.Compare(file.Description, read.Value)
            };
        }

        /// <exception cref="FileChangeException">A person could take it for a checked one.</exception>
        internal static void RequireMarks(DeviceDescription description)
        {
            if (description.Device.IsVerified || !description.Device.IsFromAgent)
                throw new FileChangeException(FileObstacle.NotMarked, "A description from an agent needs \"verified: false\" and \"agent: true\" under \"device\".");
        }

        /// <summary>Also one without a name has to be seen as an agent.</summary>
        internal static string GetAgent(string name) => RouteIdentity.Clean(name) ?? "unnamed agent";

        private static string GetText(byte[] bytes) => new UTF8Encoding(false).GetString(bytes).TrimStart('\uFEFF');
    }

    /// <summary>The permission of a person to change the file exactly as it was shown, once.</summary>
    public sealed class FileConfirmation
    {
        private bool _isUsed;

        internal FileConfirmation(FileChangePlan plan) => Plan = plan;

        public FileChangePlan Plan { get; }

        internal void Use()
        {
            if (_isUsed)
                throw new InvalidOperationException("This confirmation was already used.");
            _isUsed = true;
        }
    }

    public enum FileChangeEnd
    {
        Saved,

        /// <summary>The file is not the one that was shown, or the window has something else now.</summary>
        Changed,

        /// <summary>The copy could not be made, so nothing was changed.</summary>
        BackupFailed,
        SaveFailed
    }

    /// <summary>What followed from a confirmation.</summary>
    public sealed class FileChangeResult
    {
        internal FileChangeResult(FileChangePlan plan, FileChangeEnd end, string backupPath = null, int? version = null, Exception error = null, IReadOnlyList<Problem> problems = null) =>
            (Plan, End, BackupPath, Version, Error, Problems) = (plan, end, backupPath, version, error, problems ?? new Problem[0]);

        public FileChangePlan Plan { get; }
        public FileChangeEnd End { get; }

        /// <summary>The copy of the whole file from before; null if there is none. It is never deleted.</summary>
        public string BackupPath { get; }

        /// <summary>The number of the new version; null for a description and after a failure.</summary>
        public int? Version { get; }

        public Exception Error { get; }
        public IReadOnlyList<Problem> Problems { get; }

        /// <summary>Why nothing was changed; empty after success.</summary>
        public string GetText(string language) => End == FileChangeEnd.Saved ? "" : Error != null ? DeviceText.Get(Error, language) :
            string.Join(Environment.NewLine, Problems.Where(p => p.Severity == Severity.Error).Select(p => ProblemText.Format(p, language)));
    }
}

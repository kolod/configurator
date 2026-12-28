using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Threading.Tasks;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Problems;

namespace Configurator.Core.Workspaces
{
    public enum WorkspaceCommand
    {
        Open,
        SelectVersion,
        Search,

        /// <summary>Opening and closing rows, showing hidden ones.</summary>
        ChangeRows
    }

    /// <summary>What has to be done before a command is available.</summary>
    public enum MissingStep { None, WaitForOperation, OpenFile }

    [Flags]
    public enum WorkspaceChange
    {
        None = 0,

        /// <summary>Another file, with other rows.</summary>
        File = 1,

        /// <summary>Another version of the file is shown.</summary>
        Version = 2,

        /// <summary>The availability of commands.</summary>
        State = 4
    }

    public sealed class WorkspaceChangedEventArgs : EventArgs
    {
        internal WorkspaceChangedEventArgs(WorkspaceChange change) => Change = change;

        public WorkspaceChange Change { get; }
    }

    /// <summary>How opening a file ended. Problems can also be warnings of a file that was opened.</summary>
    public sealed class OpenResult
    {
        internal OpenResult(string path, bool succeeded, IReadOnlyList<Problem> problems, Exception error)
        {
            Path = path;
            Succeeded = succeeded;
            Problems = problems;
            Error = error;
        }

        public string Path { get; }
        public bool Succeeded { get; }
        public IReadOnlyList<Problem> Problems { get; }

        /// <summary>The file could not be accessed; null otherwise.</summary>
        public Exception Error { get; }
    }

    /// <summary>
    /// The state of the program without its window. It is used and changed only on one thread, that of the window;
    /// long work is done outside it, and the result comes back through the synchronization context.
    /// </summary>
    public sealed class Workspace
    {
        private string _language = "en";

        public event EventHandler<WorkspaceChangedEventArgs> Changed;

        /// <summary>The open file, or null.</summary>
        public ParameterArchive File { get; private set; }

        /// <summary>The version that is shown, or null.</summary>
        public ValueVersion Version { get; private set; }

        /// <summary>The rows of the table, or null while no description is known.</summary>
        public RowTree Rows { get; private set; }

        /// <summary>What the rows show; null while no description is known.</summary>
        public RowValues Values { get; private set; }

        public DeviceDescription Description => File?.Description;

        /// <summary>A long operation is running.</summary>
        public bool IsBusy { get; private set; }

        public string Language
        {
            get => _language;
            set
            {
                _language = value;
                ApplyLanguage(Rows, Values);
            }
        }

        /// <summary>Whether a command is available, or what is missing. The only place with these rules.</summary>
        public MissingStep CanDo(WorkspaceCommand command)
        {
            if (IsBusy && (command == WorkspaceCommand.Open || command == WorkspaceCommand.SelectVersion))
                return MissingStep.WaitForOperation;
            return command == WorkspaceCommand.Open || File != null ? MissingStep.None : MissingStep.OpenFile;
        }

        /// <summary>Opens a file and shows its last version. After a failure everything stays as it was.</summary>
        public async Task<OpenResult> Open(string path)
        {
            Require(WorkspaceCommand.Open);
            SetBusy(true);
            try
            {
                RowTree rows = null;
                RowValues values = null;
                var result = await Task.Run(() =>
                {
                    try
                    {
                        path = Path.GetFullPath(path);
                        var read = ParameterArchive.Open(path);
                        if (read.Value != null)
                        {
                            // The rows of a large description are also made outside the thread of the window.
                            rows = new RowTree(read.Value.Description);
                            values = new RowValues(read.Value.Description);
                            ApplyLanguage(rows, values);
                            Show(rows, values, read.Value.Versions.Last());
                        }

                        return new { File = read.Value, Result = new OpenResult(path, read.Value != null, read.Problems, null) };
                    }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is SecurityException ||
                                              e is ArgumentException || e is NotSupportedException)
                    {
                        return new { File = (ParameterArchive)null, Result = new OpenResult(path, false, new Problem[0], e) };
                    }
                });
                if (result.File == null)
                    return result.Result;
                ApplyLanguage(rows, values);
                rows.ShowHidden = Rows?.ShowHidden == true;
                File = result.File;
                Version = File.Versions.Last();
                Rows = rows;
                Values = values;
                OnChanged(WorkspaceChange.File | WorkspaceChange.Version);
                return result.Result;
            }
            finally
            {
                SetBusy(false);
            }
        }

        public void SelectVersion(int number)
        {
            Require(WorkspaceCommand.SelectVersion);
            var version = File.Versions.FirstOrDefault(v => v.Number == number) ?? throw new ArgumentOutOfRangeException(nameof(number));
            if (version == Version)
                return;
            Version = version;
            Show(Rows, Values, version);
            OnChanged(WorkspaceChange.Version);
        }

        private static void Show(RowTree rows, RowValues values, ValueVersion version)
        {
            var source = new VersionSource(version);
            values.Source = source;
            rows.SetValues(source, version.Values.Keys.Concat(version.Unread.Keys));
        }

        private void ApplyLanguage(RowTree rows, RowValues values)
        {
            if (rows == null)
                return;
            values.Language = _language;
            rows.Language = _language;
        }

        private void Require(WorkspaceCommand command)
        {
            var missing = CanDo(command);
            if (missing != MissingStep.None)
                throw new InvalidOperationException($"{command} is not available: {missing}.");
        }

        private void SetBusy(bool isBusy)
        {
            IsBusy = isBusy;
            OnChanged(WorkspaceChange.State);
        }

        private void OnChanged(WorkspaceChange change) => Changed?.Invoke(this, new WorkspaceChangedEventArgs(change));
    }
}

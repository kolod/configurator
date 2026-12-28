# Contract: Library Surface for the Window

Signatures are indicative; names and responsibilities are binding. The executable uses only public members. It is **not** named in
`InternalsVisibleTo`, so that the writing methods stay out of its reach.

## New: `Configurator.Core.Workspaces`

| Member | Responsibility |
|--------|----------------|
| `Workspace.Open(path)` | opens a file, reading it outside the thread of the window; tells whether the connection can be kept (FR-021); returns the problems and keeps the old state on failure |
| `Workspace.SelectVersion(number)` | version to show |
| `Workspace.Save(target, comment, includeSecrets, now)` | outside the thread of the window; target: new version, update the last, new file; saves edits or loaded values |
| `Workspace.PendingLoss` | set of what would be lost by leaving the present state: offline edits, loaded values, values changed in the device |
| `Workspace.CanDo(command)` | available or the missing step; the only place with these rules |
| `Workspace.Show(display)` | values, file and device, comparison of two sources |
| `Workspace.SetValue(row, text)` | offline: checks and keeps the edit, or gives the reason; online: gives the change to be planned; never writes |
| `Workspace.Changed` | what has changed: rows, values, state, progress |
| `RowTree.Rows`, `Toggle`, `OpenAll`, `CloseAll`, `Search`, `ShowHidden`, `OnlyDifferences` | flat list for the grid |
| `RowValues.Get(row)`, `GetDetails(row)` | text, state, marks, second value and result for display; description, limits, default, options and raw value of the chosen row. A secret value leaves it only masked |
| `ValueInput.Parse(item, text, values)` | number with a comma or a point, option, special name or text → `InputResult` |
| `DeviceWorker.Connect(request)`, `Disconnect()` | session on the thread of the device; the request is one attempt or a search, with timeout and repetitions |
| `DeviceWorker.SetVisible(items)`, `SetNeeded(items)` | replaces the lists of rows to read |
| `DeviceWorker.ReadAll`, `PlanChange`, `PlanRestore`, `Execute(confirmation, archive)`, `Cancel` | operations; progress and result come back on the thread of the window |
| `DeviceWorker.RunNext()` | internal: one step, for the thread and the tests |
| `DescriptionCatalog.GetAll(folder, embedded)` | descriptions with place, revision, problems and their bytes, which a new file needs |
| `ProgramSettings.Load(path)`, `Save()` | never throws because of the file |

- `DeviceWorker` calls the operations of feature 002 and adds no way to write. `Execute` takes only a `Confirmation`.
- An exception on the thread of the device ends the connection and is handed to the window; it is not swallowed.
- The namespace is `Configurator.Core.Workspaces`, so that it does not have the name of the class `Workspace`.

## Additions to features 001 and 002

| Member | Change |
|--------|--------|
| `ParameterArchive.ReplaceLast(expectedNumber, version, includeSecrets)` | adds the version with the next number and leaves out the last one, in one save; refused if the last number in the file is another one. New `SaveFailure` with texts in six languages |
| `ParameterArchive.DescriptionBytes` | the description as stored, for "Save as" and for creating a file |
| `ChangePlanner.WithIncluded(plan, include)` | a new restore plan from the present values of an existing one, without reading; nothing else differs from `PlanRestore`. The executor checks identity and the planned items again before the first write, as always |
| `ItemDependencies` | also the items of a visibility condition; stays internal |
| `DeviceText` | also the reasons why a value was not read (`UnreadReason`) |
| `TextTables` | can read tables of another assembly; public |

The contracts [archive.md](../../001-device-file-format/contracts/archive.md) (section Saving) and
[core-api.md](../../001-device-file-format/contracts/core-api.md) are updated together with the code. The archive format
does not change: a file after `ReplaceLast` is an ordinary archive with a gap in its numbers.

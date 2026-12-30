# Contract: Library Surface for the Window

Signatures are indicative; names and responsibilities are binding. The executable uses only public members. It is **not** named in
`InternalsVisibleTo`, so that the writing methods stay out of its reach.

`OpenRoute`, `CloseRoute`, the state of a route and the questions about converters are in the
[surface for routes](../../004-modbus-router/contracts/routes-api.md) of feature 004.

## New: `Configurator.Core.Workspaces`

| Member | Responsibility |
|--------|----------------|
| `Workspace.Open(path, disconnect, discard)` | opens a file, reading it outside the thread of the window; returns the problems and keeps the old state on failure. A file with another description than the connected device is not opened unless `disconnect` is set; `OpenResult.MustDisconnect` tells that (FR-021) |
| `Workspace.SelectVersion(number, discard)` | version to show |
| `Workspace.File`, `Version`, `Description`, `Rows`, `Values`, `Display`, `FirstSource`, `SecondSource` | what is open and shown |
| `Workspace.Connection`, `Attempt`, `Device`, `LossReason`, `Frames` | the connection, what the device tells about itself, why the connection was lost, and the exchanged frames |
| `Workspace.Operation`, `IsBusy`, `Progress` | the present operation; only one at a time |
| `Workspace.Load(program, discard)` | reads everything, the measured values last, with progress; the result is then in `Loaded` until it is saved, also after a cancellation or loss. If nothing was read, everything stays as it was |
| `Workspace.PlanRestore(program)` | reads what is needed for the list of changes that lead the device to the chosen version, with progress; writes nothing. Null if the connection ended before |
| `Workspace.Execute(confirmation)` | carries out exactly the confirmed plan, only in the connection and for the version it was made for, and gives the `ChangeReport` after every kind of end. The copy goes into the open file, the chosen version stays chosen, and all rows are read again. Null if the connection ended before writing began. A single change needs no file and does not change it; afterwards only the rows that depend on it are read again |
| `Workspace.Loaded` | values from the device that are not saved; offline they stay visible, marked as not saved |
| `Workspace.GetSaveOffer(asNewFile)` → `SaveOffer` | the possible targets (the first is preselected), the last version, whether there are secrets, `GetLostSecrets(includeSecrets)`, the missing parameters with reasons, in `MissingMeasured` the measured ones, and `LeftOut`: parameters of the version that the description does not have, so that they cannot be saved. `asNewFile` is "Save as" and also works without changes |
| `Workspace.Save(target, path, comment, includeSecrets)` → `SaveResult` | outside the thread of the window; target: new version, update the last, new file; saves edits or loaded values. Afterwards the file is the open one; after a failure everything stays as it was |
| `Workspace.PendingLoss` | set of what would be lost by leaving the present state: offline edits, loaded values, values changed in the device. `Open`, `SelectVersion` and `Load` refuse to lose something without `discard`, which stands for the consent of the user |
| `Workspace.CanDo(command)` | available or the missing step; the only place with these rules |
| `Workspace.Show(display)` | values, or file and device; ends a comparison |
| `Workspace.GetComparisonOffer()` → `ComparisonOffer` | the possible sources with the proposed ones, and whether a source has another description |
| `Workspace.OpenOther(path)` → `OtherFile` | reads the second file outside the thread of the window, changes nothing that is shown, and refuses another device type |
| `Workspace.Compare(first, second)` | shows two `ComparisonSource`; from the device everything that the mode compares is read, visible rows first |
| `Workspace.ComparisonMode`, `SetComparisonMode(mode)` | `Settings` or `Everything` (FR-027a); only while a comparison is shown. Every `Compare` begins with `Settings`; changing it reads what is still missing from the device |
| `Workspace.ComparisonProgress` | how much of the device has been read for it, or null |
| `Workspace.GetProposal(settings, chosen)` | what the dialog for connecting starts with: the usable interfaces, the previous session (file, last successful connection or settings file) with its identity, timeout and repetitions |
| `Workspace.Search(request)` → `SearchResult` | looks for devices and only reads; allowed when `Connect` is. `Cancel()` stops it after the present request |
| `Workspace.FoundDevices` | what the last search has found so far; `Changed` tells about each new device. Empty after another description was chosen. `GetProposal` adapts the list to the description and the previous session of that moment |
| `SearchRequest(proposal, interface, adapters, baudRate, frame, address, options)` | null means open; refuses values that Modbus does not allow |
| `Workspace.IsIdentified` | false while a device of the kind `NotIdentified` is connected |
| `Workspace.Connect(request)`, `Cancel()`, `Disconnect(discard)` | the request is one attempt, with timeout and repetitions; after a failure or cancellation the state is the one before. `Disconnect` refuses without `discard` while only the device has some changed values |
| `ConnectionRequest.Direct(description, attempt, options)` | one attempt; for a device found that of `FoundDevice.Attempt` |
| `Workspace.LostRequest` | the request to connect again after a loss; null when new communication settings were written, because the former ones are useless then |
| `Workspace.SetVisible(rows)`, `ReadAgain()` | replaces the list of rows to read; reads the visible ones once more |
| `Workspace.CompareDevice()` | the device compared with the description and the chosen version |
| `Workspace.GetAdapters()`, `CheckAdapter(adapters)` | ports of this computer or, while a route is open, those of the router; `AdapterInfo.Route` tells the difference. Notices without a request that the adapter in use is gone; for a route its connection tells that |
| `Workspace.FindObstacle(row)` → `EditObstacle` | why no value can be entered in the row now; the only place with these rules |
| `Workspace.GetEntryOffer(row)` → `EntryOffer` | what the editor starts with: present value, options and special values, whether a text is possible, whether the entry is masked |
| `Workspace.CheckValue(row, text or value)` → `EntryResult` | accepted, or the reason with the nearest valid values; changes nothing. The value of the version can always be entered again. Online a limit that another parameter holds is decided by `PlanChange`, which reads it again |
| `Workspace.SetValue(row, text or value)` → `EntryResult` | offline: checks and keeps the edit, or gives the reason; online: gives the value for `PlanChange` in `ToWrite`; never writes |
| `Workspace.Undo(row)`, `UndoAll()`, `EditCount` | takes back the edit of the row, or the last one if the row has none, and tells which one it was |
| `Workspace.PlanChange(row, value)` | reads what the user has to know before one value is written; writes nothing. Null if the connection ended before |
| `Workspace.GetChangedInDevice()` | what was changed singly in the device and not loaded since; secrets masked |
| `Workspace.KeepKnown(discard)` | after a loss: takes what is known about the device as values to save, although they are incomplete |
| `Workspace.Language` | language of the texts of the library; changes them at once |
| `Workspace.Program` | name of the program version for saved versions |
| `Workspace.Changed` | what has changed: rows, values, state, progress |
| `RowTree.Rows`, `Toggle`, `OpenAll`, `CloseAll`, `Search`, `Reveal`, `ShowHidden`, `OnlyDifferences`, `FindDifference`, `Row.Differences`, `Row.NotComparable` | flat list for the grid |
| `RowValues.Format(item, raw, values)` | one value with its unit for lists and reports; a secret value only masked |
| `RowValues.Get(row)`, `GetDetails(row)` | text, state, marks, second value and result for display; description, limits, default, options and raw value of the chosen row. A secret value leaves it only masked |
| `RowValue.IsNotDefault`, `IsDifferent`, `FileValue`; `Row.Access` | the emphases of a row ("Emphases of a row" in [data-model.md](../data-model.md)); the window only chooses the colours. `FileValue` is the value of the file if only that of the device is shown and they differ, otherwise null |
| `RowValues.Mode`, `FileSource`, `IsLeftOut(row)` | set by `Workspace`: what a comparison is about, and the file that the only shown value of a device belongs to; whether both values are shown but the mode leaves them out |
| `new ValueInput(description).Parse(item, text, values)` | number with a comma or a point, name or number of an option, special name in any language, or text → `InputResult`; never rounded |
| `DeviceWorker` | internal, used only by `Workspace`: one for each connection and each search, with a thread of its own from connecting to the end |
| `DeviceWorker.SetNeeded(items)` | a further list of rows to read |
| `DeviceWorker.ReadAll`, `PlanChange`, `PlanRestore`, `Execute(confirmation, archive)`, `Cancel` | operations; progress and result come back on the thread of the window |
| `DeviceWorker.RunNext()` | internal: one step, for the thread and the tests |
| `DescriptionCatalog.GetAll(folder, embedded)`, `Read(path)` | descriptions with place, revision, problems and their bytes, which a new file needs |
| `ProgramSettings.Load(path)`, `Save()` | never throws because of the file |

- Classes that only carry data, such as `RowValue` or `ConnectionProposal`, and enumerations are not listed.
- The window talks only to `Workspace`; `DeviceWorker` calls the operations of feature 002 and adds no way to write. `Execute` takes only a `Confirmation`; a test checks that nothing else
  calls the executor.
- An exception on the thread of the device ends the connection and is handed to the window; it is not swallowed.
- The namespace is `Configurator.Core.Workspaces`, so that it does not have the name of the class `Workspace`.

## Additions to features 001 and 002

| Member | Change |
|--------|--------|
| `ParameterArchive.ReplaceLast(expected, version, includeSecrets)` | adds the version with the next number and leaves out the last one, in one save; refused if the last version in the file is not the expected one. New `SaveFailure` with texts in six languages |
| `ParameterArchive.DescriptionBytes` | the description as stored, for "Save as" and for creating a file |
| `ChangePlanner.WithIncluded(plan, include)` | a new restore plan from the present values of an existing one, without reading; nothing else differs from `PlanRestore`. The executor checks identity and the planned items again before the first write, as always |
| `DeviceFinder.Find(request, found, progress, token)` | reports every device to `found` and returns `SearchResult`; no session. Replaces the search that stopped at the first answer |
| `SearchPlan` | internal; the next attempt, depending on the answers, and the largest number of attempts left ([research.md](../research.md) R-17) |
| `ConnectionPlanner.FindSaved(description, saved, adapters)` | replaces `GetCandidates`: the saved connection on its recognised adapter, or null |
| `IInterfaceType.GetSearchAttempts`, `Identification.IsSearchable` | removed |
| `Item.IsDiagnostic` | can only be read, or is marked as measured |
| `VersionComparer.Compare(description, first, second, mode)` | the mode is required; `Settings` leaves out every diagnostic item, until now only measured ones |
| `DeviceReader.ReadAll`, `ChangePlanner.PlanRestore` | also read measured items, after all others. `ReadAll` and the copy keep them |
| `ItemReading` | internal: asks a register that has answered before it calls the device lost because of measured items ([research.md](../research.md) R-24) |
| `ChangePlanner.PlanChanges` | excludes measured items with the existing reason `Volatile` |
| `EditObstacle.Diagnostic` | new: a measured parameter that the description allows to write; until now `NotInFile` offline, and no obstacle online |
| `ItemDependencies` | also the items of a visibility condition; stays internal |
| `DeviceText` | also the reasons why a value was not read (`UnreadReason`); a limit that a secret parameter holds is masked |
| `ValueReason.MalformedNumber` | new: the entry is not a number; only from `ValueInput`, with texts in six languages |
| `TextTables` | can read tables of another assembly; public |

The documents of features 001 and 002 that the search changes are listed in [plan.md](../plan.md).
The contracts [archive.md](../../001-device-file-format/contracts/archive.md) (section Saving) and
[core-api.md](../../001-device-file-format/contracts/core-api.md) are updated together with the code. The archive format
does not change; that versions now hold measured values is described in
[values-json.md](../../001-device-file-format/contracts/values-json.md). A file after `ReplaceLast` is an ordinary archive with a gap in its numbers.

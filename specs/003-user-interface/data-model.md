# Data Model: User Interface

Types of features 001 and 002 are used unchanged unless [workspace-api.md](contracts/workspace-api.md) says otherwise.

## Entities

| Entity | Fields | Rules |
|--------|--------|-------|
| Workspace | open file, chosen version, offline edits, connection, online values, display, comparison | changed only on the thread of the window; tells what has changed |
| OpenFile | archive, chosen version number | the last version is chosen after opening and after the user has saved; loading into the device keeps the chosen one, although it adds a copy |
| OfflineEdits | item → new raw value | only valid values; a value equal to that of the version is no edit; belongs to one version |
| OnlineValues | item → value or reason, isOld for each item; items changed in the device | emptied when another device is connected; old after a lost connection; reasons why a value was not read are forgotten when connecting again |
| Source | version of the open file, version of the second file, device | has a name for the user |
| Row | kind (Group, Parameter, Subparameter, Unknown), key, level, isOpen, hasChildren | a parameter with subparameters has no value |
| RowValue | text, state, marks (edited, dangerous, read-only, invalid, written, not written), outcome of the last single change, second value, result | see below |
| Operation | kind, progress, cancellation, report | one at a time |
| ProgramSettings | language, window, columns, folder, connection, last device (identifier of the description, model, serial number) | every field optional; the last device is used only with the same identifier of the description, and only if the file has no connection |
| SearchRequest | description, interface, adapters, given speed, frame, address (each may be open), saved connection and identity, timeout, repetitions | adapters: one if the port is given, otherwise all present; a given value may be outside the description, within the limits of Modbus |
| FoundDevice | attempt, identity, kind (Previous, Identified, NotIdentified, OtherType), checks | once for each port and address; at most one is Previous if it has a serial number |
| SearchResult | end (Finished, Cancelled, NoPort, NotSearchable), number of devices and attempts, unusable ports | no session; the port is released |

## State of a value

| State | When | Shown as |
|-------|------|----------|
| Normal | value known and displayable | value in the format of the description |
| RawOnly | not an option, or scale unknown | raw value with a sign and the reason |
| Waiting | row is visible and not read yet | "…" |
| NotRead | not visible yet, or the version has no entry | empty with a sign |
| Unread | the version or the device gives a reason | text of the reason |
| Old | read before the connection was lost | value with a sign |
| Masked | secret | "•••"; also in details, lists, reports and entry |
| NoValue | group, or parameter with subparameters | empty |

Marks have signs of their own: "*" edited, "!" an edit that later edits have made invalid, "√" written into the device,
"×" not written or not certain. The last two disappear when the row is read again.

Signs are characters or pictures with a tooltip; colour is only an addition (FR-009).

## Rows

- Level 0: groups in the order of `groups`, then "Other" for parameters without a group. Without groups in the description
  parameters are on level 0. Level 1: parameters in file order. Level 2: subparameters.
- Items of the version that the description does not have come last, in "Unknown parameters", with their raw values.
- Hidden is an item whose visibility condition is false for the values shown; an unknown condition does not hide. A
  parameter is hidden when all its items are, a group when all its parameters are.
- A search keeps rows whose number, name or description contains the text without regard to case, and their parents,
  which are shown opened. What is below a found row stays reachable: a found group or parameter with subparameters is
  closed and can be opened, unless something below it was found by a text of its own. Clearing the search restores what
  was open before.
- At first groups are open, and parameters with subparameters are closed.
- With two values in a row the visibility follows the first source. A row that differs is shown in any case, because a
  difference must not disappear silently.

## Comparison result of a row

| First | Second | Result |
|-------|--------|--------|
| value | equal value | Equal |
| value | other value | Different |
| value | no entry | OnlyFirst |
| no entry | value | OnlySecond |
| anything | with a reason, or not read yet | NotComparable |
| with a reason, or not read yet | anything | NotComparable |
| no entry | no entry | none |

- Volatile items are shown without a result. The number of differences counts Different, OnlyFirst and OnlySecond.
- A closed row shows the number of differences below it. "Only differences" keeps these three and their parents, and
  shows how many rows were not comparable, so that an empty list is not taken for "everything is equal". It is offered only
  in a comparison: side by side with the device only visible rows are read, so rows would be missing without a reason.
- Next and previous go through closed rows too, open them, and begin again at the other end.
- Both sources are free: any version of the open or the second file, and the device. Values are shown by the description
  of the open file; if the second file has another one, e.g. another revision, the dialog warns.
- A comparison ends when another version is chosen, another file is opened, one of its versions is deleted by "Update", or
  the device it needs is disconnected. After a loss it stays, and goes on reading after connecting again.
- Equality is that of `VersionComparer`; a test compares both.

## Leaving a state

`PendingLoss` is a set, because several may apply together:

| Kind | When | Asked before |
|------|------|--------------|
| OfflineEdits | edits not saved | closing, other file, other version, loading from the device |
| LoadedValues | loaded from the device, but not saved | the same, and loading again |
| ChangedInDevice | single values changed and not loaded since | closing, other file, going offline |

## Search

```text
first round:   saved settings on every port ── none saved: left out
second round:  factory settings on every port that has not answered ── the same as the saved ones: left out
third round:   for each port, those that answered first
                 answered  ──> remaining addresses, same speed and frame ──> next port
                 silent    ──> speeds from the highest × frames × addresses ──first answer──> as "answered"
end:           last attempt (Finished) | stopped (Cancelled) | no port usable (NoPort) | nothing to read (NotSearchable)
```

- Allowed when connecting is allowed; an operation like the others. The state of the connection stays Offline or Lost, and the
  values shown do not change.
- A device found stays in the list after every end. Another search or another description empties it. Whenever the dialog
  begins, the list is adapted to the description of that moment, which may have been read again, and to the previous session.
- A port that fails is left out and named with its reason; the devices already found on it stay.
- A device that is NotIdentified keeps this sign in the main window while it is connected.
- The kinds and the rule for Previous are in [research.md](research.md) R-18 and R-19.

## States of the connection

```text
Offline ──connect──> Connecting ──ok──> Online ──disconnect──> (question) ──> Offline
   ^                     │                 │  ^
   └──failed, cancelled*─┘                 │  └──connect again──┐
                                           └──no answer, port──> Lost ──disconnect──> (question) ──> Offline
```

- \* After a failure or cancellation the state is the one before, so Lost stays Lost and keeps the old values.
- Online → operation (loading, changing a value) → Online or Lost. Visible rows are read between operations. The reading for a
  comparison is no operation: it goes on beside everything else, whenever no visible row is waiting.
- Disconnecting is possible in every state. A running operation is cancelled first; the report of a writing is shown before.
- The connection is bound to the bytes of its description (FR-021). Another file with the same bytes keeps it; with
  others the question is followed by Offline.
- Lost: the port is released; values are old; entries are not possible.
- After "connect again" the device is compared with the earlier one; if it differs, the online values are emptied.
- The question is asked if values were changed singly in the device and not loaded since: load now (Online only) or
  save what is known as an incomplete version (Lost only), go on without it, or stay.
- After communication settings were changed, `Reconnection.Now` in the report of feature 002 means Lost. "Connect
  again" then asks, starting with the former settings, because the description does not tell which parameter holds which
  setting; the report names the new values. `Later` keeps Online and shows a hint in the report.

## Saving

| Situation | Offered |
|-----------|---------|
| edits of the last version | new version (preselected), update the last one, new file |
| edits of an older version | new version, new file |
| values loaded from the device, file open | new version (preselected), update the last one, new file |
| values loaded from the device, no file open | the new or existing file chosen before |

- "Update" needs a confirmation. The text depends on what is lost: a version edited by hand, read from a device, or the
  copy made before a restore.
- After a successful save the edits are empty. The list of values changed in the device becomes shorter by what was loaded
  from it. After a failure nothing is lost.
- Parameters of the version that the description does not have cannot be saved again; the dialog names them.
- "Save as" makes a new file from the version that is shown, with its edits. Without edits it is a copy with the same
  origin, time and program.
- A comparison of versions takes them as they are saved, without edits.
- Secrets are left out unless the user agrees in the dialog; the choice is not remembered. "Update" without this
  consent names the secrets that the last version holds as lost.

## Where the rules are tested

| Requirement | Test in `Configurator.Core.Tests/Workspaces` |
|-------------|------|
| FR-003, FR-004 | saving interrupted at every step; last version replaced; changed meanwhile by another program |
| FR-006, FR-038, FR-039 | every way of leaving a state with unsaved or online changes asks |
| FR-021 | other file while online: same bytes, other revision, other device |
| FR-015a | order of attempts as a list; every device of a line with several is found; what is given is the only value tried; stopping after each attempt keeps the devices |
| FR-014 | in `Configurator.App.Tests`: "Connect" only with a chosen device; given values; the port is free before the dialog closes |
| FR-015b | no request before "Scan"; same model at another address, other serial number, unreadable identity: no mark |
| FR-015c | description without identification: only the chosen item is read; never a secret one; a write still needs the confirmation of the model |
| FR-016, FR-017 | order of requests of the simulated device after scrolling |
| FR-018 | no write request in any test without a confirmation |
| FR-027, FR-029 | all three kinds of comparison; agreement with `VersionComparer` |
| FR-031, FR-032, FR-037 | availability of commands; every needed decision left out once |
| FR-041 | in `Configurator.App.Tests`: the window reacts while the device does not answer, and while a large file is opened |

Confirmed on 2026-12-28, before FR-015a to FR-015c were added, by breaking the rules in a temporary copy: 55 violations, at least one for each requirement of the table; each of
them makes a test fail. Some rules of the window (questions before leaving, decisions in the dialogs, disabled commands) are tested in
`Configurator.App.Tests`.

Confirmed in the same way on 2026-12-29 for FR-014 and FR-015a to FR-015c: 38 violations, 25 in the library and 13 in the window; each of
them makes a test fail, and the unchanged copy passes.

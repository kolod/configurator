# Research: User Interface

Measurements are from a trial program on Windows 11 (2026-12-28), built with .NET SDK 11 for `net48`; it is not part of
the repository. Windows Forms documentation was read through Context7.

## R-1 Tree with a table

- **Decision**: `DataGridView` in virtual mode (`VirtualMode`, `CellValueNeeded`). The grid knows only the number of
  visible rows; `RowTree` keeps the flat list of opened rows. The first column paints the indent, [+] or [-] and the
  number. Row heights are equal.
- **Rationale**: .NET Framework has no tree with columns like `QTreeView`. The trial with 2,000 parameters: showing
  31 ms, scrolling 6 ms (longest 13 ms), opening all to 5,200 rows 7 ms, opening one parameter 6 ms.
- **Found in the trial**: reducing `RowCount` by thousands of rows takes 0.5–0.8 s; `Rows.Clear()` before setting it
  takes 31 ms. So closing many rows clears first and restores the position; closing one parameter does not need it.
- **Alternatives**: `TreeView` beside a `ListView` (two controls to keep in step, no editing of cells); ObjectListView
  (GPL, a further dependency); WPF (against the technology section of the constitution); an own control (scrolling,
  keyboard and accessibility would have to be written again).

## R-2 Editing in the table

- **Decision**: an own cell class for the value column. A parameter with options gets an own drop-down editor (a
  `ComboBox` with `IDataGridViewEditingControl`), every other one the standard text editor. Special values are offered in the
  drop-down as well, where text entry stays possible. The entry is checked when it ends; an invalid one keeps the editor open
  with the reason, and Esc restores the old value.
- **Rationale**: tried out: both editors work in one column in virtual mode. The built-in combo box cell would need an
  own cell object in each row, which gives up virtual mode.
- **Found in the trial**: `InitializeEditingControl` of the base class must be called first, because it creates the
  editing panel; without it the first entry crashes with a `NullReferenceException`.

## R-3 One executable

- **Decision**: `Configurator.Core.dll` and `YamlDotNet.dll` are embedded as resources and loaded by
  `AppDomain.AssemblyResolve`, registered before any method that uses them. The third-party notices are embedded and
  shown in "About".
- **Rationale**: tried out: 0.66 MB in total; loading both and reading a description of 360 items takes 0.17 s. The
  shipped library is the same build that the tests used.
- **Alternatives**: compiling the sources into the executable, as in hdd-backup (does not solve YamlDotNet, and the
  executable would see the internal members, among them the writing methods); ILRepack or Costura (a further build
  dependency for a few lines of code).

## R-4 Reading the visible rows

- **Decision**: one background thread owns the session (`DeviceWorker`). It takes the next work in this order: a
  command of the user, visible rows without a value, further rows that a comparison needs. The window only replaces
  the list of visible rows; a row that has left the view before its request is no longer in the list. One step reads
  at most four rows and the items that they need, then the values are handed to the window.
- **Rationale**: `DeviceSession` allows one operation at a time and blocks. `ItemReading` of feature 002 can already be
  continued in steps; it counts silent requests and remembers over all steps that a device ignores joint
  requests. With 0.11 s per request the first values appear in under 1 s and 30 rows in under 4 s.
- **Alternatives**: `DeviceReader.Read` for each step (would forget between steps that the device is silent or ignores
  joint requests); reading everything after connecting (40 s for a real converter; the user asked for the visible rows).

## R-5 What is read together with a row

- **Decision**: before a row its scale and decimal places, and the items of its visibility condition. Limits and the
  write condition are read only when an entry is prepared, which `ChangePlanner` does. Until the visibility is known,
  the row is shown.
- **Rationale**: a value without its scale cannot be displayed; everything else would delay the visible values.

## R-6 Testable logic

- **Decision**: the worker does one step for each call (`RunNext`); in the program a thread calls it in a loop and passes the
  results to the window through its `SynchronizationContext`. Tests call the steps themselves, with the virtual clock
  of the simulated device. The state is changed only on the thread of the window.
- **Rationale**: results do not depend on timing, and there is no lock around the state.

## R-7 Updating the last version

- **Decision**: `ParameterArchive.ReplaceLast(expected, version)`: one save with the existing steps (temporary file,
  check, replace) that leaves out the last entry and adds the new one with the **next** number. If the last version in
  the file is not the expected one, because another program has saved meanwhile, it is refused.
- **Rationale**: an archive with one version stays valid, since both happen in one step. Reusing the number would make
  one number stand for two contents, e.g. in a report that names the copy. Gaps are allowed by the format, so older
  programs read such files.

## R-8 Values changed offline

- **Decision**: `OfflineEdits` holds new raw values over the chosen version; everything shown and checked uses both
  together. Saving makes a draft with the origin `manual`, the identity and the connection of the version it came from.
  "Save as" writes a new file with the same description, byte for byte, and this one version.
- **Rationale**: raw values stay exact if a scale is edited too. Existing types suffice.
- The write condition ("only while stopped") is not checked offline: it is about the equipment at the time of writing.

## R-9 Languages and sizes

- **Decision**: texts in `App*.resx`, embedded like those of the library. Layouts use `TableLayoutPanel` and
  `FlowLayoutPanel` with automatic sizes, no fixed positions. After a change of language all windows apply their texts
  again. Fonts: Segoe UI, for Japanese Meiryo UI, as in hdd-backup. A test opens every window in six languages, at
  normal and double font size, and compares the needed size of every text with its control.
- **Decision**: DPI awareness "system" in the manifest. Per-monitor awareness needs an `app.config`, that is a second
  file next to the executable; on a second monitor with another scale Windows scales the picture.

## R-10 Numbers

- **Decision** (of the user, 2026-12-28): the comma and the point are both accepted as the decimal separator,
  independent of the regional settings and of the language of the program. Numbers are shown with the separator of the
  regional settings of Windows. Separators of thousands are neither shown nor accepted; a text with two or more
  separators is refused.
- **Rationale**: the key of the numeric pad and the habit differ from the regional settings. "1.234" always means
  1.234; a user who meant 1234 sees the value in the row, and online also in the confirmation, before it is written.
  Limits and steps refuse most such mistakes as well.

## R-11 Descriptions

- **Decision**: shipped are the files `devices/*.yaml` directly in this folder; subfolders are **not** embedded. The
  program also offers `devices\*.yaml` next to the executable, and any file by a dialog. If both have the same
  identifier, both are listed with revision and place.
- **Rationale**: `devices/GMTCNT/` on the computer of the user is private; a pattern with subfolders would silently
  put it into every local build. A test checks the embedded list against the files that git knows.

## R-12 Settings

- **Decision**: `Configurator.ini` next to the executable: language, size of the window, widths of columns, last
  folder, last port and settings. Written when the program ends, only if something changed; failures are ignored.
  Values that cannot be used are replaced by defaults.

## R-13 Closing and unexpected errors

- **Decision**: closing first stops a running writing after the current request and shows its report. Then it asks about
  unsaved and online changes, cancels any other operation and only then releases the port. (The question does not come
  first, because the report would appear above it, and nothing can be saved while the device is being written.) An unexpected error shows a
  text that can be copied and leaves the program running, so that values can be saved; if it came from the thread of the
  device, the port is released and the state is "connection lost".
- **Rationale**: killing the thread during a write would leave a result that nobody sees.

## R-14 Tests of windows

- **Decision**: xUnit tests that create the windows on an own STA thread; no tool for remote control of windows. One
  test copies only the executable into an empty folder, starts it with a file and closes it.
- **Rationale**: enough for texts, availability of commands and the path from entry to confirmation. Creating windows
  on the build server has not been tried; if it is not possible there, these tests must be reported as skipped, not as
  passed.

## R-15 Including marked parameters

- **Decision**: `ChangePlanner.WithIncluded` makes the new plan from the values that the first plan has read.
- **Rationale**: `PlanRestore` reads the whole device, about 40 s for a real converter, which is not acceptable for
  every box. It is safe: the plan already holds the present values of all parameters and of everything they depend on,
  and `ChangeExecutor` reads the planned items again before the first write.

## R-16 Connection and description

- **Decision**: a connection is kept for another file only if the bytes of the description are the same.
- **Rationale**: the session converts and writes by its own description. With another revision the same number may
  have another address or scale, and a plan would show something else than it writes. Comparing bytes needs no rules
  about which differences are harmless.

## R-17 Order of the search

- **Decision**: `SearchPlan` gives the next attempt and is told whether the last one was answered. First round: the saved
  settings once on every port, the recognised adapter first, then the port with the last known name, then the others.
  Second round: the factory settings once on every port that has not answered, unless they are the saved ones.
  Third round, port by port, those that answered first: if the port has answered, only the remaining addresses with
  that speed and frame; otherwise the speeds from the highest, for each the frames in the order of the description, for
  each the addresses upwards. The first answer drops everything else on that port.
- **Decision**: a value given in the dialog replaces that of the saved settings and of the description. Without a saved
  connection the first round is left out.
- **Rationale**: the first two rounds cost one timeout and its repetitions each for a port. The second one was added by the
  user, because a new device usually has the factory settings and would otherwise be reached only after many minutes. The
  first is made on all ports, because the adapter of the user's converter has no serial number and is never recognised
  with certainty; the identity decides about the mark, not the adapter. The plan has no port and no clock,
  so its order is tested as a list.
- **Duration**: an attempt without an answer lasts the timeout. Eight speeds, four frames and 247 addresses at 0.5 s are
  66 minutes for each port. So the dialog shows the longest remaining time, updated with every answer, and values that
  are known shorten it: with speed and frame given it is 2 minutes.
- **Alternatives**: a shorter timeout for the search (slow devices would be missed; the user can set it); searching ports
  in parallel (several threads for a rare case).

## R-18 What counts as found

- **Decision**: a valid answer or a refusal means a device, as before. It is asked for its identity at once on the same open
  port, and then belongs to one of these kinds:

  | Kind | When |
  |------|------|
  | Previous | not another type, and it is the device of the previous session (R-19) |
  | Identified | there are `match` rules, and all of them and the firmware range are fulfilled |
  | NotIdentified | there are no `match` rules, or one of them or a limited firmware could not be read |
  | OtherType | a rule of `match` or the firmware range is not fulfilled |

  OtherType is listed too: it proves the settings of the line, and connecting to it only reads; loading into it is blocked.
- **Decision**: the item to read is the `probe`, then the first one of `match`, then the first readable parameter that function
  03 can read and that is not secret. If there is none, the search ends with `NotSearchable` and the dialog says so.
- **Decision**: an attempt of the full search is asked once. The number of repetitions applies to the saved and the factory
  settings, to reading the identity and to connecting.
- **Rationale**: repetitions would multiply an hour; a device that answers at all is found again by a second search.
- **Alternative**: keeping the session of each device open: impossible, since devices on one line share the port. The port is
  released when the search ends, and "Connect" opens it again.

## R-19 The previous session

- **Decision**: it is the connection of the open file; without one, the last successful connection since the program was
  started, made with the same bytes of the description; otherwise the one in `Configurator.ini`, if the identifier of the
  description is the same. The settings file also remembers this identifier, the model and the serial number.
- **Rationale**: whoever opens the file of device B after working at device A expects B. A failed attempt says nothing about a
  device. The settings file has no bytes to compare; a wrong guess costs one request, and the identity decides anyway.
- **Decision**: a device is the previous one if its serial number is the saved one. If neither side has a serial number, the
  model must be the same **and** speed, frame and address too. A known difference of the model or the serial number excludes
  it; the firmware does not count, because it can be updated. If only one side has a serial number, or neither a model nor a
  serial number is known, there is no mark.
- **Rationale**: many devices have no serial number, and several of one model stand on one line. Without the second
  condition all of them would be marked.

## R-20 The dialog runs the search

- **Decision**: the dialog is given the `Workspace` and shows `Workspace.FoundDevices`. The search is an operation of its own
  (`Searching`) and leaves the state of the connection as it is: Offline or Lost. The dialog still returns a
  `ConnectionRequest`, and the main window connects. The list stays until the next search or another description, so it is
  there again if connecting fails.
- **Decision**: "Scan" becomes "Stop" while searching. "Connect", "Close" and Esc stop the search first and wait until the
  port is released, at most for one request.
- **Rationale**: `DeviceWorker` already hands results to the thread of the window, so a search behaves in tests like every
  other operation, and only one thing uses a port at a time.

## R-21 List with pictures

- **Decision**: the standard `ListView` with large icons and groups. A label has only port and address, e.g. "COM5 · 3"; the
  kinds of R-18 are the headings of the groups. A picture drawn in code shows a device, with a red heart for the previous
  session, a question mark if not identified and a crossed circle for another type. Everything else about the chosen
  device (model, serial number, speed, frame, warning) stands below the list in a wrapping label.
- **Rationale**: tried out on Windows 11: a label is cut after two lines, already with "COM5, Adresse 1" and a name at double
  size, while a heading has the whole width. The heading makes the mark a text and not only a sign, and screen readers know
  the control. Headings keep the font of the system, whatever font the window has.
- **Alternatives**: owner-drawn list (accessibility and keyboard to be written again); a table (not what the user has drawn).

## R-22 Colours of rows

- **Decision**: fixed colours, set for each cell while it is drawn (`CellFormatting`):

  | Meaning | Where | Colour | Contrast on white / on "different" |
  |---------|-------|--------|------------------------------------|
  | different | background of the row | `#FFE8B0` | — |
  | usual text | number, name, value and all other columns | black | 21.0 / 17.4 |
  | not the default value | text of the value, bold | `#0B4FA8` | 7.8 / 6.5 |
  | read-only | text of number and name | `#5F5F5F` | 6.4 / 5.3 |
  | restricted writing | text of number and name | `#8A2A7A` | 7.8 / 6.5 |
  | chosen row | background, all text white | `#0A5CAD` | 6.7 |
  | chosen row that is different | background, all text white | `#7A5200` | 6.9 |

- **Decision**: these colours are used only if no high-contrast theme is on, the colour of windows is white and that of
  their text black. Otherwise only the colours of the theme are used; bold, signs and details remain. It is decided again
  whenever Windows reports other colours.
- **Rationale**: calculated by the formula of WCAG 2; the least is 5.3 to 1. White on the usual blue of a chosen row has only
  4.499 to 1 on Windows 10 and 11 (`#0078D7`) and 2.9 to 1 on Windows 7 (`#3399FF`), so the table needs a darker one of its
  own. A second one for different rows keeps this property visible when the row is chosen; colours of the text give way to
  white there, and the details name them. No red and green, which many people cannot tell apart, and no red at all, because
  nothing here is an error.
- **Tried out** on Windows 11: a picture of all combinations; drawing the whole table takes 5.4 ms instead of 5.1 ms.
- **Alternatives**: mixing colours from those of the theme (the contrast cannot be promised); colouring cells by
  `DefaultCellStyle` of the rows (needs an own object for each row, which gives up virtual mode).

## R-23 Comparing with the default value

- **Decision**: the default value of the description is converted into a device value, and both device values are compared: a
  special value and an option directly, a number by the scale without rounding (`ValueConverter.FindRaw`). If the scale depends on
  another parameter, that of the same source is used. If the conversion gives nothing, there is no emphasis.
- **Rationale**: tried with a real description: 289 default values take 0.33 µs each, so nothing is stored in advance; 27 of them
  depend on the value of another parameter.
- **Alternatives**: comparing displayed texts (would call values equal that differ behind the last decimal place).

## R-24 Reading diagnostic values

- **Decision**: loading reads the measured values (`volatile`) last, in a second step of the same reading; so do the copy before a
  restore and a comparison of everything. Parameters that can only be read, but are not measured, such as the rated power,
  belong to the first step, because a version is incomplete without them.
- **Decision**: if the third request in a row without an answer asks for a measured value, the register that answered last in
  this session is asked once more. If it answers, the count starts again and the reading goes on; if not, the device is
  lost, as before. This also holds for the visible rows. The same
  check is made when a joint request and its first item are silent: without it the rest of the block would get the reason
  "timeout" without being asked, and readable values would be missing (SC-010b).
- **Rationale**: tried with the simulated device: six measured parameters to which the device is silent end the reading as
  "device lost". Read together with the settings, they cost all settings of the backup. Read last, everything else is saved,
  but the reading still counts as interrupted, and then feature 002 refuses to plan a restore. Nobody noticed so
  far because measured values were not read. For all others the short way to "device lost" stays.
- **Cost**: for the same real description 52 requests instead of 41, for 353 values instead of 313. In one step
  it would be 47; five requests are a small price for a backup that does not depend on measured registers.
- **Alternatives**: a list of registers that a device does not answer (state that would have to be saved); ending the second
  step at the first silence (values that were never asked for would get the reason "timeout").

## R-25 Files with diagnostic values

- **Decision**: they are written like all other values, into `values` or, with the reason, into `unread`. The number of the format stays 1.
- **Rationale**: tried with the present build: it opens such a file without a problem and calls it complete. When it
  loads the version into a device, it lists the measured values as excluded and writes none. A version that it saves after
  editing is without them; the former versions stay as they are. There has been no release, so nobody but the user has such a build.
- **Consequence**: files of the present build have no measured values and stay complete. The mode "everything" counts these
  values as present on one side only when such a file is compared with a new one; that is true, and "settings" does not show it.

## R-26 What a restore shows

- **Decision**: the plan of feature 002 keeps naming every measured value of the version that differs with the reason
  "measured". The dialog shows these at the end under a heading of their own with their number, not among the
  exclusions that the user has to look through. A single change of a measured value is refused by the planner too.
- **Rationale**: a version now holds dozens of such values, and nearly all differ. Among them a parameter that is excluded
  because its condition is not met would be overlooked, which is a danger. Feature 002 (FR-029) still gets every
  exclusion with its reason.
- Parameters that can only be read, but are not marked as measured, stay in the list of exclusions: a different rated
  power or firmware tells that the values belong to another device.

## R-27 Choosing the mode of a comparison

- **Decision**: while a comparison is shown, the list "Show" has two entries instead of "Compare…": "Comparison: settings" and
  "Comparison: everything". The menu "View" has the item "Compare diagnostic values too" with a tick. Every new comparison begins with
  "settings"; other sources are chosen by the command "Compare" as before.
- **Rationale**: the list always shows its present entry, so the mode is visible without a further control in a bar that has
  little room in German at 200%. The number of differences in the source line names the mode too.
- **Alternatives**: a second list or a box in the bar (empty most of the time); a choice in the dialog before the comparison
  (the mode has to change while it is shown).
- File and device side by side and the background without a comparison always follow the rules of "settings" (FR-009b).

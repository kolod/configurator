# Contract: Screens

Texts are given in English; the program takes them from resource tables.

## Main window

```text
┌ File  Edit  Device  View  Help ────────────────────────────────────────────────────────┐
│ [Open] [Save]  Version: [3 · 2026-12-28 10:12 · read from device · "after repair" ▾]     │
│ [Connect] [Load from device] [Load into device]  Show: [Values ▾]  [Search…        ]     │
├────────────────────────────────────────────────────────────────────────────────────────┤
│ Number        │ Name              │ Value     │ (Device)  │ Unit │ Description           │
│ [-] Basic settings                │           │           │      │                       │
│   F0.07       │ Maximum frequency │ 50.00     │ ≠ 60.00   │ Hz   │ …                     │
│   [+] F1.02   │ Rated current     │           │ 2 differ  │      │                       │
├────────────────────────────────────────────────────────────────────────────────────────┤
│ Details of the chosen row: full description, limits, default, options, raw value         │
├────────────────────────────────────────────────────────────────────────────────────────┤
│ Online · Model X · COM7 · address 1 · description not verified   [progress] [Cancel]     │
└────────────────────────────────────────────────────────────────────────────────────────┘
```

- Columns: number (with the tree), name, value, unit, description. The second value column appears between value and unit
  only with two sources; both headers then name their source. A closed row shows there how many values differ below it.
- "Show": Values; File and device; Compare…. While a comparison is shown, "Comparison: settings" and "Comparison: everything" take the
  place of "Compare…". The line below names the mode with the number of differences.

### Colours of rows

| Place | Emphasised if |
|-------|---------------|
| background of the row | the value differs between file and device, or between the two sources of a comparison |
| text of the value, coloured and bold | it is not the default value |
| text of number and name, grey | read-only |
| text of number and name, violet | writing is restricted by a condition |

- The rules are in [data-model.md](../data-model.md), "Emphases of a row"; the colours in [research.md](../research.md) R-22.
- A chosen row has white text on a dark blue background, or a dark brown one if it differs; bold stays.
- With a high-contrast theme, or if windows are not black on white, only the colours of the theme are used.
- They cannot be switched off. The details name each of them in words, and all signs stay.

## Commands

| Command | Keys | Available when | Otherwise it says |
|---------|------|----------------|-------------------|
| Open | Ctrl+O | no operation | — |
| Save | Ctrl+S | offline edits, or loaded values that are not saved yet | nothing to save |
| Save as | Ctrl+Shift+S | a version is shown | open a file first |
| Undo entry / all entries | Ctrl+Z / — | offline edits; takes back that of the chosen row, or else the last one. In a text box Ctrl+Z belongs to the text | there are no changes |
| Connect | F9 | offline or lost, no operation; when lost, again with the same settings, without the dialog if the port is there | — |
| Disconnect | F9 (when lost only from the menu) | connecting, online or lost | connect first |
| Read again | F5 | online, no operation | connect first |
| Load from device | Ctrl+D | online, no operation | connect first |
| Load into device | Ctrl+U | online, file open, no operation | open a file first / connect first |
| File and device | Ctrl+B | online or lost, and file open | what is missing |
| Compare | Ctrl+K | a file is open, no operation | open a file first |
| Only differences | — | comparison | start a comparison first |
| Compare diagnostic values too | — | comparison; a tick shows the mode "everything" | start a comparison first |
| Show hidden parameters | — | a table is shown; a tick shows that it is on | open a file first |
| Next / previous difference | F8 / Shift+F8 | comparison or both values shown | start a comparison first |
| Search | Ctrl+F | a description is known | — |
| Open / close row, all rows | Right / Left, Ctrl+Plus / Ctrl+Minus | a table is shown | — |
| Edit value | F2, Enter, typing | writable row that is no diagnostic value; offline: file open; online: no operation; not in a comparison and not after a loss. With file and device side by side the entry is for the device while it is connected | reason in the status line |
| Exchanged frames | F12 | there was a connection | — |
| Cancel | Esc | an operation is running | — |

A command that is not available is disabled, and its tooltip names the missing step (FR-031).

## Dialogs

| Dialog | Content | Rules |
|--------|---------|-------|
| Problems of a file | position, message; "Copy" | the file open before stays |
| Choose a description | name, manufacturer, revision, verified or not, place; "Other file…" | only without an open file |
| Connection | devices found; protocol and its settings; "Scan", "Connect", "Close" | see [Connecting](#connecting) |
| Device found | what was compared with the description and the file, with results | shown if something differs or is unknown; otherwise the status line suffices |
| Save | new version / update the last / new file; the number of measured values that could not be read, if any; comment; "save secret values" if there are any | new version preselected; secrets not ticked, with a warning when updating would lose them |
| Update the last version | what is lost | "Cancel" preselected |
| Incomplete reading | missing parameters with reasons | save as incomplete (only "Save" if nothing but measured values is missing) / not now; "Not now" is preselected and keeps the values as not saved |
| Change a value | device, port, address; parameter; present → new value (secrets masked); marks, warnings and decisions | short if there are no decisions; "Cancel" preselected |
| Load into the device | device; version; changes; excluded with reasons and boxes to include marked ones; at the end, under a heading with their number, the measured values, which are never written; unlocking and commit steps; decisions; "do not save the present values first", not ticked; passwords | changing a box makes a new list from the values already read; "Write" is disabled until all decisions are made; "Cancel" preselected. What is needed stands apart from what may be chosen. One box for each condition that cannot be checked, for all its parameters; it is emptied when their list changes. Enter in a password does nothing |
| Report of writing | result of every parameter, saved copy or why it could not be saved, last comparison, restart; "Copy" | shown also after a cancellation or failure; a single written value needs no dialog, only its result in the row and in the status line; a failure is shown |
| Going offline | which values were changed in the device. Online: load now / without / stay online. After a loss, at once: connect again / save as incomplete / not now. When leaving a lost device: save as incomplete / without / cancel | the last answer is preselected; loading and saving count only if the user really saves |
| Other description | the file does not fit the connected device description; disconnect and open / cancel | "Cancel" preselected |
| Unsaved values | save / discard / cancel | "Cancel" preselected |
| Choose the other side | two lists, each with the device, the versions of the open file and those of a second one; "Second file…" | two different sources are needed; warns if the second file has another description; another device type is refused |
| Exchanged frames | time, direction, bytes, hidden bytes as `**`; "Copy" | does not block the main window |
| About | version, author, licence, third-party notices | |

Language: menu View, each language by its own name; applied at once.

## Connecting

The choice between a direct connection, a router and a converter, and what the other windows show for them, came with
[feature 004](../../004-modbus-router/contracts/screens.md). The following is the direct connection.

```text
┌ Connect to the device ───────────────────────────────────────────┐
│ Example Drive X200                                               │
│ ┌ Previous session ───────────────┐  Protocol  [Modbus RTU    ▾] │
│ │  [▣♥]                           │ ┌ Connection settings ─────┐ │
│ │ COM5 · 3                        │ │ Port     [Any          ▾]│ │
│ │ Not identified ──────────────── │ │ Speed    [Any          ▾]│ │
│ │  [▣?]     [▣?]                  │ │ Format   [Any          ▾]│ │
│ │ COM5 · 7  COM5 · 9              │ │ Address  [Any          ▾]│ │
│ └─────────────────────────────────┘ │ Answer in  [500] ms      │ │
│ model, serial number, speed, frame; │ Repetitions [2]          │ │
│ warning of the chosen device        └──────────────────────────┘ │
│ COM5, 38400 8N1, address 12 – at most 18 min left   [▓▓▓░░░░░░]  │
│ [Scan]                                      [Connect]  [Close]   │
└──────────────────────────────────────────────────────────────────┘
```

- Opening sends nothing. "Any" is preselected in the four lists; speed and address also take a typed number. Speeds and frames
  of the description are listed. The saved settings are named in the line below, and that they and the factory settings are
  tried first.
- Several serial interfaces of a description are entries of their own in "Protocol"; that of the previous session is chosen at
  first, otherwise the first one. Without any, a message comes instead of the
  dialog.
- The protocol of OVEN (AQTECK) works directly and through a router, but not through a converter of another manufacturer: if one answers, it
  is declined without a question, and a text gives the reason. If one is connected already, "Scan" is disabled with the same text. A device that occupies several addresses offers only those at which it can begin; for another number a text names
  the possible ones.
- "Scan" empties the list, starts and becomes "Stop"; the settings are disabled meanwhile. A device appears at once, and the
  first one is not chosen by the program. The end is told: how many devices, which ports could not be used and why.
- While searching on lines with other devices these get the read requests too; a text says so before the search.
- "Connect" needs a chosen device; a double click does the same. It is allowed while searching and stops the search first.
- Groups: previous session, found, not identified, other type. The text of "not identified" warns that the device may be of
  another type and its values may be shown wrongly; it is below the list as soon as such a device is chosen.
- Enter means "Connect" if a device is chosen, otherwise "Scan". Esc stops a running search, and otherwise closes.
- The list of ports follows adapters that are plugged in and out; a port that disappears becomes "Any" only when no search is
  running.
- After a failed connection the dialog comes again with the same list and settings. The list is also there when the dialog is
  opened later for the same description, with the groups for the previous session of that moment. After a lost connection
  "Connect" uses the former device without the dialog, as before.
- In the main window the source line shows "not identified" while such a device is connected.

## Entering a value

- A parameter with options gets a list; one with special values a list in which a number can be entered; the others a text
  box, which is masked for a secret and then begins empty.
- Enter, another row or any command finishes the entry, Esc restores the value. An invalid entry keeps the editor open,
  and the status line has the reason with the nearest valid values.
- Offline the value is kept in memory. Online the dialog "Change a value" follows; if the device already has the value,
  only the status line says so.

## Loading from the device

1. If loaded values are not saved yet: the question about unsaved values.
2. Without an open file: choice of a new or an existing file. An existing one is opened and gets a further version; it is
   refused if it has another description. Nothing is read before this choice.
3. Reading, with "n of m" and "Cancel" in the status line; measured values come last.
4. If values are missing: the list with the reasons. Measured values alone
   do not lead to this question, unless the reading was cancelled or interrupted; then it comes also for them, and the list has them
   at the end. If nothing was read: only a message.
5. The dialog "Save"; it comes again after a failure. "Cancel" keeps the values: the status line says that they are not
   saved, and "Save" stays available, also offline.

Closing the window asks first about values that are not saved, then disconnects. Closing while saving waits for the file.
Closing while loading ends the reading without a further question; what was read so far is not kept.

## Start

`Configurator.exe [file.dpar]`. More than one argument or another option shows the usage in a message. A file can be
dropped on the window; more than one file is refused with a message.

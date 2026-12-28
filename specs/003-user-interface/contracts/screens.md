# Contract: Screens

Texts are given in English; the program takes them from resource tables.

## Main window

```text
┌ File  Device  View  Help ──────────────────────────────────────────────────────────────┐
│ [Open] [Save]  Version: [3 · 2026-12-28 10:12 · read from device · "after repair" ▾]     │
│ [Connect] [Load from device] [Load into device]  Show: [Values ▾]  [Search…        ]     │
├────────────────────────────────────────────────────────────────────────────────────────┤
│ Number        │ Name              │ Value     │ (Device)  │ Unit │ Description           │
│ [-] Basic settings                │           │           │      │                       │
│   F0.07       │ Maximum frequency │ 50.00     │ 60.00  ≠  │ Hz   │ …                     │
│   [+] F1.02   │ Rated current     │           │ 2 differ  │      │                       │
├────────────────────────────────────────────────────────────────────────────────────────┤
│ Details of the chosen row: full description, limits, default, options, raw value         │
├────────────────────────────────────────────────────────────────────────────────────────┤
│ Online · Model X · COM7 · address 1 · description not verified   [progress] [Cancel]     │
└────────────────────────────────────────────────────────────────────────────────────────┘
```

- Columns: number (with the tree), name, value, unit, description. The second value column appears between value and unit
  only with two sources; both headers then name their source.
- "Show": Values; File and device; Compare….

## Commands

| Command | Keys | Available when | Otherwise it says |
|---------|------|----------------|-------------------|
| Open | Ctrl+O | no operation | — |
| Save | Ctrl+S | offline edits, or loaded values that are not saved yet | nothing to save |
| Save as | Ctrl+Shift+S | a version is shown | open a file first |
| Undo entry / all entries | Ctrl+Z / — | offline edits | — |
| Connect / Disconnect | F9 | no operation | — |
| Read again | F5 | online, no operation | connect first |
| Load from device | Ctrl+D | online, no operation | connect first |
| Load into device | Ctrl+U | online, file open, no operation | open a file first / connect first |
| File and device | Ctrl+B | online and file open | what is missing |
| Compare | Ctrl+K | a file is open | open a file first |
| Next / previous difference | F8 / Shift+F8 | comparison or both values shown | — |
| Search | Ctrl+F | a description is known | — |
| Open / close row, all rows | Right / Left, Ctrl+Plus / Ctrl+Minus | a table is shown | — |
| Edit value | F2, Enter, typing | writable row; offline: file open; online: no operation | reason in the status line |
| Exchanged frames | F12 | there was a connection | — |
| Cancel | Esc | an operation is running | — |

A command that is not available is disabled, and its tooltip names the missing step (FR-030).

## Dialogs

| Dialog | Content | Rules |
|--------|---------|-------|
| Problems of a file | position, message; "Copy" | the file open before stays |
| Choose a description | name, manufacturer, revision, verified or not, place; "Other file…" | only without an open file |
| Connection | saved connection / entered settings / search | the saved one is preselected if there is one; the search shows the attempt and can be cancelled |
| Device found | what was compared with the description and the file, with results | shown if something differs or is unknown; otherwise the status line suffices |
| Save | new version / update the last / new file; comment; "save secret values" if there are any | new version preselected; secrets not ticked |
| Update the last version | what is lost | "Cancel" preselected |
| Incomplete reading | missing parameters with reasons | save / do not save |
| Change a value | device, port, address; parameter; present → new value; warnings and decisions | short if there are no decisions; "Cancel" preselected |
| Load into the device | device; version; changes; excluded with reasons and boxes to include marked ones; unlocking and commit steps; decisions; passwords | changing a box makes a new plan; "Write" is disabled until all decisions are made; "Cancel" preselected |
| Report of writing | result of every parameter, saved copy, last comparison, restart; "Copy" | shown also after a cancellation or failure; a single written value needs no dialog, only its result in the row |
| Going offline | which values were changed in the device; load / save incomplete / without / stay | "Stay online" preselected |
| Unsaved values | save / discard / cancel | "Cancel" preselected |
| Choose the other side | version of this file / second file and version / device | |
| Exchanged frames | time, direction, bytes, hidden bytes as `**`; "Copy" | does not block the main window |
| About | version, licence, third-party notices | |

Language: menu View, each language by its own name; applied at once.

## Start

`Configurator.exe [file.dpar]`. More than one argument or another option shows the usage in a message. A file can be
dropped on the window; more than one file is refused with a message.

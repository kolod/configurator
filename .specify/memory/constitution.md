# configurator Constitution

## Core Principles

### I. Equipment Safety First (NON-NEGOTIABLE)

The tool changes the parameters of devices that control motors, heaters and other machinery; a
wrong value can damage equipment or injure people.

- Reading, backup and comparison MUST NOT write any parameter to the device. If a protocol needs a
  write in order to read (e.g., selecting a parameter page or entering a password), the device
  description MUST declare it and the user MUST be told before it happens.
- Every write MUST be started explicitly by the user. Before the first byte is written, the
  application MUST show the target device (model, interface, address, and the router or converter
  in between, if there is one) and the list of changes (parameter, current value, new value) and
  MUST require confirmation.
- Before writing, the application MUST check that the connected device matches the device
  description (model and, where it matters, firmware version). A known mismatch MUST block the
  write. If the device cannot be identified by its protocol, the user MUST be told and MUST confirm
  the model.
- Every value MUST be validated against the type, range, step and allowed options of the
  description before it is written. Invalid values MUST be refused, never clamped or rounded
  silently.
- Read-only parameters MUST NEVER be written. Parameters marked in the description as dangerous,
  as communication settings or as device-specific (e.g., calibration, serial number, network
  address) MUST be excluded from a restore by default and included only by an explicit choice.
- A parameter that the description allows to be changed only while the equipment is stopped MUST
  NOT be written while the device reports that it is running. If the state cannot be read, the
  user MUST be warned.
- The application MUST NOT send start, stop, output control or factory reset commands as a side
  effect of another operation.
- Before a restore overwrites parameters, the current values MUST be read and saved as a new
  version in an archive, unless the user explicitly declines.
- Every written value MUST be read back and compared where the device allows it. A write with an
  unknown result (e.g., a timeout) MUST be reported as unknown, never as successful.
- An error MUST stop the operation and report the parameter, the cause, and which parameters were
  written and which were not. Cancellation MUST be possible between any two requests and MUST give
  the same report.
- All rules of this principle apply unchanged when the device is reached through a router or a
  converter. The router program MUST NOT send anything to a device on its own, MUST NOT repeat a
  request, and MUST NOT send a request that the main program has already given up.
- An agent (a program with a language model that uses the tools of the application) MAY read and
  MAY propose changes; it MUST NOT be able to write by itself. Every write that it proposes counts
  as started by the user only when a person has confirmed it in the window of the main program,
  after the display required above. A confirmation in the agent, a setting, an argument or an
  earlier confirmation MUST NOT replace this. All other rules of this principle apply unchanged.
- Access by agents MUST be off by default and enabled only by an explicit action of the user, who
  MUST be able to see that it is active and to end it at any time. Values that the description
  marks as secret, device passwords and keys MUST NOT be given to an agent.

**Rationale**: a wrong parameter in running equipment cannot be undone by a patch, and an agent can
err or be misled by what it reads.

### II. Faithful, Versioned Parameter Archives

- All devices MUST use one unified file format: a standard ZIP archive with the application's own
  file name extension, readable by common ZIP tools.
- An archive MUST contain exactly one YAML device description and one or more JSON value files,
  plus only such auxiliary entries as the format contract defines:
  - **YAML** holds what is known about the device model: its properties, parameters (address, type,
    unit, range, default, options, access, dependencies), grouping and help texts.
  - **JSON** holds the concrete values of one version, with the metadata that identifies it: time,
    author's comment, and the device model, firmware and serial number where they are known.
- Each JSON value file is one version. Together they form the version history of the device.
  Saving values MUST add a new JSON file; an existing version MUST NOT be changed. A version MAY be
  deleted only by an explicit, confirmed user action.
- Any two versions, and any version and the connected device, MUST be comparable parameter by
  parameter, and any version MUST be selectable for a restore.
- An archive MUST be self-contained: it MUST open and be restorable without any other file, using
  the description stored in it. If the description in an archive is replaced by a newer one, all
  existing versions MUST remain readable, or the replacement MUST be refused.
- Values MUST be stored without loss: the raw device value MUST be recoverable exactly. Numbers
  MUST be written independently of the OS regional settings.
- Parameters that could not be read MUST be recorded as such. An incomplete backup MUST be clearly
  marked as incomplete, never delivered as a complete one.
- Archives MUST be saved atomically (write a temporary file, then replace), so that an interrupted
  save leaves the previous archive intact.
- The archive layout and both schemas MUST carry a format version. An archive with a newer,
  unsupported format version MUST be refused with a clear message, never opened partially.
- Archives are untrusted input: entry names, sizes and content MUST be validated, and YAML MUST NOT
  be able to create arbitrary types or run code.
- Device passwords MUST NOT be saved in an archive unless the user explicitly agrees.

**Rationale**: a backup that is inexact, incomplete or unreadable years later is worse than none.

### III. Universal by Description, Independent of Interface

- The application MUST support different kinds of industrial devices (frequency converters, OVEN
  relays and controllers, and others) through device descriptions. Adding a device that uses an
  already supported protocol MUST require only a new YAML description, not a code change.
- Device-specific behavior MUST NOT be hard-coded in the UI or the core. Behavior that a
  description cannot express belongs in a protocol driver.
- Three layers MUST stay separate: **transport** (the physical interface, e.g., RS-485/RS-232
  through a serial port, USB, Ethernet, a router or converter), **protocol** (e.g., Modbus RTU,
  Modbus TCP, OVEN), and **device description**. A protocol MUST NOT depend on a concrete
  transport where its specification allows several.
- Communication settings (port, speed, parity, address, timeouts, retries) MUST be configurable,
  with defaults taken from the description.
- The parameter editor, validation, help and comparison MUST be generated from the description and
  behave the same for every device.
- A description MUST be validated when it is loaded, and errors MUST be reported with their
  position in the file.
- Each description MUST name its source (manual and revision) and MUST state whether it has been
  verified on real hardware; the UI MUST show unverified descriptions as such.

**Rationale**: the number of device models is open-ended; the amount of code must not be.

### IV. Portable & Compact

- The project delivers three programs: the main program; the router program, which passes the
  exchange of the main program on to devices at another place; and the bridge program, which passes
  the exchange between an agent and the MCP server (the part of the main program that offers its
  functions to agents) on. Each MUST be a single executable that runs without installation
  (copy-and-run from any folder or USB stick), and the main program MUST be fully usable with
  directly connected devices without the other two and without an agent. A further program requires
  an amendment. The other rules of this constitution for "the application" and "the executable"
  apply to all three programs, as far as a program has the function concerned.
- Localized UI resources and bundled device descriptions MUST be embedded in the executable that
  uses them. Additional user descriptions MAY be loaded from a folder next to it.
- The application MUST NOT write to the registry, install services/drivers, or leave files
  outside its own folder and the user-chosen paths. Optional settings MAY be stored in a file next
  to the executable; failing to write it MUST NOT be fatal.
- Third-party runtime dependencies MUST be avoided; any exception MUST be embedded, license-
  compatible, and justified in the feature plan. Executable size SHOULD stay under 5 MB.
- The executable MUST declare `asInvoker` in its manifest, since ports and sockets need no
  elevation, and MUST be DPI-aware.
- The application MUST work fully offline. It MUST NOT make network connections other than to the
  devices, routers, converters and bridges whose address the user gave, or, for the router program,
  to the main program whose address the user gave. The only exception is port forwarding by UPnP
  (next rule). A network port MUST be opened only by an explicit
  action of the user (a command in the window or on the command line) and MUST be closed when it is
  no longer needed.
- The bridge program MAY look for the internet router of the local network by UPnP and ask it for
  port forwarding, only if the user has chosen this after being told that the port can then be
  reached from the internet; it MUST be off by default. Only the port for the MCP server MUST be
  forwarded, never the port for the agent. The forwarding MUST be limited in time where the internet
  router allows it, and MUST be removed when it is no longer needed. Forwardings of others MUST NOT
  be changed, and answers of the internet router MUST be treated as untrusted input.
- An agent MAY connect to the MCP server through the bridge program or directly to the main program.
  All rules for agents apply equally to both ways.
- The connections between the main program and the router program, between the MCP server and the
  bridge program, between the bridge program and the agent, and between the main program and a
  directly connected agent MUST be authenticated on both sides and encrypted, without a possibility
  to switch this off, and with established methods only, never own cryptography. A port for an agent,
  whether of the bridge program or of the main program, MUST be reachable only from the same computer
  unless the user chooses another local address, and MUST NOT be forwarded by UPnP. Converters
  of other manufacturers that offer no protection MAY be used only after the user has been told so
  and has agreed.

**Rationale**: the tool is used on site, on arbitrary service laptops; zero setup matters.
An open network port gives access to the parameters of machinery, so it needs protection.

### V. Windows 7 – Windows 11 Compatibility

- Every supported OS version — Windows 7 SP1, 8.1, 10, 11 (x86 and x64) — MUST be able to run
  the same executable.
- Only .NET Framework 4.8 and Win32 APIs available on Windows 7 SP1 MAY be used unconditionally.
  Newer APIs MUST be feature-detected with a fallback.
- Any feature that cannot work on Windows 7 MUST be justified in the plan and degrade
  gracefully, never crash.

**Rationale**: the target audience includes legacy and offline machines.

### VI. English-First Engineering, Localized UI

- All source code identifiers, code comments, commit messages, specifications, plans, task lists,
  README, and other documentation MUST be written in English, regardless of the language used in
  requests or discussions.
- The UI default language MUST be English. The UI MUST also be fully localized into Ukrainian,
  German, French, Spanish, and Japanese.
- No user-visible string MAY be hard-coded; all UI text, including error messages and
  confirmation dialogs, MUST come from resource tables. Adding a string requires adding it for
  all six languages (English text as fallback is permitted only as an explicitly tracked TODO).
- Device texts (parameter names, options, help) come from the YAML description, not from resource
  tables. The schema MUST allow them in several languages; a bundled description MUST contain
  English, and a missing translation MUST fall back to English, or to the language the description
  has.
- The UI language MUST follow the OS UI culture when supported, otherwise English, and MUST be
  switchable manually at runtime.
- Layouts MUST accommodate longer translations (German/French) and CJK fonts (Japanese) without
  clipping.

**Rationale**: one working language keeps the codebase maintainable; localization reaches users.

### VII. Test-Verified Device I/O

- Core logic (descriptions, validation, value conversion, archives, version comparison, protocols,
  backup and restore) MUST live in a UI-independent layer. Transports MUST sit behind an
  abstraction, so that the logic can be unit-tested against simulated devices.
- Round-trip tests MUST exist for archives (save → open → compare, with several versions) and for
  devices (backup → restore → backup → compare) against a simulated device.
- Protocol encoding and decoding MUST be tested against reference frames from the protocol
  specification or captured from real devices, and against timeouts, damaged, truncated and
  exception responses.
- The exchange through a router MUST be tested without hardware, including delayed, split and
  broken network connections, wrong keys and foreign data at an open network port. The same applies
  to the exchange through the bridge, with a simulated MCP server, agent and internet router, and to
  the direct connection of an agent to the main program, with a simulated agent.
- Archive reading MUST be tested against damaged, truncated, malicious and unsupported files.
- Every bundled device description MUST pass automated schema validation.
- Every safety rule in Principle I MUST have at least one automated test.
- Before a release, a manual hardware checklist MUST be executed on at least one real device per
  supported protocol, and on at least Windows 7 SP1 and Windows 11.

**Rationale**: communication bugs stay silent until a restore fails; tests are the early signal.

### VIII. Simplicity

- Scope is limited to reading, editing, comparing and writing the parameters of industrial
  devices, and to backing them up to and restoring them from versioned archives.
- The router program only passes on the exchange of the main program; it MUST NOT read, interpret
  for its own purposes, change or store parameters.
- Access by agents is limited to the scope above and to device descriptions inside archives: an agent
  MAY create new archives, only in the one folder that the user has set for this, and MAY propose
  changes of the description and the values in the archive that is open in the main program, which
  take effect only after a person has confirmed them there. A description from an agent MUST be
  stored only inside an archive, never as a file of its own. An agent MUST NOT create, change or
  delete anything in the folder of device descriptions, overwrite an existing file when it creates
  one, or change any other file.
- The bridge program only passes on the exchange between an agent and the MCP server; it MUST NOT
  interpret, permit, change, show or store the content. The programs MUST NOT contain a language
  model or connect to one themselves.
- Features outside that scope (SCADA or continuous monitoring, data logging, process control,
  programming of PLC logic, firmware updates, cloud synchronization, scheduled backup, branching
  and merging of versions) require a constitution amendment.
- Prefer the simplest design that satisfies the principles above (YAGNI); abstractions MUST be
  justified by a concrete current need. The layers of Principle III are justified by it; a runtime
  plugin system is not.

**Rationale**: a compact tool stays reliable by staying small.

## Technology & Platform Constraints

- **Language**: C#.
- **Runtime**: .NET Framework 4.8 (ships with Windows 10 1903+ and Windows 11, installable on
  Windows 7 SP1 / 8.1). Newer .NET (Core/5+) MUST NOT be used as it does not support Windows 7
  without a large self-contained runtime that violates Principle IV.
- **UI**: Windows Forms (built into .NET Framework, Windows 7 compatible, small footprint).
- **Archive**: ZIP by `System.IO.Compression` from the BCL.
- **Data formats**: YAML for device descriptions, JSON for values, both UTF-8. The BCL has no YAML
  parser; the choice between an embedded library and an own parser of a documented YAML subset MUST
  be justified in the feature plan per Principle IV.
- **Device access**: `System.IO.Ports` and `System.Net.Sockets` from the BCL, or P/Invoke to Win32.
  No own kernel drivers; adapters use the drivers already installed in the OS.
- **Localization**: `.resx` resources compiled into the main assembly (no satellite folders in
  the shipped artifact).
- **Build**: SDK-style project targeting `net48`, `AnyCPU` (prefer 32-bit off), producing one
  executable per program; reproducible build via `dotnet build` / MSBuild.
- **Testing**: an xUnit- or NUnit-based test project that targets `net48`.

## Development Workflow & Quality Gates

- Work follows Spec Kit: specify → (clarify) → plan → tasks → implement. Each plan MUST pass the
  Constitution Check against Principles I–VIII before research and again after design.
- Every change that touches device write paths MUST be reviewed with an explicit Principle I
  checklist.
- Every change to the archive layout or to the YAML or JSON schema MUST update the documented
  format contract and MUST keep archives of earlier released versions readable.
- A change is mergeable only when: it builds with warnings treated as errors, all automated tests
  pass, no hard-coded UI strings were introduced, all six languages have entries for new strings,
  and all code/docs are in English.
- Releases MUST record the SHA-256 hash of each shipped executable and the hardware checklist
  results from Principle VII.

## Governance

- This constitution supersedes all other development practices for this project. Where a
  spec, plan, or task conflicts with it, the constitution wins until amended.
- Amendments require: a written proposal (in English) describing the change and its rationale,
  and a Sync Impact Report at the top of this file for the review of the amendment, removed before
  the amended file is committed. Dependent templates read this file at runtime.
- Versioning follows semantic versioning: MAJOR for removing or redefining a principle, MINOR
  for adding a principle/section or materially expanding guidance, PATCH for clarifications.
- Compliance is reviewed at every plan's Constitution Check and in every code review; any
  justified deviation MUST be recorded in the plan's Complexity Tracking table.

**Version**: 1.3.0 | **Ratified**: 2026-12-27 | **Last Amended**: 2026-12-31

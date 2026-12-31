# Contract: Core Library Surface

What later features (screens, communication, restore) use. Signatures are indicative; names and
responsibilities are binding.

| Member | Responsibility |
|--------|----------------|
| `DescriptionReader.Read(Stream, fileName)` → `ReadResult<DeviceDescription>` | description or `null`, and all problems |
| `DeviceDescription.Items`, `.Find(key)` | items with effective properties, in display order |
| `DeviceDescription.Parameters` | rows of the expandable table: `IsContainer` tells whether `Items` are the rows of a nested table |
| `LocalizedText.Get(language)` | text with the fallback order |
| `ValueConverter.ToDisplay(item, raw, values)` | displayed value and text, option or special name, or "unknown value" with the raw value |
| `ValueConverter.ToRaw(item, decimal or text, values)` | valid raw value; or invalid with reason, limiting item and nearest neighbours; or undetermined. Text is only for `text` items; the screen reads numbers in the user's format |
| `ValueConverter.Check(item, raw, values)` | the same result for a raw value: a chosen option or special value, or a value of a backup |
| `ConditionEvaluator.Evaluate(condition, values, item)` | true, false or unknown, and the explanation text; `item` is the owner of the condition, needed for `[*]` |
| `ParameterArchive.Create(path, descriptionBytes, version, includeSecrets = false)` | new archive; refuses an existing file |
| `ParameterArchive.Open(path)` → `ReadResult<ParameterArchive>` | checked content; the object is the state of the file at that moment |
| `ParameterArchive.AddVersion(version, includeSecrets = false)` | saves and returns the new state of the archive, whose last version is the added one, or the problems; `includeSecrets` only with the user's consent. A failure of the file itself is an `ArchiveSaveException` or another I/O exception |
| `ParameterArchive.ReplaceLast(expected, version, includeSecrets = false)` | the same, but deletes the last version in the same save; refused (`SaveFailure.LastVersionChanged`) if the last version in the file is no longer the expected one. Only after a confirmation by the user |
| `ParameterArchive.Path`, `.Description`, `.Versions`, `.DescriptionBytes` | file, description, versions in order of their numbers, and a copy of the description as stored |
| `VersionComparer.Compare(description, first, second, mode)` | differences in display order, items unknown to the description last; `mode` is `Settings`, without diagnostic items, or `Everything` |
| `Item.IsDiagnostic` | can only be read, or is volatile: saved, but never written |
| `ConnectionPlanner.FindSaved(description, saved, adapters)` | the saved connection on its adapter, if this is recognised without doubt; otherwise null |
| `ConnectionData.Route` | the way to a router or converter (`connection.route` in the [values](values-json.md)), or null for a direct connection; `AdapterInfo.Route` tells the same of a port. See the [surface for routes](../../004-modbus-router/contracts/routes-api.md) |
| `IdentityComparer.Compare(description, saved, values)` | match, mismatch or cannot be determined, with every check; saved identity is optional, `values` are the read raw values |
| `IdentityComparer.GetIdentity(description, values)` | model, firmware and serial number to save in a version |
| `ProblemText.Get(problem, language)` | localized message |
| `InterfaceDefinition.Accepts(settings)`, `Accepts(adapter)`, `CanUseRoute(kind)` | whether these settings, for example an address, or this adapter are possible with the interface |
| `SerialConnection`, `SerialSettings` | what all serial protocols have in common; `ModbusRtuConnection` and `OvenConnection` are different connections also with equal numbers |
| `RawValue.FromDecimal(number)`, `.Decimal` | a number with its own decimal point |
| `IInterfaceType` | name, address family, reading and check of settings and addresses, address step, which kinds of routes are possible |

Communication with devices (sessions, reading, search, changes and restore) is described in the
[library surface for devices](../../002-modbus-rtu/contracts/device-api.md), and the state of an open file and a connection in
the [library surface for the window](../../003-user-interface/contracts/workspace-api.md). The network is used only on the way to a serial
line, through a router or converter; devices with `modbus-tcp` can be described, but not connected yet.

- `values` is a read-only lookup from item to raw value; a missing item is unknown.
- Classes that only carry data, such as `Item` or `ValueVersion`, and enumerations are not listed.
- Models are immutable after reading and may be used from several threads.
- The current time and the program version are passed in by the caller.
- The description is stored in the archive byte for byte as it was supplied, including comments.
- No member depends on the culture of the current thread.

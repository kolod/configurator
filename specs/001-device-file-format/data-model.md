# Data Model: Device Description and Value File Format

Field-level syntax is in [contracts/](contracts/). This file describes the model after loading.

## Relations

```text
Archive 1 ── 1 DeviceDescription 1 ── 1..* Interface
   │                 ├── 1 Identification
   │                 ├── 0..* Group, OptionList, SubparameterSet, Condition
   │                 └── 1..* Parameter 1 ── 0..* Subparameter
   └── 1..* ValueVersion 1 ── * StoredValue / UnreadValue
```

A parameter without subparameters and a subparameter are both **items**: the things that have an
address and a value. A parameter with subparameters is only a container and the source of inherited
properties.

## Entities

| Entity | Main content |
|--------|--------------|
| DeviceDescription | format, id, revision, names, author, source, firmware range, verified, default encoding |
| Interface | id, type, type-specific settings; an unknown type is kept as unusable with a warning |
| Identification | expected values and the items holding model, firmware, serial; or "not identifiable" |
| Parameter | number, group, inheritable properties, subparameters |
| Item | key (`P02.01` or `P02.01[2]`), effective properties after inheritance |
| Representation | data type, encoding, scale, decimals, unit or options or bit texts, special values |
| Limit | constant, or a reference to an item; displayed units |
| Condition | comparison, `running`, name, `all`, `any`, `not`; explanation text |
| RestoreRules | unlocking, commit, restart |
| LocalizedText | one text, or texts by language |
| ValueVersion | sequence number, time, origin, complete, identity, connection, values, unread |
| RawValue | integer, 32-bit float, text, or bytes that none of these can represent |
| VersionDifference | item, kind (different, only in first, only in second, unread in first, unread in second), both values |
| Problem | severity, code, file, line, column, subject, arguments |

## Rules

- **Inheritance** (FR-023): for each property the subparameter's own value wins as a whole; objects are
  not merged. `unit`, `options` and `bits` exclude each other: setting one at the subparameter level
  removes an inherited other. `special` and `default` are read for the data type of the subparameter.
- **References** resolve to items. `[*]` means "the same subparameter as mine"; without a subparameter it
  resolves to nothing.
- **Cycles**: allowed for limits; refused among scale, decimals and visibility, and among named conditions
  including `running`.
- **Text fallback**: requested language, English, first language in the file.
- **Conversion**: displayed = raw × multiplier / divisor + offset, rounded half away from zero to the
  decimals. An entered value is accepted only if some raw value is displayed exactly as entered;
  otherwise the nearest valid neighbours are returned. If a referenced multiplier or divisor is unknown or
  zero, referenced decimals are outside 0–9, or the resulting scale is smaller than one unit of the last
  decimal place, the raw value is shown and marked, and input is undetermined with the reason. Factors
  outside 10⁻⁹–10⁹ are treated like zero.
- **Referenced numbers** are the displayed number of the other item, or the raw number if it has options. A
  special value (e.g. "no limit") is not a number: a limit or scale taken from it is unknown.
- **Order of checks for an entered value**: special value or option → data type range → conversion →
  step → minimum and maximum. The result is valid, invalid with a reason, or undetermined when a
  referenced value is not known. A known limit is applied even when the other one is unknown. The same
  checks apply to a raw value, e.g. from a backup.
- **Conditions** compare displayed numbers (raw for options and bits). Unknown are: an unread value, a value
  without a number, "less" or "greater" for a text, a boolean or a special value. `all` is false if one part
  is false, `any` is true if one part is true; otherwise one unknown part makes the result unknown.
- **Completeness** (`ValueVersion.complete`): a version is complete when every item of the description that is not volatile
  has a value. Items recorded as `write-only` or `secret` do not make it incomplete. Volatile items are saved too, but a missing
  one changes nothing.
- **Secrets**: a value of a `secret` item is replaced by the unread reason `secret` on saving, unless the
  caller passes the user's consent for this save.
- **Comparison** uses raw values, so it does not depend on scale or language. Two items without a value are not a
  difference, whatever the reasons. The caller chooses the mode: Settings leaves out every diagnostic item, that is a volatile one
  or one that can only be read; Everything compares all. Items unknown to the description are compared in both.
- **Firmware order**: the text is split into its groups of digits, which are compared as numbers; a missing
  group counts as 0. Text without digits cannot be compared, and the result is "cannot be determined".
- **Identity** of a connected device: the rules of `match`, the firmware range, and the saved model, firmware
  and serial number are compared; texts must be equal except for surrounding spaces. One difference makes a
  mismatch. It is a match only if everything could be compared and at least a rule, the model or the serial
  number agrees; otherwise it cannot be determined. A match without an equal serial number means only the same
  kind of device. Options and special values are compared by their number and are not a firmware version.

## Life cycle of a version

```text
draft in memory ──save──> stored (sequence number assigned, never changed)
```

A failed save leaves the draft in memory and the archive as it was. Deleting a version is not part of
this feature.

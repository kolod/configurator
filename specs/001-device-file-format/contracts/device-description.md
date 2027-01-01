# Contract: Device Description (YAML), format 1

One UTF-8 YAML 1.2 document. Anchors, aliases, tags and duplicate keys are errors. Both block and `{ }`
styles are allowed. Unknown fields are errors. Numbers are decimal, or hexadecimal with `0x`; the decimal
separator is a point. *Req.* = required.

## Common forms

- **text**: `Motor` or `{ en: Motor, uk: Двигун }`.
- **reference**: a parameter number, `"P00.03"`, `"P02.01[2]"`, or `"P02.05[*]"` (same subparameter as the
  referring item). Numbers are text exactly as printed in the manual, without `[`, `]` or surrounding
  spaces. Quote them, so that other YAML tools also read them as text.
- **number or reference**: `400` or `{ parameter: "P00.03" }`.
- Limits, steps, defaults and condition constants are in **displayed units**. Option values, special
  values and bit numbers are **raw**.

## Top level

| Field | Req. | Meaning |
|-------|------|---------|
| `format` | yes | `1`; a higher number is refused |
| `device` | yes | see below |
| `encoding` | no | `{ byteOrder: big\|little, wordOrder: big\|little }`, default `big`, `big` |
| `interfaces` | yes | list, at least one of a known type |
| `identification` | yes | rules, a probe, or `none` |
| `state` | no | `{ running: <condition> }` |
| `restore` | no | see below |
| `groups` | no | list of `{ id, name }`, in display order |
| `options` | no | shared lists: `<id>: [ { value, name } ]` |
| `sets` | no | shared subparameter names: `<id>: [ { id, name } ]` |
| `conditions` | no | shared conditions: `<id>: <condition>` |
| `parameters` | yes | list, in display order |

**`device`**: `id` (req.; letters, digits, `.`, `-`, `_`; one per model), `revision` (req.; integer ≥ 1),
`name` (req.; text), `manufacturer` (req.), `author` (req.), `source` (req.; manual and its revision),
`verified` (req.; `true`/`false`), `agent` (`true`: made or changed by an agent; default `false`), `category`, `firmware: { min, max }`, `license`,
`changes: [ { revision, text } ]`.

## Interfaces

Common: `id` (req.; must not equal an address family name), `type` (req.), `name`.

| Type | Address family | Fields |
|------|----------------|--------|
| `modbus-rtu` | `modbus` | `baudRates` (req.), `frames` (req.; `8N1`, `8E1`, `8O1`, `8N2`…), `addresses: { min, max, step }` (default 1–247), `factory: { baudRate, frame, address }` (req.), `timeoutMs` (500), `pauseMs` (0), `maxRegisters` (125), `errorAnswer` (see below) |
| `oven` | `oven` | those of `modbus-rtu` without `maxRegisters` and `errorAnswer`; addresses 0–255 |
| `modbus-tcp` | `modbus` | `port` (502), `unitId` (1), `timeoutMs` (1000), `maxRegisters` (125) |

An unknown type gives a warning; its fields and addresses are not checked.

**`addresses.step`** (default 1): how many addresses one device occupies, beginning with the one at which it is connected. A device
can begin only at `min`, `min + step` and so on; the search tries only these, and every other address is refused, also when the user enters
it. The last device needs all its addresses, so `max` is at most 247 (`oven`: 255) − `step` + 1. `factory.address` must be possible.

**Search**: only on serial interfaces. After the settings of the previous session the `factory` settings are tried on every
port; then the `baudRates` from the highest to the lowest, for each of them the `frames` in the order listed, and for each
of these all `addresses`. After the first answer on a port only its other addresses follow. An attempt reads one item
(with Modbus by function 03, 04 or 01, depending on its area): the `probe`, otherwise the first suitable item of `match`, otherwise the first suitable parameter of the file;
a secret one is never read. A device that answers is also asked for `model`, `firmware`, `serial` and the items of `match`.

**`errorAnswer`** describes a device that reports a refused request not by a Modbus exception, but by an answer with
function 06: `{ register, codes }`. `register` (req.; 0–65535) is the register in such an answer; `codes` is a list
`[ { value, name } ]` with unique values 0–65535, and an unlisted code is shown as a number. A writable `holding` item, or an
unlocking or commit step, at the same register is a `field-conflict` error.

**Address**: `address: { <family or interface id>: <address> }`; the interface id wins. For `modbus`:

| Field | Req. | Meaning |
|-------|------|---------|
| `area` | yes | `holding`, `input`, `coil`, `discrete` |
| `register` | yes | 0–65535, zero-based as sent in the request (manual number 40001 = `holding`, 0) |
| `bit` | for `bool` in a register | 0–15 |
| `byte` | no | `low` (default) or `high`, for 8-bit types |

For `oven`, for example `address: { oven: { name: "C.SP", index: 2 } }`:

| Field | Req. | Meaning |
|-------|------|---------|
| `name` | yes | the name in the protocol: one to four characters of `A–Z`, `0–9`, `-`, `_`, `/` and space, each with or without a dot after it; upper and lower case are the same; not `n.Err` |
| `index` | no | the channel, added to the address of the device: 0 (default) to `step` − 1 |

`addressStep` of `sub` moves the index. The types are `bool`, `uint8`, `uint16` and `decimal`, and only with `access: read` also `float32`
and `text` with a `length` of at most 15.

## Parameters

| Field | Inherited | Req. | Meaning |
|-------|-----------|------|---------|
| `id` | no | yes | parameter number, unique |
| `name` | yes | yes | text |
| `description` | yes | no | text |
| `group` | no | no | group id |
| `address` | yes | yes, for items | see above |
| `type` | yes | yes, for items | `bool`, `int8`, `uint8`, `int16`, `uint16`, `int32`, `uint32`, `float32`, `bits8`, `bits16`, `bits32`, `text`, `decimal` |
| `length` | yes | for `text` | bytes, 1–250 |
| `digits` | yes | no | only for `decimal`: how many digits the device can show, 1–6 (6); a minus sign takes the place of one |
| `encoding` | yes | no | overrides the top-level default |
| `access` | yes | yes, for items | `read`, `read-write`, `write` |
| `writeIf` | yes | no | condition; must have a `text` |
| `visibleIf` | yes | no | condition |
| `unit` | yes | no | text |
| `options` | yes | no | list id, or a list `[ { value, name } ]` |
| `bits` | yes | for `bits*` | `<bit>: text` |
| `special` | yes | no | `[ { value, name } ]` |
| `display` | yes | no | see below |
| `min`, `max` | yes | no | number or reference |
| `step` | yes | no | number > 0, counted from zero |
| `default` | yes | no | number, text, `true`/`false` for `bool`, option value, or `{ special: <raw> }` with a value listed in `special` |
| `flags` | yes | no | `dangerous`, `communication`, `device-specific`, `secret`, `volatile` |
| `order` | yes | no | integer, write order in a restore; default 0, equal numbers in file order |
| `pauseAfterMs` | yes | no | pause after writing |
| `sub` | no | no | subparameters |

**`flags`**: `dangerous`, `communication` and `device-specific` values are restored only if the user chooses them; a `secret` value is
masked, saved only with the consent of the user and never restored. `volatile` marks a measured value, such as a reading, a counter
or a record of faults. It is read last and saved for diagnosis, but never written to a device, neither in a restore nor singly,
also if `access` allows it; a missing one does not make a version incomplete. A parameter with `access: read`
that is not `volatile`, such as the rated power, is needed for a complete version.

`unit`, `options` and `bits` exclude each other. `options` need an integer type or `bool` (values 0 and 1);
`special` needs a numeric type. `min`, `max`, `step` and `display` are not allowed with
`options`, `bits`, `bool` or `text`.

**`display`**: `multiplier` (1), `divisor` (1), `offset` (0), `decimals` (0), `scaleByDecimals` (false).
`multiplier`, `divisor` and `decimals` accept a reference; an unusable referenced value is handled as in
[data-model.md](../data-model.md) (Conversion). With `scaleByDecimals: true` the value is
additionally divided by 10 to the power of `decimals`. Constants: absolute value up to 10⁹, and at least
10⁻⁹ for multiplier and divisor; decimals 0–9. A constant scale smaller than one unit of the last decimal place is
an error. `float32` accepts only `decimals`, which affects the display and not the stored value.

**`decimal`**: a number that carries its own decimal point; only for `oven`. 155.0 and 155 are two values, because the device shows them
differently, but limits, steps and conditions compare the number. The largest is 1048575 without its decimal point, with up to 7 decimal
places. The entry of the user decides about the decimal places; a number that needs more than `digits` is refused and never rounded. With
`display: { decimals: n }`, at most `digits` − 1, the device keeps exactly `n`, and entries get them. Other fields of `display`, a reference in
`decimals`, `special`, `options` and `bits` are conflicts.

**`sub`**, one of:

- list of names: `{ set: motors, addressStep: 0x100 }`
- count: `{ count: 4, first: 0, addressStep: 1 }` (numbers `first`, `first`+1, …; default `first` is 1)
- individual: `[ { id: "1", name: …, address: …, … } ]`, with any inherited field

`addressStep` (req. for the first two forms; 1–65535) is added to the register for each next subparameter, on
every interface. `count` is 1–20,000. With `set` each subparameter has the name from the set, with `count`
the name of the parameter. A subparameter number is unique in its parameter and must not be `*`.

A parameter with `sub` has no value itself: it needs `id` and `name`, and a reference must name one of its
subparameters. A subparameter cannot have `group` or `sub`. An inherited property cannot be removed, only
replaced (see "Inheritance" in [data-model.md](../data-model.md)); so `min` at the parameter does not go
together with `options` at a subparameter.

A mistake in an inherited property is listed once, for the first subparameter it concerns.

## Conditions

```yaml
conditions:
  stopped:
    not: running
    text: { en: Only while the drive is stopped, uk: Лише коли привід зупинено }
  vectorAndStopped:
    all: [ stopped, { parameter: "P05.00[1]", equals: 2 } ]
```

A condition is a name, `running`, `{ all: [...] }`, `{ any: [...] }`, `{ not: … }`, or a comparison:
`{ parameter, [bit], equals | notEquals | less | lessOrEqual | greater | greaterOrEqual | in }`. Any object
form may have `text`. A reference with `[*]`
is allowed only in `writeIf` and `visibleIf` of a subparameter, not in shared conditions, `state`,
`identification` or `restore`. A condition written in a parameter has at most 200 parts and constants.
Named conditions and `running` must not refer to each other in a circle. A comparison with an unknown value makes the result unknown, never true.

## Identification and restore

```yaml
identification:
  match: [ { parameter: "d00.00", equals: 100 }, { parameter: "d00.03", equals: 15 } ]
  model: "d00.00"
  firmware: "d00.01"
  serial: "d00.04"
restore:
  unlock: [ { parameter: "P00.99", ask: { en: Service password, uk: Сервісний пароль }, pauseAfterMs: 100 } ]
  commit: [ { address: { modbus: { area: holding, register: 0x2000 } }, type: uint16, value: 1, pauseAfterMs: 500 } ]
  restart: true
```

`identification` needs `match` or `probe`. `probe: "<item>"` names one item that is harmless to read: any
valid answer, including an error answer of the protocol, means that a device is present, and the user
confirms the model. Items used here must be readable. `firmware` of `device` is compared part by part as
numbers.

A search is possible with `identification: none` too, and then reads the first readable parameter. If reading any parameter
of the device has an effect, name a harmless one as `probe`. Without `match` every device that answers is shown as "not
identified", because it may be of another type.

`unlock` and `commit` are write steps with **raw** values; `restart: true` means that the user must restart
the device. An `unlock` step has either `ask` (text; the value is requested from the user each time and is
not saved) or `value` together with `publicCode: true`, which states that the code is printed in the
manual. A `value` without `publicCode: true` is a `missing-field` error.

## Smallest valid description

```yaml
format: 1
device:
  id: example.relay1
  revision: 1
  name: Example Relay
  manufacturer: Example
  author: J. Smith
  source: "Relay manual, rev. A"
  verified: false
interfaces:
  - id: rs485
    type: modbus-rtu
    baudRates: [9600]
    frames: [8N1]
    factory: { baudRate: 9600, frame: 8N1, address: 1 }
identification: { probe: "1" }
parameters:
  - id: "1"
    name: Switch-on delay
    address: { modbus: { area: holding, register: 0 } }
    type: uint16
    unit: s
    display: { divisor: 10, decimals: 1 }
    min: 0
    max: 600
    access: read-write
```

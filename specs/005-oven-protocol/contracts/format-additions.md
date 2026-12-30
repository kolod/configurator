# Contract: Additions to the File Formats

All additions stay in format 1: no version of the program has been released, and existing files keep their meaning. They are
entered in the contracts of [feature 001](../../001-device-file-format/contracts/), which are binding.

## Description: interface type `oven`

```yaml
interfaces:
  - id: rs485
    type: oven
    baudRates: [9600, 115200]
    frames: [8N1]
    addresses: { min: 0, max: 248, step: 8 }
    factory: { baudRate: 9600, frame: 8N1, address: 0 }
    timeoutMs: 300
```

The fields are those of `modbus-rtu` without `maxRegisters` and `errorAnswer`; addresses are 0–255. Address family: `oven`.

**`addresses.step`** (default 1, also for `modbus-rtu`): how many addresses one device occupies. Possible addresses are `min`,
`min + step` and so on; others are refused also when the user enters them. The last device needs all its addresses, so `max` is at most
255 (Modbus: 247) − `step` + 1. `factory.address` must be a possible one.

**Address of a parameter**: `address: { oven: { name: "C.SP", index: 0 } }`.

| Field | Req. | Meaning |
|-------|------|---------|
| `name` | yes | one to four characters of `A–Z 0–9 - _ /` and space, each may be followed by one dot; upper and lower case are the same; not `n.Err` |
| `index` | no | the channel, added to the address of the device: 0 (default) to `step` − 1, so that no address of a neighbour can result |

`addressStep` of `sub` moves the index. Allowed types: `bool`, `uint8`, `uint16`, `decimal`; only with `access: read` also `float32`
and `text` with a `length` of at most 15.

## Description: data type `decimal`

A number that carries its own decimal point. Only for `oven`.

| Field | Meaning |
|-------|---------|
| `digits` | 1–6 (6), for `decimal` only: how many digits the device can show; a minus sign takes one of them |
| `display: { decimals: n }` | the device keeps exactly `n` decimal places, at most `digits` − 1; entries get them. Without it the entry decides |

Other fields of `display`, a reference in `decimals`, `special`, `options` and `bits` are conflicts. Largest number: 1048575 without its
decimal point, with up to 7 decimal places. Limits, steps and conditions compare the number, so there 155 = 155.0.

## Values

A value of the type `decimal` is a JSON number whose decimal places count: `155.0` and `155` are different values.

`connection` of the type `oven` has the fields of `modbus-rtu`, with addresses 0–255.

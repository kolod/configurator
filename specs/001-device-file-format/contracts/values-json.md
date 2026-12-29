# Contract: Values of One Version (JSON), format 1

UTF-8 without a byte order mark. The program writes strict JSON with one value per line.

| Field | Req. | Meaning |
|-------|------|---------|
| `format` | yes | `1`; a higher number is refused |
| `created` | yes | ISO 8601 with seconds and UTC offset |
| `origin` | yes | `device`, `manual`, `before-restore` |
| `complete` | yes | see [data-model.md](../data-model.md) |
| `comment`, `author` | no | text |
| `program` | yes | program version |
| `description` | yes | `{ "id", "revision" }` |
| `device` | no | `{ "model", "firmware", "serial" }`, displayed texts or `null` |
| `connection` | no | see below |
| `values` | yes | object: item → raw value |
| `unread` | no | object: item → `timeout`, `rejected`, `invalid-response`, `cancelled`, `write-only`, `secret`, `unsupported` |

- **Item**: `"P00.03"` or `"P02.01[2]"`. An item is never in both `values` and `unread`.
- **Order** of values: as in the description. Order has no meaning when reading.
- Volatile items are measured values. They are saved like all others, in `values` or with the reason in `unread`, but the version is
  complete without them, and they are never written to a device. They are absent in files of earlier builds.
- Secret items are in `unread`, or in `values` with the user's consent; volatile ones too.
- `unsupported`: the program cannot reach the item with the interface used. The version is incomplete.
- Unknown fields and items give a warning and stay in the file, because versions are never rewritten.
- If `complete` is `true` but the content is not complete, the version is treated as incomplete, with a
  warning. `false` is always believed.
- A known item whose value does not fit its type gives a warning, keeps the value, and counts as missing.
- On saving, write-only items without a value are recorded in `unread`. A version is not saved if it has an
  item that the description in the archive lacks (it could be a secret) or a value that does not fit.

## Raw values

The value as the device holds it, after byte and word order and before scaling.

| Type | JSON |
|------|------|
| integers, `bits*` | integer |
| `bool` | `true` / `false` |
| `float32` | number with up to 9 significant digits |
| `text` | string, without trailing zero bytes; half of a surrogate pair is not text |
| anything these cannot represent exactly (NaN, infinity, negative zero, bytes that are not text) | `{ "hex": "7FC00000" }`, most significant byte first; for text in reading order |

## Connection

```json
{
  "interface": "rs485",
  "type": "modbus-rtu",
  "adapter": { "serial": "A10XYZ12", "vid": "0403", "pid": "6001", "lastPort": "COM7" },
  "baudRate": 19200,
  "frame": "8E1",
  "address": 3
}
```

For `modbus-tcp`: `interface`, `type`, `host`, `port`, `unitId`. `serial` is `null` when the adapter has none.

**Selection**: an adapter matches when `serial`, `vid` and `pid` are all present and equal. Exactly one
match is recognised, and the search begins on it. Letter case is ignored. No match, several matches or no
serial number: the saved settings are still tried on every port, on `lastPort` first. The
interface is found by `interface` and `type`; if the description lacks it, the saved settings are not used.
The user chooses the interface and may give the port, speed, frame and address; then only this value is
tried. The program does not connect over a network yet. After connecting, the device identity is
compared with `device` and with the description (`match`, firmware range); a difference is reported.

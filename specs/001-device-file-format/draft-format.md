# Draft: device description (YAML) and values (JSON)

> **Superseded** by the contracts in [contracts/](contracts/), which differ in details (for example,
> addresses are given once per protocol family). Kept as the record of the first draft.

Illustration for [spec.md](spec.md), to be turned into the format contract during planning. Field names
are proposals. The device, its registers and its values are **fictional**.

## Archive

```text
pump-3.<extension>            ZIP
├── device.yaml               the only description
└── values/
    ├── 0001.json             versions, never changed after saving
    └── 0002.json
```

## device.yaml

```yaml
format: 1                           # version of this file format

device:
  id: example.vfd100-1k5            # permanent, never translated; one file per model
  revision: 3                       # revision of this description
  name: Example VFD-100, 1.5 kW
  manufacturer: Example Drives
  category: frequency-converter
  firmware: { min: "1.10", max: "2.99" }
  author: J. Smith
  source: "VFD-100 User Manual, rev. C"
  verified: false                   # not yet checked on real hardware

interfaces:
  - id: rs485
    type: modbus-rtu
    baudRates: [4800, 9600, 19200, 38400]
    frames: [8N1, 8E1, 8O1, 8N2]
    addresses: { min: 1, max: 247 }
    factory: { baudRate: 9600, frame: 8N1, address: 1 }
    timeoutMs: 300
    pauseMs: 5
    maxRegisters: 16                # largest block in one request
    byteOrder: big                  # device-wide default
    wordOrder: big                  # for 32-bit values
  - id: lan
    type: modbus-tcp
    port: 502
    unitId: 1

identification:                     # read requests only
  match:
    - { parameter: "d00.00", equals: 100 }   # series
    - { parameter: "d00.03", equals: 15 }    # power size: 1.5 kW
  model: "d00.00"
  firmware: "d00.01"

state:
  running: { parameter: "d00.02", bit: 0, equals: 1 }

restore:
  commit:                           # store the values permanently
    address: { rs485: { area: holding, register: 0x2000 }, lan: { area: holding, register: 0x2000 } }
    value: 1
    pauseMs: 500

groups:
  - { id: status, name: { en: Status, uk: Стан } }
  - { id: motor, name: { en: Motor, uk: Двигун } }
  - { id: control, name: { en: Control, uk: Керування } }

options:                            # shared option lists
  controlMode:
    - { value: 0, name: { en: V/f, uk: Скалярне (V/f) } }
    - { value: 2, name: { en: Vector, uk: Векторне } }

sets:                               # shared names of subparameters
  motors:
    - { id: "1", name: { en: Motor 1, uk: Двигун 1 } }
    - { id: "2", name: { en: Motor 2, uk: Двигун 2 } }

conditions:
  stopped:
    not: running
    text: { en: Only while the drive is stopped, uk: Лише коли привід зупинено }

parameters:
  # Read-only values used above
  - id: "d00.00"                    # always quoted: the number is text
    group: status
    name: { en: Model code, uk: Код моделі }
    address: { rs485: { area: input, register: 0 }, lan: { area: input, register: 0 } }
    type: uint16
    access: read
  - id: "d00.01"
    group: status
    name: { en: Firmware, uk: Версія прошивки }
    address: { rs485: { area: input, register: 1 }, lan: { area: input, register: 1 } }
    type: uint16
    access: read
    display: { divisor: 100, decimals: 2 }
  - id: "d00.02"
    group: status
    name: { en: Status word, uk: Слово стану }
    address: { rs485: { area: input, register: 2 }, lan: { area: input, register: 2 } }
    type: bits16
    bits:
      0: { en: Running, uk: Працює }
      1: { en: Fault, uk: Аварія }
    access: read
    flags: [volatile]               # measured value, not part of a backup
  - id: "d00.03"
    group: status
    name: { en: Power size code, uk: Код потужності }
    address: { rs485: { area: input, register: 3 }, lan: { area: input, register: 3 } }
    type: uint16
    access: read

  # Limit taken from another parameter
  - id: "P00.03"
    group: control
    name: { en: Maximum frequency, uk: Максимальна частота }
    address: { rs485: { area: holding, register: 3 }, lan: { area: holding, register: 3 } }
    type: uint16
    unit: { en: Hz, uk: Гц }
    display: { divisor: 100, decimals: 2 }   # displayed = raw * multiplier / divisor + offset
    min: 10
    max: 400
    default: 50
    access: read-write
    writeIf: stopped
  - id: "P00.04"
    group: control
    name: { en: Upper frequency limit, uk: Верхня межа частоти }
    address: { rs485: { area: holding, register: 4 }, lan: { area: holding, register: 4 } }
    type: uint16
    unit: { en: Hz, uk: Гц }
    display: { divisor: 100, decimals: 2 }
    min: 0
    max: { parameter: "P00.03" }
    default: 50
    special:
      - { value: 0xFFFF, name: { en: No limit, uk: Без обмеження } }
    access: read-write

  # Uniform data sets: common properties once, the address moves by a step
  - id: "P02.01"
    group: motor
    name: { en: Rated motor current, uk: Номінальний струм двигуна }
    description:
      en: Copy the value from the motor nameplate.
      uk: Перепишіть значення з таблички двигуна.
    address: { rs485: { area: holding, register: 0x0201 }, lan: { area: holding, register: 0x0201 } }
    type: uint16
    unit: A
    display: { divisor: 10, decimals: 1 }    # raw 50 is shown as 5.0 A
    min: 0.1
    max: 20
    default: 3.8                    # for this power size
    access: read-write
    writeIf: stopped
    flags: [dangerous]
    sub: { set: motors, addressStep: 0x100 }

  # Block: every subparameter differs
  - id: "P05.00"
    group: control
    name: { en: Local control, uk: Місцеве керування }
    access: read-write
    sub:
      - id: "1"
        name: { en: Control mode, uk: Режим керування }
        address: { rs485: { area: holding, register: 0x0500 }, lan: { area: holding, register: 0x0500 } }
        type: uint16
        options: controlMode
        default: 0
      - id: "2"
        name: { en: Acceleration time, uk: Час розгону }
        address: { rs485: { area: holding, register: 0x0501 }, lan: { area: holding, register: 0x0501 } }
        type: uint32
        unit: { en: s, uk: с }
        display: { divisor: 10, decimals: 1 }
        min: 0
        max: 3600
        default: 10

  - id: "P14.00"
    group: control
    name: { en: Device address, uk: Адреса пристрою }
    address: { rs485: { area: holding, register: 0x0E00 }, lan: { area: holding, register: 0x0E00 } }
    type: uint16
    min: 1
    max: 247
    default: 1
    access: read-write
    flags: [communication]          # not restored by default
```

A protocol that addresses by name fits the same structure:
`address: { oven: { name: "SP", index: 0 } }`. If the decimal point position is itself a setting:
`display: { decimals: { parameter: "dP" }, scaleByDecimals: true }`.

## values/0002.json

Values are raw device values: `50` below is shown as 5.0 A.

```json
{
  "format": 1,
  "created": "2026-12-28T07:47:00+02:00",
  "origin": "device",
  "complete": false,
  "comment": "After replacing the pump motor",
  "author": "J. Smith",
  "program": "1.0.0",
  "description": { "id": "example.vfd100-1k5", "revision": 3 },
  "device": { "model": "100", "firmware": "2.05", "serial": null },
  "connection": {
    "interface": "rs485",
    "adapter": { "serial": "A10XYZ12", "vid": "0403", "pid": "6001", "lastPort": "COM7" },
    "baudRate": 19200,
    "frame": "8E1",
    "address": 3
  },
  "values": {
    "d00.00": 100,
    "d00.01": 205,
    "d00.03": 15,
    "P00.03": 5000,
    "P00.04": 65535,
    "P02.01[1]": 50,
    "P02.01[2]": 38,
    "P05.00[1]": 2,
    "P14.00": 3
  },
  "unread": {
    "P05.00[2]": "timeout"
  }
}
```

`"P02.01[1]"` is subparameter 1 of parameter `P02.01`. The dot is part of the manufacturer's number and
has no structural meaning; only the brackets separate the subparameter.

## What was added to the original draft, and why

| Addition | Reason |
|----------|--------|
| Identification of model and firmware | Never write into the wrong device (constitution, Principle I) |
| Byte and word order, register area, block size | Devices differ, and 32-bit values are garbled without them |
| `running` state and write conditions with a text | "Only while stopped" can be checked and explained |
| Marks: dangerous, communication, device-specific, secret, volatile | A restore must not change the address or calibration; measured values are not a backup |
| Write order, pauses, restart, permanent-store command | Some devices keep written values only until power-off |
| Named special values | "0 = off", "9999 = disabled" do not fit a scale |
| Shared option lists and set names | No repetition over hundreds of parameters |
| Groups and visibility conditions | Navigation in devices with hundreds of parameters |
| A separate description per model | Defaults and limits depend on the power size |
| Raw values in JSON | A corrected formula does not change old backups |
| `complete`, `unread`, `origin` | An incomplete backup is never taken for a complete one |
| Description identifier and revision in JSON | It is known what the values were read with |

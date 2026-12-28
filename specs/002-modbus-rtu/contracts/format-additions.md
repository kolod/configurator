# Contract: Additions to the File Formats

Both additions stay in format 1: no version of the program has been released, existing files keep their meaning, and the
reference archive must still open. They are entered in the contracts of
[feature 001](../../001-device-file-format/contracts/) together with the code.

## Description: `errorAnswer`

A field of the interface type `modbus-rtu`, not required.

```yaml
interfaces:
  - id: rs485
    type: modbus-rtu
    baudRates: [9600]
    frames: [8N1]
    factory: { baudRate: 9600, frame: 8N1, address: 1 }
    errorAnswer:
      register: 0x8001
      codes:
        - { value: 1, name: Wrong password }
        - { value: 6, name: { en: Change not permitted, uk: Зміна не дозволена } }
```

| Field | Req. | Meaning |
|-------|------|---------|
| `register` | yes | 0–65535, the register in an answer with function 06 that reports an error |
| `codes` | no | list `[ { value, name } ]`, value 0–65535, unique; an unlisted code is shown as a number |

A writable `holding` item, or an unlocking or commit step, at the same register is a `field-conflict` error, because its correct
answer could not be told from an error.

## Values: reason `unsupported`

`unread` may contain `unsupported`: the program cannot reach the item with the interface used. The version is incomplete.

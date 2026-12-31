# Contract: Exchange in the OVEN Protocol

Derived from two captures of the manufacturer's program with a TPM138 of 2011 (software 0.05) and from table B.1 of its manual.
"Seen" means seen in a capture.

## Frame

`#`, then every byte as two characters (high half first, `G` = 0 … `V` = 15), then CR (0x0D). The bytes are:

| Byte | Content |
|------|---------|
| 0 | address 0–255 |
| 1 | bits 7–5: 0 (the low part of an address of 11 bits); bit 4: 1 in a read request, otherwise 0; bits 3–0: length of the data |
| 2–3 | code of the parameter, high byte first |
| 4… | data, 0 to 15 bytes |
| last 2 | checksum of all bytes before it, high byte first |

Checksum: polynomial 0x8F57, start value 0, most significant bit first.

Code of a name: each character gives twice its index in `0…9 A…Z - _ / space`; a dot adds 1 to the character before it; missing
characters are spaces. The checksum over the four values, seven bits each, is the code. Upper and lower case are the same.

## Requests

| Request | Bit 4 | Data | Answer |
|---------|-------|------|--------|
| read | 1 | none | bit 4 = 0, same address and code, the value |
| write | 0 | the value | the same frame |

Channel *n* (from 0) of a device has the base address + *n*.

| Frame | Meaning |
|-------|---------|
| `#GGHGTMOHIHIM` CR | read `dev` at address 0 |
| `#GGGOTMOHKTJOJJJHKTLILKIGOMHP` CR | its answer, `M831MRT ` |
| `#GGGIIGIGHMGUQSTT` CR | write or value of `C.SP`: 155.0 |

(The frames in the tests are the reference; this table is checked by them.)

## Judging an answer

1. An echo of the request is skipped. Whether the adapter makes one is learned from the first answered read; before that a write is
   not possible, because its acknowledgement equals the echo.
2. Everything before a `#` is skipped. The first intact frame with the asked address and code and with bit 4 = 0 is the answer.
3. An intact frame of the asked address with the code of `n.Err` (0x0233), if another one was asked: refused. The data is the code of the
   refusal (1 byte) and the code of the refused parameter (2 bytes). Seen for `rEAd` with the code `0B`: `#GOGJGIJJGRONOKMIOL` CR,
   and for writes of numbers that the device does not accept, with the codes `41` and `42`; the old value stays.
4. An acknowledgement with other data than was sent, and everything else: invalid.

## Acknowledgement of a write

Seen in all 67 cases where a write changed the stored value, and in none where it did not (`PrtY`, written without data, aside): the device sends only the first characters of its answer and then
one damaged byte, for example `23 47 47 47 49 56 FD`. The same request repeated 0.2 s later, when the value was already stored, was
answered correctly. Two service parameters (`t.inC`, `CHAr`) were never acknowledged correctly.

So the program does not repeat the write. It waits until the line is silent and reads the value (FR-012). The silence matters:
a late acknowledgement cannot be told from the answer to the read.

## Values

| Type in the description | Data |
|-------------------------|------|
| `uint8`, `uint16`, `bool` | high byte first, 1 to 4 bytes, as long as the value fits the type; written with as few bytes as possible |
| `decimal` | 1 to 3 bytes: bit 7 of the first one = negative, bits 6–4 = number of decimal places, the rest = the digits as a whole number. Read with any length, written with 2 bytes, or 3 for more than 4095 |
| `float32` | 4 bytes, high byte first; further bytes (the time of the measurement) are ignored. One single byte is an error code: refused |
| `text` | the characters in reverse order |

Seen: `10` = 0.0; `11` = 0.1; `1A` = 1.0; `16 0E` = 155.0; `33 E8` = 1.000; `00 9B` = 155; written `10 01` is read as `11`. The number of
bytes and a negative zero have no meaning. The device keeps the decimal places as they were written: after `00 9B` over OVEN it
reported 0 decimal places over Modbus.

Written by this program and read back (`HYSt`, `C.SP`): 0.100 as `30 64`, 0.10 as `20 0A` (read as `2A`), 0.1 as `10 01` (read as `11`), 155 as
`00 9B`, 155.0 as `16 0E`. So the device keeps the point of every value by itself. It does not depend on the parameter `dP`, which stayed 1.

Tried with a test program at channel 8: 37 numbers of `C.SP` and `HYSt` with 0 to 3 decimal places and up to four digits were kept exactly. More than four
digits are refused (`42`). Of the number of decimal places the device takes only the lower two bits: 0.1234 (`44 D2`) became 1234 without a
refusal. So a program must not send more than three; here `digits: 4` of the description prevents it.

## Times

Silence before a request: at least 3.5 characters, as for Modbus RTU. The real device needed 47 to 94 ms from the request to the end of its answer, at 9600 bit/s.

# Contract: Modbus RTU Exchange

## Which part runs where

Since [feature 004](../../004-modbus-router/spec.md) the line can be at another computer.

| Part | Class | Direct | Through our router | Through a foreign converter |
|------|-------|--------|--------------------|-----------------------------|
| pauses, late answers, sending, collecting (steps 1 to 3 below, and the silence before a different request) | `SerialLine` | program | router | translating: the converter; transparent: program |
| judging (step 4), repetition, echo, record of frames | `ModbusMaster` | program | program | program |

The way to a router is in [router-exchange.md](../../004-modbus-router/contracts/router-exchange.md), that to a converter in
R-9 to R-11 of the [research](../../004-modbus-router/research.md). A router never repeats a request and never sends one on its own.

## Frames

All numbers have the high byte first; the CRC (polynomial 0xA001, start 0xFFFF) has the low byte first.

| Frame | Bytes |
|-------|-------|
| Read request | address, `03` or `04`, register (2), count (2), CRC (2) |
| Read answer | address, the same function, byte count, data (2 × count), CRC (2) |
| Request for coils | address, `01`, first coil (2), count (2), CRC (2) |
| Answer with coils | address, `01`, byte count, one bit for each coil, the first one lowest in the first byte, CRC (2) |
| Write request and its correct answer | address, `06`, register (2), value (2), CRC (2) |
| Exception | address, function + `80`, code, CRC (2) |

Function 03 reads the area `holding`, 04 `input`, 01 `coil`. Function 02 (`discrete`) is not used, and nothing but holding registers is written.

Address 1–247. Count 1 to `maxRegisters` (at most 125), for coils 1 to 16: the answer about 17 to 24 coils has 8 bytes like the request, so an
echo of the adapter could pass for it.

Reference frames:

| Meaning | Request | Answer | Source |
|---------|---------|--------|--------|
| Write 5000 to F00A, device 2 | `02 06 F0 0A 13 88 97 AD` | the same | manual |
| Read F002, 2 registers, device 1 | `01 03 F0 02 00 02 56 CB` | `01 03 04 00 00 00 01 3B F3` | manual |
| Status | `01 03 30 00 00 01 8B 0A` | `01 03 02 00 03 F8 45` | capture |
| Fault code | `01 03 80 00 00 01 AD CA` | `01 03 02 00 00 B8 44` | capture |
| Refused write | `01 06 F0 00 00 01 7B 0A` | `01 06 80 01 00 06 71 C8` | capture |
| Outputs 1 to 8 of a TPM138, all off | `08 01 00 00 00 08 3D 55` | `08 01 01 00 52 14` | real device |
| Input register 64 of a TPM138 | `08 04 00 40 00 01 30 87` | `08 04 02 00 01 A4 F1` | real device |

## One exchange

1. Wait until 3.5 characters (1.75 ms above 19200 bit/s), and at least `pauseMs`, have passed since the last byte.
2. Discard input; send the request.
3. Collect bytes until a complete answer or the timeout. The timeout starts when the request has been sent, computed from its
   length and the speed. In echo mode, first take off the request. An answer that began in time gets the additional time that its
   length needs at the speed of the line.
4. Classify:

| Received | Result |
|----------|--------|
| right address, function, length, CRC, and for 06 the same register and value | Success |
| exception for the function, right address and CRC | Refused, code |
| function 06 with the register of `errorAnswer`, right address and CRC | Refused, code |
| nothing | NoAnswer |
| anything else | InvalidAnswer, bytes kept |

Function 06 is not sent until an exchange to read has shown whether the adapter returns an echo.

Leading bytes that cannot begin an answer are skipped, because switching the line direction often creates one.

## Repetition

| | Read | Write |
|---|------|-------|
| NoAnswer, InvalidAnswer | repeated, default 2 times; during the search only with the saved and the factory settings and for the identity | never |
| Refused | no | no |
| PortError, also a lost connection to a router or converter | no | no |

Codes 5 (acknowledge) and 6 (busy) of a standard exception are refusals like the others.

After an exchange with any unanswered or invalid attempt, input is discarded for one timeout before a different request. If an
answer came late, the line must be quiet for two timeouts, because the answers to the repetitions follow one timeout apart. So an
answer that comes up to two timeouts after its request is never taken for another register. Modbus RTU gives no means to recognise
a later one: the timeout must suit the device.

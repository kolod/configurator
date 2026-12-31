# Research: OVEN Protocol

## R-1 Source of the protocol

**Decision**: the captures of the manufacturer's program reading and writing a whole TPM138, checked against the names and codes of table
B.1 of the manual. The result is [contracts/oven-exchange.md](contracts/oven-exchange.md).
**Rationale**: every frame of both captures except the damaged acknowledgements passes the checksum, and the calculated code of
every name agrees with the manual (the manual has a transposed `72BE` for `Sbit`; the device uses `B72E`).
**Rejected**: reading the vendor's library; not needed.

## R-2 Separation of the protocols

**Decision**: `IProtocolDriver` turns items into requests and answers into values. `ItemReading` keeps the order, the joint requests and
the rule for a lost device; it does not know registers. `LineProtocol` tells the line where an answer ends. The common part of both
masters is `LineMaster`.
**Rationale**: the rules for safety (no repeated write, echo, drained line, secret values in the record) stay in one place.
**Rejected**: a second set of session, finder and executor for OVEN: every rule would exist twice.

## R-3 The decimal point is part of the value

**Decision**: data type `decimal` with a raw value of digits and decimal places.
**Rationale**: the device stores the point with each value and shows it. The manufacturer's program restored 155 where the device had held
155.0, so it loses the point; this program should not.
**Alternatives**: a second parameter for the point, as in the Modbus description: one write would change two items, and neither could be
read back alone. Storing the coded number: it would mean nothing to a reader of the file.

## R-4 Damaged acknowledgements

**Decision**: with OVEN a value that is read back equal after a missing or damaged acknowledgement is "written". With Modbus a damaged
answer stays "unknown", as feature 002 decided.
**Rationale**: a TPM138 damages the acknowledgement of every write that changes something, so without this no change would ever succeed.
Principle I asks for reading back and comparing; that is what proves the value. The line is drained first, because a late
acknowledgement looks like an answer to the read.
**Rejected**: repeating the write as the manufacturer's program does (Principle I and FR-003).

## R-5 Devices with several addresses

**Decision**: `addresses.step`, checked in the description, in the search, for entered and for saved settings.
**Rationale**: a TPM138 at 16 uses 16 to 23. Connected at 17, every channel would be taken for the next one, and a write would change the
wrong channel.

## R-6 No router yet

*Superseded for the router by [feature 006](../006-oven-router/research.md); converters of other manufacturers stay excluded.*

**Decision**: refuse a route together with `oven` before anything is sent.
**Rationale**: the router checks that it passes on intact Modbus frames for one device; opening that needs a new version of its protocol and
its own safety review.

## R-7 Two descriptions for the TPM138

**Decision**: `aqteck.tpm138-oven.yaml` beside the present one, now `aqteck.tpm138-modbus.yaml` (until 2026-12-31 `aqteck.tpm138.yaml`).
**Rationale**: setpoint and hysteresis have another form over Modbus (two registers), so one item cannot serve both interfaces.
**Consequence of a later test**: over Modbus the device sets the setpoint to 0 when its decimal point is written, and it has no function that writes
both registers at once. So the Modbus description only reads setpoint and hysteresis; they are changed with the OVEN protocol.

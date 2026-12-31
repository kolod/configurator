# Research: OVEN Protocol through the Router

## R-1 How a frame travels

**Decision**: a new function 109 with the fields of function 104. The function tells the protocol; the router checks the frame by the rules of
that protocol.
**Rationale**: the router stays unable to send anything but one intact request to one device. A main program without OVEN never uses the function; a
router without it refuses it with code `01`, which the contract has always had.
**Rejected**:
- *Any data to the line*: whoever has the key, or a defect in the main program, could send something that no device protocol checks, and
  the router could not tell when an answer is complete.
- *A protocol field in function 104*: an older router would take the added byte for a part of the frame. It would refuse it as wrong data,
  which cannot be told from a real mistake.
- *Function 104 for both, with the protocol recognised from the frame*: a decision by guessing, at the place where safety needs a rule.

## R-2 No new version of the exchange

**Decision**: the version stays 1.
**Rationale**: the contract asks for a new number if an existing program would *misunderstand* a change. An unknown function is refused by every
router of version 1 without any effect. A new number would cut off older programs from Modbus, against FR-005.

## R-3 How an older router is noticed

**Decision**: by the refusal `01` of the first request, which is always a read. It becomes a port failure of its own kind, `RouterTooOld`.
**Rationale**: a port failure already ends a search on this port, a connection or an operation, and its text is shown everywhere. The frame counts as not
sent, so the record of frames does not show it.
**Rejected**: a list of abilities in the information of the router: a second source for the same fact, and it would still need the refusal.

## R-4 The lines

**Decision**: no new class. The router uses `SerialLine`, which since feature 005 asks a `LineProtocol` for the address, the kind of request and the end
of an answer. Only the protocol has to come with the request.
**Consequence**: late acknowledgements are awaited at the router, where the times are exact, not at the main program.

## R-5 Which routes a protocol can use

**Decision**: `CanUseRoute(RouteKind)` instead of a property. `modbus-rtu`: every kind; `oven`: only `Router`; `modbus-tcp`: none.
**Rationale**: the library asks it for every adapter, also for one from a saved connection, so the dialog is not the only guard.

## R-6 The dialog

**Decision**: the route can be opened with OVEN chosen. If a converter answers, the program declines it by itself instead of asking for the
agreement, and shows the reason. If a converter is connected already, only searching is blocked.
**Rationale**: what is at the other end is known only after calling. Asking for an agreement that leads to nothing would be wrong.

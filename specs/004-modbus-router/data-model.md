# Data Model: Modbus RTU through a Router

Types of features 001 to 003 are used unchanged unless a contract of this feature says otherwise.

## Entities

| Entity | Fields | Rules |
|--------|--------|-------|
| Route | direction (`Calls`, `Waits`), host, network port, kind, name | how a line is reached; none for a direct connection. Host: name or address without port, at most 255 characters; empty for `Waits`. Port 1–65535. Compared by value without the name |
| RouteKind | `Router`, `Translating`, `Transparent`, `Unknown` | `Unknown` only until a device has answered; it never belongs to a session and is never saved |
| RouterKey | 95 random bits | text form and check character: R-2. Its text appears only in the entry field, the settings of the router and the output of the command line that made it |
| RouteIdentity | kind, name, manufacturer, model, version, greeting, address | address: of a caller, seen by this program; null if it was called. The rest is what the other side tells; each part may be missing. Control characters are replaced; at most 100 characters each; marked as told by the other side |
| RouteConnection | route, identity, state, lines, failure | one at a time in a workspace |
| RemoteLine | number, port name, adapter name, serial, vid, pid | shown and used like `AdapterInfo`; `AdapterInfo.Route` tells where it is, null for this computer |
| LineRequest | frame, echo mode, time for the answer, pause, usual length of the answer, valid until | frame: 4 to 256 bytes with a right checksum, address 1–247 |
| LineResult | status, late bytes, received bytes, port failure | see below |
| RouterSettings | ports, direction, host, network port, key, name, language, window | direction seen from the router: `Waits` (default) or `Calls` with a host. `ConfiguratorRouter.ini`; every field optional; an unusable value counts as missing |
| RouterStatus | state, address of the main program, open line with speed and frame, numbers of requests, answers and missing answers, failure | what window and command line show; never contents (FR-025) |

## Route in a version (`connection.route`)

| Field | Req. | Rule |
|-------|------|------|
| `direction` | yes | `calls` or `waits`, seen from the main program |
| `kind` | yes | `router`, `translating`, `transparent` |
| `host` | with `calls` | text |
| `port` | yes | 1–65535 |
| `name` | no | what the other side told |

With a converter `adapter` is missing, and `baudRate` and `frame` have no meaning (R-10). A key is never written. An invalid route gives a warning, and the connection is then not proposed. Without `route` the connection is a direct one, as in all earlier files.

## State of a route connection

```text
Closed → Connecting → Recognising → (Protecting → Authenticating) → Open → Closed
            ↑ Waiting ┘                                              └→ Lost
```

| State | Leaves it by |
|-------|--------------|
| Waiting | a caller (→ Recognising), the user |
| Connecting | connection made; failure after 5 s |
| Recognising | router → Protecting; otherwise → Open as a converter, after the consent of the user |
| Protecting, Authenticating | success; failure or 10 s |
| Open | the user, end of the other side, 8 s of silence |

- While waiting, a caller that fails does not end the waiting. When a router or an accepted converter is connected, the network port is closed.
- The port is opened again only (a) during a search, when the other kind of a calling converter is tried: then only a call from the same address is accepted; (b) by "connect again" after a loss. In both cases the dialog shows the addresses and can stop the waiting.
- Consent (FR-021a) is asked once for each route while the program runs. If a router was expected - a key was entered, or the route was saved with the kind `Router` - the question is the separate warning. While waiting with a key entered there is no question: a caller that is not a router is refused, and only the status line tells it. While waiting without a key a router is refused with `WrongKey`, and the waiting goes on.
- Consent to a calling converter holds for its address; another address is asked about again.

## State of the router program

```text
Stopped → Waiting or Calling → Connected → (line open ⇄ closed) → Waiting or Calling
```

Calling again: after 1, 2, 5, 10 and then every 10 s. After a wrong key or an unsuitable version it goes on calling every 10 s and shows the reason.

## Result of a line

| Status | Meaning | In the main program |
|--------|---------|---------------------|
| Done | sent; the received bytes, perhaps none | judged by `ModbusMaster`: success, refusal, invalid, no answer |
| TooLate | not sent, because its time was over | the connection is given up as too slow (`ConnectionLost`) |
| Withdrawn | not sent, because it was withdrawn | cancelled |
| PortFailed | the serial port failed | port error with the kind and code from the router |

If the network connection ends before the result: port error `ConnectionLost`. For a write this is "unknown", as `ChangeExecutor` does already with every port error; for a read "not read".

## Failures

New kinds of `PortFailureKind`, for an open connection: `ConnectionLost`, `RouterStopped`; since feature 006 also `RouterTooOld`: the router does not know the protocol of the device, and has sent nothing.

`RouteFailureKind`, while connecting: `NotReachable`, `NameUnknown`, `PortInUse`, `NotAllowed` (firewall or rights), `WrongKey`, `InUse`, `WrongVersion`, `NotARouter` (no router where one is needed, or it breaks the exchange), `OtherCaller` (somebody else than the converter that has to call again), `NoAnswer`, `Cancelled`, `Other`.

"Device does not answer" stays `NoAnswer` and is used only when the router reports silence or a converter does not pass on an answer.

## Where the rules are tested

Without another name the tests are in `Configurator.Core.Tests/Routing`. "Window" is `Configurator.App.Tests`, "router" is `Configurator.Router.Tests`.

| Requirement | Test |
|-------------|------|
| FR-003 | network port open only while waiting; addresses shown and waiting stopped in the window; a call again only from the same converter |
| FR-006 | window: router, line and address of the device in every place that names the device |
| FR-007 | `Archives`: every kind and direction returns unchanged; damaged routes; no key in a file. `Workspaces`: the route of the previous session is proposed |
| FR-008 | each reason told apart, from the connection to the text in the window |
| FR-009 | the line gets the frame and its times unchanged; `Communication`: silent interval and pause on a simulated line |
| FR-010 | requests counted at the line: each once, none of the router's own |
| FR-011, FR-012 | restore with the connection cut before and after every message; request held up, given up, too late |
| FR-013 | delay of 300 ms; router that does not tell the result; request that reached the router too late |
| FR-014 | silence of the network at rest and during a request, at both sides; calling again |
| FR-015 | second main program, second router |
| FR-016 | serial port open only while it is used; router: nothing open after the start |
| FR-017 to FR-017b | wrong key, no key, somebody in between, another version; example of the standard; keys with mistakes; delay and number of callers; what is told before the proof |
| FR-018 | random, damaged, endless and slow data at both network ports |
| FR-019 | the address that is called |
| FR-020, FR-020a | messages byte by byte; the question is no valid frame; names compared |
| FR-020b to FR-021f | converters of both kinds and directions: names, kind, consent, memory, late and missing answers; window: questions, warnings and disabled settings |
| FR-025 | members of the state of the router; router: nothing of a request in the window |
| FR-026 | present request finished, ports free, main program told; router: question in the window, end by the keyboard |

Confirmed on 2026-12-30 by breaking the rules in a temporary copy: 216 violations, those of the single phases once more and new ones, at least one for
each requirement of the table. Three were not noticed at first, all because of gaps in the tests:

- a main program that takes a request that came too late for the router for a silent device (FR-013);
- a router that ignores the pause of the request (FR-009);
- a main program that does not notice the silence of the network by itself: the test gave both sides the same time, so the router told it (FR-014).

Tests were added; now a test fails for each violation. For seven of them the test does not come to an end instead of failing, and the time limit of
the run tells it. Two further violations change nothing that a test could see: without a key a router is refused in any case, because no other
key can be right; and Windows never agrees on a connection as weak as the last check of the protection refuses.

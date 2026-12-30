# Contract: Library Surface for Routes

Signatures are indicative; names and responsibilities are binding. "Internal" members are not visible to the two programs.

## Internal: `Configurator.Core.Communication`

| Member | Responsibility |
|--------|----------------|
| `ILine.Exchange(LineRequest, token)` → `LineResult`; `Configure(settings)`; `Dispose()` | sends a frame at most once and gives what was received; a failure of the port is a result too, so that late bytes are not lost. Only `Configure` throws a `PortException` |
| `SerialLine(IByteChannel, IClock, settings)` | pauses, late answers, sending and collecting; the only place with the times of a line |
| `ModbusMaster(ILine, …)` | repetitions, judging, echo, record of frames, never repeats a write. Its results for a direct connection stay exactly as they were |
| `DeviceFinder`, `DeviceSession`, `DeviceAccess` | open a line by `AdapterInfo` instead of by the name of a port |

## Internal: `Configurator.Core.Routing`

| Member | Responsibility |
|--------|----------------|
| `RouterMessage` | builds and reads messages; refuses wrong lengths; no other class knows the bytes |
| `Scram` | client and server side of SCRAM-SHA-256(-PLUS); checked with the example of RFC 7677 |
| `RouterCertificate` | the certificate of one start and its removal, also of leftovers (R-3) |
| `RouterLine : ILine` | a line of our router |
| `IRouteConnection` | what is common to `RouteConnection` (our router) and `ConverterConnection`: route, identity, adapters, `OpenLine`, `Confirm(adapter)`, `Lost` |
| `RouteListener` | what a connection tells or asks while it is made: `OnRefused`, `OnWaiting` (a converter has to call again), `Consent`; without `Consent` only a router is accepted |
| `Recognition` | the one question of R-8; gives nothing for our router, otherwise the kind and what the converter tells about itself |
| `ModbusTcp` | messages of converters: transaction numbers, conversion from and to a serial frame |
| `ConverterConnection` | the network connection with a converter; makes it anew where R-9 and R-11 need it |
| `ConverterLine : ILine` | a translating converter |
| `NetworkChannel : IByteChannel` | a transparent converter as a serial port; `Configure` changes nothing |
| `RouteWaiter` | the open network port of either program; gives one caller after the other |
| `RouteReceiver` | waiting in the main program: examines at most 4 callers at a time, tells who was refused, and closes the network port as soon as one has proved the key |
| `RouteCaller` | the call of either program, to all addresses of a name within the time for connecting |
| `ReachableAddresses` | the addresses of this computer; only looks, nothing is sent |

## Public, for the main program

| Member | Responsibility |
|--------|----------------|
| `Route`, `RouteKind`, `RouteIdentity`, `RouteFailure`, `RouterKey` | see [data-model.md](../data-model.md); `RouterKey.TryParse(text)`, `RouterKey.Create()`; `ToString()` of a key does not contain it |
| `Workspace.OpenRoute(route, key)` → `RouteResult`; `consent` is optional | calls or waits, recognises, protects; outside the thread of the window; `Cancel()` ends it. `consent(identity, isRouterExpected)` is asked on the thread of the window before a converter is used; without consent the connection is closed, and waiting goes on. It is not asked while waiting with a key: a caller that is not a router is then refused |
| `Workspace.Route`, `RouteIdentity`, `RouteState`, `RouteLoss` | the present connection, and why it ended; `Changed` tells about it |
| `Workspace.RouteRefusal` | while waiting: address and reason of the last caller that was not let in; `Changed` tells about it |
| `Workspace.IsConverterAwaited` | during a search or while connecting: the converter has to call again because the other kind is tried |
| `Workspace.FindKey(route)` | the key with which there was a connection since the program was started |
| `Workspace.CloseRoute()` | releases line, connection and network port |
| `Workspace.GetAdapters()` | with an open route its lines instead of the ports of this computer; for a converter one entry for each kind that is still possible |
| `Workspace.GetReachableAddresses()` | addresses of this computer, for the person at the router |
| `AdapterInfo.Route` | null for a port of this computer |
| `ConnectionData.Route`, `ConnectionProposal.Route`, `Key`, `KeepsKey` | the route is saved with a version, all are proposed again |
| `ProgramSettings.Route`, `Key` | the last route; the key only if the user wants it, encrypted for the user (R-15) |
| `Decision.ConverterAccepted`, `Decisions.ConverterAccepted` | the decision of FR-021c, needed until something was written in this connection; without it there is no confirmation. FR-021d belongs to the warnings of communication settings |
| `WriteResult.IsConfirmedByConverter`, `ChangeReport.IsThroughMemory` | the value read back came through a translating converter |
| `AdapterInfo.IsConverter` | the line has no name, and speed and frame are set in the converter |

- Search, connecting, reading, planning and writing take the same members as before; the way follows from `AdapterInfo`.
- `Workspace.Connect` after a loss opens the same route first, waiting for the router if necessary; it can be cancelled. For a waiting route the window calls `OpenRoute` from the dialog, which shows the addresses.
- Going offline closes the route. Opening another file does so only if it disconnects.
- For a converter, `SearchRequest` refuses a given speed or frame.

## Public, for the router program

| Member | Responsibility |
|--------|----------------|
| `RouterHost(RouterSettings)` | `Start()`, `Stop()`, `Status`, `Changed` on any thread. Has all rules of the router: one main program, ports only while used, calling again, closing |
| `RouterHost.GetReachableAddresses()` | the addresses of this computer, for the person at the main program |
| `RouterSettings.Load(path)`, `Save()` | never throws because of the file; the name of the computer is not written, so that a prepared folder can be used on another one |
| `AdapterMemory` | `Find(port, present)`, `Forget(port)`: finds the adapter of a chosen port again under another name, by its serial number if it is the only one with it. Used by `RouterHost` and the window |
| `SerialAdapters.GetPresent()` | as before |
| `RouterSettings.SaveKey(path, key)` | changes only the key in the file; tells whether it was written |
| `RouterCommandLine.Parse(arguments)` | settings, file with the key and command, or the kind of the mistake and what is wrong; opens nothing |

`RouterHost` has no member that gives the content of a request or answer.

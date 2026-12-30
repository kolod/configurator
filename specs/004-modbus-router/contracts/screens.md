# Contract: Changes in the Windows of the Main Program

Everything else of [feature 003](../../003-user-interface/contracts/screens.md) stays.

## Connecting

Above "Protocol" comes the list "Connection": "Direct", "Call a router or converter", "Wait for a router or converter". With one of the last two:

```text
│ Connection     [Call a router or converter ▾]          │
│ Address, port  [192.168.1.20            ] [47502 ▾]    │
│ Key            [************************] [Show]       │
│ ☐ Keep the key on this computer      [Open connection]│
│ Router "Hall 3", version 1.0, according to its own ... │
```

- The "Modbus settings" stand in pairs, speed beside frame and time beside repetitions, so that the dialog fits on small screens with large text.
- "Port" is a list with 47502 and 502, in which a number can be entered.
- When waiting, the address is replaced by the addresses under which this computer can be reached, and the button is called "Wait". Pressing it again, "Close" and Esc stop the waiting and release the network port at once. The status line names addresses (at most four; the field has all) and port, and says that the firewall of Windows may ask; after a refused caller its address and the reason instead of that.
- Opening the dialog, choosing an entry and entering something open nothing.
- Once connected, the button becomes "Close connection"; "Port" under "Modbus settings" lists the lines of the router, and "Scan" and "Connect" work as before. Without a connection to the router "Scan" is disabled, with the reason in the status line.
- The key can be shown by a button while it is entered. A mistake in it is told before connecting.
- The line below names the router or converter with the words "according to its own statement", and for one that has called its address; without a statement "unknown converter" and its address. While nothing is connected and no key is entered, it says that the key stays empty for a converter.
- **Foreign converter**: a question first: not a router of this project, not protected, not encrypted, which functions are missing. "Cancel" is preselected. If a router was expected, the question has a warning of its own and says that somebody may pretend to be the router.
  Then the list of ports is disabled with the text "(set in the converter)", speed and frame are disabled and show "–"; what was entered there comes back without the converter. The status line names the kind as soon as it is known. If no device answers in either form: a text that names the settings of the converter as the possible cause.
- When waiting with a key entered, only a router is accepted. Others are refused without a question; the status line names its address and the reason. An empty key is no mistake. If a router answers then, the status line says so and asks for its key.
- If a calling converter has to call again during the search, the dialog says so, shows the addresses again, and "Stop" ends the waiting.
- After a loss "Connect" uses the same route without the dialog when the program calls. When it waits, the dialog comes, already waiting and with the addresses, and goes on by itself as soon as the router or converter has called. Without a kept key the dialog comes with the route filled in; the key of the present run is remembered until the program ends.
- The previous session proposes its route, with the group "previous session" as before.

## Elsewhere

| Place | Change |
|-------|--------|
| Status line, source, change of a value, load into the device, report, exchanged frames | "Hall 3 / COM5" instead of "COM5"; for a converter its name or "converter" and the address, without speed and frame |
| Change of a value, load into the device, with a converter | one more decision, once in each connection: the converter may answer from its memory; this should be switched off in its settings |
| The same, for communication settings with a converter | the warning says that the converter must be changed by hand afterwards |
| Report with a translating converter | "written, according to the converter" instead of "written" |
| Lost connection | "connection to the router lost", "the router was stopped" and "device does not answer" are different texts |
| Exchanged frames | the frames of the line as with a direct connection. For a translating converter address and checksum are added by the program; a line at the top says so |

Every new text exists in six languages; names of adapters and routers are shown as they are.

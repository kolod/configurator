# Contract: Bridge Program

`ConfiguratorBridge.exe`, one file. Without arguments: window; with arguments: command line.

## Window

```text
┌ Configurator MCP bridge ─────────────────────────────────────┐
│ Language        [English  ▾]                                 │
│ ─ MCP server ─────────────────────────────────────────────── │
│ Port            [47503]                                      │
│ Addresses       [192.168.1.35            ▾] [Copy]           │
│ Key             [7K2M-…                   ] [Copy] [New key] │
│ ☐ Reachable from the internet (UPnP)                         │
│ Public address  203.0.113.7:47503           [Copy]           │
│ State   Connected with Hall 3 (198.51.100.4) since 14:02:31  │
│ ─ Agent ──────────────────────────────────────────────────── │
│ Address, port   [This computer only      ▾] [47504]          │
│ [Settings for the agent …]                  [New token]      │
│ State           Connected                                    │
│ Requests: 124 · Answers: 123 · Failures: 1 · Last: 14:31:07  │
│ What to do next, and what is wrong                           │
│ [Start]                                              [Close] │
└──────────────────────────────────────────────────────────────┘
```

- Starting the program opens nothing and sends nothing, except that an unlimited forwarding left behind is removed, which is told (R-6). "Start" opens both ports and becomes "Stop"; ports and address are disabled meanwhile, keys can be replaced.
- "Reachable from the internet" asks once when it is ticked: the port can then be reached from the whole internet. Another agent address than this computer asks in the same way.
- "Settings for the agent" shows the kinds "Claude Code" and "General", with the token hidden until "Show" is pressed, and "Copy" and "Save…" for each part. Copying works also while it is hidden. If a file to be saved exists already, a question says that all of its content would be replaced.
- "Stop" acts at once, without a question. Closing the window and new keys ask if somebody is connected; "Cancel" is preselected. When Windows is shut down, there is no question.
- Failures of the forwarding say what can be done, with the port to forward by hand. The public address stays empty if a call from the internet cannot arrive; the hint tells why. Firewall: as in the router program.
- A refused caller is shown with address and reason; of many of them only the number and the last one. An MCP server that has gone is shown with the time.
- After a new key or token a hint says who needs it. Without a connection they are replaced without a question.

## Command line

```text
ConfiguratorBridge --start [options]
ConfiguratorBridge --agent-settings claude-code|general [options]
ConfiguratorBridge --show-key | --new-key | --new-token | --help [--language code]
```

| Argument | Meaning |
|----------|---------|
| `--start` | opens both ports and works until it is ended |
| `--port number` | outer port; default 47503 |
| `--agent-port number` | default 47504 |
| `--agent-address address` | a local address of this computer; default 127.0.0.1. With another one the agent port can be reached from the local network |
| `--forward` | asks the internet router for port forwarding; the port can then be reached from the whole internet |
| `--name text` | name shown at the MCP server; default: name of the computer |
| `--key-file path` | the key is the first line of this file instead of that of the settings |
| `--agent-settings kind` | writes the settings, with the token, to the standard output; `claude-code` as one JSON object with the fields `.mcp.json` and `settings.json` |
| `--show-key` | writes out nothing but the present key for the MCP server |
| `--new-key`, `--new-token` | makes a new one, keeps it and writes out nothing but it |
| `--language code` | en, uk, de, fr, es, ja; default: that of Windows |
| `--help` | the arguments; also after a mistake |

- An unlimited forwarding left behind is removed by `--start` and by the start of the window, and this is told, also if it was not possible.
- `--start` writes the addresses under which the outer port can be reached, and the public one when it is known or changes. If there was no key yet, the new one is written out once.
- With `--forward` or another `--agent-address` the warning of the window is written at each start and stands in `--help`; giving the argument counts as the consent.
- `--show-key`, `--new-key`, `--new-token` and `--help` stand alone or with `--language`. A new key or token that cannot be kept is not written out, and the command fails. A bridge that is running keeps the former one until its next start; its window writes its own ones back when it closes, so make new ones there while it is open.
- `--key-file` does not change the key of the settings.
- Warnings go to the error output. A failure of the forwarding that lasts is written once.
- Keys and tokens as arguments are refused, and the message does not repeat them.
- Missing options are taken from their defaults, not from the settings of the window; key, token and identity come from the settings file. With `--agent-settings` the options for the agent must be the same as with `--start`.
- Output, encoding, Ctrl+C and exit codes 0, 1 and 2 as in the [router program](../../004-modbus-router/contracts/router-program.md#command-line). The first Ctrl+C closes both ports and removes the forwarding, for at most 5 s.

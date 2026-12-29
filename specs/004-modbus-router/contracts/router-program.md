# Contract: Router Program

`ConfiguratorRouter.exe`, one file. Without arguments: window; with arguments: command line.

## Window

```text
┌ configurator router ─────────────────────────────────────────┐
│ Name       [Hall 3                    ]     Language [▾]     │
│ Serial ports   ☑ COM5  USB Serial Port                       │
│                ☐ COM7  USB Serial Port                       │
│ ◉ Wait for the main program     port [47502]                 │
│     Addresses of this computer: 192.168.1.20                 │
│ ○ Call the main program         address [            ] [47502]│
│ Key   7K2M-…                         [Copy] [New key]        │
│ ──────────────────────────────────────────────────────────── │
│ State      Connected with 192.168.1.35                       │
│ Line       COM5, 19200 8E1                                   │
│ Requests 1240 · Answers 1238 · No answer 2                   │
│ [Start]                                             [Close]  │
└──────────────────────────────────────────────────────────────┘
```

- Starting the program opens nothing. "Start" needs a port, a key and, for calling, an address; it becomes "Stop", and the settings are disabled meanwhile.
- At the first start a key is made and shown. "New key" asks first.
- With one serial port present it is ticked at first. The list follows adapters that are plugged in and out; a ticked one that comes back under another name is recognised by its serial number.
- A failure is shown at "State" with what to do; for waiting also that the firewall of Windows may ask, needs an administrator for that, and that calling is the other way.
- "Stop" and closing ask first while a main program is connected; "Cancel" is preselected. The present request is finished.
- Settings are kept when "Start" is pressed and at the end.

## Command line

```text
ConfiguratorRouter --ports COM5[,COM7] --listen [47502]        [options]
ConfiguratorRouter --ports COM5[,COM7] --call host[:47502]     [options]
ConfiguratorRouter --list | --new-key | --help
```

| Argument | Meaning |
|----------|---------|
| `--ports` | the serial ports to offer |
| `--listen`, `--call` | exactly one of them; IPv6 as `[address]:port` |
| `--key-file path` | the key is the first line of this file; without it that of `ConfiguratorRouter.ini` beside the program; if there is none, one is made, kept there and written out once |
| `--name text` | name shown in the main program; default: name of the computer |
| `--language code` | en, uk, de, fr, es, ja; default: that of Windows |
| `--list` | the serial ports with the names of their adapters |
| `--new-key` | makes a key, keeps it in the settings file and writes it out |

A key given as an argument is not possible and is not offered: other programs can see arguments. Other settings of the file are not used by the command line and not changed.

- Each change of state is one line: time `yyyy-MM-dd HH:mm:ss`, then the text. States and results go to the standard output, mistakes and failures to the error output.
- Ctrl+C and Ctrl+Break finish the present request, release both ports and end the program; a second one ends at once. Closing the console does the same as the first.
- A lost connection does not end the program. A serial port that fails is reported and tried again at the next request to open it.

| Exit code | Meaning |
|-----------|---------|
| 0 | ended by the user, or the wanted output was written |
| 1 | failure: network port in use, no key file, serial port unknown |
| 2 | wrong arguments; nothing was opened |

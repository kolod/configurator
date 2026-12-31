# configurator

A portable Windows program for setting, backing up and restoring the parameters of industrial devices
(frequency converters, relays, controllers) from different manufacturers and over different interfaces.

- A device is described in a YAML file: interfaces, parameters, units, limits, help texts. A new device needs
  a new file, not a new program.
- Values are saved in an archive (`.dpar`, an ordinary ZIP file) with the description and one JSON file for
  each saved version. A saved version is never changed; only the last one can be replaced, after a confirmation.

![Main window: a tree of parameters with the values of the file and of the device side by side](docs/window.png)

*A fictional converter, played by the simulated device of the tests.*

## State

The program

- opens archives: parameters as a tree with a table, all versions, search, six languages;
- connects to a device over Modbus RTU or the protocol of OVEN (AQTECK), lists the devices that it finds if their settings are unknown, and reads the rows that are visible, also
  side by side with the file;
- reaches a device also over the network, through a [router](#devices-at-another-computer): a second program at the computer with the
  serial port, or, only with Modbus RTU, a converter of another manufacturer with limited functions;
- loads all parameters from the device into a new version, instead of the last one, or into a new file; measured values such as
  the record of faults are saved too, for diagnosis, but never written into a device;
- loads a version into the device: it shows what would be written, saves the present values as a further version, writes
  after a confirmation, reads every value back and reports every result;
- compares two versions, two files, or a file and the device, only the settings or everything;
- shows by colours which values differ from the file or from the default, and which parameters cannot be written or only
  under a condition;
- changes single values: without a device they are kept until they are saved; with a device each one is written after its
  own confirmation.

A third program, the [bridge](#bridge-for-agents), is prepared for the access of agents (programs with a language model). **It is of no use yet**: the part
of the main program that would call it does not exist.

With Modbus it uses the functions 03, 04 and 01 (read registers, input registers and coils) and 06 (write one register), so
32-bit values, texts and coils can be read but not written. Discrete inputs (function 02) are not read. The protocol of OVEN needs addresses of 8 bits and does not work through converters of other manufacturers.

### Not checked yet

- **Writing with Modbus was tried only with a simulated device.** Searching, connecting, reading and saving were tried once with a real
  frequency converter. Do not use the program on equipment whose wrong settings could do harm.
- **With the protocol of OVEN searching, reading and the writing of two parameters were tried with a real device**, a TPM138 at a serial port of the same
  computer. The settings agreed with those of the program of the manufacturer, apart from those changed since; a restore was not tried. The protocol was derived from recordings of the manufacturer's program with a TPM138, with
  which the simulated device agrees byte for byte; see the [review](specs/005-oven-protocol/checklists/safety.md) and the
  [quickstart](specs/005-oven-protocol/quickstart.md). [Through the router](specs/006-oven-router/quickstart.md) the same values were read, and the writing was done.
- **The router was tried with one real device**, over the internet, otherwise within one computer and with simulated lines; the converters of other manufacturers only with simulated
  ones. Real converters are still to be tried.
- **The bridge was tried within one computer**, with Claude Code and a simulated MCP server. Its request to an internet router was tried only with a
  simulated one; the way over the internet, two computers and Windows 7 are still to be tried, see its
  [quickstart](specs/007-mcp-bridge/quickstart.md#by-hand-before-a-release).
- Windows 8.1 and 10. On Windows 7 SP1 only the reading just mentioned and the protected connection of the router were tried; everything
  else was done on Windows 11.
- The German, French, Spanish and Japanese texts were not reviewed by native speakers.
- The writing of parameters and the protection of the network connection were not reviewed by an independent person; see the safety
  reviews of the [program](specs/003-user-interface/checklists/safety.md), the [router](specs/004-modbus-router/checklists/safety.md) and the
  [bridge](specs/007-mcp-bridge/checklists/safety.md).

What is due before a first release is listed in the [quickstart](specs/003-user-interface/quickstart.md#by-hand-before-the-first-release) and in that of the
[router](specs/004-modbus-router/quickstart.md#by-hand-before-a-release).

## Start the program

1. There is no download yet: [build it](#build-and-test). The program is the single file
   `src/Configurator.App/bin/Release/net48/Configurator.exe`; it can be copied anywhere, also to a USB stick. It needs
   .NET Framework 4.8, which Windows 10 (1903) and 11 have, and no administrator rights. It writes only the files you save
   and its settings, `Configurator.ini` next to it.
2. Start it, or give it a file: `Configurator.exe backup.dpar`. A file can also be dropped on the window.
3. To connect, press F9. With an open file its description is used. Otherwise the program asks for one. It contains
   the descriptions of the folder [devices](devices/); for another device put a [description](#describe-a-device) into the folder `devices`
   next to the program, or choose its file. "Scan" then looks for devices of this description. It only reads, but other devices on the same line
   receive its requests too. Choose a device in the list and press "Connect".
4. "Load from device" (Ctrl+D) makes a backup, "Load into device" (Ctrl+U) restores the chosen version. Before anything is
   written, the program shows the device, every change, and what is left out with the reason:

   ![Question before writing: changes, parameters left out with reasons, and the needed decisions](docs/write.png)

Every command is in the menu with its key; the tooltip of a disabled one says what is missing.

## Devices at another computer

The list "Connection" in the dialog for connecting offers these ways to a device:

| Way | Needed at the device | Protection | Functions |
|-----|----------------------|------------|-----------|
| Direct | nothing, the serial port is at this computer | – | all |
| Call a router | `ConfiguratorRouter.exe`, which waits | key, encrypted | all |
| Wait for a router | `ConfiguratorRouter.exe`, which calls this computer | key, encrypted | all |
| Call or wait for a converter of another manufacturer | a converter between Modbus TCP and RTU, or a transparent one | **none** | only Modbus RTU; no choice or search of speed and frame, no list of lines, no exact cause of a missing answer |

For devices with the protocol of OVEN the router program must be as new as the main program; an older one works only with Modbus, and the main
program says so.

Waiting is for the side that can be reached; if a firewall or a mobile network prevents that, let the other side wait.

1. Copy `src/Configurator.Router/bin/Release/net48/ConfiguratorRouter.exe` to the computer with the serial port. Like the main program it is
   a single file without installation; its settings are in `ConfiguratorRouter.ini` next to it.
2. Start it, tick the serial port and press "Start". Or without a window:

   ```powershell
   ConfiguratorRouter --list
   ConfiguratorRouter --ports COM5 --listen
   ConfiguratorRouter --ports COM5 --call 192.168.1.35
   ```

   `--help` shows [all arguments](specs/004-modbus-router/contracts/router-program.md#command-line).
3. In the main program press F9, choose "Call a router or converter" or "Wait for a router or converter", and enter the key that the router
   shows. It can be read out by phone. Then "Scan" and "Connect" work as with a port of this computer.

The proposed network port is 47502. Whoever has the key can change the parameters of the equipment, so give it only to the person who
needs it. A converter of another manufacturer has no protection at all: the program asks before it uses one. Use it only in a
network that you trust.

## Bridge for agents

`ConfiguratorBridge.exe` runs on the computer of an agent such as Claude Code. It waits at one network port for the call of an MCP server, the program
that offers its tools to agents, and passes the requests of the agent on to it. So the computer at the equipment needs no open port. The MCP
server of the main program is still to be made; whoever wants to build one finds everything in the
[description of the exchange](specs/007-mcp-bridge/contracts/bridge-exchange.md).

1. Copy `src/Configurator.Bridge/bin/Release/net48/ConfiguratorBridge.exe` to a folder of its own and start it. It is a single file without
   installation; it writes its settings, `ConfiguratorBridge.ini`, and a certificate for the agent, `ConfiguratorBridge.pem`, next to it.
2. Press "Start". Give the address and the key that the window shows to the MCP server.
3. Press "Settings for the agent …" and take both parts over into the files of Claude Code that are named there. Another agent needs the
   values under "General", and it must be able to trust a given certificate. Then start the agent again.

Or without a window:

```powershell
ConfiguratorBridge --start
ConfiguratorBridge --agent-settings claude-code
```

`--help` shows [all arguments](specs/007-mcp-bridge/contracts/bridge-program.md#command-line). The proposed network ports are 47503 for the MCP server
and 47504 for the agent; the second one can be reached only from the same computer unless you choose another address.

Before you use it:

- **Whoever controls the computer of the bridge can read all messages.** Both connections are encrypted, but separately, and in between the
  messages are readable in the memory of the bridge. It neither shows nor saves them.
- **An agent sends what it reads to the provider of its language model**, for example names and values of parameters.
- The bridge does not check what an agent asks for. What is permitted, and the confirmation of every write by a person, is the task of the MCP server.
- "Reachable from the internet (UPnP)" is off. If you tick it, the bridge asks the internet router to forward the port of the MCP server, and
  everybody on the internet can reach this port; only the key protects it then.
- The settings for the agent contain an access token. Keep them out of repositories. Token and key can be replaced at any time, and "Stop" ends the
  access at once.

## Build and test

Needs Windows and the .NET SDK named in [global.json](global.json). The first build downloads packages.

```powershell
dotnet build Configurator.slnx -c Release
dotnet test tests/Configurator.Core.Tests -c Release --no-build
dotnet test tests/Configurator.App.Tests -c Release --no-build
dotnet test tests/Configurator.Router.Tests -c Release --no-build
dotnet test tests/Configurator.Bridge.Tests -c Release --no-build
```

The programs target .NET Framework 4.8 and are meant for Windows 7 SP1 to Windows 11.

## Describe a device

1. Copy the [smallest valid description](specs/001-device-file-format/contracts/device-description.md#smallest-valid-description)
   to `devices/<device id>.yaml`.
2. Add the parameters from the manual. Two larger, fictional examples are a
   [frequency converter](tests/Configurator.Core.Tests/Fixtures/Devices/converter.yaml) with motor data sets
   and a [device with a parameter block](tests/Configurator.Core.Tests/Fixtures/Devices/block.yaml).
3. Check the file; every problem is listed with its line and column:

   ```powershell
   dotnet test tests/Configurator.Core.Tests -c Release --filter DeviceFiles
   ```

A wrong limit or address can damage equipment. Set `verified: true` only after a check on the real device. See
also [devices/README.md](devices/README.md).

## Documentation

| Document | Content |
|----------|---------|
| [Device description](specs/001-device-file-format/contracts/device-description.md) | the YAML format |
| [Values](specs/001-device-file-format/contracts/values-json.md) | the JSON format of one version |
| [Archive](specs/001-device-file-format/contracts/archive.md) | the `.dpar` file and its limits |
| [Problems](specs/001-device-file-format/contracts/problems.md) | codes of all messages |
| [Core library](specs/001-device-file-format/contracts/core-api.md) | descriptions, values and archives |
| [Communication](specs/002-modbus-rtu/contracts/device-api.md) | reading, search, changes and restore |
| [Protocol of OVEN](specs/005-oven-protocol/contracts/oven-exchange.md) | frames, answers and values |
| [Workspace](specs/003-user-interface/contracts/workspace-api.md) | what the window uses |
| [Screens](specs/003-user-interface/contracts/screens.md) | commands, keys and dialogs |
| [Routes](specs/004-modbus-router/contracts/routes-api.md), [their screens](specs/004-modbus-router/contracts/screens.md) | what the main program uses and shows for routers and converters |
| [Router program](specs/004-modbus-router/contracts/router-program.md) | window, arguments and exit codes |
| [Exchange with the router](specs/004-modbus-router/contracts/router-exchange.md) | the protocol, for building another router |
| [Bridge program](specs/007-mcp-bridge/contracts/bridge-program.md) | window, arguments and exit codes |
| [Agent port](specs/007-mcp-bridge/contracts/agent-port.md) | how agents connect, failures and generated settings |
| [Exchange with the bridge](specs/007-mcp-bridge/contracts/bridge-exchange.md) | the protocol, for building an MCP server |
| [Constitution](.specify/memory/constitution.md) | rules of the project; safety of the equipment comes first |

## License

[MIT](LICENSE). Third-party components: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

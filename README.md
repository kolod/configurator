# configurator

A portable Windows program for setting, backing up and restoring the parameters of industrial devices
(frequency converters, relays, controllers) from different manufacturers and over different interfaces.

- A device is described in a YAML file: interfaces, parameters, units, limits, help texts. A new device needs
  a new file, not a new program.
- Values are saved in an archive (`.dpar`, an ordinary ZIP file) with the description and one JSON file for
  each saved version. A saved version is never changed; only the last one can be replaced, after a confirmation.

## State

The library

- reads and checks descriptions, converts and checks values, and keeps versions in archives;
- finds a device on a serial port over Modbus RTU, reads its parameters and saves them as a version;
- changes single parameters and restores a saved version, after a plan and a confirmation, and reads every
  written value back.

It uses the Modbus functions 03 (read) and 06 (write one register), so 32-bit values and texts can be read but
not written.

The program `Configurator.exe` makes and restores backups: it opens archives (parameters as a tree with a table, all
versions, search, six languages), connects to a device and reads the rows that are visible, also side by side with the
file. "Load from device" reads all parameters and saves them as a new version, instead of the last one, or in a new
file. "Load into device" shows what would be written, saves the present values as a further version, writes the chosen
version after a confirmation, and reports every result. Two versions, two files, or a file and the device can be
compared completely. Single values are changed in the table: without a device they are kept until they are saved, with
a device each one is written after its own confirmation. There is no download; after the build below it is in
`src/Configurator.App/bin/Release/net48`. It contains no descriptions of devices yet: open an archive, put a
description into the folder `devices` next to the program, or choose its file when connecting.

**The communication was tried only with a simulated device**, never with a real adapter or a real device. Not
checked either: Windows 7, 8.1 and 10. The German, French, Spanish
and Japanese messages were not reviewed by native speakers.

## Build and test

Needs Windows and the .NET SDK named in [global.json](global.json). The first build downloads packages.

```powershell
dotnet build Configurator.slnx -c Release
dotnet test tests/Configurator.Core.Tests -c Release --no-build
dotnet test tests/Configurator.App.Tests -c Release --no-build
```

The program targets .NET Framework 4.8 and is meant for Windows 7 SP1 to Windows 11.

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
| [Core library](specs/001-device-file-format/contracts/core-api.md) | what the user interface will use |
| [Communication](specs/002-modbus-rtu/contracts/device-api.md) | reading, search, changes and restore |
| [Constitution](.specify/memory/constitution.md) | rules of the project; safety of the equipment comes first |

## License

[MIT](LICENSE). Third-party components: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

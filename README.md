# configurator

A portable Windows program for setting, backing up and restoring the parameters of industrial devices
(frequency converters, relays, controllers) from different manufacturers and over different interfaces.

- A device is described in a YAML file: interfaces, parameters, units, limits, help texts. A new device needs
  a new file, not a new program.
- Values are saved in an archive (`.dpar`, an ordinary ZIP file) with the description and one JSON file for
  each saved version. Old versions are never changed.

## State

The core library reads and checks descriptions, converts and checks values, keeps versions in archives and
prepares the connection to a known device. **There is no user interface and no communication with devices
yet**, so there is nothing to download and run.

Not checked so far: Windows 7, 8.1 and 10, real devices and adapters. The German, French, Spanish
and Japanese messages were not reviewed by native speakers.

## Build and test

Needs Windows and the .NET SDK named in [global.json](global.json). The first build downloads packages.

```powershell
dotnet build Configurator.slnx -c Release
dotnet test tests/Configurator.Core.Tests -c Release --no-build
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
| [Constitution](.specify/memory/constitution.md) | rules of the project; safety of the equipment comes first |

## License

[MIT](LICENSE). Third-party components: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

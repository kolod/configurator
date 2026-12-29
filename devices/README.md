# Device descriptions

Descriptions of real devices that are shipped with the program.

- One file per model, named `<device id>.yaml`.
- `source` names the manufacturer's manual and its revision.
- `verified: true` only after the description was checked on real hardware.
- Every text by language must contain English.
- Readings, counters and the record of faults have the flag `volatile`: they are saved for diagnosis, never written, and not
  needed for a complete backup.
- `identification` should have a rule in `match`: otherwise the search shows every device as "not identified". If reading
  a parameter can have an effect, name a harmless one as `probe`.

The format is defined in
[device-description.md](../specs/001-device-file-format/contracts/device-description.md). Check a file
with:

```powershell
dotnet test tests/Configurator.Core.Tests -c Release --filter DeviceFiles
```

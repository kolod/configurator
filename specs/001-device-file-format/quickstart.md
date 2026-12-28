# Quickstart: Validate the File Format Feature

## Prerequisites

Windows, .NET SDK 11.0.1xx, internet access for the first package restore.

## Build and test

```powershell
dotnet build Configurator.slnx -c Release
dotnet test tests/Configurator.Core.Tests -c Release --no-build
```

Expected: no warnings, all tests pass.

## Scenarios

| # | Scenario | Expected | Covers |
|---|----------|----------|--------|
| 1 | Read the three fixture devices: converter with data sets, relay, device with a block | no errors, all items present | US1, US4, SC-001 |
| 2 | Read descriptions with one deliberate mistake, one for each code in [problems.md](contracts/problems.md) | that code, with the correct line | SC-003 |
| 3 | Read a description with several mistakes | all are reported | US1 |
| 4 | Convert a table of raw and displayed values in both directions | exact match; 5.03 with step 0.1 is refused with 5.0 and 5.1 | US2 |
| 5 | Convert every raw value of the 16-bit fixture items to the display and back | the same raw value | FR-017 |
| 6 | Create an archive, add versions, reopen under `uk-UA`, `de-DE` and `ja-JP` | 2,000 values identical, old versions byte for byte equal | US3, SC-002 |
| 7 | Interrupt the save at every step (simulated) | the previous archive opens | US3 |
| 8 | Open truncated, bit-flipped, oversized, wrongly named and too new archives | refused with a problem, no crash | SC-006 |
| 9 | Prepare connection attempts with the adapter on another port, absent, without a serial number | the order of [values-json.md](contracts/values-json.md) | US5 |
| 10 | Compare two versions with changed, missing and unread items | exactly these are listed | US3, FR-036 |
| 11 | Open the reference archive of format 1 | no problems, known values | compatibility |
| 12 | Open an archive with 2,000 parameters and 50 versions | under 2 s | SC-005 |

## Check an own description

Copy it to `devices/<device id>.yaml` and run:

```powershell
dotnet test tests/Configurator.Core.Tests -c Release --filter DeviceFiles
```

Every problem is listed with line and column. The format is in
[device-description.md](contracts/device-description.md).

## Manual checks

- An archive saved by the program opens in Windows Explorer and 7-Zip, and its files are readable in
  Notepad.
- An archive repacked with 7-Zip still opens.
- A person who knows a manual adds one simple parameter in under 2 minutes by following an example (SC-004).

## Last run: 2026-12-28, Windows 11 x64

| Check | Result |
|-------|--------|
| Scenarios 1–12 | passed as automatic tests: 555 tests, as a 64-bit and as a 32-bit process, and with files checked out with CRLF line ends |
| Archive in Windows Explorer | the ZIP component of Explorer lists and extracts the reference archive |
| Files readable in Notepad | not opened by hand; JSON is UTF-8 without BOM with CRLF line ends; the description keeps the line ends of its author, and Notepad before Windows 10 1809 shows LF files as one line |
| Archive repacked with 7-Zip | opens without problems (repacked with the command line of NanaZip, which is based on 7-Zip) |

Not run:

- Windows 7 SP1, 8.1 and 10, and a 32-bit Windows.
- SC-004: a person who adds a parameter by following an example in under 2 minutes.
- The workflow `.github/workflows/ci.yml`: the repository has no server yet.
- Review of the German, French, Spanish and Japanese messages by native speakers.
- Real devices and adapters; this feature has no communication.

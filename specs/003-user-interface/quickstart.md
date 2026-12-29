# Quickstart: Checking the Feature

Prerequisites: Windows, .NET SDK 11 as in `global.json`. The automatic part needs no serial port and no device, but a screen of at
least 1920 × 1080, because the windows are also tested with the double font size.

```powershell
dotnet build Configurator.slnx -c Release
dotnet test tests/Configurator.Core.Tests -c Release
dotnet test tests/Configurator.App.Tests -c Release
src/Configurator.App/bin/Release/net48/Configurator.exe
```

Expected: no warnings; all tests pass; only tests that need the private capture are skipped. One test compares the descriptions in the
program with those that git knows, so it fails while `devices/` holds a description that is not added to git.

## Automatic

| Scenario | Expected | Spec |
|----------|----------|------|
| File with 2,000 parameters and 50 versions | shown within 3 s; scrolling under 0.1 s | US1, SC-001 |
| Connect to the simulated device, scroll, open rows | visible rows first; first value within 1 s and 30 rows within 5 s of virtual time | US2, SC-002 |
| Search on two simulated lines, one with three devices | saved settings first, then the factory settings, which find a device on one port within 5 s; all devices listed; the previous one marked; no other speed after the first answer on a line | US2, FR-015a, FR-015b |
| Search with a description without identification data | only the chosen item is read; every device "not identified", with the warning also after connecting | US2, FR-015c |
| Search with port, speed, frame or address given, stopped at every attempt | nothing else is tried; the devices found stay | FR-014, FR-015a |
| Connect, show, compare, load from the device | no write request | SC-003 |
| The three kinds of comparison with known differences | exactly these; unread rows never equal | US4, SC-005 |
| Rows with all combinations of the three emphases, also chosen, and with a high-contrast theme | contrast at least 4.5 to 1; only colours of the theme; every emphasis named in the details; no additional request | US1, US2, FR-009a to FR-009d, SC-010a |
| Load from the simulated device with a record of faults; some measured registers refused, others silent | all readable values in the file; reasons for the others; the version is complete, the dialog for saving tells how many are missing, and a restore can be planned. Cancelled among the measured values: the question comes before saving | US3, FR-022a, SC-010b |
| Two versions that differ only in diagnostic values, both modes | 0 differences with "settings", exactly these with "everything" | US4, FR-027a, SC-010b |
| Restore of a version with diagnostic values | none is written; they stand under their own heading | US5, FR-022a |
| File saved before the third part | opens as complete; rows of measured values say that there is no value | FR-022a |
| Every needed decision left out in turn | no confirmation, no write request | US5, SC-006 |
| Saving interrupted at every step, new version and update | old or new state; other versions unchanged | US6, SC-007 |
| Every way of leaving with changed values | a question is asked | SC-008 |
| Device does not answer | the window reacts within 0.2 s | SC-009 |
| Every window in six languages, normal and double font size | no cut text | SC-010 |
| Only the executable in an empty folder | starts and shows a file; writes nothing except the settings | FR-043 |

The tests run as 64-bit processes; the same as 32-bit ones, as on an old computer:

```powershell
dotnet test tests/Configurator.Core.Tests -c Release -- RunConfiguration.TargetPlatform=x86
dotnet test tests/Configurator.App.Tests -c Release -- RunConfiguration.TargetPlatform=x86
```

Last run: 2026-12-29 on Windows 11, all scenarios as expected with both, also those of the third part (FR-009a to FR-009d, FR-022a, FR-027a):
1,696 tests. The one that compares the descriptions with git failed in the working folder, because a description there is not added to git,
and passed in a fresh clone. The program built there contains no description of a device.

## By hand, before the first release

To be done on Windows 7 SP1, 8.1, 10 and 11 (SC-011); steps 3 to 9 on at least one real converter (SC-012), with the
**motor disconnected** or the equipment made safe.

1. Copy only `Configurator.exe` to a stick, start it from there without administrator rights, open a file.
2. Change the language; look through all windows at 100% and 200%; look at the colours of the rows, also with a high-contrast theme.
3. Scan with the speed of the device given; connect to it; compare ten values with the display of the device.
4. Load from the device into a new file; note the time; compare the record of faults with the display.
5. Change one harmless value online; check it on the device; go offline and answer the question with "load".
6. Compare the two versions with "settings": exactly this value differs. With "everything" readings and counters may differ too.
7. Load the first version into the device; check the list before confirming; read the report.
8. Connect again after a restart of the program: "Scan" finds the device at once and marks it as that of the previous session.
9. Unplug the cable while rows are read and, separately, while a version is loaded from the device.

Record the results here and in the release notes. **Not complete yet.** Done so far, by the user:

- 2026-12-29, Windows 7 SP1, one real frequency converter: found and connected (step 3), all parameters read into a new file (step 4), and
  after disconnecting connected again from the list. An error in the last step was found and corrected; repeated without errors.
  The time and the comparison with the display were not recorded, and nothing was written into the device.

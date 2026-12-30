# Quickstart: OVEN Protocol

## Tests

```powershell
dotnet test tests/Configurator.Core.Tests --filter "Oven|Decimal|DeviceFiles"
```

The tests with a whole capture run only where `devices/tpm138/` has the files; elsewhere they are skipped.

## By hand, with a TPM138 on a test bench

Nothing dangerous may be connected to its outputs.

1. At the front panel (PL-4): `Prot` = OVEN, `Addr` = 0, `A.Len` = 8, `LEn` = 8.
2. Press F9, choose the description "AQTECK TPM138 controller (OVEN protocol)", "Scan". One device at address 0 is found, with model and firmware.
3. Read everything into a new file. Compare some values with the front panel, above all `C.SP` and `HYSt` with their decimal points.
4. Change `C.SP` of logic unit 1 to a value with one decimal place, then to one without. After each the program must say "written",
   and the indicator must show exactly the entry.
5. Change `HYSt` of logic unit 8: only this one may change. This proves the numbering of the channels for writing.
6. Restore the version of step 3 and compare the file with the device: no differences.
7. Set `Addr` = 16, search again: found once, at 16.
8. Switch the device off while reading: a clear message within 10 seconds.
9. With a connected sensor compare the measured values with the indicator (not seen in any capture).

After steps 3 to 6 `verified: true` can be set in the description.

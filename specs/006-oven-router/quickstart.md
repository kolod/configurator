# Quickstart: OVEN Protocol through the Router

## Tests

```powershell
dotnet test tests/Configurator.Core.Tests --filter "RoutedOven|RouterMessage|RouterHost"
```

## By hand, with a TPM138 on a test bench

Nothing dangerous may be connected to its outputs. First do the [checks with a direct connection](../005-oven-protocol/quickstart.md).

1. Leave the **old** `ConfiguratorRouter.exe` running at the computer with the serial port. In the main program press F9, choose the description
   "AQTECK TPM138 controller (OVEN protocol)", connect to the router and press "Scan". The text says that the router program must be updated.
2. Replace the router program by the new one and start it. "Scan" finds the device once, with model and firmware.
3. Read everything into a new file and compare it with one that was read directly: no differences.
4. Change `C.SP` of logic unit 1. The program must say "written", and the indicator must show the entry.
5. Restore the version of step 3 and compare again.
6. Pull out the network cable while reading, and once more during a restore. The message comes within 10 seconds, and the report agrees with
   the indicator.
7. With a device or description of Modbus on the same router: everything works as before.

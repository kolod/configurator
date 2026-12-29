# Quickstart: Checking the Feature

Prerequisites: Windows, .NET SDK 11 as in `global.json`. No serial port and no device are needed.

```powershell
dotnet build Configurator.slnx -c Release
dotnet test tests/Configurator.Core.Tests -c Release
dotnet test tests/Configurator.Core.Tests -c Release --filter "FullyQualifiedName~Communication"
```

Expected: no warnings; all tests pass; the replay of the private capture is shown as skipped unless `devices/GMTCNT/` exists.

| Scenario | Expected | Spec |
|----------|----------|------|
| Read the fictional converter | 100% of values equal the registers; no write request | US1, SC-001, SC-004 |
| Read with the timing of the real converter (virtual time) | at most 40 s | SC-002 |
| Damaged, late, foreign and missing answers, random with a fixed seed | no wrong value; reasons recorded | SC-003 |
| Cable pulled out | DeviceLost or PortError within 10 s of virtual time | SC-005 |
| Every row of the table in [research.md](research.md) R-11 | the result of the table; at most one write request | US2 |
| Backup, change of all writable items, restore, backup | equal values; the archive has the copy made before the restore | US3, SC-009 |
| Restore interrupted after each step in turn | the report agrees with the registers | SC-010 |
| Search with factory settings, saved connection, other settings | every device found, in the order of [feature 003](../003-user-interface/research.md) R-17; no write request | US4, SC-007 |
| Refusal `01 06 80 01 00 06 71 C8` with and without `errorAnswer` | refused with text; unknown with the bytes | FR-022 |

Not covered here: the serial port with a real adapter, Windows 7, and a real device. They belong to the hardware checklist before a release
([constitution](../../.specify/memory/constitution.md), Principle VII).

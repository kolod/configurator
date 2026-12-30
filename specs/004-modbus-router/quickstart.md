# Quickstart: Checking the Feature

Prerequisites as in [feature 003](../003-user-interface/quickstart.md). The automatic part needs no serial port, device or administrator rights; it uses only
network connections within the computer.

```powershell
dotnet build Configurator.slnx -c Release
dotnet test tests/Configurator.Core.Tests -c Release
dotnet test tests/Configurator.App.Tests -c Release
dotnet test tests/Configurator.Router.Tests -c Release
```

Expected: no warnings, all tests pass, each program is one file under 5 MB.

## Automatic

| Scenario | Expected | Spec |
|----------|----------|------|
| All tests of features 002 and 003 for a direct connection | unchanged results after dividing the master | – |
| The same backup directly, through a router that waits, and one that calls | the same requests on the line, values and reasons; at most 25% more time | US1, US2, SC-001, SC-002 |
| Delay of 300 ms in each direction | no wrong "device does not answer" | FR-013, SC-003 |
| Restore, with the connection cut before and after every message in turn | no write twice, none after the report, report agrees with the registers | FR-011, FR-012, SC-004 |
| A request held back in the network for longer than its time | not sent | FR-012 |
| Silence of the network, at rest and during a request | noticed by both sides within 10 s | FR-014, SC-006 |
| Wrong key, no key, somebody in between with a certificate of their own, another version | refused with the right reason; no list of lines; nothing on the line | US1, FR-017 to FR-018 |
| Random, damaged and very long data at both open network ports | nothing on the line; a right program can connect afterwards | FR-018, SC-007 |
| Recorded traffic of a backup | contains neither the key nor values, registers or names | SC-011 |
| Recognition request put on a line as it is | is no valid frame; its first byte is no address and not the broadcast | FR-020a |
| Example of RFC 7677; messages of [router-exchange.md](contracts/router-exchange.md) byte by byte | equal | FR-020 |
| Simulated converters of both kinds and directions: with greeting, signs of life, memory, silence, late answers, exceptions 0A and 0B, a call again after a new connection | kind found without a question; right values; no write confirmed by a wrong answer; only the permitted requests | US5, SC-009, SC-010 |
| Waiting with a key, and a stranger or a converter calls | refused without a question, the waiting goes on | FR-018, FR-021a |
| Waiting again, for the other kind of a converter and after a loss | addresses shown, can be stopped, for the kind only the same address | FR-003 |
| Second main program; second router | refused; the first one is not disturbed | FR-015 |
| Files with and without `route`, damaged routes | readable; no key in any file | FR-007 |
| Command line: every argument, mistakes, output, exit codes, end by the keyboard | as in [router-program.md](contracts/router-program.md) | US4 |
| Windows in six languages, normal and double font size | no cut text | FR-027 |
| Starting and ending, also by force, and starting again | ports free within 2 s; no key container left | SC-008, R-3 |

## By hand, at once with one computer and one adapter

1. `ConfiguratorRouter --list`, then `ConfiguratorRouter --ports COM5 --listen`; note the key.
2. In the main program: "Call a router or converter", address `127.0.0.1`, the key, "Connect to the router", "Scan", connect.
3. Load from the device; compare with a version read directly: 0 differences with "settings".
4. The same with "Wait" in the main program and `--call 127.0.0.1` in the router.
5. Start the router by a double click and repeat step 2 with its window. Pull the adapter and put it in again.

Do not write to a device that drives anything.

## By hand, before a release

- Two computers and a real network, one with Windows 7 SP1, in both directions and both roles. Only the connection itself was tried on Windows 7, within one computer (see below).
- Firewall of Windows with and without administrator rights; network cable pulled during reading.
- At least one real converter of each kind; note product, firmware and whether it answers the recognition. Its behaviour with refused writes that some devices answer in an unusual way.
- Reading a key by phone, SC-005.
- The hardware checklist of feature 003 through a router, with the **motor disconnected**.

Record the results here. **Nothing of it is done yet.**

## Results

### Automatic scenarios (T058)

2026-12-30, Windows 11, in a fresh clone with the changes of the last phase, each as a 64-bit and as a 32-bit process:

- 2,407 tests pass, one is skipped, because its recorded frames are not in the repository. No warnings. The programs have 1.26 MB and 0.95 MB.
- One test of the command line failed once in the 64-bit run ("network port in use"). The cause was in the tests: a process that one test
  started inherited the network port of another one and kept it open. These tests do not run beside each other any more; afterwards all
  78 tests of the router program passed again on both platforms. Neither program starts other processes.
- `git status`, the embedded files and both programs contain nothing private. Found and corrected: the programs contained the path of the
  folder in which they were built, and with it the name of the user.
- A main program written in another language, only from [router-exchange.md](contracts/router-exchange.md), worked with the real
  `ConfiguratorRouter.exe`: 38 checks, no serial port was opened.

### Protected connection on Windows 7 (T015)

2026-12-30, by the user, with a small trial program that uses the code of the library: Windows 7 SP1, 64 bit, .NET Framework 4.8 (release
528049), both ends in one computer.

| Check | Result |
|-------|--------|
| Temporary certificate | made in 544 ms, its key container removed at the end |
| Router waits | TLS 1.2, AES-256, ECDHE, SHA-384; connected in 248 ms; a message there and back in 0.14 ms |
| Router calls | the same; connected in 40 ms; 0.11 ms |
| Wrong key | refused at both sides as wrong key |

Research R-1 and R-3 hold. Two computers, one with Windows 7 and one with Windows 11, are still to be tried.

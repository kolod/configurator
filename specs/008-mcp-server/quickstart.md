# Quickstart: Checking the Feature

Prerequisites, build and tests as in [feature 007](../007-mcp-bridge/quickstart.md). Expected: no warnings, all pass, `Configurator.exe` stays one file under 5 MB.

## Automatic

"Agent" is a simulated one over a real local connection; "device" is the simulated one of the earlier features.

| Scenario | Expected | Spec |
|----------|----------|------|
| All tests of the bridge after its HTTPS server takes a parameter | unchanged results | R-2 |
| First start; start again after access was on | access off, no port open, no function permitted; the settings are kept | FR-001, FR-002 |
| Each tool with each of the 64 sets of functions | permitted or `not-permitted` as in [mcp-tools.md](contracts/mcp-tools.md); a refused one sends nothing to the device | FR-004, SC-003 |
| Each line of the table "MCP" there, also damaged, deep and very long JSON | that answer; the next request works | FR-015, FR-050 |
| Same work directly and through the real bridge | equal answers, requests to the device and log, apart from times | FR-017, SC-008 |
| All values read by the agent and shown in the window | equal | SC-008 |
| A device and a file with unmistakable secret values, also as limit, default, condition and in a proposal; key and token also in a reason | in no answer, no log, no recorded traffic | FR-040, FR-042, SC-004 |
| Reading, searching, comparing | no write request at the device | FR-019 |
| Proposal: confirm, refuse, ignore, withdraw, end of the session, of the permission, of the connection, other file | the state of [data-model.md](data-model.md#proposal); only the first one writes, exactly the list | FR-024 to FR-029, SC-002 |
| Proposal with each kind of mistake | refused as a whole, with every reason; no question | FR-026 |
| Dangerous and communication settings in a proposal | written only with their own box | FR-026 |
| A present value changes before "Show", while the dialog is open, before the first write | the new value is shown, or nothing is written and it is shown again | FR-028 |
| Backup: file of the device open, the same with unsaved changes, none open, other device open, incomplete, disk full, write-protected | right place; without a complete or accepted backup nothing is written | FR-032 to FR-034, SC-005 |
| Restoring the backup afterwards | the device has its former values | SC-005 |
| The connection of the agent cut before and after every message of a confirmed change; the same request sent again | at most one write; the report agrees with the device | FR-030, SC-010 |
| "Stop access" during searching, reading, before and during writing | nothing after 2 s; report as after a cancellation; port free | FR-007, SC-007 |
| Window: a command, a dialog, a reading of the person while the agent asks; a command of the person while the agent reads 350 values | the person goes on; the agent waits or gets `busy`; in the second case its reading ends after the present request and it gets `cancelled`; a confirmed write goes on; the window reacts within 0.2 s | FR-021, SC-009 |
| Changed values and descriptions of the open file; file changed on the disk meanwhile; edits not saved | backup first, new version, older ones unchanged; refused in the last two cases | FR-035, FR-036a |
| Descriptions that take away each protection, also by a new number at the same address | each one shown; not saved without its box | FR-036d |
| Names of files: paths, `..`, reserved names, streams, trailing dots, existing files, the folder of descriptions | refused; nothing outside the folder | FR-036b, SC-005a |
| Log: known series of requests; end by force in between; full disk; two programs; 100 MB reached | one `request` each; interrupted ones can be recognised; no writes without a log; only own files deleted | FR-041 to FR-044, SC-006 |
| Bridge: wrong key, not reachable, busy, other version, lost, replaced key | told apart; calls again in the times of the contract | FR-016 |
| Generated settings read by a test, which connects with nothing else; a new key | works; the old one is refused at once | FR-013, FR-014 |
| Files with the new marks in the reader of the last version | a version with `agent`: readable, with a warning; a description with `agent: true`: not readable (accepted) | R-11 |
| `get_program_info` with no function permitted; functions given and taken away during a session and a running request | always answered; takes effect at once, without a new connection | FR-003, FR-005 |
| Change of the kind of connection, addresses that are not allowed, port in use | settings of both kinds stay; public addresses refused; with the bridge no port is open, and nothing is ever sent to an internet router | FR-008 to FR-012 |
| All tools and their arguments | none takes a network address, path, password or key, or offers starting, stopping, outputs or factory reset; none gives the log | FR-018, FR-031, FR-045 |
| Values, units, limits, causes of missing values, verified or not; progress and cancellation from both sides | as in the window; both can cancel | FR-022, FR-023 |
| Descriptions: all places, with problems, any other file named; a new file with mistakes | problems with line and column; other files refused; nothing created | FR-036c, FR-038 |
| Backups after many changes and with a full log | all still there | FR-037 |
| Name and reason of the agent with control characters, very long, from right to left | plain, shortened, in one place | FR-047 |
| The tests of the main program without access | unchanged results | FR-046 |
| All dialogs and the bar in six languages, normal and double font size | no cut text; keys typed while a proposal arrives confirm nothing | FR-025, FR-049 |

## By hand, as soon as reading works

With the real Claude Code, a test version of the program with the simulated device, and a new configuration folder:

1. Start access with "Search" and "Read", take the settings over, `claude mcp list` shows "Connected". Note the time from the start of the program (SC-001).
2. Let the agent find the device and tell a value. Let it try to write: it has to name the missing function.
3. Read everything, longer than 60 s with a slowed device. No time limit is hit (R-5).
4. Permit writing. Let it propose a change, confirm after 2 minutes, and see whether it fetches the result by itself (R-6).
5. Stop and start the access. Note whether Claude Code goes on by itself or needs `/mcp`.

## By hand, before a release

With the user: a real device (reading; one harmless change with its backup and the way back), the real bridge on a second computer, Windows 7 SP1, a firewall, and SC-001 with a person who has not seen this part. Changes at a real internet router need a consent of their own.

## Results

### As soon as reading worked (T029)

2027-01-01, Windows 11, Claude Code 2.1.175. The real main window with the simulated drive of the tests, 300 further measured parameters, and a direct connection; "Search" and "Read" permitted. Step 1 with `claude mcp list` in a configuration folder of its own; the others with the model Haiku in one session
of `claude -p`, without the settings and plugins of the user and without other MCP servers:

| Step | Result |
|------|--------|
| 1 | "Connected" with nothing but the written settings, 1.8 s after the start of the program, by a script. The time of a person (SC-001) is not measured |
| 2 | the model searched, connected and read "Maximum frequency", 50.00 Hz, as in the device. Asked to write, it tried nothing, named the missing write permission and where to give it: it knew it from `get_program_info` |
| 3 | one call with 95 parameters and a slowed device took 77 s and gave all values; no time limit was hit. The bar counted from 1 to 95 |
| 5 | goes on by itself with the next use of a tool, without `/mcp`: the call with the old session is refused (`unknown-session`), Claude Code begins a new one and sends the call again. The device stays connected meanwhile |

No write request reached the device, and the token is not in the log. Step 4 is below.

- The first question was sent before Claude Code had connected the MCP server. The model then had no tools and invented an answer. That lies with `claude -p`, not with the program: wait for the server before the first question.
- After the access was started again, the log counted `request` and `session` from 1 without a line between. The line `access` (T032) will separate them; [agent-log.md](contracts/agent-log.md) says so now.

Not tried: the interactive window of Claude Code, other models, a real device.

### As soon as proposals worked (T049)

2027-01-01, the same set-up with "Search", "Read" and "Write parameters" permitted, model Haiku. The person was played by a script that pressed the buttons of the real dialog.

| Case | Result |
|------|--------|
| a value that is not possible (F0.07 to 45 Hz, lowest 50) | refused at once with the reason and the nearest value; no dialog. The model passed this on, wrote nothing and asked what to do |
| F1.01 from 879 % to 100 %, confirmed after 2 minutes | the model proposed it, waited once for 30 s with `get_proposal`, then told the user that the person has to confirm, and ended its turn. It did **not** fetch the result by itself. Asked 3 s after the writing, it read the parameter and `get_proposal`, and named the result, the backup with its path and the needed restart |
| F0.20, marked as dangerous, refused | `needsChoice` named it, and the dialog said that it was not chosen. The waiting `get_proposal` answered at once; the model said that nothing was written and did not propose it again |

One write reached the device, after the confirmation and after the line `backup` of the log. The token is not in the log.

- The result is not lost if the model does not wait: it gets it with the next question (R-6).
- The reason that the model gave for F1.01 was wrong in substance ("output frequency scaling"). It is only the word of the agent; the person decides by the list.

Not tried: a proposal that runs out, other models, the interactive window, a real device.

### Each rule broken once (T068)

2027-01-01. 107 changes of the program, each alone in a temporary copy, each breaking one rule of FR-024 to FR-036d, FR-040 or FR-043. At first a test failed for 98 of them. After new tests it fails for 104; the other three remove a check behind which
another one stands. Details: [data-model.md](data-model.md#tests-of-the-rules).

### Contracts alone (T069)

2027-01-01. An agent and a reader of the log in Python, made only from [mcp-tools.md](contracts/mcp-tools.md), [agent-log.md](contracts/agent-log.md) and [agent-port.md](../007-mcp-bridge/contracts/agent-port.md), with the real main window, the simulated drive and a direct connection. They used all tools,
with proposals for the device, for values and for the description, and compared the log with every answer. All checks pass. What the contracts did not say is added there.

### 32 and 64 bits (T070)

2027-01-01, Windows 11; the 32-bit form in a fresh copy of the repository, built with `-p:PlatformTarget=x86`, so that the started programs are 32-bit too. No warnings.

| Form | Result |
|------|--------|
| 64 bits | all 3,651 tests pass |
| 32 bits | 3,648 tests pass. Two are skipped, because their recorded frames are not in the repository, and one cannot pass, because it demands a program that is not bound to 32 bits. Two failures of the first run were mistakes of tests (corrected, both passed then): a file left by T068, and the comparison named in the [safety review](checklists/safety.md) |

`Configurator.exe` has 2.06 MB, the bridge 1.48 MB and the router 1.40 MB.

### Before a release (T073)

**Nothing is done yet.**

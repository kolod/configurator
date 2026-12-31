# Quickstart: Checking the Feature

Prerequisites as in [feature 004](../004-modbus-router/quickstart.md). The automatic part needs no internet, device or administrator rights.

```powershell
dotnet build Configurator.slnx -c Release
dotnet test tests/Configurator.Core.Tests -c Release --no-build
dotnet test tests/Configurator.Bridge.Tests -c Release --no-build
dotnet test tests/Configurator.Router.Tests -c Release --no-build
dotnet test tests/Configurator.App.Tests -c Release --no-build
```

After the build the four test projects can run at the same time, as in CI. Expected: no warnings, all pass, each program is one file under 5 MB.

## Automatic

| Scenario | Expected | Spec |
|----------|----------|------|
| All tests of the router after the common parts were taken out | unchanged results | – |
| Requests, notifications, event streams and GET streams, in both MCP forms (with and without a session), directly and through the bridge | the same bytes in bodies, the same permitted fields and order | US1, FR-023, SC-002 |
| 200 requests one after the other, directly and through the bridge | at most 50 ms more in 95% | SC-003 |
| Several agents at the same time, one of them slow | each gets only its own answers; the others are not held up | FR-023 |
| Either connection cut before and after every message in turn | no call twice; each ends with the failure of [agent-port.md](contracts/agent-port.md) | FR-024, SC-004 |
| Silence of the MCP server, at rest and during a call; a jump of the clock as after sleep; a new call afterwards | noticed within 10 s; the agent goes on within 5 s without new settings | FR-025, SC-005 |
| Second MCP server, while the first lives and while it is silent | refused; takes its place | FR-004, R-8 |
| Wrong key, other version, somebody in between with another certificate | refused with the right reason; nothing else is told | FR-005, FR-013 |
| 40 silent callers and a steady stream of new ones from many addresses at the outer port, 80 connections without a token at the agent port, and random, damaged and long data at both | the right MCP server and agent connect within 10 s | FR-018, SC-006 |
| Every line of the table in [agent-port.md](contracts/agent-port.md), also a web page and a foreign `Host` | that status; nothing at the MCP server | FR-014, FR-019 |
| Certificate | not an authority, no key usage, right addresses; the same after a restart; new for a new address | FR-028, R-1 |
| Generated settings read by a test, which connects with nothing else | works; a new token makes them invalid | US2 |
| Recorded traffic of both sides; window, output and settings file | contain neither key, token nor content; the settings file has them only encrypted | FR-020, FR-030, SC-007 |
| Simulated internet router: agrees, port taken, only unlimited, refuses, silent, private address, foreign entry, wrong or endless answers, addresses of other hosts | as in R-6; the waiting always goes on; no connection to another host | US3, FR-007 to FR-012 |
| Without forwarding chosen | nothing is sent to an internet router; with an unlimited entry left behind only its removal, which is told | SC-009 |
| Stop, end by force, new start | ports free and forwarding removed within 5 s; no key container left | SC-008 |
| Command line: every argument, mistakes, output, exit codes | as in [bridge-program.md](contracts/bridge-program.md) | US5 |
| Window in six languages, normal and double font size | no cut text | FR-035 |

## By hand, as soon as the agent port works

With the simulated MCP server of the tests, which offers one harmless tool, and the real Claude Code:

1. `ConfiguratorBridge --start`; take the settings over from `--agent-settings claude-code`; start Claude Code. `claude mcp list` shows "Connected".
2. Let the agent use the tool.
3. End the MCP server during a slow use of the tool. The agent has to say that the result is unknown. This checks R-5.
4. Start the MCP server again. Note whether Claude Code goes on by itself or needs `/mcp`.
5. The same with the certificate variable in the settings of a project instead of the user.
6. Replace the token and use the old settings. Note what Claude Code shows after 401 and whether it tries a login of its own; the bridge answers 404 to that.

## By hand, before a release

The MCP server of the main program is not made yet. The one of the tests takes its place; its only tool waits and gives a text back. `Configurator.Bridge.Tests.exe` with the other files of its folder
can be copied to another computer; `key.txt` holds the key that the window of the bridge shows:

```powershell
Configurator.Bridge.Tests.exe mcp-server 203.0.113.7:47503 key.txt
```

1. **A real internet router.** Tick "Reachable from the internet (UPnP)" and press "Start". The forwarding "Configurator MCP bridge" stands in the pages of the internet router, for at most an hour. It is gone after "Stop".
   Start again and kill `ConfiguratorBridge.exe` in the Task Manager: it is gone within an hour. Note the product.
2. **A call over the internet**, with the MCP server at a mobile connection and the public address that the window shows. An agent at the bridge uses the tool.
3. **Two computers**: the bridge on Windows 7 SP1 with its address in the local network chosen for the agent, and the agent on another computer. The certificate file has to be copied there and its path in the settings changed.
4. **Firewall**: the first start with and without administrator rights. A question of Windows that is refused must not stop the bridge from working within the computer.
5. **SC-001**: a person who does not know the program gets the file, the running MCP server of the tests and Claude Code, but no help. They use the tool within 5 minutes after copying the file. Note where they hesitate.

## Results

2026-12-31, Windows 11, Claude Code 2.1.175 (steps 1, 5 and 6 with `claude mcp list` in a configuration folder of its own; steps 2 to 4 with the model Haiku in one session of `claude -p`); bridge and MCP server from `Configurator.Bridge.Tests.exe` (`run <folder> <arguments>`, `mcp-server <port> <key file>`):

| Step | Result |
|------|--------|
| 1 | `claude mcp list` shows "Connected" with nothing but the written settings; asked were `initialize`, `notifications/initialized`, the GET stream and `tools/list`. Without an MCP server: "Failed to connect" |
| 5 | not connected; the variable has to be in the settings of the user |
| 6 | "Server rejected the configured Authorization header (HTTP 401) … OAuth fallback is disabled"; no login is tried |
| 2 | the tool was used, and its text came back |
| 3 | the agent got "The connection to the MCP server was lost. The result of the request is unknown.", both as the last event of a stream and with 502, and said that the result is unknown. The program did not send the call again; the model had been told not to repeat it. Without an MCP server it got the text of 503 |
| 4 | goes on by itself with the next use of the tool, without `/mcp`: after 404 for the old session Claude Code begins a new one and sends the same call again |

Not tried: a session that began while no MCP server was connected, and the interactive window of Claude Code.

### Automatic scenarios (T051)

2026-12-31, Windows 11, each as a 64-bit and as a 32-bit process; the latter in a fresh copy of the repository, built with `-p:PlatformTarget=x86`, so that the programs which the tests start are 32-bit too:

- 2,970 tests pass: library 2,136, bridge program 104, router program 78, main program 652. No warnings. In the fresh copy two are skipped, because their recorded frames are not in the repository, and one cannot
  pass, because it demands a program that is not bound to 32 bits. The programs have 1.57 MB, 1.16 MB (bridge) and 1.09 MB.
- An MCP server and an agent written in another language, only from [bridge-exchange.md](contracts/bridge-exchange.md) and [agent-port.md](contracts/agent-port.md), worked with the code of the bridge in both forms: 57 checks.
- `git status`, the embedded files and all three programs contain nothing private. Found and corrected: router and bridge contained the path of the folder in which they were built, and with it the name of the user, if the
  drive was written as "c:" instead of "C:", as Visual Studio Code does.

### Before a release (T052)

**Nothing is done yet.**

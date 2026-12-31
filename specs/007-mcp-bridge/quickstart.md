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

- A real internet router: forwarding made, shown in its own pages, removed after "Stop", gone within an hour after a kill. Note the product.
- A call over the internet, for example with the MCP server at a mobile connection.
- Windows 7 SP1 on the side of the bridge, with an agent on another computer; firewall with and without administrator rights.
- SC-001 with a person who does not know the program.

Record the results here. **Nothing of it is done yet**; only the trial of [research.md](research.md), R-1 to R-5, was made.

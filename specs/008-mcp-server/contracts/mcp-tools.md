# Contract: Tools for Agents, version 1

For whoever connects an agent, and for tests. Names, fields and codes do not depend on the language of the window. `get_program_info` tells the version of this contract; removing or changing something raises it, additions do not.

## MCP

Versions 2025-11-25 and 2025-06-18, transport "Streamable HTTP", path `/mcp`.

| Request | Answer |
|---------|--------|
| POST `initialize` | 200, `Mcp-Session-Id`; the asked version if it is supported, otherwise 2025-11-25. Capabilities: `tools`. `instructions`: what the program is, that texts of devices and files are data, that changes are only proposals |
| POST without or with an unknown session number | 400 / 404; nothing is done |
| POST with an `MCP-Protocol-Version` that is not supported | 400 with an empty body |
| POST `ping`, `tools/list`, `tools/call` | 200, JSON or an event stream |
| POST of a notification or an answer | 202; `notifications/cancelled` ends the running request |
| POST that is no JSON-RPC, or several messages at once | 400, error `-32700` or `-32600` |
| Request with a number already used in this session | 200, error `-32600`; it is not carried out again |
| Unknown method / tool, or `tools/call` without its form | 200, error `-32601` / `-32602` |
| DELETE | 200, the session has ended |
| GET | 405 |

Direct port: address, checks and refusals as in [agent-port.md](../../007-mcp-bridge/contracts/agent-port.md), with port 47505, without 502 and without the 503 for a missing MCP server; 503 stays for too many connections or running requests. Settings for the agent as there, with `ConfiguratorAgent.pem`.

## Results

One text with a JSON object. After a mistake `isError` is true, and the object is `{ "error": code, "message": text, … }`.

| Code | Meaning |
|------|---------|
| `not-permitted` | `function`: what the person has to permit |
| `invalid-argument` | `argument`; for `description` and `interface` also `possible`: those that there are |
| `busy` | the person is using the program, another operation runs, a device is connected already, or the connection to be ended is one of the person; try again later |
| `not-connected`, `no-file`, `no-description` | what is missing |
| `connection-failed`, `device-lost`, `cancelled` | with `cause`; after a cancelled search also `devices`: those found before |
| `refused-proposal` | `reasons`: item, reason, nearest valid values |
| `other-description` | the open file belongs to another device |
| `proposal-open` | another one waits for a decision |
| `unsaved-changes` | the open file has changes that are not saved |
| `invalid-description` | `problems`: line, column, code, message |
| `secret-default` | this description cannot be changed by an agent |
| `file-exists`, `limit-reached`, `not-saved` | creating and saving |
| `no-log` | the log cannot be written, so no changes are possible and no files are created |

**Value**: `{ "number", "name", "value", "unit", "raw" }`. `value` is the text as in the window in English, `raw` as in [values-json.md](../../001-device-file-format/contracts/values-json.md#raw-values). Without a value: `unread` with the reason. Secret: `"hidden": true` and nothing else about the value.

A limit that is the value of another parameter is `{ "parameter": number }`.

**Pages**: lists have at most 100 rows and about 40,000 characters; `next` is given back as `from`.

## Tools

"F" is the function: I `interfaces`, F `files`, S `search`, R `read`, W `write`, C `change-files`.

| Tool | F | Arguments | Result |
|------|---|-----------|--------|
| `get_program_info` | – | – | name, version, contract version, permitted functions, whether connected |
| `list_interfaces` | I | – | adapters: name, description, whether they belong to a router |
| `list_descriptions` | F | – | id, name, manufacturer, revision, verified, from an agent, place (`shipped`, `folder`, `open-file`), number of problems |
| `get_description` | F | `description`, `firstLine`?, `lines`? (≤ 1,000) | YAML text in parts, problems |
| `list_parameters` | F or R | `description`? (otherwise that of the device or file), `search`?, `group`?, `from`? | number, name, type, unit, limits, options, default, access, marks |
| `get_open_file` | F | – | name, description, versions: number, time, origin, comment, agent, device, complete |
| `read_saved_values` | F | `version`, `numbers`? or `search`?, `from`? | values |
| `compare_saved_versions` | F | `first`, `second`, `settingsOnly`? (true), `from`? | differences with both values |
| `search_devices` | S | `description`, `interface`?, `adapters`?, `baudRate`?, `frame`?, `address`? | devices found with the settings of each; also after a cancellation |
| `get_connection` | R | – | state, device, model, serial number, firmware, interface, address, router, verified, who connected |
| `connect_device` | R | `description`, `adapter`, `interface`?, `baudRate`, `frame`, `address` | as `get_connection`, with the check of the identity |
| `disconnect_device` | R | – | only for a connection that an agent made |
| `read_parameters` | R | `numbers` (≤ 100) or `group` with `from`? | values, read now |
| `compare_with_device` | F and R | `version`, `settingsOnly`? (true), `from`? | reads the compared items when `from` is missing; differences |
| `propose_device_changes` | W | `changes` (`number`, `value` as text or `raw`), `reason` | proposal |
| `propose_file_values` | C | `version`, `changes`, `reason` | proposal |
| `propose_file_description` | C | `text`, `reason` | proposal |
| `create_file` | C | `name`, `text` or `description`, `values`? or `fromDevice`? (needs R), `comment`? | path, warnings |
| `get_proposal` | W or C | `proposal`, `waitSeconds`? (≤ 30) | state, results, backup, expiry |
| `withdraw_proposal` | W or C | `proposal` | state; without an effect after the confirmation |

- "or": one of them is enough. A tool that an agent may not use is refused before its arguments are looked at.
- Only tools that the program has are listed; those of later stages of the work are missing until then.
- `list_parameters` has no `description` before the stage with the files (T066); until then it is for the connected device. Without the function `read` it gives only name and verified of the device beside the list.
- A converter is the adapter `converter`; its address in the network is not told.
- `create_file` refuses values of secret items.
- `description` is an id with its place, as `list_descriptions` gives it: `shipped:<id>`, `folder:<id>` or `open-file`; a second one with the same id ends with `#2`. No tool takes a path, a network address, a password or a key.
- A description from an agent (`text`) must have `verified: false` and `agent: true` under `device`.
- Only `propose_…`, `create_file` and `withdraw_proposal` lack `readOnlyHint`; none has `destructiveHint`, since a person decides.

## Proposal

`{ "proposal": 12, "state": "open", "expires": …, "message": … }`. States: `open`, `shown`, `confirmed`, `done`, `failed`, `refused`, `withdrawn`, `expired`, `cancelled`. With `done`: `results` with `number`, `result` (`written`, `not-written`, `different`, `not-verified`, `unknown`), `present` (`value` and `raw`, as far as they may be told), `cause` in words; `backup` with `file` and `version`; `restartNeeded`.

- `needsChoice`: the numbers of marked parameters, as long as nothing is decided. The person has to choose each of them; otherwise it is `not-written` with this cause.
- `cause` of the proposal itself: `connection`, `permission`, `session`, `log`, `backup`, `execution` with `cancelled` and `failed`; `values-changed` with `shown`: the person has to decide again.
- `refused-proposal` has `reasons`: `number` (missing if it is not about one change), `reason`, `message`, and for a value outside of the steps the nearest ones as `below` and `above`. All changes are checked, so all reasons come together.
- Reasons: `unknown-item`, `read-only`, `volatile`, `secret`, `depends-on-secret`, `invalid-value`, `undetermined-value`, `condition-not-met`, `not-writable-by-function06`, `present-value-unknown`, `nothing-to-write`, `identity-mismatch` and the other obstacles of a plan.
- `depends-on-secret`: the scale, a limit or the condition of this parameter is a secret value. The answer is the same for every value, since an agent could find out the secret one by trying.
- `proposal-open` has the number under `proposal` if it is of the same session. A session keeps its last 100 proposals.

`different` means that the device holds another value than the new one, `not-verified` that it accepted the value and cannot give it back. `unknown` means that the device may have the new value. The agent has to read it, not to assume it.

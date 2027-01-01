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
| `busy` | the person is using the program, another operation runs, a device is connected already or still connected, the connection to be ended is one of the person, or the device has changed values that are in no file yet; `message` says which |
| `not-connected`, `no-file`, `no-description` | what is missing |
| `connection-failed`, `device-lost`, `cancelled` | with `cause`; after a cancelled search also `devices`: those found before |
| `refused-proposal` | `reasons`: item, reason, nearest valid values |
| `other-description` | the open file belongs to another device |
| `proposal-open` | another one waits for a decision |
| `unsaved-changes` | the open file has changes that are not saved |
| `invalid-description` | `problems`: line, column, severity, code, message; empty if only the marks of an agent are missing, which `message` says |
| `secret-default` | this description tells a secret value, so an agent cannot change it |
| `file-exists`, `limit-reached`, `not-saved` | creating and saving; `not-saved` also if the open file cannot be read or another program has changed it |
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
| `list_descriptions` | F | `from`? | id, name, manufacturer, revision, `verified`, `fromAgent`, place (`shipped`, `folder`, `open-file`), number of problems; one that cannot be used has no id, but `mistakes` |
| `get_description` | F | `description`, `firstLine`?, `lines`? (≤ 1,000) | YAML text in parts, problems |
| `list_parameters` | F or R | `description`? (otherwise that of the device or file), `search`?, `group`?, `from`? | number, name, type, unit, limits, options, default, access, marks |
| `get_open_file` | F | `from`? | name, description, versions: number, time, origin, comment, agent, device, complete |
| `read_saved_values` | F | `version`, `numbers`? or `search`?, `from`? | `version`, `count`, `values`, `unknown`: numbers that the description does not have |
| `compare_saved_versions` | F | `first`, `second`, `settingsOnly`? (true), `from`? | `count`, `differences` with both values, `notCompared` |
| `search_devices` | S | `description`, `interface`?, `adapters`?, `baudRate`?, `frame`?, `address`? | devices found with the settings of each; also after a cancellation |
| `get_connection` | R | – | state, device, model, serial number, firmware, interface, address, router, verified, who connected |
| `connect_device` | R | `description`, `adapter`, `interface`?, `baudRate`, `frame`, `address` | as `get_connection`, with the check of the identity |
| `disconnect_device` | R | – | only for a connection that an agent made; `busy` as long as the device has changed values that are in no file yet, because only the person can give them up |
| `read_parameters` | R | `numbers` (≤ 100) or `group` with `from`? | values, read now |
| `compare_with_device` | F and R | `version`, `settingsOnly`? (true), `from`? | reads the compared items when `from` is missing; `first` and `device`, otherwise as `compare_saved_versions` |
| `propose_device_changes` | W | `changes` (`number`, `value` as text or `raw`), `reason` | proposal |
| `propose_file_values` | C | `version`, `changes`, `reason` | proposal |
| `propose_file_description` | C | `text`, `reason` | proposal; only while no device is connected |
| `create_file` | C | `name`, `text` or `description`, `values`? (≤ 2000) or `fromDevice`? (needs R), `comment`? | `path`, `version`, `values`: how many, `complete`, `warnings` |
| `get_proposal` | W or C | `proposal`, `waitSeconds`? (≤ 30) | state, results, backup, expiry |
| `withdraw_proposal` | W or C | `proposal` | state; without an effect after the confirmation |

- "or": one of them is enough. A tool that an agent may not use is refused before its arguments are looked at.
- Only tools that the program has are listed; those of later stages of the work are missing until then.
- `list_parameters` without `description` is for the connected device (with R), otherwise for the open file (with F); `no-description` if there is neither. Without the function `read` it gives only name and verified of the device beside the list.
- A converter is the adapter `converter`; its address in the network is not told.
- `create_file` refuses values of secret items.
- `get_description` gives `lines` (of the whole text), `firstLine`, `text` and, if there is more, `next`: both are numbers of lines. In the text every value of a secret parameter is `(hidden)`: defaults, constants of conditions, values of the steps of a restoration, and the same value elsewhere; `note` says so.
- `mistakes` of a description in the folder have line, column, severity and code, but no message, because the text of a broken file could be secret.
- `notCompared` has all secret parameters and those without a known value, whether they differ or not. So it tells nothing about them.
- `description` is an id with its place, as `list_descriptions` gives it: `shipped:<id>`, `folder:<id>` or `open-file`; a second one with the same id ends with `#2`. No tool takes a path, a network address, a password or a key.
- A description from an agent (`text`) must have `verified: false` and `agent: true` under `device`.
- Only `propose_…`, `create_file` and `withdraw_proposal` lack `readOnlyHint`; none has `destructiveHint`, since a person decides.

### Fields

Of the results that the table describes only in words. `?`: not always there. Identity: `model`?, `serial`?, `firmware`?; `hidden`? names those of them that come from a secret parameter.

| Tool | Fields |
|------|--------|
| `get_program_info` | `name`, `version`, `contract`, `permitted`, `connected` |
| `list_interfaces` | `adapters`: `name`, `description`?, `router` |
| `list_descriptions` | `count`, `descriptions`: `id`?, `device`, `name`, `manufacturer`, `revision`, `verified`, `fromAgent`, `place`, `file`, `problems` (how many), `mistakes`? or `cause`? |
| `list_parameters` | `device`: `name`, `verified`, `fromAgent`; `count`; `groups`? of a whole description: `id`, `name`, `count`; `parameters`: `number`, `name`, `group`?, `type`, `length`?, `unit`?, `min`?, `max`?, `step`?, `options`? and `special`? (`raw`, `name`), `bits`? (`bit`, `name`), `default`?, `access` (`read`, `write`, `read-write`), `marks`?, `description`?, `visibleIf`?, `writeIf`? |
| `get_open_file` | `file`, `description` (fields of a device as in `list_descriptions`), `count`, `versions`: `number`, `time`, `origin`, `complete`, `comment`?, `agent`?, `device`? with the identity |
| `search_devices` | `end`, `attempts`, `devices`: `kind`, `interface`, `adapter`, `router`, `baudRate`? and `frame`? (not with a converter), `address`, identity; `unusable`?: `adapter`, `cause` |
| `get_connection`, `connect_device` | `state`, and with a device: `device` (`name`, identity, `verified`, `fromAgent`?), the settings as in `search_devices`, `identity` (`state`; `checks`: `property`, `state`, `parameter`?, `expected`?, `actual`?, or `hidden`), `identified`, `connectedBy` (`agent`, `person`), `cause`? of a loss |
| `read_parameters` | `device`, `values`: as **Value** |
| `compare_saved_versions` | `first`, `second`: the numbers; `count`, `differences`: `number`, `name`, `kind`, `first` and `second`, each with `value` and `raw` or with `unread`; `notCompared`? |
| `compare_with_device` | the same, with `device` instead of the number `second`, and in each difference `present` instead of `second` |

`next` is there if more follows.

## Proposal

`{ "proposal": 12, "state": "open", "expires": …, "message": … }`. States: `open`, `shown`, `confirmed`, `done`, `failed`, `refused`, `withdrawn`, `expired`, `cancelled`. With `done`: `results` with `number`, `result` (`written`, `not-written`, `different`, `not-verified`, `unknown`), `present` (`value` and `raw`, as far as they may be told), `cause` in words; `backup` with `file` and `version`; `restartNeeded`. For the open file there are no `results`: `file` is its name, `version` the number of the new version (not for a description), and `backup` has only `file`.

- `needsChoice`: the numbers of marked parameters, as long as nothing is decided. The person has to choose each of them; otherwise it is `not-written` with this cause.
- `protections` of `propose_file_description`: what the new text takes away or changes, with `number` or `name`, `part`, `before` and `after`. The person has to accept each of them.
- `leftOut` of `propose_file_values`: the numbers of values that the new version will not have, because they are secret or not in the description. The person has to accept that too.
- `cause` of the proposal itself: `connection`, `file` (another file, changes that are not saved, a changed file on the disk, or a device that was connected), `permission`, `session`, `log`, `backup`, `execution` with `cancelled` and `failed`; `values-changed` with `shown`: the person has to decide again.
- `refused-proposal` has `reasons`: `number` (missing if it is not about one change), `reason`, `message`, and for a value outside of the steps the nearest ones as `below` and `above`. All changes are checked, so all reasons come together.
- Reasons: `unknown-item`, `read-only`, `volatile`, `secret`, `depends-on-secret`, `invalid-value`, `undetermined-value`, `condition-not-met`, `not-writable-by-function06`, `present-value-unknown`, `nothing-to-write`, `write-only`, `value-lost` (a stored value would be lost, or a secret parameter would be removed or get another type), `identity-mismatch` and the other obstacles of a plan.
- `depends-on-secret`: the scale, a limit or the condition of this parameter is a secret value. The answer is the same for every value, since an agent could find out the secret one by trying.
- `proposal-open` has the number under `proposal` if it is of the same session. A session keeps its last 100 proposals.

`different` means that the device holds another value than the new one, `not-verified` that it accepted the value and cannot give it back. `unknown` means that the device may have the new value. The agent has to read it, not to assume it.

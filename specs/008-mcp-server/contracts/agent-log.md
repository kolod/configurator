# Contract: Log of the Work of Agents, version 1

`agent-<yyyy-MM-dd>-<nnn>.jsonl`, UTF-8 without a byte order mark, one JSON object per line, LF; `<nnn>` counts from 001 each day. Common fields: `time` (ISO 8601 with offset and milliseconds), `kind`.

| `kind` | Fields |
|--------|--------|
| `start` | `log`: 1, `program`, first line of each file |
| `access` | `state` `on`: `connection` (`direct`, `bridge`), `address` with port (of this computer, or of the bridge as it was entered), `functions`; `state` `off`: `cause` (`person`, `program`: it was closed, `failure`: Windows does not permit calling the bridge) |
| `functions` | `functions`: after a change |
| `session` | `session` (counts up; never the real number), `state` `begin`: `agent`, `version`, as far as it told them; `state` `end`: `cause` (`agent`, `token`: replaced, `too-many`: gave way to a new one, `access`, `connection`: the one to the bridge was lost, or the agent was gone before it got its number) |
| `refused` | `cause` (`protection`: no HTTPS, or the certificate was not accepted; `host`, `web-page`, `path`, `token`, `form`), `address` of the last caller, `count`: callers with this cause since the last such line; at most one line a minute for each cause |
| `request` | `request` (counts up), `session`, `tool`, `arguments`, `decision` (`permitted`, `refused`); with `refused` `reason`: `not-permitted`, `invalid-argument` (their form is wrong), `repeated` (its number was used before), `no-session`, `unknown-session`, `unknown-tool`, `not-a-request`, `not-json` |
| `result` | `request`, `ok`, `answer`, `durationMs`, `shortened`: `true` if `answer` is only the first 65,536 characters of its JSON, as a text |
| `proposal` | `proposal`, `request`, `state`, `cause` as in [mcp-tools.md](mcp-tools.md#proposal): each change of the state; `confirmed` and `refused` come from the person |
| `backup` | `proposal`, `file`, `version` (not for the copy of a whole file), `ok`, `cause` |
| `write` | `proposal`, `number`, `before`, `new`, `present` (each with `value` and `raw`), `result` as in [mcp-tools.md](mcp-tools.md#proposal) |
| `file` | `request`, `name`, `length`, `sha256`: a created file |

- `request` and `session` count from 1 again after each `access` with `on`, also within a file. This line comes before all others of an access; if it could not be written at once, it is made up for before the next line, and so is `functions`. A start that failed, for example because the port is in use, has no line. With the bridge the access is on from the start, also while the bridge is still being called.
- `request`, `backup` and the state `confirmed` are on the disk before the next step begins. `access` with `off` is missing after an end by force, and so is the `result` of an interrupted request. The program itself waits at most 1 s for a request when it is closed, so that one can also lack its `result` then.
- `"hidden": true` stands for something left out: values of secret items, values of unknown numbers, also when an agent proposes them, descriptions (then with `length` and `sha256`), and parts equal to a key or token.
- What a person has confirmed goes on after the end of the access. Its lines still belong to this access, whose `off` comes after them.
- A new file at the change of the day and above 10 MB. Above 100 MB in all the oldest files are deleted, only those with a name of this form.
- `decision` tells only whether the request was carried out. What a permitted one could not do stands in its `result`: `ok` is `false`, and `answer` has the code.
- Methods without a tool (`initialize`, `ping`, `tools/list`) have no line of their own. All refused messages other than those with `not-permitted` and `invalid-argument` have `length` (bytes of the message) instead of `arguments`; `tool` and `session` are there only as far as they are known, and the `result` has no `answer`.
- Names and values of parameters are readable. Treat the file accordingly.

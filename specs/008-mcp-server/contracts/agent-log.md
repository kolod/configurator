# Contract: Log of the Work of Agents, version 1

`agent-<yyyy-MM-dd>-<nnn>.jsonl`, UTF-8 without a byte order mark, one JSON object per line, LF. Common fields: `time` (ISO 8601 with offset and milliseconds), `kind`.

| `kind` | Fields |
|--------|--------|
| `start` | `log`: 1, `program`, first line of each file |
| `access` | `state` (`on`, `off`), `connection` (`direct`, `bridge`), `address`, `functions`, `cause` |
| `functions` | `functions`: after a change |
| `session` | `session` (counts up; never the real number), `state` (`begin`, `end`), `agent`, `version`, `cause` |
| `refused` | `cause` (`token`, `web-page`, `form`, …), `address`, `count`: callers since the last such line, at most one line a minute |
| `request` | `request` (counts up), `session`, `tool`, `arguments`, `decision` (`permitted`, `refused`), `reason` |
| `result` | `request`, `ok`, `answer`, `durationMs`, `shortened` |
| `proposal` | `proposal`, `request`, `state`, `cause`: each change of the state; `confirmed` and `refused` come from the person |
| `backup` | `proposal`, `file`, `version`, `ok`, `cause` |
| `write` | `proposal`, `number`, `before`, `new`, `present`, `result` as in [mcp-tools.md](mcp-tools.md#proposal) |
| `file` | `request`, `name`, `length`, `sha256`: a created file |

- `request` and `session` count from 1 again after each `access` with `on`, also within a file.
- `request`, `backup` and the state `confirmed` are on the disk before the next step begins. `access` with `off` is missing after an end by force, and so is the `result` of an interrupted request.
- `"hidden": true` stands for something left out: values of secret items, values of unknown numbers, descriptions (then with `length` and `sha256`), and parts equal to a key or token.
- A new file at the change of the day and above 10 MB. Above 100 MB in all the oldest files are deleted, only those with a name of this form.
- Methods without a tool (`initialize`, `ping`, `tools/list`) have no line of their own. Messages that are no valid request are a `request` without `arguments`, with their length.
- Names and values of parameters are readable. Treat the file accordingly.

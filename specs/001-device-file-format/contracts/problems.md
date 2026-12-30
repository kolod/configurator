# Contract: Problems

Each problem has a severity, a code, the file (`device.yaml`, `values/0002.json`), line and column from 1
where known, the item or field, and arguments for the message. A file with at least one **error** is not
opened. All problems that can be found independently are reported, up to 200 for each file. A syntax error
ends the checking of its file.

| Code | Severity | Cause |
|------|----------|-------|
| `syntax` | error | not valid YAML/JSON |
| `forbidden-yaml` | error | anchor, alias or tag |
| `limit-exceeded` | error | a limit of [archive.md](archive.md) |
| `format-too-new` | error | newer format version |
| `missing-field` | error | required field is absent |
| `unknown-field` | error in YAML, warning in JSON | probably a typing mistake |
| `wrong-type` | error | e.g. text instead of a number |
| `out-of-range` | error | value of a field is not allowed |
| `duplicate` | error | key, parameter, option value or identifier |
| `field-conflict` | error | fields that exclude each other |
| `unknown-reference` | error | parameter, group, list, set or condition does not exist |
| `reference-cycle` | error | scale, visibility or a named condition depends on itself |
| `invalid-limits` | error | constant minimum above maximum |
| `invalid-default` | error | default is outside the data type, limits, options, special values or step |
| `lossy-display` | error | too few decimals for the scale |
| `no-usable-interface` | error | no known interface type, or an item without an address for one |
| `same-address` | warning | two writable items share an address |
| `unknown-interface` | warning | interface type is not supported |
| `missing-english` | warning; error in `devices/` | a text by language has no English |
| `unknown-item` | warning; error on saving | value for an item that the description does not have |
| `value-mismatch` | warning; error on saving | stored value does not fit the data type |
| `completeness-mismatch` | warning | `complete` contradicts the content |
| `no-versions` | error | archive without versions |
| `not-an-archive` | error | not a supported ZIP file |
| `damaged-entry` | error | CRC or unpacking failed |
| `unexpected-entry` | error | entry name is not allowed |
| `missing-entry` | error | no `device.yaml` |
| `foreign-version` | error | version belongs to another description |
| `invalid-route` | warning | way to a router cannot be used; the connection is not proposed |

The program's own exceptions never reach the caller because of file content; only access to the file
itself (missing, locked, disk full) is reported as an I/O error.

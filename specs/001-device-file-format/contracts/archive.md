# Contract: Archive (`*.dpar`), layout 1

```text
device.yaml          required, exactly one
values/0001.json     versions; at least 4 digits, numbered from 1
values/0002.json
```

- An ordinary ZIP file with Deflate or stored entries, without encryption, ZIP64 or multiple parts.
- The layout version is the `format` of `device.yaml`; each JSON file has its own `format`.
- Entry names are compared without regard to case. Any other entry is refused, except the empty directory
  entry `values/`, which other ZIP tools add. Absolute paths, `..`, `\` and duplicates are therefore
  refused. Files are never unpacked to disk by their names.
- The order of versions is their number, not their time. The next number is the highest existing number
  plus 1; gaps are allowed. Two spellings of one number (`0001`, `00001`) are refused.
- At least one version is required; a new archive is created together with its first version.
- `description.id` of a version must equal `device.id`, otherwise the archive is refused.

## Limits

| Limit | Value |
|-------|-------|
| archive file | 64 MB |
| entries | 10,001 |
| `device.yaml` unpacked | 8 MB |
| one version unpacked | 8 MB |
| all entries unpacked | 64 MB (over 1,000 versions of 2,000 values) |
| nesting in YAML and JSON | 32 |
| items per description, and per version | 20,000 |
| interfaces per description | 32 |
| chain of references (conditions, scale, visibility) | 32 |
| parts and constants of a condition written in a parameter | 200 |

Sizes are counted while unpacking; the sizes stated in the ZIP header are not trusted.

## Reading

1. Check size, central directory and entry names. 2. Unpack each entry with a limit and compare its CRC-32
with the central directory. No checksum covers the entry names, so the name before the data must equal the
name in the central directory. 3. Read the description; errors stop the opening. 4. Read the versions; a damaged
version refuses the whole archive and names the entry.

## Saving

1. Create `<name>.dpar.tmp` beside the archive, which also keeps a second program from saving at the same
time; then read the archive again from disk and check it. 2. Write the existing entries with the same
content, then the new version. 3. Flush, reopen and check. 4. Replace the original. On an error the
original is unchanged and the temporary file is removed, except when step 4 itself fails; then its path is
reported. An existing `.tmp` file is reported and not overwritten.

"Update the last version" (`ReplaceLast`) is the same save, with one difference in step 2: the entry of the last
version is left out. The new version gets the next number, not the number of the deleted one, so a gap remains and one
number never stands for two contents. All other entries stay the same byte for byte. In step 1 the last version on the
disk must be the one that the user agreed to delete; if another program has changed it meanwhile, nothing is saved.

"Replace the description" (`ReplaceDescription`) is the same save too: in step 2 `device.yaml` gets the new content, and every version
stays the same byte for byte. It is refused if the file on the disk is not exactly the one that was read (SHA-256), or if a
version could no longer be read. The program uses it only for a change proposed by an agent and confirmed by a person, after a
copy of the whole file (feature 008); a version that an agent proposed is added under the same condition.

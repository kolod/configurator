# Research: Device Description and Value File Format

Measurements were made on 2026-12-28 with small test programs on .NET Framework 4.8 under Windows 11.

## R-1 YAML parser

- **Decision**: YamlDotNet 18.1.2, used through its event parser (`Parser`), not its deserializer.
- **Rationale**: it has a .NET Framework build (`net47`), no dependencies, MIT licence, 300 KB, and works
  when embedded in a single executable (tested). Versions before 18.1.2 can be crashed by a small file
  ([GHSA-r5w3-c3gf-w53h](https://github.com/advisories/GHSA-r5w3-c3gf-w53h)). The event parser gives the
  position of every node and the original text of scalars (`010` and `No` stay text), and never creates
  .NET types. The deserializer stops at the first error, while FR-034 and User Story 1 require all of
  them.
- **Alternatives considered**: `DeserializerBuilder` (first error only); SharpYaml and VYaml (only
  .NET Standard builds with several dependencies to embed); an own YAML subset (more code and tests than
  the 0.3 MB saved justify).
- **To handle**: an unclosed bracket ends in `InvalidOperationException` without a position. Every
  exception of the parser is therefore caught and reported with the position of the last good event.

## R-2 JSON reader and writer

- **Decision**: read JSON with the same event parser into the same node tree, followed by a strictness
  check: braces and brackets only, names and texts in double quotes, other scalars must be JSON numbers,
  `true`, `false` or `null`. Write with a small own writer.
- **Rationale**: one tree, one set of limits and positions for both formats. Fifty files with 2,000
  values each were parsed in 117 ms. Escapes, including surrogate pairs, are decoded correctly.
- **Accepted**: comments and trailing commas in a hand-edited file are tolerated. The program itself
  writes strict JSON.
- **To handle**: YAML treats U+0085, U+2028 and U+2029 as line breaks, so the writer escapes these, all
  control characters and U+FEFF. The parser refuses the escape of an unpaired surrogate, so the writer
  replaces it by U+FFFD in comments; as a device value it is refused.
- **Alternatives considered**: the BCL reader `JsonReaderWriterFactory` (faster, but gives no line
  numbers); `JavaScriptSerializer` (no positions); System.Text.Json or Newtonsoft.Json (another embedded
  dependency).

## R-3 Damaged archives

- **Decision**: `System.IO.Compression.ZipArchive` for reading and writing, plus an own CRC-32 check
  against the ZIP central directory.
- **Rationale**: in a test with one flipped bit in 1,508 positions, `ZipArchive` returned wrong data
  without an error in 1,233 cases and raised an error in 275. The CRC is part of the ZIP format, so
  archives repacked by other tools remain valid. The CRC does not cover entry names (a flipped bit turned
  version 1 into 2001), so the two copies of each name are compared too.
- **Alternatives considered**: a separate list of hashes in the archive (breaks when the user repacks
  the archive by hand); a third-party ZIP library (another dependency).

## R-4 Saving

- **Decision**: write a complete new file next to the archive, flush it to disk, open and check it, then
  replace the original with `MoveFileEx` (`REPLACE_EXISTING | WRITE_THROUGH`). The archive is read again
  from disk immediately before saving, so versions added meanwhile by another program are kept.
- **Rationale**: an interruption leaves either the old or the new file. On FAT/exFAT media the final
  replacement is not guaranteed to be atomic; the checked temporary file then remains for recovery.
- **Alternatives considered**: updating the ZIP in place (an interruption damages the only copy).

## R-5 Numbers

- **Decision**: integers are converted with `decimal`; 32-bit floating-point values are stored with 9
  significant digits and have no scale.
- **Rationale**: `decimal` represents tenths and hundredths exactly. Nine digits returned the same bits
  for all finite values among 2 million random 32-bit patterns. A scale on floating-point values could
  not satisfy the "same device value" rule of FR-017.
- **Rule**: a constant scale must be at least one unit of the last displayed decimal place, otherwise two
  device values would look equal; such a description is refused.

## R-6 Address by protocol family

- **Decision**: `address` is keyed by the address family of the interface type (`modbus` for both
  `modbus-rtu` and `modbus-tcp`). An interface identifier as the key overrides it for one interface.
- **Rationale**: the draft repeated the same register for every interface of every parameter.

## R-7 File name extension

- **Decision**: `.dpar` ("device parameters"), defined in one place.
- **Rationale**: short and pronounceable; one web search found no known use. `.par` and `.dpa` are taken
  by several programs.

## R-8 Message texts

- **Decision**: the library reports codes with arguments; texts are `.resx` tables in six languages
  embedded in the library, with English as the fallback.
- **Rationale**: tests check codes, not sentences; the later application only shows the text.

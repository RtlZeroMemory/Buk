# bsum

bsum is Buk's flagship application ([FLAGSHIP-001](../../roadmap/slices/FLAGSHIP-001.md)):
a streaming summary tool for CSV, TSV and log files, written in ordinary Buk
against the public Std packages. It grows with every Era-1 feature slice
(decision P3); its friction log is [PAIN-POINTS.md](PAIN-POINTS.md).

## Usage

```text
bsum [--csv | --tsv | --lines] [<file> | -]...
bsum --help
```

```text
$ bsum sales.csv crlf.csv
lines  bytes  blank  min  max  file
    5     68      1    2    3  sales.csv
    4     15      1    1    2  crlf.csv
    9     83      2    1    3  total
```

- `lines`: physical lines. LF ends a line; a CR directly before the LF belongs
  to the terminator, any other CR is content; a final line without a
  terminator counts.
- `bytes`: input size in bytes.
- `blank`: lines with no content.
- `min`, `max`: the fewest and most fields on a non-blank line. `--csv` (the
  default) splits on commas outside double quotes, with the quote state reset
  at each line end; `--tsv` splits on tabs; `--lines` counts no fields and
  omits both columns. A file without non-blank lines shows 0 and 0.
- `-` names standard input, and without any input argument bsum reads
  standard input alone; its row is named `-`. Each `-` reads from where the
  previous one stopped, so a second `-` after a pipe has drained counts
  nothing (decision SI4).
- `total` appears for more than one summarized file; its field range spans
  every file that has a non-blank line.
- Options may appear anywhere. The same mode twice is accepted; two different
  modes are a usage error. `--help` wins wherever it appears; otherwise the
  first problem in argument order is reported.

Numbers are right-aligned; columns are separated by two spaces. File names are
printed with printable ASCII characters as themselves and every other native
code unit (control characters, non-ASCII) as `?` until native names can be displayed ([NATIVE-TEXT-001](../../roadmap/slices/NATIVE-TEXT-001.md)).

### Errors and exit status

| Status | Meaning | Example stderr |
| --- | --- | --- |
| 0 | every input was summarized | |
| 1 | an input could not be read; it is reported and skipped, the other inputs still print | `bsum: cannot read 'missing.csv': native error 2`, `bsum: cannot read standard input: standard input is unavailable` |
| 2 | usage error (usage follows on stderr), or bsum itself failed: a console write (`bsum: cannot write output`) or an allocation (`bsum: out of memory`) | `bsum: unknown option '--sum'`, `bsum: conflicting mode '--lines'` |

`--help` and `-h` print the usage line on stdout and exit 0.

## Building

```powershell
pwsh ./tools/buk.ps1 build
$bukc = "src/Buk.Compiler/bin/Release/net10.0/win-x64/bukc-host.exe"
& $bukc authority grant dogfood/bsum/buk.toml Buk.Std.Kernel Buk.Std.Sys.Arguments Buk.Std.Sys.Console Buk.Std.Sys.Environment Buk.Std.Sys.Files Buk.Std.Sys.Process Buk.Std.Sys.Time
& $bukc build dogfood/bsum/buk.toml --out <directory>
```

The grant must be repeated after every edit of bsum's source (pain point 20).
The black-box test is
`NativeDogfoodTests.bsum summarizes csv, tsv and log files with aligned golden tables`
(`pwsh ./tools/buk.ps1 test -Filter "FullyQualifiedName~bsum"`); it builds bsum
from source and source-free and checks exact stdout, stderr and exit status,
including lines, delimiters and open quotes that straddle the 4096-byte read
boundary, and standard input piped to `-` or read without input arguments
(a closed standard input is checked on Linux). The console-write and
allocation failure paths are not exercised.

## Layout

[The statistics example](examples/statistics.buk) composes with the current
`Bsum.Aggregate` scanner and keeps the production CLI and table unchanged
(D-2026-10-07-23). It combines exact integer totals before explicitly converting
with `f64.RoundFrom`, dividing and printing two decimal places. The ratio is
**total input bytes per nonblank data line**: bytes includes terminators and
blank-line bytes. Empty and all-blank inputs print `n/a` before division.
It does not average per-file ratios. Run the native example's exact output and
exit assertions through the existing package-composition test:

```powershell
pwsh ./tools/buk.ps1 test -Filter "DisplayName~bsum statistics example"
```

The test compiles the example with the actual current `src/aggregate.buk` and
checks unequal input sizes, a fractional combined ratio, and both zero-data
cases. The ordinary bsum golden test continues to check its production table.

| Module | File | Owns |
| --- | --- | --- |
| `Main` | `src/main.buk` | exit statuses, the per-file loop, the application error |
| `Bsum.Cli` | `src/cli.buk` | option parsing into a `Command` |
| `Bsum.Input` | `src/input.buk` | streaming a file or standard input (any `Std.IO.Reader`) through a 4096-byte buffer |
| `Bsum.Aggregate` | `src/aggregate.buk` | the line/field scanner and summary arithmetic |
| `Bsum.Output` | `src/output.buk` | the aligned table and every message text |

## Stages

| Stage | Needs | Adds | State |
| --- | --- | --- | --- |
| 0 | current Buk | argument parsing, file reading, line splitting, line/byte/blank/field counts, aligned output | landed |
| 1 | TEXT-001, SYNTAX-ERGO-001, DERIVE-001 | real output, value `if`, derived error unions | TEXT-001 output in use (`DisplayFormat`, `TextWriter`); the rest waits |
| 2 | MODULES-001 | modules cli, input, aggregate, output | landed with stage 0 |
| 3 | SCALAR-001, FLOAT-001, PARSE-001 | numeric columns, sum/mean | waiting |
| 4 | HASHMAP-001, STRING-001, ITER-ADAPT-001 | group-by | waiting |
| 5 | TEST-001 | Buk unit tests | waiting |
| 6 | Era 3 runtime | parallel chunk processing | waiting |

## Build-time log

The compiler-performance canary. Each row is `pwsh ./tools/buk.ps1 measure
-Mode native -Manifest dogfood/bsum/buk.toml` on the verified Release build:
cold is the first run into an empty build directory, warm is the next run into
the same directory. Times are the compiler's own wall time for a full native
build (the host process adds about 1 s).

| Date | Commit | Source lines | Cold | Warm | Notes |
| --- | --- | --- | --- | --- | --- |
| 2026-09-24 | a25939a (stage 0, first cut) | 629 in 5 files | 16.8 s | 16.8 s | Std dependencies 13.4 s of it (no persistent cache yet, COMPILER-CACHE-001); bsum itself 2.1 s. AMD64 Family 26, Windows 11. |

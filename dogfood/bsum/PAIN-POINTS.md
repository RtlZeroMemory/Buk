# bsum pain points

Every friction point met while writing bsum, with its owner. An entry names an
existing slice when one owns the fix, or the spec or decision entry filed for
it. When the owner lands, it migrates the bsum code named here and deletes the
entry. Stage 0 was written on 24 September 2026 at `origin/main` 45a7873.

## Compiler defects (bsum carries a workaround)

| # | Pain point | Workaround in bsum | Owner |
| --- | --- | --- | --- |
| 1 | A `catch` expression passed straight to a generic call inside a generic body fails with `infrastructure: ConsumerVerification "HIR025 invalid generic function application metadata"`, with no source location. | `WriteName` binds the rune with `let` first (`src/output.buk`). | [GENERIC-CATCH-ARGUMENT-001](../../roadmap/slices/GENERIC-CATCH-ARGUMENT-001.md) (new) |
| 2 | `total = Combine(total, row.Counts)` inside `for row in rows` is an internal compiler error (`MIR061 borrowed argument forwarding is not yet admitted`); swapping the arguments builds. | `WriteTable` copies `row.Counts` into a `let` first (`src/output.buk`). | [FOR-FIELD-FORWARD-001](../../roadmap/slices/FOR-FIELD-FORWARD-001.md) (new) |
| 3 | A value `match` whose first arm is `0` and a later arm is `usize` is typed from the first arm (i32), contrary to delayed integer defaulting; the rejection also reports a false `SEM065 match is not exhaustive`. Swapping the arms builds. | `let fields: usize = match …` in `EndLine` (`src/aggregate.buk`). | [MATCH-LITERAL-JOIN-001](../../roadmap/slices/MATCH-LITERAL-JOIN-001.md) (new) |

## Missing API

| # | Pain point | Workaround in bsum | Owner |
| --- | --- | --- | --- |
| 4 | No standard input. `bsum -` cannot read a pipe. | `-` is a usage error with its own message. | [STDIN-001](../../roadmap/slices/STDIN-001.md) (lane M) |
| 5 | `OsStringView`/`PathView` have no `ToText` and no lossy display, although `std/platform-io.md` designs both. A file name cannot be printed. | `WriteName` walks code units, writes printable ASCII as runes and `?` otherwise; output differs per target for non-ASCII names. | [NATIVE-TEXT-001](../../roadmap/slices/NATIVE-TEXT-001.md) (new) |
| 6 | `Args` is not iterable; every loop is an index loop with `match arguments.Get(index) { .None => panic, … }`. | Index loops in `Parse` and `Summarize`. | [NATIVE-TEXT-001](../../roadmap/slices/NATIVE-TEXT-001.md) (new) |
| 7 | `FileError` carries only a native code; there is no portable "not found". | Messages say `native error 2`. | [FILE-ERROR-KIND-001](../../roadmap/slices/FILE-ERROR-KIND-001.md) (new) |
| 8 | No `StringView.FromBytes` (UTF-8 validation), designed in `std/text-unicode.md`; file contents cannot become text, so all processing is on bytes. | Byte-level scanner with `b','` style constants. | [UNICODE-001](../../roadmap/slices/UNICODE-001.md) |
| 9 | No line or field splitting on views. | Hand-written state machine (`Scanner`). | [STRING-001](../../roadmap/slices/STRING-001.md) (`Split`, `Lines`) |
| 10 | No width or alignment in formatting. | `DecimalWidth` and `WriteSpaces` in `src/output.buk`. | [INTERP-001](../../roadmap/slices/INTERP-001.md) (static width/alignment specifiers) |
| 11 | No integer or float parsing, no HashMap: numeric columns and group-by wait. | Stage 0 counts only. | [PARSE-001](../../roadmap/slices/PARSE-001.md), [FLOAT-001](../../roadmap/slices/FLOAT-001.md), [HASHMAP-001](../../roadmap/slices/HASHMAP-001.md) |

## Language and boilerplate

| # | Pain point | Workaround in bsum | Owner |
| --- | --- | --- | --- |
| 12 | A `match` arm cannot be a block, so an arm cannot `return`, assign or run two statements (`.Err(error) => { Report(error); failed = true; }`). Each such arm produced about six syntax diagnostics. | `is` tests in sequence (`Parse`, `Summarize`). | [SYNTAX-ERGO-001](../../roadmap/slices/SYNTAX-ERGO-001.md) (statement-position block arms filed for its design gate); cascade: [DIAG-003](../../roadmap/slices/DIAG-003.md) item 21 |
| 13 | Unit-returning arms need a named no-op function. | `Nothing()` in `src/output.buk`, `Ignore()` in `src/main.buk`. | [SYNTAX-ERGO-001](../../roadmap/slices/SYNTAX-ERGO-001.md) (`{}` arms) |
| 14 | An application error union plus one `From` conformance per case. | `BsumError` and two `conform … to From` blocks in `src/main.buk`. | [DERIVE-001](../../roadmap/slices/DERIVE-001.md), [ERROR-COMPOSE-001](../../roadmap/slices/ERROR-COMPOSE-001.md); `Main() fails E` in [SYNTAX-ERGO-001](../../roadmap/slices/SYNTAX-ERGO-001.md) |
| 15 | No text constants (`SEM322 constants require an admitted integer or Boolean type`). | `Heading(column)` returns the column headings. | decision [F2](../../development/decision-log.md#2026-09-24-flagship-001-bsum-decisions) (proposed) |
| 16 | `attempt` needs `import Std.Kernel.{Result}`; without it the error is `SEM132 attempt requires an ordinary Result[success,failure] union application`, which does not mention the import. | The import in `src/main.buk`. | decision [F4](../../development/decision-log.md#2026-09-24-flagship-001-bsum-decisions) (proposed); diagnostic: [DIAG-003](../../roadmap/slices/DIAG-003.md) item 19 |
| 17 | `StringView` members work only on a local: `"lines".ByteLength()` is `SEM105 type has no constrained interface method 'ByteLength'`, a misleading message. | `HeadingWidth` binds the heading to a `let` first. | [DECL-VIEWS-001](../../roadmap/slices/DECL-VIEWS-001.md) (view methods declared in Kernel) and [STRING-001](../../roadmap/slices/STRING-001.md) (filed under its flagship feedback) |
| 18 | One top-level namespace per package (M7): private constants such as `FirstArgument` collide across modules, and each collision reports two diagnostics (`SEM326` and `SEM366`). | `FirstArgument` is `internal` in `Bsum.Cli` and imported by `Main`; the native-code message moved into `Bsum.Output`. | [MODULES-002](../../roadmap/slices/MODULES-002.md); duplicate report: [DIAG-003](../../roadmap/slices/DIAG-003.md) item 20 |
| 19 | No byte-literal patterns, so byte classification is an `if` chain. | `Accept` in `src/aggregate.buk`. | [SCALAR-PATTERN-001](../../roadmap/slices/SCALAR-PATTERN-001.md) |

## Tooling

| # | Pain point | Owner |
| --- | --- | --- |
| 20 | Every edit of bsum's own source invalidates the authority grant for its Std graph: the next `bukc build` fails with PRJ032 until `bukc authority grant …` runs again. | decision [F3](../../development/decision-log.md#2026-09-24-flagship-001-bsum-decisions) (proposed) |
| 21 | A build takes about 17 s, cold or warm (Std is recompiled every time; bsum itself is about 2 s). The Era 1 goal is under 5 s warm. | [COMPILER-CACHE-001](../../roadmap/slices/COMPILER-CACHE-001.md) |
| 22 | No Buk formatter; bsum is hand-formatted. | [FORMAT-001](../../roadmap/slices/FORMAT-001.md) |

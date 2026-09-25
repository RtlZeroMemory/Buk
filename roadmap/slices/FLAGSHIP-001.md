# FLAGSHIP-001: a real Buk application

| Field | Value |
| --- | --- |
| Lane | F (continuous) |
| Minimum review tier | B |
| Depends on | grows with Era-1 slices; start as one file now, go multi-file after MODULES-001. In the next wave, no separate flagship work starts until MEMORY-SAFETY-001 lands (MS1); the umbrella lands its own bsum change |
| Unblocks | the evidence for every ergonomic decision |
| Decisions | P1, P3 |
| Profile | stdlib-core |
| Status | in progress (stage 0 landed) |

## Goal

A genuinely useful data-processing command-line tool written in ordinary Buk.
Targets: about 1.5K lines at day 30, about 5K lines at week 6, 20K lines at the
end of Era 2. Every Era-1 feature slice lands a real use here in the same
publication (P3).

## Choice (owner may override within 48 hours)

**`bsum`: a streaming CSV/TSV/log aggregation tool.** It:
- reads files or stdin;
- splits lines and fields;
- parses integers and floats;
- groups by key (HashMap);
- computes count/sum/min/max/mean;
- prints aligned tables or JSON;
- fails with readable diagnostics.

It exercises IO, text, parsing, floats, collections, typed failure, resources,
formatting and later concurrency (parallel file chunks). The alternatives were
a grep-like tool and a jq-lite; both need less numeric work.

## Scope per stage

| Stage | Needs | Adds | State |
| --- | --- | --- | --- |
| 0 | current Buk | Argument parsing, file reading, line splitting, counting lines/bytes, fixed-format output via existing Std | landed: `dogfood/bsum`, lines/bytes/blank lines/CSV-TSV field range, aligned tables, exit statuses 0/1/2 (decision F1) |
| 1 | TEXT-001, SYNTAX-ERGO-001, DERIVE-001 | Real output, value `if`, derived error unions | partly: TEXT-001 output (`TextWriter`, `DisplayFormat`) in use; SYNTAX-ERGO-001 and DERIVE-001 not landed |
| 2 | MODULES-001 | Split into modules (cli, input, aggregate, output) | landed with stage 0 (five modules) |
| 3 | SCALAR-001, FLOAT-001, PARSE-001 | Numeric columns, sum/mean | waiting |
| 4 | HASHMAP-001, STRING-001, ITER-ADAPT-001 | group-by | waiting |
| 5 | TEST-001 | Buk unit tests | waiting |
| 6 | Era 3 runtime | Parallel chunk processing | waiting |

Reading standard input waits for [STDIN-001](STDIN-001.md); printing native
file names for [NATIVE-TEXT-001](NATIVE-TEXT-001.md). The friction found so far
is indexed in [dogfood/bsum/PAIN-POINTS.md](../../dogfood/bsum/PAIN-POINTS.md),
and the build-time log is in [dogfood/bsum/README.md](../../dogfood/bsum/README.md#build-time-log).

## Acceptance (per stage)

- End-to-end tests with golden stdout for fixture inputs (`tests/corpus` or a
  dogfood test class).
- Error cases (missing file, bad number) produce the specified message and exit
  code.
- Build time is recorded per stage as a canary for compiler performance.
- Every pain point found (boilerplate, confusing diagnostics, missing API) is
  filed as a slice or decision entry within the same week.

## Existing dogfood notes

- Weave writes node letters through `WriteRune` (TEXT-001).
- Rift writes its two fixed JSON documents with direct `Output.Write` calls.
  Its dogfood test pins the report path as `[noalloc]`, and a generic writer
  call does not yet carry the concrete writer's `noalloc` fact. It moves to
  `equal.Display(change output)` when
  [GENERIC-EFFECT-001](GENERIC-EFFECT-001.md) lands.

## Documents and ledgers to update

`development/dogfood.md`, `dogfood/<name>/README.md`, CONTEXT.md (flagship
status line).

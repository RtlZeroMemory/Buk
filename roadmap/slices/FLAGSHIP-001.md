# FLAGSHIP-001: a real Buk application

| Field | Value |
| --- | --- |
| Lane | F (continuous) |
| Minimum review tier | B |
| Depends on | grows with Era-1 slices; start as one file now, go multi-file after MODULES-001 |
| Unblocks | the evidence for every ergonomic decision |
| Decisions | P1, P3 |
| Profile | stdlib-core |
| Status | queued (start immediately) |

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

| Stage | Needs | Adds |
| --- | --- | --- |
| 0 (now) | current Buk | Argument parsing, file reading, line splitting, counting lines/bytes, fixed-format output via existing Std |
| 1 | TEXT-001, SYNTAX-ERGO-001, DERIVE-001 | Real output, value `if`, derived error unions |
| 2 | MODULES-001 | Split into modules (cli, input, aggregate, output) |
| 3 | SCALAR-001, FLOAT-001, PARSE-001 | Numeric columns, sum/mean |
| 4 | HASHMAP-001, STRING-001, ITER-ADAPT-001 | group-by |
| 5 | TEST-001 | Buk unit tests |
| 6 | Era 3 runtime | Parallel chunk processing |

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

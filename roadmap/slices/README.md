# Slices and lanes

This directory holds one specification file per queued slice. A slice is one
coherent, independently landable change. The [roadmap](../roadmap.md) owns lane
order; each spec owns its slice's scope and acceptance. Decisions referenced as
D*/P*/W* are in the [decision log](../../development/decision-log.md).

## Lanes

A lane is a sequence of slices with one writer at a time and mostly disjoint
path ownership. Lanes run in parallel; `origin/main` is the only integration
point. Rebase onto `origin/main` before landing.

| Lane | Owns (primary paths) | First slices |
| --- | --- | --- |
| **L1: language surface and packages** | `src/Buk.SourceSyntax`, `src/Buk.Project`, binder statement/control paths, `language/grammar.md`, `language/control-patterns.md`, `language/failure.md`, `language/async-execution.md` | MODULES-001 → SYNTAX-ERGO-001 → MODULES-002 → MODULES-003 → TRY-MARKER-001 → EXEC-ERGO-001 |
| **L2: types and data** | scalar/type identities, conversions, derive, ABI/LLVM scalar lowering, `language/types.md`, `language/derivation.md` | SCALAR-001 → SCALAR-PATTERN-001 → DERIVE-001 → ERROR-COMPOSE-001 → FLOAT-001 → INTERP-001 → ABI-INTEXT-001 |
| **S: standard library in Buk** | `lib/`, `std/*.md`, Std corpus tests | TEXT-001 → TEXT-DEBUG-001 → STRING-001 → TEST-001 → ITER-TERMINAL-001 → PARSE-001 → ITER-ADAPT-001 → HASH-001 → RAWSTORAGE-001 → HASHMAP-001 → ARENA-001 → MIGRATE-HEAP-001 |
| **C: compiler core** | query/driver, verifiers, projection trust, diagnostics infrastructure, `compiler/*.md` | DIAG-002 → CONFORM-DIAG-001 → VIEW-SELF-COPY-001 → DIAG-003 → COMPILER-CACHE-001 → VERIFY-CONSOLIDATE-001 → QUERY-DRIVER-001 → HIR-COLLAPSE-001 → BINDER-SPLIT-001 |
| **G: generics and iterator foundation** | generic interface methods and defaults, static opaque results, default-witness projection identity, imported member resolution, generators, `language/generics-interfaces.md`, `language/generators.md` | IFACE-GENERIC-001 → IFACE-GENERIC-002 → CAPSULE-PRIVATE-DISPATCH-001 → DEFAULT-SELF-REPR-001 → OPAQUE-RESULT-001 → IFACE-GENERIC-DEFAULT-001 → GENERIC-EFFECT-001 → DEFAULT-WITNESS-IDENTITY-001 → IMPORTED-STATIC-MEMBER-001; CORE-GENERATOR-001 first in Era 2 |
| **H: harness, tests and tooling** | `tools/`, `tests/` infrastructure, `development/*.json`, CI | HARNESS-HARDEN-001 → NIGHTLY-001 → LEDGER-GEN-001 → TEST-PROJECT-SPLIT-001 → REF-ASSEMBLY-001 → FUZZ-001 → LINUX-LANE-001 → FORMAT-001 → DOC-LINT-001 |
| **F: flagship application** | `dogfood/` | FLAGSHIP-001 (continuous) |

Cross-lane prerequisites are owned by the table in the
[roadmap](../roadmap.md#lanes); each spec's "Depends on" field must agree with
that table, and a change updates the table and the affected specs together.
When two lanes must touch the same file (commonly
`src/Buk.Semantics/Binding/BodyBinding.fs`), the later lander rebases; keep such
edits small and local, and never reformat unrelated code. BINDER-SPLIT-001 runs
only when L1/L2 have no slice in flight.

Parked or frozen (do not start without an owner decision): DIST-001
(source-free distribution, formerly "D10"; branch
`codex/d10-source-free-libraries` at 4052722, parked by P7),
BKI-INFERENCE-001 (frozen by P4), SCALAR-002 (i128/u128, no Era-1 consumer), COMPILER-PERF-001 (partial wins merge
through REF-ASSEMBLY-001 per P8), open sums, generative domains, SIMD,
LTO/PGO, general Meta (Era 4).

## Slice lifecycle

```text
pwsh ./tools/buk.ps1 slice-start -Slice <ID>      # new worktree + branch slice/<id> from origin/main
  read CONTEXT.md, this spec, the canonical owners it names
  implement → focused tests (test -Affected / -Filter) → corpus cases
pwsh ./tools/buk.ps1 slice-pr                      # push branch, open a draft PR
  reviews per tier (development/slice-review-policy.md)
  fix → recheck → all required reviewers clear the final identity
pwsh ./tools/buk.ps1 validate -Profile <profile> -ReviewReport <review.json>   # S3, once
pwsh ./tools/buk.ps1 land -Receipt <receipt.json>  # fast-forward origin/main; PR shows merged
```

A slice that is not clear after two review rounds or twelve working hours is
split (W4): land the finished, reviewed part and write a follow-up spec.

## Spec template

Copy this block into `roadmap/slices/<ID>.md`.

```text
# <ID>: <title>

| Field | Value |
| --- | --- |
| Lane | L1 / L2 / S / C / G / H / F |
| Minimum review tier | A / B / C (the harness computes the floor from paths) |
| Depends on | slice IDs that must land first |
| Unblocks | slice IDs waiting on this one |
| Decisions | D*/P*/W* entries |
| Profile | S3 profile, usually stdlib-core |
| Status | queued / active / landed |

## Goal
## Why now
## Scope
## Out of scope
## Design notes and known code sites
## Acceptance
## Tests
## Documents and ledgers to update
## Flagship use
```

Acceptance lists behavioral, negative and boundary cases derived from the
canonical specification, not from the implementation. Every language or Std
slice adds file-based corpus cases under `tests/corpus/` (see its README).

# Slices and lanes

This directory holds one specification file per queued slice. A slice is one
coherent, independently landable change. The [roadmap](../roadmap.md) owns lane
order; each spec owns its slice's scope and acceptance. Decisions referenced as
D*/P*/W*/SB* and the other decision IDs are in the [decision log](../../development/decision-log.md).

Current delivery:
[CALLABLE-RESULT-BACKING-001](CALLABLE-RESULT-BACKING-001.md) landed as PR61 at `3ea58608`. [INFER-MATCH-TUPLE-JOIN-001](INFER-MATCH-TUPLE-JOIN-001.md) landed as PR62 at `50b43756`. PR63 landed [INFER-CALL-ANCHOR-001](INFER-CALL-ANCHOR-001.md), including the owner-authorized [inline-array contract](INFER-ARRAY-DISCOVERY-001.md), at `0cbfa430`. PR64 landed thunk linkage at `a1a919b3` under delegated D07, with no passing S3 receipt claimed; its original landed-main case is `ok`, compile0/native42, closing OOS-01. PR65 landed review tiers at `4972dbcc` through the strict harness; the existing MEMORY-SAFETY-003 remainder is current. The [ERA1 integration](ERA1-INTEGRATION-001.md) lands PR69 [BORROW-PRECISION-CLOSEOUT-001](BORROW-PRECISION-CLOSEOUT-001.md) with [EDGE-RECLAIM-001](EDGE-RECLAIM-001.md)'s SEM151 part and [CALLABLE-IDENTITY-EL1-001](CALLABLE-IDENTITY-EL1-001.md), PR67 [SYNTAX-ERGO-001](SYNTAX-ERGO-001.md) with its members, PR68 [FLOAT-001](FLOAT-001.md) and [INTERP-001](INTERP-001.md), PR70 [ERROR-COMPOSE-001](ERROR-COMPOSE-001.md) with [DERIVE-001](DERIVE-001.md), [TRY-MARKER-001](TRY-MARKER-001.md) and [EXEC-ERGO-001](EXEC-ERGO-001.md), [RECURSIVE-STORAGE-001](RECURSIVE-STORAGE-001.md) and [CALLABLE-ENV-DROP-001](CALLABLE-ENV-DROP-001.md) together; the gated follow-ups are queued in lane C. The [Final Borrow Checker plan](../borrow-final-plan.md) landed: [BORROW-CORE-001](BORROW-CORE-001.md) at `6560eba58`, and [BORROW-WITNESS-001](BORROW-WITNESS-001.md), [BORROW-PRECISION-001](BORROW-PRECISION-001.md) and [BORROW-QUALIFY-001](BORROW-QUALIFY-001.md) at `819d2461c` via PR #85 ([BORROW-FINAL-INTEGRATION-001](BORROW-FINAL-INTEGRATION-001.md)); [BORROW-PROGRAMME-CLOSEOUT-DOCS-001](BORROW-PROGRAMME-CLOSEOUT-DOCS-001.md) records it. Next: [BORROW-CLOSEOUT-002](BORROW-CLOSEOUT-002.md), landing as Stage 0 of [BORROW-FOUNDATION-001](BORROW-FOUNDATION-001.md) (the October 2026 borrow audit's plan as amended, [BORROW-FINISH-PLAN-001](BORROW-FINISH-PLAN-001.md); FOUNDATION-1/8/9 owner-decided 2026-10-26, serial execution), whose Stage 1 finishes the borrow checker; then the Std rewrite from [STD-REWRITE-OWNERS-001](STD-REWRITE-OWNERS-001.md) (CLOSEOUT-NEXT2 as amended by FOUNDATION-8: the documents slice serialized after Stage 0, Std code at qualification T).

## Lanes

A lane is a sequence of slices with one writer at a time and mostly disjoint
path ownership. Lanes run in parallel; `origin/main` is the only integration
point. `land -Rebase` absorbs an advanced `origin/main` when it lands.

| Lane | Owns (primary paths) | First slices |
| --- | --- | --- |
| **L1: language surface and packages** | `src/Buk.SourceSyntax`, `src/Buk.Project`, binder statement/control paths, `language/grammar.md`, `language/control-patterns.md`, `language/failure.md`, `language/async-execution.md` | MODULES-003 → LOCK-PORTABLE-001 → IMPORTED-MEMBER-PREREQ-DIAG-001 → FAILS-SET-PARSER-001 (bug stub) (TRY-MARKER-001 and EXEC-ERGO-001 landed) |
| **L2: types and data** | scalar/type identities, conversions, derive, ABI/LLVM scalar lowering, `language/types.md`, `language/derivation.md` | NEVER-VALUE-001 with NEVER-COERCE-001 → DIVERGING-LET-EXIT-001 → IS-BORROWED-OWNER-001 → IS-LOOP-RETIRE-001 → ABI-INTEXT-001 → MATCH-BORROWED-MOVE-OUT-001 (BORROW-CLOSEOUT-002 C11) → OPAQUE-VIEW-TAKE-STORE-001 (BORROW-CLOSEOUT-002 C11) (DERIVE-001, ERROR-COMPOSE-001, FLOAT-001 and INTERP-001 landed) |
| **S: standard library in Buk** | `lib/` except lane M's packages, `std/*.md` except lane M's documents, Std corpus tests | the Std rewrite after BORROW-CLOSEOUT-002 (CLOSEOUT-NEXT2), STD-REWRITE-OWNERS-001 first; TEXT-DEBUG-001 → STD-COLLECT-001 → STRING-001 → TEST-001 → ITER-TERMINAL-001 → PARSE-001 → UNICODE-001 → BYTES-001 → ITER-ADAPT-001 → HASH-001 → RAWSTORAGE-001 → HASHMAP-001 → ARENA-001 → MIGRATE-HEAP-001 → MIGRATE-HEAP-002 → QUEUE-001 → CELL-001 → STD-MINMAX-001 |
| **M: Std system layer** | `lib/Std.Sys.*`, `lib/Std.Platform`, `lib/Std.IO`, `lib/Std.IO.Buffered`, `lib/Std.Sync`, `lib/Std.Thread`, `lib/Std.Runtime`, `std/platform-io.md`, `std/native-threading.md`, `std/synchronization.md`, `std/runtime-async.md`, `std/temporal.md` | FILE-ERROR-KIND-001 → STD-SYS-001 → STD-PLATFORM-001 → NATIVE-TEXT-001 → SYSTEM-ALLOC-001; STD-TIME-001 in Era 2; the eight async sprints (ASYNC-PROTOCOL-001 … STD-RUNTIME-001) in Era 3 |
| **C: compiler core** | query/driver, verifiers, projection trust, diagnostics infrastructure, `compiler/*.md` | BORROW-CLOSEOUT-002 (the close-out sprint, CLOSEOUT-NEXT1, CLOSEOUT-NEXT2, CLOSEOUT-NEXT3; landing as Stage 0 of BORROW-FOUNDATION-001, then its members CONTRACT → CATALOG → GENERATOR → VIEWED-STORAGE → PROVENANCE → VERIFIERS → GATES → RESIDUALS → QUALIFY; FOUNDATION-1 proposed), whose CLOSEOUT-002 members are BORROW-ELEMENT-BACKING-001 (follow-up stub, BP-R230) → BORROW-TEMPLATE-DEFERRED-PATHS-001 (follow-up stub) → BORROW-TEMPLATE-PART-FLOW-001 (follow-up stub) → BORROW-TOKEN-OVERWRITE-001 (follow-up stub) → BORROW-TOKEN-REFERENT-RETENTION-001 (follow-up stub) → BORROW-CALLABLE-RETENTION-001 (follow-up stub) → BORROW-DIAG-REPORT-SPANS-001 (follow-up stub) → BINDER-PARALLEL-REPLAY-001 (BORROW-CLOSEOUT-002 C11) → WORKER-BUDGET-SCHEDULER-001 (follow-up stub) → LINK-RECEIPT-LINUX-001 → BUILD-FFI-TREATY-001, BUILD-SYNTAX-CAPACITY-001, APPLICATION-KEY-LENGTH-001, NR1-TYPE-AWARE-001 → RECURSIVE-TRAVERSAL-001 (proposed) → RECURSIVE-RESOURCE-001 (proposed) → GRANT-SCOPE-001 (scope owner landed; acceptance cells open) → FFI-SYMBOL-LINK-001 → RELATION-SOURCE-001 (Std-rewrite readiness) → WARM-BUILD-002 → HIR-MATCH-COVERAGE-001 → HIR-COLLAPSE-001 → BINDER-SPLIT-001 → COMPILE-SCALE-003 (deferred by the owner); DEBUG-INFO-001 in Era 2 (the Final Borrow Checker plan: BORROW-CORE-001 (members SCRATCH-CLAIM-CONTAINER-ESCAPE-001, MATCH-TAKE-TRANSFER-PLACEMENT-001, SPAN-INDEX-VIEW-COPY-001, FORWARDED-LENDING-DEFAULT-ICE-001, CLOSURE-RAW-VIEW-EVIDENCE-001, VERIFIER-CONFORMANCE-EMPTY-SLOT-001, MUSTDROP-INLINE-TAKE-ARG-001, CLEANUP-JOIN-TAKE-001, ASYNC-GENERIC-CLOSURE-FRAME-001, TEMPLATE-SUSPENSION-FACTS-001; absorbs RELATION-BUDGET-CAPACITY-001) → BORROW-WITNESS-001 (members DIAG-003, EXPLAIN-BORROW-QUERY-001, DIAG-INLINE-ORIGIN-001, PLANNED-SITE-ORIGIN-001, RAW-RECONSTRUCTION-DIAG-001) → BORROW-PRECISION-001 (members FIELD-STORE-LOAN-001, BORROW-PRECISION-SURVIVORS-001, REPLACE-RESULT-BACKING-001, RELATION-ANY-SOURCE-002, EMPTY-CASE-EVIDENCE-001, PARTIAL-MOVE-RECLAIM-001, FALLIBLE-TAKE-RECLAIM-001, GENERIC-PANIC-EDGE-001) → BORROW-QUALIFY-001 landed: Sprint 2 at `6560eba58`, Sprints 3-5 at `819d2461c` via PR #85; CALLABLE-ENV-DROP-001 landed with the ERA1 wave, PR74; BORROW-BASELINE-001, Sprint 1, landed; MEMORY-SAFETY-003 (VIEW-WRITE-001, VIEW-TOKEN-EDGE-001, RELATION-INFER-REASSIGN-001) landed via PR66) |
| **G: generics and iterator foundation** | generic interface methods and defaults, static opaque results, default-witness projection identity, imported member resolution, builtin declarations in Std (`@builtin_representation`), the Allocator protocol, generators, `language/generics-interfaces.md`, `language/generators.md` | CONST-HEAD-DISPATCH-001 → OWNER-METHOD-ARGUMENTS-001 → STRUCTURAL-HEAD-PUBLICATION-001 → COHERENCE-OWNERSHIP-001 → PRIVATE-BOUND-MEMBER-PUBLICATION-001 → CAPSULE-TRANSITIVE-TYPE-001 → CLOSURE-ENV-CONSTRAINTS-001 (BORROW-CLOSEOUT-002 C11) → UNSAFE-CAPSULE-CALL-001 → BKI-ENCODING-001 → GENERIC-IFACE-001 → DECL-VIEWS-001 → DEFAULT-WITNESS-IDENTITY-001 → DECL-CONTAINERS-001 → ALLOC-PROTOCOL-001 → DEFAULT-SELF-REPR-001 → OPAQUE-RESULT-001 → IFACE-GENERIC-DEFAULT-001 → GENERIC-EFFECT-001 → CLOSURE-EXPR-CHANGE-EXIT-001 → GENERIC-SEND-BOUND-001 → CONST-SUBSTITUTION-001; CORE-GENERATOR-001 first in Era 2 |
| **H: harness, tests and tooling** | `tools/`, `tests/` infrastructure, `development/*.json`, CI | HARNESS-TRAIN-002 → RUNTIME-PACK-ROOT-001 (follow-up stub) → RUNTIME-ORACLE-STACK-001 (follow-up stub) → NIGHTLY-001 → STD-LINT-001 → LEDGER-GEN-001 → TEST-PROJECT-SPLIT-001 → REF-ASSEMBLY-001 → FUZZ-001 → LINUX-LANE-001 → FORMAT-001 → DOC-LINT-001 → BORROW-REPLAY-VERSIONED-001 (follow-up stub) |
| **F: flagship application** | `dogfood/` | FLAGSHIP-001 (continuous) |

Cross-lane prerequisites are owned by the table in the
[roadmap](../roadmap.md#lanes); each spec's "Depends on" field must agree with
that table, and a change updates the table and the affected specs together.
Some slices of lanes G and M must edit a package that lane S owns (DECL-VIEWS-001
and ALLOC-PROTOCOL-001 edit `lib/Std.Kernel`; DECL-CONTAINERS-001 and
SYSTEM-ALLOC-001 edit `lib/Std.Memory`). Such a slice takes lane S's slot for
that package while it runs: the S writer does not start a slice that edits the
same package until it lands, and the cross-lane table records any ordering that
matters. When two lanes must touch the same file (commonly
`src/Buk.Semantics/Binding/BodyBinding.fs`), the later lander rebases; keep such
edits small and local, and never reformat unrelated code. BINDER-SPLIT-001 runs
only when L1/L2 have no slice in flight.

[COMPILE-SCALE-002](COMPILE-SCALE-002.md), the owner's 4 October 2026 compiler
performance request, landed on 5 October 2026 with the Windows ReadyToRun compiler;
its unmet targets are [COMPILE-SCALE-003](COMPILE-SCALE-003.md), deferred by the
owner until after the borrow fix round.

Parked or frozen (do not start without an owner decision): DIST-001
(source-free distribution, formerly "D10"; branch
`codex/d10-source-free-libraries` at 4052722, parked by P7),
BKI-INFERENCE-001 (frozen by P4), SCALAR-002 (i128/u128, no Era-1 consumer), COMPILER-PERF-001 (partial wins merge
through REF-ASSEMBLY-001 per P8), open sums, generative domains, SIMD,
LTO/PGO.

Meta is accepted for staged delivery: [M1–M3 in Era 2, M4 in Era 3 and M5
in Era 4](../meta-architecture-freeze.md). Its indexed slices use the existing
lanes and the roadmap prerequisite table; current lane heads are unchanged.

## Slice lifecycle

Era 3 runtime delivery follows the eight-sprint
[async sprint plan](../async-sprint-plan.md):
ASYNC-PROTOCOL-001 (verification foundation) → ASYNC-FRAMES-001 (task core) →
ASYNC-SCOPES-001 (owned pending work) → ASYNC-WAITABLES-001 (waiting) →
ASYNC-WORKERS-001 (lanes and portable IO) → {ASYNC-WINDOWS-001, ASYNC-LINUX-001}
→ STD-RUNTIME-001 (integration). Each sprint is one slice built in milestones;
Darwin admission (ASYNC-DARWIN-001) is hardware-gated. This does not change the
current lane head.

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
| Lane | L1 / L2 / S / M / C / G / H / F |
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
## Std use
## Adoption list
## Documents and ledgers to update
## Flagship use
```

"Std use" names the Std code that the feature simplifies; the slice lands that
change (decision SB8). "Adoption list" collects the Std stand-ins written while
a designed feature is still unimplemented: whoever writes a stand-in adds it to
the adoption list of the slice that owns the feature, and that slice migrates
it. Stand-ins carry no TODO comments. A slice that changes a source idiom also
ships the canonical fix and migrates `lib/`, `dogfood/` and `tests/` (SB7; see
[agent workflow](../../development/agent-workflow.md#std-migration-rule-and-idiom-gate)).

Acceptance lists behavioral, negative and boundary cases derived from the
canonical specification, not from the implementation. Every language or Std
slice adds file-based corpus cases under `tests/corpus/` (see its README).

PERF-IDENTITY-001 lands through owner merge of PR77. Final pre-check, three Tier C
reviews and S3 (11,067/11,067) passed on code candidate `a0be1b5c`; GT4 was measured
there, and its misses (host 50k and bsum edit, M5 pathology, the 50-cycle heap) are
carried to PERF-PARALLEL-001 T5.4/T5.5/T5.7/T5.8. A post-review fix round removed the
one-shot MIR family overhead. The evidence is in the [sprint record](../assessments/perf-identity-001/README.md).
QUERY-DRIVER-001 and COMPILE-SCALE-003 item 8 are superseded/closed at the scoped
serial query boundary, with priced remainders in PERF-PARALLEL-001 T5.8.
[EXPLAIN-BORROW-QUERY-001](EXPLAIN-BORROW-QUERY-001.md) is queued in lane C after
PERF-IDENTITY-001; it reconciles reachable-build versus all-materialized explain
applications before reusing Verified witnesses.

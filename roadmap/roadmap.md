# Buk Roadmap

This document owns live implementation order. Capability states and evidence
remain in [project state](../status/project-state.json) and the language/Std
ledgers. Each queued slice has a specification in [slices/](slices/README.md);
decisions are recorded in the [decision log](../development/decision-log.md).
The reasoning behind this order is the
[24 September 2026 assessment](assessments/buk-critical-analysis-2026-09-24.md).

## Current execution order — 6 October 2026

The queue is ordered by **what the next real program needs** (P1), not by
semantic dependency depth. Correctness bugs still come first. Precision lanes
are frozen to bug fixes (P4). Measurement and qualification are nightly output,
not slices (P6).

### Delivery order (default since 25 September 2026)

The order below is Buk's delivery priority (decision SQ1). The
[finishing map](finishing-map.md) shows where each slice sits among the eight
tracks and four eras. The lane rows further down stay the catalogue of queued
work and its path ownership. Since decision SQ2 (25 September 2026) the owner
has re-enabled parallel work: a wave runs several independent slices of this
order at once, each with its own worktree, review set, S3 run and landing.
Wave 3 (25–26 September) landed the rows listed under "Landed in wave 3"
below; the next wave is planned from the rows that follow.

| Step | Slice (a bundle lands as one slice) | Why here |
| --- | --- | --- |
| landed (wave 3) | the wave-3 slices, see [Landed in wave 3](#landed-in-wave-3-2526-september-2026) | memory safety, module namespaces, generic crashes, literal joins, harness gates, the build cache, compiler speed, the scaling benchmark |
| landed (borrow program) | [BORROW-AUDIT-001](slices/BORROW-AUDIT-001.md), then [BORROW-STORY-001](slices/BORROW-STORY-001.md) | decisions BM1 and BA5: the audit's P1 and P2 fixes (with SPLIT-SOURCE-WRITE-001, TAKE-VIEW-RETURN-LOAN-001 and COPY-BOUND-VIEW-READ-001), the coarse split, one definition of the ownership predicates and the test matrix, slice by slice under a relaxed process, in about a day; deviation recorded by BORROW-AUDIT-001 at the owner's direction. Story 1 landed at `9d2d934c` (every member spec closed); story 2 landed (S1a to S5 and the fix slices R2, R5, R5b, R6, R8; its public-semantics rulings are decision BA9); R3 and R2b were deferred to the fix round. Open items: the [borrow backlog](assessments/borrow-backlog-2026-09.md) (BORROW-CLOSEOUT-001) |
| done | [BORROW-RE-REVIEW-001](slices/BORROW-RE-REVIEW-001.md) | the Claude and GPT Astra re-reviews of the whole borrow checker on `4a212765`, merged in the [consolidated findings](assessments/borrow-re-review-2026-09-consolidated.md): not ready yet, 12 new wrong-code classes; owner decisions proposed as BA10 to BA18 |
| landed (PR48–60) | the finite [BORROW-FIX-ROUND-001](slices/BORROW-FIX-ROUND-001.md) repairs, including [BOX-TAKE-PAYLOAD-001](slices/BOX-TAKE-PAYLOAD-001.md), and [BORROW-QUALIFICATION-001](slices/BORROW-QUALIFICATION-001.md) | PR60 (`6ba26cab`) closes the exception; the dated qualification preserves its supported scope and deferred findings. Strict checks, tiered reviews, genuine S3 receipts and `land -Rebase` apply now |
| landed (PR61) | [CALLABLE-RESULT-BACKING-001](slices/CALLABLE-RESULT-BACKING-001.md) | RR45 and loaded fake-compiler timeout closeout landed at `3ea58608` through the strict harness |
| landed (PR62) | [INFER-MATCH-TUPLE-JOIN-001](slices/INFER-MATCH-TUPLE-JOIN-001.md) | nested tuple/match prerequisite landed at `50b43756` with authentic stdlib-core evidence |
| landed (PR63) | [INFER-CALL-ANCHOR-001](slices/INFER-CALL-ANCHOR-001.md) | selected results, typed shapes, indexed and inline list/repeat anchors, bounded child reuse and default provenance; owner explicitly absorbed [INFER-ARRAY-DISCOVERY-001](slices/INFER-ARRAY-DISCOVERY-001.md) into this PR on 7 October; landed at `0cbfa430` |
| landed (PR64) | [CALLABLE-THUNK-LINK-001](slices/CALLABLE-THUNK-LINK-001.md) | `a1a919b3` under delegated D07 no-rerun disposition; original landed-main case `ok`, compile0/native42 closes OOS-01; no passing S3 receipt claimed |
| landed (PR65) | [REVIEW-TIERS-001](slices/REVIEW-TIERS-001.md) | landed alone at `4972dbcc` with strict tier-C review and authentic foundation evidence before the semantic candidates |
| landed (H, 8 October) | [HARNESS-S3-SPEED-001](slices/HARNESS-S3-SPEED-001.md) | slotted in at the owner's request: the S3 sample's worker count from the real CPU count, the sample in four shards of one plan, and shorter serial collections, for a faster S3 without a weaker gate |
| landed (PR66) | [MEMORY-SAFETY-003](slices/MEMORY-SAFETY-003.md): its members' code is on `origin/main`; it has no authentic S3 receipt of its own, which [BORROW-BASELINE-001](slices/BORROW-BASELINE-001.md) T1.9 records; its P3 remainders are owned by the [Final Borrow Checker plan](borrow-final-plan.md) sprints (disposition matrix §6) | audit claim C29 in the [Claims Register](assessments/borrow-final-plan-001/claims-register.md) |
| landed (lane H, after PERF-PARALLEL-001; S5-R135, S5-R137) | [BUILD-RUNTIME-PATCH-001](slices/BUILD-RUNTIME-PATCH-001.md) (lane H; tip `575622cc2`) | fresh restores fail on the NU1902/NU1903 advisories for `Microsoft.NETCore.App.Runtime` 10.0.11, so no fresh worktree builds until the pinned runtime pack is patched |
| landed (borrow plan; Sprints 3-5 at `819d2461c` via [PR #85](https://github.com/RtlZeroMemory/Buk/pull/85)) | the [Final Borrow Checker plan](borrow-final-plan.md) (owner direction, 13 October 2026; decisions FN1–FN7): [BORROW-BASELINE-001](slices/BORROW-BASELINE-001.md) → [BORROW-CORE-001](slices/BORROW-CORE-001.md) → [BORROW-WITNESS-001](slices/BORROW-WITNESS-001.md) → [BORROW-PRECISION-001](slices/BORROW-PRECISION-001.md) → [BORROW-QUALIFY-001](slices/BORROW-QUALIFY-001.md); five sprints, each one bundle (one integration branch, one Tier-C review, one S3, one landing), with the existing borrow and ownership slices and bug stubs as members; BORROW-CORE-001 landed at `6560eba58`, Sprints 3-5 as one integration ([BORROW-FINAL-INTEGRATION-001](slices/BORROW-FINAL-INTEGRATION-001.md); S3 stdlib-core passed), its [dated record](assessments/borrow-qualify-001/README.md) holding the exit gates (all open; no qualification claimed) and named limits | a stabilised borrow checker before the Std rewrite, which builds on the qualified checker; the [audit](assessments/borrow-final-plan-001/README.md) found no production accepted-unsound reproduction but one suspected one (C33), 13 internal-error stubs (C34), dead solver machinery, crashing budgets and advice that does not repair; while the plan runs it holds lane C's compiler owners and the S3 slot |
| **next (2b)**, now (owner instructions, 21 and 22 October 2026; decisions CLOSEOUT-NEXT1, CLOSEOUT-NEXT2, CLOSEOUT-NEXT3) | [BORROW-CLOSEOUT-002](slices/BORROW-CLOSEOUT-002.md), one close-out sprint for every residual the Sprints 3-5 landing carried (members C1-C10 with the follow-up stubs as members, and C11 for the four pre-rewrite internal errors); it lands as Stage 0 of [BORROW-FOUNDATION-001](slices/BORROW-FOUNDATION-001.md), the plan of the October 2026 [borrow audit](assessments/borrow-audit-2026-10/README.md) (decision FOUNDATION-1, owner-decided 2026-10-26), whose Stage 1 builds the foundation (contract, catalog, generator, one owner per judgment, verifier gates) and implements the carried rows on it; the Std rewrite (full) starts at its qualification T (FOUNDATION-8 as amended, owner-decided 2026-10-26); execution is serial (FOUNDATION-9) | every carried row fails closed today (a sound program rejected or a coarse diagnostic); closing them in one serial sprint (one writer, card by card) finishes the borrow checker the Std rewrite builds on |
| **next (3)**, at BORROW-FOUNDATION-001's qualification T (owner direction, 15 October 2026, FN1; order of 22 October 2026, CLOSEOUT-NEXT2; FOUNDATION-8 as amended, owner-decided 2026-10-26: the documents slice E0b is serialized after Stage 0) | the [Std rewrite plan](stdlib-rewrite-plan.md), cemented by [STD-REWRITE-PLAN-001](slices/STD-REWRITE-PLAN-001.md): [STD-REWRITE-OWNERS-001](slices/STD-REWRITE-OWNERS-001.md) first (entry item E0b), then the readiness rows of plan §4 and the eight sprints [STD-CORE-001](slices/STD-CORE-001.md) → [STD-MEMORY-001](slices/STD-MEMORY-001.md) → {[STD-SYSTEM-001](slices/STD-SYSTEM-001.md), [STD-TEXT-001](slices/STD-TEXT-001.md), [STD-COLLECTIONS-001](slices/STD-COLLECTIONS-001.md)} → [STD-PLATFORM-002](slices/STD-PLATFORM-002.md) → [STD-DATA-001](slices/STD-DATA-001.md) → [STD-QUALIFY-001](slices/STD-QUALIFY-001.md), beside the async sprints (plan §4 schedule) | the production Std in Buk on the qualified checker; containers move from the compiler into Std, and container-only defects are superseded by the rewrite as must-pass regressions (borrow plan §7). The plan's §11 absorbs the queued Std specs of lane S and the Std items of the "then" row below; STD-REWRITE-OWNERS-001 records that in the lane tables. No code slice of the plan starts before qualification T (E0b documents after Stage 0); today's `lib/` Std is replaced by it |
| landed (ERA1 integration) | [ERA1-INTEGRATION-001](slices/ERA1-INTEGRATION-001.md): PR69 [BORROW-PRECISION-CLOSEOUT-001](slices/BORROW-PRECISION-CLOSEOUT-001.md) (with EDGE-RECLAIM-001's SEM151 part and [CALLABLE-IDENTITY-EL1-001](slices/CALLABLE-IDENTITY-EL1-001.md)), PR67 below, PR68 [FLOAT-001](slices/FLOAT-001.md) and [INTERP-001](slices/INTERP-001.md), PR70 [ERROR-COMPOSE-001](slices/ERROR-COMPOSE-001.md) with [DERIVE-001](slices/DERIVE-001.md), [TRY-MARKER-001](slices/TRY-MARKER-001.md) and [EXEC-ERGO-001](slices/EXEC-ERGO-001.md), [RECURSIVE-STORAGE-001](slices/RECURSIVE-STORAGE-001.md) and [CALLABLE-ENV-DROP-001](slices/CALLABLE-ENV-DROP-001.md) (PR74) | owner instruction of 8 October 2026: one branch, one full run, one review pass, one S3 and one landing; conflict decisions and wave fixes in the [integration record](assessments/era1-integration-001/integration-record.md) |
| landed (PR67, in the ERA1 integration) | [SYNTAX-ERGO-001](slices/SYNTAX-ERGO-001.md) with [TEXT-CONST-001](slices/TEXT-CONST-001.md), [PRELUDE-RESULT-001](slices/PRELUDE-RESULT-001.md) and [PATTERN-ALTERNATIVE-001](slices/PATTERN-ALTERNATIVE-001.md) | value `if`, block arms, empty products, fallible `Main`, discard, text constants, prelude `Result`, pattern alternatives; bsum pain points #15 and #16 |
| **now (1)**, before all language and Std work (owner direction, 9 October 2026; plan accepted) | the [compiler performance plan](compiler-performance-plan.md): [PERF-REDUNDANT-001](slices/PERF-REDUNDANT-001.md) (landed at `423a623d`; timing gates measured under decision GT1; [sprint record](assessments/perf-redundant-001/README.md)) → [PERF-PRODUCTS-001](slices/PERF-PRODUCTS-001.md) (landed; timing gates measured after landing, plan §6; [sprint record](assessments/perf-products-001/README.md)) → [PERF-VERIFY-001](slices/PERF-VERIFY-001.md) (landed at `2f25b663`; gate measured after landing under decision GT3, mirWork carried to PERF-IDENTITY-001 T4.11(a); [sprint record](assessments/perf-verify-001/README.md)) → [PERF-IDENTITY-001](slices/PERF-IDENTITY-001.md) (lands through owner merge of PR77; [sprint record](assessments/perf-identity-001/README.md)) → [PERF-PARALLEL-001](slices/PERF-PARALLEL-001.md) (lands through owner merge of PR #78; [sprint record](assessments/perf-parallel-001/README.md)); priced remainders are the lane C follow-ups named in the Sprint 5 closeout | measured at the ERA1 landing: mirWork at 96.6% of its cap, S3 31.5 min, a 50k-line edit 67 s; language development is paused until the compiler is fast ([baseline](assessments/compiler-performance-baseline-2026-10-09.md)) |
| 5 | [BKI-ENCODING-001](slices/BKI-ENCODING-001.md), then [UNSAFE-CAPSULE-CALL-001](slices/UNSAFE-CAPSULE-CALL-001.md), then [GENERIC-IFACE-001](slices/GENERIC-IFACE-001.md), then [STD-COLLECT-001](slices/STD-COLLECT-001.md) | structure before growth (four slices in sequence; UNSAFE-CAPSULE-CALL-001 is a spec prerequisite of GENERIC-IFACE-001) |
| landed (2026-10-05) | [COMPILE-SCALE-002](slices/COMPILE-SCALE-002.md), the consolidated compiler performance work, with [R2R-BUILD-001](slices/R2R-BUILD-001.md) for Windows | reusable compiler products, object-only receipts and the ReadyToRun compiler landed; the unmet targets are [COMPILE-SCALE-003](slices/COMPILE-SCALE-003.md), deferred by the owner until after the borrow fix round |
| then | the rest of the Era 1 finish line of the finishing map: [PARSE-001](slices/PARSE-001.md), [RAWSTORAGE-001](slices/RAWSTORAGE-001.md), [HASH-001](slices/HASH-001.md), [HASHMAP-001](slices/HASHMAP-001.md), [TEST-001](slices/TEST-001.md) (DERIVE-001, ERROR-COMPOSE-001, TRY-MARKER-001, FLOAT-001, INTERP-001 and EXEC-ERGO-001 landed with the ERA1 integration) | what the flagship's exit criterion names |

Rules:
- A bundle is one slice: one worktree, one review set, one S3 run and one
  landing. Each member spec keeps its own acceptance and is marked landed.
- Deviations are allowed and only need recording: pulling a feature forward,
  reordering, slotting in a small independent item (for example
  TEXT-DEBUG-001, FILE-ERROR-KIND-001, STD-SYS-001 or ASYNC-PROTOCOL-001), or
  inserting a newly found correctness bug (it goes before feature work, P1).
  The slice that deviates, or a docs-only slice, edits this table and the
  finishing map with a one-line reason. Nothing else changes.
- Each step first pulls in its specs' unmet "Depends on" items (for example
  TEST-001 needs TEXT-DEBUG-001); pulling one in is recorded like any other
  deviation.
- Parallel slices land with `land -Rebase` by default; the coordinator may
  batch ready slices into a merge train (`train-enqueue`, `train`) under the
  validation policy's tier and profile rules.
- `truth` still checks that the CONTEXT lane table and `nextGoal` name each
  lane's first slice; this table decides which of them runs next.

### Remaining borrow precision queue

After MEMORY-SAFETY-003 reconciles its existing VIEW-WRITE-001,
VIEW-TOKEN-EDGE-001 and RELATION-INFER-REASSIGN-001 members, trim duplicate
findings from these groups in this order. The [qualification assessment](assessments/borrow-qualification-001/README.md)
and [historical reconciliation](assessments/borrow-qualification-001/historical-reconciliation.md)
retain exact probes and outcomes; this queue schedules work and asserts no new support. The accepted [Final Borrow Checker plan](borrow-final-plan.md) absorbs every group below into its sprints (its disposition matrix, §6, names the owner of each row); this table stays as the record of the groups.
[BORROW-PRECISION-CLOSEOUT-001](slices/BORROW-PRECISION-CLOSEOUT-001.md) (PR69) closed the
rows of the first six groups that its [completion matrix](assessments/borrow-precision-closeout-001/completion-matrix.md)
marks done; the last four rows are its gated follow-ups.

| Group | Existing owner/finding anchors |
| --- | --- |
| View, field, container and callback propagation | MEMORY-SAFETY-003 members; [RELATION-ANY-SOURCE-002](slices/RELATION-ANY-SOURCE-002.md); qualification's deferred propagation rows |
| Overwritten carrier/target loan lifetime and reassignment origins | [RELATION-INFER-REASSIGN-001](slices/RELATION-INFER-REASSIGN-001.md); trim its umbrella overlap before assigning the survivors |
| Scalar nested-argument over-retention | f09 / FR08 in the [borrow backlog](assessments/borrow-backlog-2026-09.md) |
| Indexed element/token alias precision | i13 / FR25 and related holder/affine rows in the backlog and qualification; VIEW-TOKEN-EDGE-001 overlap first |
| Surviving complete-product loop restrictions | qualification's complete-product rows. PR69 closed the nested-storage, SEM151 ([EDGE-RECLAIM-001](slices/EDGE-RECLAIM-001.md)) and temporary-Box rows and admitted Box payloads that own storage (decision BP-NESTED-STORAGE); recursive storage stays SEM150 |
| Callable diagnostic clarity and constant-index effect precision | [DIAG-003](slices/DIAG-003.md), [CALLABLE-IDENTITY-EL1-001](slices/CALLABLE-IDENTITY-EL1-001.md) and the qualification's deferred diagnostic/effect rows |
| Diagnostic columns of inline calls and BA13 panic-free operations | [DIAG-INLINE-ORIGIN-001](slices/DIAG-INLINE-ORIGIN-001.md) (queued; restores the columns PR69 relabelled) |
| Views stored into fields of local holders | [FIELD-STORE-LOAN-001](slices/FIELD-STORE-LOAN-001.md) (queued; the six PR69 gated field-store rows) |
| Flow-sensitive write-token reach | [BORROW-PRECISION-SURVIVORS-001](slices/BORROW-PRECISION-SURVIVORS-001.md) (queued after FIELD-STORE-LOAN-001; the PR69 census row rr21) |
| Replace results that follow the prior payload | [REPLACE-RESULT-BACKING-001](slices/REPLACE-RESULT-BACKING-001.md) (queued; needs an owner decision on the relation atom; re-admits the two exchange rows PR69 pinned to SEM202) |
| A fallible Take storage owner discarded with `_ =` before its failure points | [FALLIBLE-TAKE-RECLAIM-001](slices/FALLIBLE-TAKE-RECLAIM-001.md) (implemented on the Sprint 4 OWNERSHIP member branch: `Reclaimed` and the hand-back use idiom under BB1, ratified BP-R94; ERA1 FR1 C2) |
| One storage field moved out of an owner that has others | [PARTIAL-MOVE-RECLAIM-001](slices/PARTIAL-MOVE-RECLAIM-001.md) (queued; partial moves with remainder reclaim; ERA1 FR1 S3) |
| Union field updates proven empty by a guard, after a loop or block, or by the complement | [EMPTY-CASE-EVIDENCE-001](slices/EMPTY-CASE-EVIDENCE-001.md) (implemented on the Sprint 4 OWNERSHIP member branch: guards, loops, blocks and the two-case complement in the binder, HIR and MIR; ERA1 FR2 R2-10) |

New failure-root algebra, generic Send, new opaque associated-item facilities,
stable escaping closure environments and pending runtime containment retain
their existing design/dependency gates. Later ergonomics, generic foundations
and the remaining roadmap follow their actual dependencies; parked/frozen
items stay parked/frozen. Do not create one slice per historical probe row.

### Landed in the 24 September reconciliation

The governance, harness and tooling reconciliation (decision W6) was reviewed at
tier C, validated with `stdlib-core` and published with `land`:

- roadmap, decision log, slice specifications, CONTEXT.md/CLAUDE.md/AGENTS.md,
  Claude Code skills and reviewer agent;
- harness: git-aware enumeration, incremental `build` (`build -Full` for the
  authoritative rebuild), `clean`, tiered-only review, branch/PR slice flow
  (`slice-start`, `slice-pr`, `land`), `test -Affected`, `context`, `help`,
  concurrent S3 checks and four profiles instead of seventeen. The harness is
  about 3,394 lines at the reviewed candidate (origin/main before the
  reconciliation: 3,207 lines; it passed through 4,848 lines mid-branch before
  consolidation, and the review fixes added about 200 lines of checks and
  regressions). The retired `sync`, `stale-contracts`,
  `design-reference-integrity` and thin `bukc` wrappers are gone; link checks
  run inside `truth`;
- tests: rebalanced xUnit collections, artifact retention, file-based corpus
  runner (`tests/corpus/`);
- compiler: human diagnostics (`path:line:col` with source excerpts, JSON
  output, expected/found types, cascade suppression), order-independent CLI
  parsing with exit 64 for usage errors, the PRJ032 missing-authority-grant
  diagnostic, complete structural fingerprints (the `%A` truncation bug is
  fixed), resolve-before-intrinsic dispatch (user methods named `Nullable`,
  `IsNotNull`… no longer hijacked), relaxed numeric-literal policy (D5), a
  pipe-deadlock fix for child processes, opt-in LLVM verify-each, and an
  in-process library compilation memo (repeated Rift builds in one process:
  about 8–9 s → 2.5–3 s; conditions and the other
  [measurements](history/reconciliation-2026-09-24-measurements.md) are recorded
  separately).

DIAG-001 (the first diagnostics step) is therefore complete; DIAG-002 and
DIAG-003 carry the remaining diagnostics work.

The exact delivered scope is recorded in the reconciliation commit messages.

### Landed in wave 2 (25 September 2026)

Ten wave slices landed on `origin/main`:
- HARNESS-DOCS-001 `c9d14b0`
- WAVE2-DECISIONS-001 `a36f673`
- SCALAR-PATTERN-001 `2e66c93`
- IMPORT-ONCE-001 `260fe06`
- STDIN-001 `fa35894`
- HARNESS-TRAIN-001 `2382179`
- VIEW-SELF-COPY-001 `742d44c`
- MODULES-002 (part A) `0563305`
- CAPSULE-PRIVATE-DISPATCH-001 `6e0ccb5`
- STD-KERNEL-001 `93049ae`

W4 splits and the specs that now own the remainder:
- MODULES-002 → [MODULES-NAMESPACE-001](slices/MODULES-NAMESPACE-001.md);
- VIEW-SELF-COPY-001 → [SEQUENCED-LEND-001](slices/SEQUENCED-LEND-001.md);
- HARNESS-TRAIN-001 → [HARNESS-TRAIN-002](slices/HARNESS-TRAIN-002.md);
- STD-KERNEL-001's SB2 part → [STD-COLLECT-001](slices/STD-COLLECT-001.md) and
  [GENERIC-IFACE-001](slices/GENERIC-IFACE-001.md);
- COMPILER-CACHE-001 → IMPORT-ONCE-001 (landed) and
  [COMPILER-CACHE-001](slices/COMPILER-CACHE-001.md) part 2 (the persistent
  cache);
- CAPSULE-PRIVATE-DISPATCH-001's CP3 → [BKI-ENCODING-001](slices/BKI-ENCODING-001.md).

The wave found three wrong-code defects: LOOP-LOAN-KILL-001, LOCAL-ESCAPE-001
and SEQUENCED-LEND-001. Together with the other borrow and ownership defects it
found, they are the items of
[MEMORY-SAFETY-001](slices/MEMORY-SAFETY-001.md) (decision MS1).

The owner's async machinery design (decision AT1, the ASYNC-* specs in lane M,
Era 3) landed separately and does not change any lane head.

Next: the owner first directed that MEMORY-SAFETY-001 run first and alone
(MS1); decision SQ2 then re-enabled parallel work, and wave 3 ran it in
parallel with three bundles of the Delivery order above. The close-out audit is
[WAVE2-CLOSE-001](slices/WAVE2-CLOSE-001.md).

### Landed in wave 3 (25–26 September 2026)

Parallel wave (SQ2) run by the wave-3 orchestrator under the owner's
delegation; every landing passed its S3 profile:
- WAVE3-START-001 `b3726b6`, WAVE3-DELEGATION-001 `4c4171e7` (documents)
- MODULES-NAMESPACE-001 with FACTS-MODULES-001 `161ae081`
- GENERIC-CATCH-ARGUMENT-001 bundle `cc95ebff`
- MEMBER-RESOLUTION-001 `ba9b9a70` and MEMBER-RESOLUTION-002 `755655be`
- MATCH-LITERAL-JOIN-001 bundle `1479a428`
- DIVERGING-CATCH-001 with NEVER-STATEMENT-001 `f5a48317`
- GENERIC-COPY-BOUND-001 `009344a3`
- HARNESS-GRANTS-001 with HARNESS-BUILD-ISOLATION-001 `d3f86317`
- COMPILER-CACHE-001 part 2 `ba14ef64`
- WARM-BUILD-001 `2fff2b0e`
- MEMORY-SAFETY-001 `6ac6f007` (items 1–9 and 11)
- COMPILE-SCALE-001 `20814bbd`
- RELATION-ANY-SOURCE-001 `510f5ac3`
- MEMORY-SAFETY-002 `076f5c1b`

W4 splits and the specs that now own the remainder:
- MEMBER-RESOLUTION-001 → [MEMBER-RESOLUTION-002](slices/MEMBER-RESOLUTION-002.md) (landed);
- GENERIC-COPY-BOUND-001 → [CLOSURE-EXPR-CHANGE-EXIT-001](slices/CLOSURE-EXPR-CHANGE-EXIT-001.md);
- the DIVERGING-CATCH bundle → [NEVER-VALUE-001](slices/NEVER-VALUE-001.md) with [NEVER-COERCE-001](slices/NEVER-COERCE-001.md);
- MEMORY-SAFETY-001 item 10 → [VIEW-WRITE-001](slices/VIEW-WRITE-001.md), in [MEMORY-SAFETY-003](slices/MEMORY-SAFETY-003.md) (MS3);
- RELATION-ANY-SOURCE-001 → [RELATION-ANY-SOURCE-002](slices/RELATION-ANY-SOURCE-002.md).

The wave's review rounds found most of their defects in the borrow checker,
which led to decision BM1. The owner's rulings at the close-out (SX1, LA1, BM1,
RT1, NR1) are in the decision log.

### Owner rulings on the wave-2 decision list (25 September 2026)

The owner answered the wave-2 decision list with eleven amendments, recorded as
OG1, OD1–OD10 and OC1–OC13 in the
[decision log](../development/decision-log.md#2026-09-25-owner-rulings-on-the-wave-2-decision-list)
by [OWNER-RULINGS-001](slices/OWNER-RULINGS-001.md). The last two open items
were then ratified by [OWNER-RULINGS-002](slices/OWNER-RULINGS-002.md): OD2a as
option (B) with OD2b (exclusive referent authority of directly held write
tokens, applied to MutView writes, MutableSpan element writes and
mutable-subview methods, implemented in VIEW-WRITE-001) and CP6 with the
wording OC14. The affected specs and owner documents were updated before any
dependent implementation. For the
next wave (OD9, amendment 11) the rulings set this course, which SQ2 later
amended as the SQ2 bullet says:

- MEMORY-SAFETY-001 was to run first and alone. It now has eleven items: the
  coordinator placed the work that the owner's amendment 7 requires (OC3) in
  milestone M5 as item 11, [CALLABLE-BORROW-CONTRACT-001](slices/CALLABLE-BORROW-CONTRACT-001.md). Its round cap (two full rounds) and its dependency-closed
  drop rule stay in force.
- Delivery was then to continue one slice at a time by the Delivery order
  above (decision SQ1, which superseded the parallel phase and the first merge
  train of OD9; the first real train was to wait until parallel slices existed
  again).
- Decision SQ2 (owner, 25 September 2026) then re-enabled parallel work for
  wave 3: MS1's "first and alone" and SQ1's one-slice-at-a-time mode no longer
  hold. The Delivery order stays the priority order, and the review cap, the
  drop rule and the safety-first order stay in force.
- The safety-first order holds: correctness and soundness slices before
  feature work in each lane (P1), soundness dependencies close over drops,
  review rounds stay capped (W4, MS1), and every landing goes through the
  receipt-enforcing harness workflow (`validate`, then `land` or `train`).
- Working trusted bridges stay exported with accurate capability claims and
  are replaced only through their planned owning mechanisms (OC13, SB6a).
- Agents run only that harness workflow (`pwsh ./tools/buk.ps1 …`); the owner
  configures the permissions that let them do so without repetitive prompts
  (OD10; the owner configured narrow harness allow rules on 25 September
  2026), and blanket bypass or direct publication commands are not
  authorized.

### Lanes

Lanes are the catalogue of queued work and its path ownership; the Delivery
order above sets their priority (SQ1), several lanes may run a slice at once
(SQ2), and `origin/main` stays the only integration point. See [slices/README.md](slices/README.md#lanes) for path
ownership and the slice lifecycle.

| Lane | Order (each item is one slice spec) |
| --- | --- |
| **L1: language surface and packages** | [MODULES-003](slices/MODULES-003.md) → [LOCK-PORTABLE-001](slices/LOCK-PORTABLE-001.md) → [IMPORTED-MEMBER-PREREQ-DIAG-001](slices/IMPORTED-MEMBER-PREREQ-DIAG-001.md) → [FAILS-SET-PARSER-001](slices/FAILS-SET-PARSER-001.md) (bug stub) ([TRY-MARKER-001](slices/TRY-MARKER-001.md) and [EXEC-ERGO-001](slices/EXEC-ERGO-001.md) (PR70, ERA1 integration), MODULES-001, MODULES-002, FACTS-MODULES-001, MODULES-NAMESPACE-001, [TEXT-CONST-001](slices/TEXT-CONST-001.md), [PRELUDE-RESULT-001](slices/PRELUDE-RESULT-001.md) and [SYNTAX-ERGO-001](slices/SYNTAX-ERGO-001.md) (PR67), [MEMBER-RESOLUTION-001](slices/MEMBER-RESOLUTION-001.md) and [MEMBER-RESOLUTION-002](slices/MEMBER-RESOLUTION-002.md) landed) |
| **L2: types and data** | [NEVER-VALUE-001](slices/NEVER-VALUE-001.md) with [NEVER-COERCE-001](slices/NEVER-COERCE-001.md) → [DIVERGING-LET-EXIT-001](slices/DIVERGING-LET-EXIT-001.md) → [IS-BORROWED-OWNER-001](slices/IS-BORROWED-OWNER-001.md) → [IS-LOOP-RETIRE-001](slices/IS-LOOP-RETIRE-001.md) → [ABI-INTEXT-001](slices/ABI-INTEXT-001.md) → [MATCH-BORROWED-MOVE-OUT-001](slices/MATCH-BORROWED-MOVE-OUT-001.md) (BORROW-CLOSEOUT-002 C11) → [OPAQUE-VIEW-TAKE-STORE-001](slices/OPAQUE-VIEW-TAKE-STORE-001.md) (BORROW-CLOSEOUT-002 C11) ([DERIVE-001](slices/DERIVE-001.md) and [ERROR-COMPOSE-001](slices/ERROR-COMPOSE-001.md) (PR70, ERA1 integration), FLOAT-001 and INTERP-001, [PATTERN-ALTERNATIVE-001](slices/PATTERN-ALTERNATIVE-001.md) (PR67), SCALAR-001, SCALAR-PATTERN-001 and the MATCH-LITERAL-JOIN-001 bundle with NESTED-EXHAUSTIVE-001, CATCH-DISCOVERY-001, LET-PATTERN-PARSE-001, BOX-PAYLOAD-BINDING-001, MUSTDROP-PANIC-EDGE-001 and CLOSURE-TAKE-CAPTURE-PANIC-001, and the DIVERGING-CATCH-001 bundle with NEVER-STATEMENT-001 landed; [TUPLE-LET-OWNER-001](slices/TUPLE-LET-OWNER-001.md) was fixed by OWNERSHIP-ICE-001 in BORROW-STORY-001) |
| **S: standard library in Buk** | [TEXT-DEBUG-001](slices/TEXT-DEBUG-001.md), a readiness row of the [Std rewrite plan](stdlib-rewrite-plan.md) that, like every slice of the plan, starts at qualification T (FOUNDATION-8 as amended) after the plan's first slice [STD-REWRITE-OWNERS-001](slices/STD-REWRITE-OWNERS-001.md); then the plan's readiness rows (§4) and sprints. [STD-COLLECT-001](slices/STD-COLLECT-001.md) is entry item E5 of the plan, after GENERIC-IFACE-001 (not absorbed). The queued chain that follows is absorbed by the sprints (§11), and STD-REWRITE-OWNERS-001 records that here: [STRING-001](slices/STRING-001.md) → [TEST-001](slices/TEST-001.md) → [ITER-TERMINAL-001](slices/ITER-TERMINAL-001.md) → [PARSE-001](slices/PARSE-001.md) → [UNICODE-001](slices/UNICODE-001.md) → [BYTES-001](slices/BYTES-001.md) → [ITER-ADAPT-001](slices/ITER-ADAPT-001.md) → [HASH-001](slices/HASH-001.md) → [RAWSTORAGE-001](slices/RAWSTORAGE-001.md) → [HASHMAP-001](slices/HASHMAP-001.md) → [ARENA-001](slices/ARENA-001.md) → [MIGRATE-HEAP-001](slices/MIGRATE-HEAP-001.md) → [MIGRATE-HEAP-002](slices/MIGRATE-HEAP-002.md) → [QUEUE-001](slices/QUEUE-001.md) → [CELL-001](slices/CELL-001.md) → [STD-MINMAX-001](slices/STD-MINMAX-001.md) (TEXT-001, STD-ARCH-001 and STD-KERNEL-001 landed) |
| **M: Std system layer** | [FILE-ERROR-KIND-001](slices/FILE-ERROR-KIND-001.md) → [STD-SYS-001](slices/STD-SYS-001.md) → [STD-PLATFORM-001](slices/STD-PLATFORM-001.md) → [NATIVE-TEXT-001](slices/NATIVE-TEXT-001.md) → [SYSTEM-ALLOC-001](slices/SYSTEM-ALLOC-001.md); then [STD-TIME-001](slices/STD-TIME-001.md) (Era 2), then the Era-3 [async sprints](async-sprint-plan.md) [ASYNC-PROTOCOL-001](slices/ASYNC-PROTOCOL-001.md) → [ASYNC-FRAMES-001](slices/ASYNC-FRAMES-001.md) → [ASYNC-SCOPES-001](slices/ASYNC-SCOPES-001.md) → [ASYNC-WAITABLES-001](slices/ASYNC-WAITABLES-001.md) → [ASYNC-WORKERS-001](slices/ASYNC-WORKERS-001.md) → {[ASYNC-WINDOWS-001](slices/ASYNC-WINDOWS-001.md), [ASYNC-LINUX-001](slices/ASYNC-LINUX-001.md)} → [STD-RUNTIME-001](slices/STD-RUNTIME-001.md), with [ASYNC-DARWIN-001](slices/ASYNC-DARWIN-001.md) hardware-gated (Sprint 1 may start once the plan lands, and its M1 lands before STD-PLATFORM-001's S3) (STDIN-001 landed) |
| **C: compiler core** | [BORROW-CLOSEOUT-002](slices/BORROW-CLOSEOUT-002.md), the close-out sprint (CLOSEOUT-NEXT1, CLOSEOUT-NEXT2, CLOSEOUT-NEXT3), landing as Stage 0 of [BORROW-FOUNDATION-001](slices/BORROW-FOUNDATION-001.md) (then its members [CONTRACT](slices/BORROW-FOUNDATION-CONTRACT-001.md) → [CATALOG](slices/BORROW-FOUNDATION-CATALOG-001.md) → [GENERATOR](slices/BORROW-FOUNDATION-GENERATOR-001.md) → [VIEWED-STORAGE](slices/BORROW-FOUNDATION-VIEWED-STORAGE-001.md) → [PROVENANCE](slices/BORROW-FOUNDATION-PROVENANCE-001.md) → [VERIFIERS](slices/BORROW-FOUNDATION-VERIFIERS-001.md) → [GATES](slices/BORROW-FOUNDATION-GATES-001.md) → [RESIDUALS](slices/BORROW-FOUNDATION-RESIDUALS-001.md) → [QUALIFY](slices/BORROW-FOUNDATION-QUALIFY-001.md); FOUNDATION-1 and FOUNDATION-9 serial, owner-decided 2026-10-26), whose CLOSEOUT-002 members are [BORROW-ELEMENT-BACKING-001](slices/BORROW-ELEMENT-BACKING-001.md) (follow-up stub, BP-R230: element backing as its own body fact) → [BORROW-TEMPLATE-DEFERRED-PATHS-001](slices/BORROW-TEMPLATE-DEFERRED-PATHS-001.md) (follow-up stub, BP-R235: mixed template result contracts) → [BORROW-TEMPLATE-PART-FLOW-001](slices/BORROW-TEMPLATE-PART-FLOW-001.md) (follow-up stub, PLACES S2: per-part template result flow) → [BORROW-TOKEN-OVERWRITE-001](slices/BORROW-TOKEN-OVERWRITE-001.md) (follow-up stub, BA16b: token overwrite transfer) → [BORROW-TOKEN-REFERENT-RETENTION-001](slices/BORROW-TOKEN-REFERENT-RETENTION-001.md) (follow-up stub, joins class D and nested tokens) → [BORROW-CALLABLE-RETENTION-001](slices/BORROW-CALLABLE-RETENTION-001.md) (follow-up stub, FR-05, FR-06, IE-40: callable retention and failure facts) → [BORROW-DIAG-REPORT-SPANS-001](slices/BORROW-DIAG-REPORT-SPANS-001.md) (follow-up stub, BP-R211 report spans) → [BINDER-PARALLEL-REPLAY-001](slices/BINDER-PARALLEL-REPLAY-001.md) (BORROW-CLOSEOUT-002 C11: parallel body merge duplicate type) → [WORKER-BUDGET-SCHEDULER-001](slices/WORKER-BUDGET-SCHEDULER-001.md) (follow-up stub, BP-R63) → [LINK-RECEIPT-LINUX-001](slices/LINK-RECEIPT-LINUX-001.md) (follow-up of PERF-PRODUCTS-001 ruling R17: closed Linux link plans for completed-link receipts) → [BUILD-FFI-TREATY-001](slices/BUILD-FFI-TREATY-001.md) (possible trust gap: owner priority item), [BUILD-SYNTAX-CAPACITY-001](slices/BUILD-SYNTAX-CAPACITY-001.md), [APPLICATION-KEY-LENGTH-001](slices/APPLICATION-KEY-LENGTH-001.md), [NR1-TYPE-AWARE-001](slices/NR1-TYPE-AWARE-001.md) (bug stubs from PERF-IDENTITY-001; [GENERIC-FAILS-HEADER-ORDER-001](slices/GENERIC-FAILS-HEADER-ORDER-001.md) was fixed by it) → [RECURSIVE-TRAVERSAL-001](slices/RECURSIVE-TRAVERSAL-001.md) (proposed) → [RECURSIVE-RESOURCE-001](slices/RECURSIVE-RESOURCE-001.md) (proposed) → [GRANT-SCOPE-001](slices/GRANT-SCOPE-001.md) (scope owner landed; acceptance cells open) → [FFI-SYMBOL-LINK-001](slices/FFI-SYMBOL-LINK-001.md) → [RELATION-SOURCE-001](slices/RELATION-SOURCE-001.md) (Std-rewrite readiness; the Std rewrite may pull it forward) → [WARM-BUILD-002](slices/WARM-BUILD-002.md) → [HIR-MATCH-COVERAGE-001](slices/HIR-MATCH-COVERAGE-001.md) → [HIR-COLLAPSE-001](slices/HIR-COLLAPSE-001.md) → [BINDER-SPLIT-001](slices/BINDER-SPLIT-001.md) → [COMPILE-SCALE-003](slices/COMPILE-SCALE-003.md) (deferred by the owner); then [DEBUG-INFO-001](slices/DEBUG-INFO-001.md) in Era 2 (the [Final Borrow Checker plan](borrow-final-plan.md): [BORROW-CORE-001](slices/BORROW-CORE-001.md) (members: [SCRATCH-CLAIM-CONTAINER-ESCAPE-001](slices/SCRATCH-CLAIM-CONTAINER-ESCAPE-001.md), [MATCH-TAKE-TRANSFER-PLACEMENT-001](slices/MATCH-TAKE-TRANSFER-PLACEMENT-001.md), [SPAN-INDEX-VIEW-COPY-001](slices/SPAN-INDEX-VIEW-COPY-001.md), [FORWARDED-LENDING-DEFAULT-ICE-001](slices/FORWARDED-LENDING-DEFAULT-ICE-001.md), [CLOSURE-RAW-VIEW-EVIDENCE-001](slices/CLOSURE-RAW-VIEW-EVIDENCE-001.md), [VERIFIER-CONFORMANCE-EMPTY-SLOT-001](slices/VERIFIER-CONFORMANCE-EMPTY-SLOT-001.md), [MUSTDROP-INLINE-TAKE-ARG-001](slices/MUSTDROP-INLINE-TAKE-ARG-001.md), [CLEANUP-JOIN-TAKE-001](slices/CLEANUP-JOIN-TAKE-001.md), [ASYNC-GENERIC-CLOSURE-FRAME-001](slices/ASYNC-GENERIC-CLOSURE-FRAME-001.md), [TEMPLATE-SUSPENSION-FACTS-001](slices/TEMPLATE-SUSPENSION-FACTS-001.md); absorbs [RELATION-BUDGET-CAPACITY-001](slices/RELATION-BUDGET-CAPACITY-001.md)) → [BORROW-WITNESS-001](slices/BORROW-WITNESS-001.md) (members: [DIAG-003](slices/DIAG-003.md), [EXPLAIN-BORROW-QUERY-001](slices/EXPLAIN-BORROW-QUERY-001.md), [DIAG-INLINE-ORIGIN-001](slices/DIAG-INLINE-ORIGIN-001.md), [PLANNED-SITE-ORIGIN-001](slices/PLANNED-SITE-ORIGIN-001.md), [RAW-RECONSTRUCTION-DIAG-001](slices/RAW-RECONSTRUCTION-DIAG-001.md)) → [BORROW-PRECISION-001](slices/BORROW-PRECISION-001.md) (members: [FIELD-STORE-LOAN-001](slices/FIELD-STORE-LOAN-001.md), [BORROW-PRECISION-SURVIVORS-001](slices/BORROW-PRECISION-SURVIVORS-001.md), [REPLACE-RESULT-BACKING-001](slices/REPLACE-RESULT-BACKING-001.md), [RELATION-ANY-SOURCE-002](slices/RELATION-ANY-SOURCE-002.md), [EMPTY-CASE-EVIDENCE-001](slices/EMPTY-CASE-EVIDENCE-001.md), [PARTIAL-MOVE-RECLAIM-001](slices/PARTIAL-MOVE-RECLAIM-001.md), [FALLIBLE-TAKE-RECLAIM-001](slices/FALLIBLE-TAKE-RECLAIM-001.md), [GENERIC-PANIC-EDGE-001](slices/GENERIC-PANIC-EDGE-001.md)) → [BORROW-QUALIFY-001](slices/BORROW-QUALIFY-001.md) landed: Sprint 2 at `6560eba58`, Sprints 3-5 at `819d2461c` via PR #85; [BORROW-BASELINE-001](slices/BORROW-BASELINE-001.md), the plan's Sprint 1, landed the census, the [gate table](assessments/borrow-baseline-001/gate-table.md) and the memory-error oracle; [MEMORY-SAFETY-003](slices/MEMORY-SAFETY-003.md) landed via PR66, its receipt truth recorded by BORROW-BASELINE-001 T1.9; [COMPILE-SCALE-002](slices/COMPILE-SCALE-002.md), DIAG-002, CONFORM-DIAG-001, [IMPORT-ONCE-001](slices/IMPORT-ONCE-001.md), [COMPILER-CACHE-001](slices/COMPILER-CACHE-001.md) (both parts), [WARM-BUILD-001](slices/WARM-BUILD-001.md), [COMPILE-SCALE-001](slices/COMPILE-SCALE-001.md) (scaling benchmark and budgets), [VIEW-SELF-COPY-001](slices/VIEW-SELF-COPY-001.md), [MEMORY-SAFETY-001](slices/MEMORY-SAFETY-001.md), the borrow and ownership umbrella, landed with items 1–9 and 11, [MEMORY-SAFETY-002](slices/MEMORY-SAFETY-002.md) (access summaries, scope-end loans, argument borrows), [RELATION-ANY-SOURCE-001](slices/RELATION-ANY-SOURCE-001.md), the BORROW-STORY-001 story-1 members (SPLIT-SOURCE-WRITE-001, DECLARATION-KILL-001, AFFINE-INDEX-FACT-001, CALL-ACCESS-001, CALL-ACCESS-002, ARGUMENT-CLOSURE-LOAN-001, TAKE-VIEW-RETURN-LOAN-001, CARRIED-LOAN-CONTAINERS-001, WRITE-TOKEN-FORWARD-001, LOOK-TRANSFER-WITH-001, BORROW-OWNERS-004, BORROW-OWNERS-005, BORROW-OWNERS-006, GENERIC-CALLABLE-RESULT-001, the coarse BORROW-SPLIT-001) and story 2 (BORROW-OWNERS-001, 002, 003, 007, BORROW-SPLIT-002, BORROW-MATRIX-003) landed, and [TAKE-CALLABLE-RESULT-001](slices/TAKE-CALLABLE-RESULT-001.md) was found fixed by BORROW-CLOSEOUT-001; [BORROW-PRECISION-CLOSEOUT-001](slices/BORROW-PRECISION-CLOSEOUT-001.md) landed in PR69 with [EDGE-RECLAIM-001](slices/EDGE-RECLAIM-001.md)'s SEM151 part and [CALLABLE-IDENTITY-EL1-001](slices/CALLABLE-IDENTITY-EL1-001.md); [RECURSIVE-STORAGE-001](slices/RECURSIVE-STORAGE-001.md) landed with the ERA1 wave, and [CALLABLE-ENV-DROP-001](slices/CALLABLE-ENV-DROP-001.md) with it (PR74)) |
| **G: generics and iterator foundation** | [CONST-HEAD-DISPATCH-001](slices/CONST-HEAD-DISPATCH-001.md) → [OWNER-METHOD-ARGUMENTS-001](slices/OWNER-METHOD-ARGUMENTS-001.md) → [STRUCTURAL-HEAD-PUBLICATION-001](slices/STRUCTURAL-HEAD-PUBLICATION-001.md) → [COHERENCE-OWNERSHIP-001](slices/COHERENCE-OWNERSHIP-001.md) → [PRIVATE-BOUND-MEMBER-PUBLICATION-001](slices/PRIVATE-BOUND-MEMBER-PUBLICATION-001.md) → [CAPSULE-TRANSITIVE-TYPE-001](slices/CAPSULE-TRANSITIVE-TYPE-001.md) → [CLOSURE-EXPR-CHANGE-EXIT-001](slices/CLOSURE-EXPR-CHANGE-EXIT-001.md) → [CLOSURE-ENV-CONSTRAINTS-001](slices/CLOSURE-ENV-CONSTRAINTS-001.md) (BORROW-CLOSEOUT-002 C11: closure environment associated constraints) → [CONST-SUBSTITUTION-001](slices/CONST-SUBSTITUTION-001.md); then, after E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001), the [Std rewrite plan](stdlib-rewrite-plan.md)'s lane G items in plan §4 order: entry items E4 [BKI-ENCODING-001](slices/BKI-ENCODING-001.md) → [UNSAFE-CAPSULE-CALL-001](slices/UNSAFE-CAPSULE-CALL-001.md) and E5 [GENERIC-IFACE-001](slices/GENERIC-IFACE-001.md), then readiness bundle (a) [DEFAULT-SELF-REPR-001](slices/DEFAULT-SELF-REPR-001.md) → [OPAQUE-RESULT-001](slices/OPAQUE-RESULT-001.md) → [DEFAULT-WITNESS-IDENTITY-001](slices/DEFAULT-WITNESS-IDENTITY-001.md) → [IFACE-GENERIC-DEFAULT-001](slices/IFACE-GENERIC-DEFAULT-001.md) → [GENERIC-EFFECT-001](slices/GENERIC-EFFECT-001.md) → [DECL-VIEWS-001](slices/DECL-VIEWS-001.md) → [INLINE-CAPSULE-001](slices/INLINE-CAPSULE-001.md), then bundle (c) [ALLOC-PROTOCOL-001](slices/ALLOC-PROTOCOL-001.md), [GENERIC-SEND-BOUND-001](slices/GENERIC-SEND-BOUND-001.md), [OWNER-INDEX-001](slices/OWNER-INDEX-001.md) (DECL-CONTAINERS-001 is absorbed by STD-MEMORY-001, plan §11); then [CORE-GENERATOR-001](slices/CORE-GENERATOR-001.md) as the first item of Era 2 (IFACE-GENERIC-001, IFACE-GENERIC-002, CAPSULE-PRIVATE-DISPATCH-001, GENERIC-CATCH-ARGUMENT-001, GENERIC-CONFORMANCE-DEFAULT-001, CATCH-STORAGE-CREATE-001, GENERIC-MOVE-CHECK-001, GENERIC-RECURSION-LIMIT-001, GENERIC-COPY-BOUND-001 and [COPY-BOUND-VIEW-READ-001](slices/COPY-BOUND-VIEW-READ-001.md) (in BORROW-STORY-001 slice B3) landed) |
| **H: harness, tests, tooling** | [HARNESS-TRAIN-002](slices/HARNESS-TRAIN-002.md) ([BUILD-RUNTIME-PATCH-001](slices/BUILD-RUNTIME-PATCH-001.md) first, see the delivery order) → [PERF-S3-WALL-001](slices/PERF-S3-WALL-001.md) → [RUNTIME-PACK-ROOT-001](slices/RUNTIME-PACK-ROOT-001.md) (follow-up of BUILD-RUNTIME-PATCH-001, BP-R48) → [RUNTIME-ORACLE-STACK-001](slices/RUNTIME-ORACLE-STACK-001.md) (stack-scope oracle, BP-R121; after BORROW-QUALIFY-001, before the Std rewrite's first sprint) → [NIGHTLY-001](slices/NIGHTLY-001.md) → [STD-LINT-001](slices/STD-LINT-001.md) → [LEDGER-GEN-001](slices/LEDGER-GEN-001.md) → [TEST-PROJECT-SPLIT-001](slices/TEST-PROJECT-SPLIT-001.md) → [REF-ASSEMBLY-001](slices/REF-ASSEMBLY-001.md) → [FUZZ-001](slices/FUZZ-001.md) (general targets; the `fuzz` command and the borrow targets are delivered by [BORROW-CORE-001](slices/BORROW-CORE-001.md) T2.14) → [LINUX-LANE-001](slices/LINUX-LANE-001.md) → [FORMAT-001](slices/FORMAT-001.md) → [DOC-LINT-001](slices/DOC-LINT-001.md) → [BORROW-REPLAY-VERSIONED-001](slices/BORROW-REPLAY-VERSIONED-001.md) (follow-up stub, BP-R234a) ([HARNESS-S3-SPEED-001](slices/HARNESS-S3-SPEED-001.md), HARNESS-FLOW-001, HARNESS-HARDEN-001, [HARNESS-DOCS-001](slices/HARNESS-DOCS-001.md), [HARNESS-TRAIN-001](slices/HARNESS-TRAIN-001.md), [HARNESS-GRANTS-001](slices/HARNESS-GRANTS-001.md) and [HARNESS-BUILD-ISOLATION-001](slices/HARNESS-BUILD-ISOLATION-001.md) landed) |
| **F: flagship application** | [FLAGSHIP-001](slices/FLAGSHIP-001.md), continuous; every Era-1 feature slice lands a use here (P3) |

Cross-lane prerequisites (the rest of each lane is independent). This table is
the single owner of cross-lane ordering: each spec's "Depends on" field must
agree with it, and a change to a cross-lane prerequisite updates this table and
the affected specs together.

| Slice | Waits for |
| --- | --- |
| CALLABLE-RESULT-BACKING-001 | BORROW-QUALIFICATION-001 (landed PR60; strict harness active) |
| INFER-MATCH-TUPLE-JOIN-001 | landed as PR62 at `50b43756`; preceding CALLABLE-RESULT-BACKING-001 landed as PR61 at `3ea58608` |
| INFER-CALL-ANCHOR-001 | INFER-MATCH-TUPLE-JOIN-001 landed as PR62 at `50b43756` |
| INFER-ARRAY-DISCOVERY-001 | acceptance contract absorbed into INFER-CALL-ANCHOR-001 by direct owner authorization on 7 October; no separate queued delivery |
| CALLABLE-THUNK-LINK-001 | CALLABLE-RESULT-BACKING-001 and INFER-MATCH-TUPLE-JOIN-001 landed; INFER-CALL-ANCHOR-001 including inline arrays landed as PR63 at `0cbfa430`; BORROW-FIX-ROUND-001 and BOX-TAKE-PAYLOAD-001 landed |
| MEMORY-SAFETY-003 | MEMORY-SAFETY-002 (landed), REVIEW-TIERS-001 in the owner delivery order; reconcile PR48–60 first |
| RECURSIVE-STORAGE-001 | EDGE-RECLAIM-001's nested storage reclaim (lane C, ERA1 integration, landing with PR69) and DERIVE-001 (lane L2, landing with PR70), with the integration must-fixes A16 (MIR043), A17 (MIR046), A20 (closure-field SEM321) and A21 (HIR054) |
| RECURSIVE-TRAVERSAL-001 | RECURSIVE-STORAGE-001 |
| RECURSIVE-RESOURCE-001 | RECURSIVE-STORAGE-001 |
| CALLABLE-ENV-DROP-001 | the ERA1 integration (landing with PR69/PR70), including its must-fixes A23 and A24 (closure environment placement in loops and across `await`), A20, EDGE-RECLAIM-001's nested storage reclaim and CALLABLE-IDENTITY-EL1-001; RECURSIVE-STORAGE-001 first or coordinated (shared owners); lane M's slot for `lib/Std.Thread` and `lib/Std.Runtime` while it runs |
| FLOAT-001 | SCALAR-001 (landed) |
| INTERP-001 | TEXT-001 (landed); CAPSULE-PRIVATE-DISPATCH-001 (landed; `String.Format` is a Std.Memory generic that formats through a private StringBuilder) |
| Rift reporting through `DisplayFormat` (FLAGSHIP-001) | GENERIC-EFFECT-001 (`noalloc` through generic writers) |
| Capacity rule (SB15): the Std slices that add generic code (STRING-001, ITER-TERMINAL-001, PARSE-001, ITER-ADAPT-001, HASH-001, HASHMAP-001, QUEUE-001) | No longer a gate: both halves landed, CAPSULE-PRIVATE-DISPATCH-001 (CP2 capsule sharing) and [IMPORT-ONCE-001](slices/IMPORT-ONCE-001.md) (import once). The listed slices wait only on their other prerequisites. History of the numeric-policy session imports: TEXT-001 moved them from 58.4% to 73.9% of the limit; IMPORT-ONCE-001 from 73.86% (99,128,198 bytes) to 9.76% (13,093,440 bytes); CAPSULE-PRIVATE-DISPATCH-001 from 9.93% (13,328,433 bytes, after STDIN-001) to 9.43% (12,653,923 bytes) with String Display (73.86% to 73.41% measured before import-once). |
| STRING-001 | DECL-VIEWS-001 (SB10: StringView's methods are declared in Kernel, which reshapes STRING-001); SCALAR-PATTERN-001 (landed; Rune patterns for iteration) |
| ITER-TERMINAL-001 | ERROR-COMPOSE-001; DECL-VIEWS-001 (SB10: `Sort`, `SortBy` and `BinarySearch` are Span methods declared in Kernel) |
| ITER-ADAPT-001 | ERROR-COMPOSE-001, OPAQUE-RESULT-001 (overrides: IFACE-GENERIC-DEFAULT-001) |
| CORE-GENERATOR-001 | OPAQUE-RESULT-001, ITER-ADAPT-001 (adapter implementers to migrate) |
| HASH-001 | SCALAR-001 (landed), DERIVE-001 |
| RAWSTORAGE-001 | SCALAR-001 (landed) |
| HASHMAP-001 | HASH-001, DERIVE-001 (RAWSTORAGE-001 is earlier in lane S) |
| PARSE-001 | SCALAR-PATTERN-001 (landed; byte and Rune literal patterns); IMPORTED-STATIC-MEMBER-001 (landed in lane L1 by MEMBER-RESOLUTION-001); MEMBER-RESOLUTION-002 (landed; `<int>.Parse` is a builtin-head conformance member, reached across packages without importing its interface only with on-demand admission, MR5) |
| PARSE-001 float half | FLOAT-001 |
| ARENA-001 | ALLOC-PROTOCOL-001 (Arena is an ordinary conformance of the Kernel `Allocator` protocol) |
| MIGRATE-HEAP-001 | DECL-CONTAINERS-001 (declare first); RELATION-SOURCE-001 (builtin relation facts in source); NIGHTLY-001 (performance infrastructure for the parity gates) |
| MIGRATE-HEAP-002 | DECL-CONTAINERS-001; RELATION-SOURCE-001 (and MIGRATE-HEAP-001, earlier in lane S) |
| UNICODE-001 | DECL-VIEWS-001 |
| NATIVE-TEXT-001 | UNICODE-001 (`ToText` and lossy display reuse `StringView.FromBytes` admission) |
| STD-COLLECT-001 | GENERIC-IFACE-001 (`FromIterator[T]` is a generic interface; SK1) |
| DECL-CONTAINERS-001 | STD-COLLECT-001 (SB2: Kernel's `Collect` must stop naming `List` before List is declared in Std.Memory) |
| STD-SYS-001 | MODULES-002 (landed: `extern` declarations and module attributes in multi-module packages) |
| SYSTEM-ALLOC-001 | ALLOC-PROTOCOL-001 |
| TRY-MARKER-001 | the diagnostics slices (DIAG-002 landed, DIAG-003) are helpful, not required |
| QUERY-DRIVER-001 | superseded/closed by PERF-IDENTITY-001 at the scoped serial query boundary; remaining granularity/parallelism in PERF-PARALLEL-001 |
| EXPLAIN-BORROW-QUERY-001 | PERF-IDENTITY-001; member of BORROW-WITNESS-001 (Sprint 3), after its witness task T3.1 on the same integration branch |
| BORROW-BASELINE-001 | PERF-PARALLEL-001 landed (the performance plan's last sprint); BUILD-RUNTIME-PATCH-001 landed (S5-R137); plan accepted (FN1) |
| BORROW-CORE-001 | BORROW-BASELINE-001 landed with its gate table complete; T2.8 reads `Std.Runtime`'s worker bound in a test only (no lane-M edit) |
| BORROW-WITNESS-001 | BORROW-CORE-001 |
| BORROW-PRECISION-001 | BORROW-WITNESS-001; FN3 stage 2 for its joins member; the three BORROW-BASELINE-001 T1.10 owner rows for its OWNERSHIP members (unratified members are ejected, OR5) |
| BORROW-QUALIFY-001 | BORROW-PRECISION-001 |
| FUZZ-001 (lane H) | BORROW-CORE-001 (the `fuzz` command and the borrow targets, T2.14) |
| The Std rewrite ([plan](stdlib-rewrite-plan.md), cemented by STD-REWRITE-PLAN-001; first slice STD-REWRITE-OWNERS-001, documents serialized after Stage 0) | BORROW-FOUNDATION-001 qualification T (FOUNDATION-8 as amended, owner-decided 2026-10-26, superseding CLOSEOUT-NEXT2; BORROW-QUALIFY-001 landed, FN1) |
| BINDER-SPLIT-001 | no L1/L2 slice in flight |
| LINUX-LANE-001 | FACTS-MODULES-001 (landed; lane L1; `facts check` on multi-module packages); its container-grant derivation moved to ASYNC-PROTOCOL-001 M1 (AT8) |
| DOC-LINT-001 | FORMAT-001 |
| [ASYNC-PROTOCOL-001](slices/ASYNC-PROTOCOL-001.md) (async Sprint 1) | none to start (a green Linux lane on its base); it takes over the container-grant derivation from LINUX-LANE-001 (H) through the landed `grants` route, and its `tools/` and profile edits land solo |
| [ASYNC-FRAMES-001](slices/ASYNC-FRAMES-001.md) (async Sprint 2) | EXEC-ERGO-001 (L1); GENERIC-EFFECT-001 (G); RELATION-SOURCE-001 (C) and the BORROW-FINISH-001 facts Sprint 1's probes name; CAPSULE-PRIVATE-DISPATCH-001 (landed); ATOMIC-SUB-001 (Era 3, no lane; counter decrements) |
| [ASYNC-SCOPES-001](slices/ASYNC-SCOPES-001.md) (async Sprint 3) | ERROR-COMPOSE-001 (L2; `JoinValue` failure sets); OPAQUE-RESULT-001 (G; opaque `IntoEvents`/`IntoOutcomes`); GENERIC-SEND-BOUND-001 (G; the Send bound on the generic adapters and ChildSet) |
| [ASYNC-WAITABLES-001](slices/ASYNC-WAITABLES-001.md) (async Sprint 4) | none across lanes today; Sprint 1 probes `Select.Any`'s fixed resource-array shape, and a failing probe adds its owner here |
| [ASYNC-WORKERS-001](slices/ASYNC-WORKERS-001.md) (async Sprint 5) | GENERIC-SEND-BOUND-001 (G; `RunRequired`) |
| [STD-RUNTIME-001](slices/STD-RUNTIME-001.md) (async Sprint 8) | lane F path coordination for `dogfood/Beacon` |

| [META-EVAL-001](slices/META-EVAL-001.md) | QUERY-DRIVER-001; HIR-COLLAPSE-001 (portable verified-body owner decision) |
| [META-MEMORY-001](slices/META-MEMORY-001.md) | META-EVAL-001; ALLOC-PROTOCOL-001; RAWSTORAGE-001; TEXT-CONST-001 |
| [META-COMPANION-001](slices/META-COMPANION-001.md) | META-MEMORY-001; BKI-ENCODING-001 |
| [META-REFLECTION-001](slices/META-REFLECTION-001.md) | META-COMPANION-001 |
| [META-STATIC-001](slices/META-STATIC-001.md) | META-REFLECTION-001; GENERIC-EFFECT-001 |
| [META-CONST-IDENTITY-001](slices/META-CONST-IDENTITY-001.md) | META-STATIC-001 |
| [META-DISCOVERY-001](slices/META-DISCOVERY-001.md) | META-CONST-IDENTITY-001; TEST-001 |
| [META-QUOTE-001](slices/META-QUOTE-001.md) | META-DISCOVERY-001 |
| [META-MACRO-001](slices/META-MACRO-001.md) | META-QUOTE-001 |
| [META-DERIVE-001](slices/META-DERIVE-001.md) | META-QUOTE-001; DERIVE-001; HASH-001; TEXT-DEBUG-001 |
| [JSON-001](slices/JSON-001.md) | STRING-001; PARSE-001; FLOAT-001; GENERIC-IFACE-001; GENERIC-EFFECT-001 |
| [META-JSON-001](slices/META-JSON-001.md) | META-DERIVE-001; META-MACRO-001; JSON-001 |
| [META-CODE-001](slices/META-CODE-001.md) | META-JSON-001 |
| [META-TRANSFORM-001](slices/META-TRANSFORM-001.md) | META-CODE-001 |
| [META-QUOTED-001](slices/META-QUOTED-001.md) | META-CODE-001 |
| [META-BUILD-001](slices/META-BUILD-001.md) | META-TRANSFORM-001; META-QUOTED-001; DIST-001 (distribution integration) |
| [SMART-FFI-001](slices/SMART-FFI-001.md) | META-BUILD-001; FFI-SYMBOL-LINK-001 |

### Eras

- **Era 1 (about 6 weeks): ordinary programs.** Lanes L1, L2, S and F as above,
  with C, G, H and M alongside (lane G's OPAQUE-RESULT-001 is on the Era 1
  critical path through ITER-ADAPT-001). The Std architecture and de-shimming
  program (decisions SB1–SB15) runs through lanes S, M and G. Exit criterion: the flagship (at least
  5K lines, multi-file) reads files, parses numbers including floats, groups
  with a HashMap, prints formatted output, has Buk unit tests, builds in under
  5 s warm, and contains no hand-written `From` blocks, `Ignore()` helpers,
  `await` in synchronous code, or `const One = 1`.
- **Era 2: product core.** Generators first
  ([CORE-GENERATOR-001](slices/CORE-GENERATOR-001.md), lane G; Std adapters
  move their bodies to generators), then Meta M1–M3 (ordinary CTFE, reflection/static control, user generation
  and derives; [bounded slices](meta-architecture-freeze.md)), minimal LSP, `explain` service with
  failure sites, JSON parse/serialize, Process/Environment/Path completion,
  one temporal owner ([STD-TIME-001](slices/STD-TIME-001.md)), debug information
  ([DEBUG-INFO-001](slices/DEBUG-INFO-001.md)), Linux parity, then DIST-001 (source-free distribution, formerly "D10") before
  a first public preview. M1–M3 and the JSON runtime/derive product gate are
  required before that preview; independent product work may interleave by prerequisites.
- **Era 3: runtime and concurrency.** Meta M4 Code inspection, body transforms,
  providers and quoted closures accompany named runtime/product consumers. Waiter queues, multi-worker runtime,
  Operation/Select/Channel, retire trusted runtime bridges
  ([STD-RUNTIME-001](slices/STD-RUNTIME-001.md)),
  [ATOMIC-SUB-001](slices/ATOMIC-SUB-001.md) (atomic `FetchSub`/`Decrement`),
  Beacon. Driven by flagship needs. The
  [async sprint plan](async-sprint-plan.md) delivers the runtime in eight
  sprints: verification foundation (ASYNC-PROTOCOL-001), task core, owned
  pending work, waiting, lanes and portable IO, then the Windows and Linux
  backends in parallel, then integration (STD-RUNTIME-001). Darwin admission is
  hardware-gated. Design acceptance does not advance implementation evidence or
  current lane heads.
- **Era 4: advanced power.** Meta M5 declared build actions and Smart FFI,
  named opaque, Pool, open
  sums, OPT-GEN-002+, SIMD, LTO/PGO.

Meta's [accepted delivery plan](meta-architecture-freeze.md) assigns each slice
to an existing lane; it creates no new competing writer lane and changes no
current lane head. Era 1 compiler-known derives and tests remain useful;
META-DERIVE-001 and META-DISCOVERY-001 explicitly own their later replacement.

### Parked and frozen

| Item | Disposition |
| --- | --- |
| DIST-001 source-free distribution (formerly "D10") | Parked (P7). Reviewed branch `codex/d10-source-free-libraries` (4052722) preserved; integrate in Era 2 before a public preview. A source-free distribution must ship the transitive bundle closure: capsules are shared by owner reference (CP2, CP4). |
| BKI-INFERENCE-001 | Frozen (P4) until the flagship needs lending/opaque precision. The failure-site service part moves to DIAG-002/Era 2. |
| COMPILER-PERF-001 | Its all-or-nothing scorecard is retired (P8); partial wins are salvaged by REF-ASSEMBLY-001 and TEST-PROJECT-SPLIT-001. |
| OPT-GEN-002…008, LTO/PGO, SIMD | Era 4, gated on named flagship workloads. |
| HKT/specialization breadth, generative domains, open sums | Frozen; no new breadth. |
| [SCALAR-002](slices/SCALAR-002.md) i128/u128 | Parked: no Era-1 consumer needs 128-bit integers. |
| Explicit platform authority (CORE-PLATFORM-AUTHORITY-001) | Designed; no longer a prerequisite for Std IO (D9). |
| Restricted-if human study | Withdrawn; value `if` ratified (D3). |

The superseded 23 September order is preserved in
[history/roadmap-order-2026-09-23.md](history/roadmap-order-2026-09-23.md).

## Historical execution baseline — 9 September 2026

Everything from here to the end of this document is historical context. Where it
conflicts with the current order above or the
[decision log](../development/decision-log.md), those win: in particular the
restricted-if human gate is superseded by D3, and `semantic-panic-trap` and the
other retired validation profiles are no longer admitted.

Verified origin/main: `64e8614923fe23a92f89d15e39a8858af23ef13c`. **CORE-ARCH-001 is complete**, including Batch C `95206bae` and the unused-binding cleanup. [Post-refactor reconciliation](history/strategic-reconciliation-64e8614.md) records code findings, independently checked receipts and remaining limits. The retained C and cleanup gates each passed 2,080 full-suite, 165 HIR, 231 MIR and 39 LLVM checks, zero skips, and native exit 42. This is retained Windows evidence, not fresh Linux/fresh-process qualification or proof that deferred features were implemented.

The owner authorizes the following five product groups as **eight substantial publication slices**, one fresh task per slice. S05 used gpt-5.6-sol/high. The current owner override assigns S06 gpt-6-astra/low and S07-S08 gpt-5.6-sol/medium. The [scoped acceptance](history/post-refactor-slices.md) defines each row; the [completion-driven dispatch contract](autonomous-product-execution-goal.md) tells the worker to publish, hand off and stop. The coordinator starts the next task only after verifying the handoff. No periodic supervision or helper-sized publication loops.

| Group | Fresh worker slices, in order | Observable result |
| --- | --- | --- |
| 1. Ordinary source foundations | **S01:** remaining CONST → full INDEX and HIR ownership-state investigation. **S02:** INFERENCE-001 A → B. | Required named static values and ordinary checked index places, then whole-call/ready-callback context, selected construction and anchored matches. |
| 2. Synchronous streaming IO | **S03:** IO-002 → IO-003. | Writer/WriteAll and caller-buffer Copy connect real binary files to Output with honest short operations and owned failures. |
| 3. Conformance and numeric coherence | **S04:** CONFORMANCE → NUMERIC A. **S05:** INFERENCE-002 → NUMERIC B. | Stable nominal selection and consuming From, then exact delayed literal defaults and the finite numeric/native conversion matrix. |
| 4. Direct callable contracts | **S06:** CLOSURE-002. | Context composes through ordinary source; Thread and admitted Runtime boundaries use direct selected Discharge and remove displaced aliases/adapters. |
| 5. Storage and complete Std modernization | **S07:** STORAGE → SCRATCH. **S08:** STD-MODERN-001. | Honest allocation/footprint and explicit bounded Scratch, then every implemented Std source/target modernized with strict numeric/source standards. |

These S labels identify publication/task boundaries, not new semantic capability IDs. Internal A/B or package milestones retain all binary acceptance without requiring extra receipts. This schedule supersedes earlier per-constituent publication suggestions for this queue. Use the matching root profile and every triggered constituent obligation, the current deferred-combined author attestation and one successful settled S3 per row. Keep scope substantial; files or context compactions do not create releases.

S01 now implements the bounded CONST/INDEX surface and the confirmed HIR availability repair; its [acceptance inventory](history/s01-const-index-acceptance.md) records scope and executed focused evidence. Its reviewed terminal receipt governs publication. S02 implements CORE-INFERENCE-001 A/B with [whole-expression acceptance](history/s02-inference-acceptance.md). S03 implements byte Writer/WriteAll and caller-buffer Copy with [streaming IO acceptance](history/s03-streaming-io-acceptance.md). S04 implements bounded CORE-CONFORMANCE-001 and consuming From (CORE-NUMERIC-001 A), with [conformance/conversion acceptance](history/s04-conformance-conversion-acceptance.md). S05 implements exact integer inference and the finite native conversion matrix, with [inference/numeric acceptance](history/s05-inference-numeric-acceptance.md). S06 implements bounded direct callable contracts with [acceptance evidence](history/s06-direct-callable-acceptance.md). S07 implements honest target storage explanations and bounded explicit Scratch with [acceptance evidence](history/s07-storage-scratch-acceptance.md). S08 completes the exhaustive implemented-Std sweep with [exact source and qualification evidence](history/s08-stdlib-modernization-acceptance.md): 30/30 sources have zero numeric-policy violations and all 38 supported source-target qualifications pass under permanent strict integration. That eight-slice queue remains closed. The owner-authorized continuation begins with S09's [lossless Path/OsString owner-view composition](history/s09-path-owner-view-acceptance.md).

### Reuse completed evidence

Do not replay published bounded MustDrop/whole-store repairs (`b4976dc`, `26140de7`), closure admission/failure-context/generic collection (`0ea71e27`), inherent conformance prerequisites (`6bf09679`), returned/store backing (`873d01ad`), process ownership (`d502cb8a`), scoped implication (`1a7efff2`), native authority (`a80fbf0`), const report protection (`bc23236`), associated lexical scope (`510e3fce`), index admission (`9966a177`) or named extents/declaration completion (`b53f2ebc`). Their exact bounded evidence and remaining acceptance live in their existing inventories and [52634454 reconciliation](history/strategic-reconciliation-52634454.md).

The refactor [plan](compiler-modularization/plan.md), [module map](compiler-modularization/compiler-module-map.json) and [qualification](compiler-modularization/c-qualification.md) retain architecture/history. Their extraction schedules are closed. New implementation uses current semantic owners, opaque admission, eight assemblies, maintainer documentation and FS1182; it does not restart R00–R11.

### Dependencies and accepted boundaries

CONST/INDEX precede S02 local inference. A discovers whole-expression types without executing ownership effects; B reuses it for selected nominal construction and explicit match anchors. Keep existing literal commitments until S05. Consuming From in S04 settles conversion identity before delayed defaults and numeric breadth. IO can use explicit nominal conformance and side-specific failures; defaults/full From are not artificial prerequisites. Touched Std is modernized in every slice; only S08 closes the complete source/API inventory.

[Composition amendments](abstraction-composition-plan.md), [local inference](history/expression-local-inference-plan.md), [original IO outcome acceptance](history/strategic-reconciliation-6bf09679.md) and [final compiler/Std acceptance](history/stdlib-modernization-plan.md) (historical; superseded for Std by decisions SB1–SB15) remain semantic acceptance authorities. Pull a minimal complete correctness prerequisite before its actual consumer when reproduced; do not disguise a bug with prohibited source ceremony. Unknown or unavailable platform evidence stays explicit; an available failed test requires repair. A source-inspected suspicion is not a confirmed runtime defect.

### Earlier post-S08 continuation context

The original eight-slice queue stopped after S08. The owner subsequently
authorized S09 to implement lossless Path/OsString constructors and
allocation-free `AsView`; its bounded evidence is recorded above. The accepted
order continues through S10's [writable files, consuming Finish and file-to-file
Copy](history/s10-writable-files-acceptance.md); next is minimal Copy-item Iterator
materialization, then ITER-ERROR-001's complete
Map/Collect target-error experiment, then resource/lending support. Existing
product tasks 2.1–2.5 own these semantics. The experiment's finite paired-program/admission criteria precede widening task
2.4. Under the owner's current deferred-combined policy, author comparison is
recorded honestly and independent readability review remains deferred. This is
separate from restricted-if's human gate (superseded by D3). The current order above inserts S12's name-first migration and S13's
callable-relation prerequisite and sequences the accepted design amendments.

Source-free artifact/trust/import and fresh-process upgrade qualification require stable identity, bounded decoding/authentication and actual fresh-process consumers. CORE-QUERY-001 limits move before an actual consumer that needs them; measured optimization and full editor tooling do not block unrelated sequential work. Then complete native synchronization/Once, structured Runtime, Channel and Beacon in the accepted dependency order. CORE-ERASURE-001 gates the first consumer needing owned/advanced/suspending erasure; finish that consumer's complete prerequisite without blocking unrelated work on all erasure breadth.

Restricted-if keeps its human-evidence gate (superseded by D3). General const/meta/derive, typed JSON/Smart FFI, advanced breadth and independent product qualification retain their frozen dependencies. No absent human cohort or future Runtime API blocks an independently eligible authorized slice.

### Principal closure lane

The bounded repair published in `0ea71e27` is complete within its inventory.
The new generic/borrow findings do not reopen the closure freeze. Broader
pre-entry cleanup, retained crossing and the full matrix remain open.

The [bounded slice inventory](history/core-closure-001.md) records current implementation
and evidence separately from the full freeze acceptance matrix.

The [freeze](principal-closure-authority-inference-freeze.md) owns semantics;
`Syntax.fs`, `Binding.fs` and existing HIR/MIR/projection/explanation owners own
implementation. Do not merely remove SEM015. Preserve omission versus explicit
`[]`; infer omitted parameter authority from the expected contract, not from a
new global search. Check explicit-mode conflicts and free variables under `[]`.

Infer one normalized capture result through nested closures and projected places
as well as bare locals. Cover field/index mutation and transfer, mutability,
repeatability, capture-time retirement, cleanup and borrowed escape/crossing.
Use existing explicit-capture transitions. No inferred Copy/Clone/Retain/Shared
or stronger ownership solely to satisfy escape is admitted. Explicit `[copy x]`
requires proven Copy and must observably snapshot mutable x; `copy` remains an
ordinary identifier outside its contextual capture role.

Use actual OwnedArray initializer and SmallList.Drain callbacks as native
acceptance; migrate only when the new spelling is executable. Equivalent
explicit/inferred forms must agree in normalized IR, projected generic capsules,
public hashes and native behavior. Explanations expose the real demand origin;
canonical fixes preserve deliberate pinning. Use `semantic-panic-trap` (historical;
that profile is retired, see the current profiles) with
required projection/borrow/native lanes; add actual concurrency execution when
claiming concurrency acceptance. A sequential closure slice need not wait for
unfinished runtime APIs, but Beacon requires the full relevant closure matrix.

### Product lanes and work-budget dependencies

Paths/short IO/direct output first use existing public packages and native FFI;
exercise native-string preservation, embedded NUL rejection, owner/view lifetime,
short reads/writes, EOF/zero progress, meaningful finalization and failure cleanup.
Rift's fixed Boolean JSON output uses existing Output.Write;
full typed Json.Write/Deserialize and a const evaluator are not prerequisites.
Lazy Copy adapters then materialize via the one `.Collect(...)` boundary and
forwarded StorageDestination. Resource/lending materialization follows with
partial target/residual ownership and invalidation evidence. No second Iterator,
hidden cloning, spill, allocator fallback or recursive resource cleanup.

Each artifact/distribution slice uses the existing resolver, projection writer,
authentication and compiler process routes. Require persisted explicit trust,
finite decode/input limits before allocations, missing/stale/malformed artifact
refusals, and fresh-process native/generic/borrowing consumers after source removal.
Same-process deletion evidence is reusable but insufficient for this boundary.

[The query inventory](history/core-query-001.md) remains partial. Finish specific missing
MirAsync, recursive-value, authentication/decoding and LLVM checkpoints as a
consumer requires them; callbacks at entry alone do not bound traversal. Preserve
typed capacity/cancellation, sticky failure, exact-bound/one-less tests, midpoint
cancellation and no successful partial cache publication. Record measurement
units precisely; visited checkpoints are not a latency or total allocation bound.
Only then optimize measured dependency/cutoff/retention costs on real workloads.
Keep one query engine and no default unbounded alternate route for accepted
request APIs. Public/library changes still require source-free identity evidence.

### Concurrency continuation

AT1 accepts [Runtime machinery](../std/runtime-machinery.md), AT2–AT8 amend
it, and the [async sprint plan](async-sprint-plan.md) orders its eight sprints.
That contract replaces earlier provisional runtime mechanisms. Sprint 1's
executable protocol, weak-memory and mutation gates precede dependent
production work. Exact-target
native receipts remain necessary for implementation and support claims.

[The completion inventory](advanced-concurrency-production-completion-plan.md)
retains all obligations. Reuse Thread's published native work. Finish native
Mutex/RwLock/Once storage, Discharge, Look access, poison and retry first where
they are runtime dependencies. Then deliver bounded RuntimeHost/Scope/Child
containment and outcome/discharge, real Operation/ExternalCompleter completion,
Select/DrainSet loser ownership, required BlockingExecutor behavior and suspending
sync in their actual dependency order. These are separate vertical publications.

Channel must reach its frozen Runtime[C] + Discharge[T] + tuple-return surface
and real bounded waiters, cancellation/drain and exactly-once ownership outcomes
before Beacon qualifies it. Ordinary wrappers return semantic values through
explicit await; split-phase primitives remain for their unique capability.
Supervisor/ServiceHandle and other inventoried breadth remain open until proved.
Native success, typed failure, Panic containment, cancellation, source-free
consumers and supported Windows/Linux execution are required where triggered.

### Compiler rewrite boundaries

Rewrite only a shared path whose contract fails or whose measured cost breaks
its budget. Preserve the completed expression/operator invariants. The current
queue directs repairs through ownership admission/cleanup, closure normalization,
projection identities, diagnostic/service transactions and query work/lifetimes
as each acceptance boundary requires. Backend consumes verified order, exits,
layout and runtime plans; it never rediscovers semantics from names or shapes.
Follow every caller and sibling producer/consumer before changing representation.
Replace the owner atomically and remove the displaced path and its tests/shims.
Keep the existing assemblies and phase-typed IR. File size alone does not justify
a parser/binder/MIR/backend restart, a file-splitting project or a second cache.

Acceptance combines independently specified values/event traces, hostile
verifiers, source-free contracts and focused target execution. Differential
parity alone can preserve the same bug twice. Each slice publishes its bounded
evidence; later work never waits for one final megaslice commit.

## Publication history (not the current queue)

`CORE-EXPR-001` was published as `0f63ffa83f5d226d0d4b54598b33027e709a8111`
under `semantic-panic-trap`, with three clear independent reviews and 791 passing
Windows tests plus the profile's HIR/MIR/LLVM and native smoke lanes.
The existing Binding/HIR, MIR and LLVM owners preserve source-order operand
values, generic Copy snapshots and logical borrowing places. AddReserved overflow
enters controlled Panic and discharges its incoming resource before caller cleanup;
ordinary Add evaluates its payload before reservation. Focused Windows x64 native
values/traces, hostile HIR/MIR checks and source-free consumers pass. Fresh resource
prefixes without proven exit disposition are rejected; this is not partial-resource
construction closure.

`CORE-NEG-001` was published as `d9f57bebbcac98e3fdbbd9c791ba34ca83f47c03`
under `semantic-panic-trap`, with three clear independent reviews, 805 passing
Windows tests and the required HIR/MIR/LLVM/native smoke lanes.
The existing Binding/HIR and MIR owners preserve admitted `i32`/`i64` negation
width, observe Copy views and lower to typed checked subtraction. Direct signed
minimum literals require no arithmetic workaround; positive out-of-range and
below-minimum literals remain rejected. Focused native values, minimum-overflow
LIFO cleanup, unsigned rejection, hostile HIR/MIR and source-free parity pass.
This does not admit new numeric widths or peer inference for unary literals.

`CORE-BOOL-001` was published as `bb6c9a4d6b3f2ae65039df379bf2a2dbef0a8fed`
under `semantic-panic-trap`, with three clear independent reviews, 832 passing
Windows tests and the required HIR/MIR/LLVM/native smoke lanes.
Canonical not/and/or use the existing syntax, Binding/HIR and projection owners
and ordinary MIR branches. Focused Windows x64 evidence covers Boolean values,
skipped/executed effects, typed failure, Panic and resource transfer, nested `is`
dominance in values/If/While/match conditions, Copy views and source-free parity.
Hostile HIR and source checks reject conditional loss of incoming ownership;
parser budgets and conditional-await plan verification pass. This is not actual
suspension evidence. Unary `!` was removed and first-party sources migrated;
Linux source migration does not establish Linux execution.

`CORE-CMP-001` was published as `301d52054b9d79a13a299776bbfceb52e9dba7f5`
under `semantic-panic-trap`, with three clear independent reviews, 883 passing
Windows tests and the required HIR/MIR/LLVM/native smoke lanes. Authenticated nominal Eq/Ord
use existing interface calls, with Look ownership, one evaluation per operand,
typed-failure/Panic continuation and canonical Ordering tests. Std.Kernel supplies
ordinary Eq/Ord conformances for the admitted i32/i64/u8/u16/u32/usize/bool subset.
Nullary `.Case` expressions use an exact contextual sum type; no receiver or match
subject inference comes from an unrelated result. Native Boolean ordering places
false before true. The shared control owners repair reproduced If/Match/Catch
incoming-Take joins and omit synthetic exits after all-divergent match arms.

Focused Windows x64 evidence passes 135 comparison/Boolean/ownership tests and
49 projection/native-cleanup/dogfood tests. Source-free consumers use real producer
bundles after producer source deletion. Imported conformance keys survive
reprojection, and emission consumes the canonical projection symbol map; the
independent name/numeric-suffix symbol reconstruction was deleted. Exact authority,
contract, member-owner and symbol checks remain active. This is bounded comparison
parity, not completion of library artifact transport/trust or a fresh compiler
process qualification. Derivation, new numeric widths, payload-case inference,
resource-prefix closure, runtime obligations and the restricted-if human gate
(superseded by D3) remain separate.

`CORE-RESOURCE-001` implements the bounded SmallList/OwnedArray resource Set
replacement/rejection boundary; its publication profile is `semantic-panic-trap`.
Set returns an independent owner. Collection success disarms the incoming cleanup;
rejection retains it until the returned rejected value transfers that owner.
Binding rejects OwnedArray-valued control without the required provenance, matching
HIR. HIR checks exact two-field rejection metadata before inspecting either field.
Projection retains an exported provider's conformance to an imported interface and
its exact interface declaration; consumer selection uses the projected method binding.

The Windows native fixture `owned collections discharge residual resource payloads`
checks 36 Set combinations (two families, replacement/rejection, fresh/armed/nested
incoming values, normal/typed-failure/Panic exits), two armed Add neighbors, a local
generic policy, and six zero-sized resource cases. Twelve armed Set combinations
also compile, link and execute from real bundles after producer and Std source
deletion; invalid and ambiguous imported policies remain source diagnostics.
Five semantic cases check OwnedArray admission and malformed rejection layouts.
These are bounded same-process source-free results, not fresh-process artifact/trust
qualification or Linux evidence. Explicit Discharge policy remains required.
`CORE-RESOURCE-002`, `CORE-EXPLAIN-001` and `CORE-QUERY-001` were delivered together
in `c16057a`, under the [historical exception](#historical-exception--2026-09-06).
Their inventories retain
implemented behavior, focused evidence and remaining acceptance; they are not
three still-unpublished candidates. **CORE-BASELINE-001** was published as
`b7a07098bcbceae9f5f24a96c64c455b7a9b3e0f` under `semantic-panic-trap`,
with three clear independent reviews, 962 passing tests, zero skips,
57 HIR / 89 MIR / 30 LLVM checks and native exit 42. **HARN-SYNC-001** was
published as `38fba5eece37882fc458754f4375e0582b1b0904`, with three clear
independent reviews and foundation S3. **CORE-RESOURCE-002** acceptance was
published as `652be5f9aa2dc1a03f74a143646eb7b5ac7d182a` with three clear
independent inherited-code reviews, 972 passing tests, zero skips, HIR/MIR/LLVM
lanes (62/89/30) and native exit 42 under `semantic-panic-trap`.
**CORE-EXPLAIN-001** acceptance was published as
`cb523f8d3aad14ce8924045c3ee4565ab1445540` under that profile, with three clear
independent reviews, 977 passing tests, zero skips, HIR/MIR/LLVM lanes (62/89/30)
and native exit 42. **CORE-CLOSURE-001** contextual parameters and capture-set
pinning were published as `08b01bc8c17a454174fed154d4465ef92fad4f95`, with
three independent reviews, 993 tests, zero skips, the same verifier lanes and
native exit 42. Principal Change capture was published as `ea9eb770d07f4d12136bf7d981251e1128906d48`
with three independent reviews, 1010 tests, zero skips, the same verifier lanes
and native exit 42. Principal Take and capture/borrowed-owner preservation were
published as `a88784f5ad1b0b66187eff6c7a2e32af4687c85e` with three independent
reviews, 1044 tests, zero skips, the same verifier lanes and native exit 42.
Explicit Copy snapshots were published as `2c79f674667070b1ac26bb29c697e7339202c943`
with three independent reviews, 1059 tests, zero skips, 67 HIR / 93 MIR / 30 LLVM
checks and native exit 42. Source-linked closure authority explanations were
published as `1ef4e121d9e210374ae41e032e41e18c855ece6b` with three independent
reviews, 1065 tests, zero skips, the same verifier lanes and native exit 42.
The observed 80-term binary closure stack failure was repaired and published as
`c5b08419c8628fa2e27cafcbc25c3d6c5abb4587` with three independent reviews,
1067 tests, zero skips, the same verifier lanes and native exit 42. General binder
recursion and request accounting remain incomplete. Generic scoped callback
composition and principal contextual generic typing were published as
`5507937f0c8e6ed2e7a4e7d4d5034408a2c37b65` with three independent reviews,
1086 tests, zero skips, 71 HIR / 93 MIR / 30 LLVM checks and native exit 42.
Retained Thread.Spawn Copy snapshots and the reached parser-progress and lowered-cleanup
disposition repairs were published as `1174497060108f81034402d0af09ee9331920cbc` with
three independent reviews, 1109 tests, zero skips, 71 HIR / 95 MIR / 30 LLVM checks
and native exit 42. Inferred disjoint scoped-child write acceptance and specific
conflict rejection were published as `6987426ee596673a411f155419886ae73f962ee8` with
three independent reviews, 1114 tests, zero skips, the same verifier lanes and native
exit 42. Nested Take and contextual/explicit Take parameter explanations were published as `08f03cc4a1cc0feaae85ba3a0aa64d49e7cfd5ca` with three independent reviews, 1118 tests, zero skips, the same verifier lanes and native exit 42. Expected-contract block callbacks and reached deferred-ownership/invoked-capture verification paths were published as `80253e4e69d3061c2f06df6b31ff700fa2a6fe75` with three independent reviews, 1164 tests, zero skips, 72 HIR / 100 MIR / 30 LLVM checks and native exit 42. Direct Thread.Spawn block result inference and authenticated stopping owned expressions were published as `796c8924e231615e090d1bd219c5592697f4f864` with three independent reviews, 1198 tests, zero skips, 75 HIR / 100 MIR / 30 LLVM checks and native exit 42. Pre-entry capture cleanup transport, broader generic/source-free crossing and the full freeze matrix stay open.
The [CORE-IO-001 inventory](history/core-io-001.md) records published b1991708 Rift reporting, dd62ff92 associated-error dispatch and 9c3be17 shared ReadUpTo/Rift short reads, plus bounded ReadExact owned-error transport and its Copy-tuple/failure-exit repairs. Generic inherent-member owner arguments now have bounded implementation and exported-adapter evidence, with publication owned by the matching receipt. S03 supplies bounded write/copy composition and partial-output acceptance in its [evidence inventory](history/s03-streaming-io-acceptance.md); path/startup lifetime reconciliation remains open.
The const evaluator and runtime remain unfinished.

### Historical exception — 2026-09-06

This delivery contains resource construction, canonical explain/repair and
request-accounting changes to the extent recorded in the three slice inventories
below; full acceptance is not established. The affected-suite run executed 303
tests, all passed with zero skipped
(`.buk/test-results/d7aff110d4f645dd991adfe61cfd69af`).

The author and maintainer explicitly waived the unavailable correctness review
and authorized commit/push on 2026-09-06. The same reviewer repeatedly stopped
with a platform content-policy notice; this waiver is not reviewer clearance.
Architecture and product findings were fixed and received targeted review.
The candidate was reconciled by fast-forward and a local rebase onto `origin/main` at `30e60a8`.
Publication uses this explicit maintainer exception to the normal review/receipt
route; no successful product S3 or S3 receipt is claimed. The repository harness
and its default requirements remain unchanged. Earlier hold statements in slice
chronologies describe the status before this exception.

Reconciled-candidate S1 failed: 945 tests executed, 942 passed, three failed,
zero skipped (`.buk/test-results/46e3fdcb31524fa1ad1ae6f507c3abcd`). Release build
had zero warnings/errors; doctor, truth, harness self-tests and format checks
passed. Later S1 architecture/diff steps did not execute after test failure.
The maintainer also explicitly authorized proceeding despite blocking checks;
these failures were recorded without disabling or relabeling them. The later
CORE-BASELINE-001 repair and fresh evidence are recorded in the publication
history above. That historical failing run contained:

- `BackendTests.aggregate layouts reject admitted-range overflow`: expected
  ABI008, received ABI011.
- `MustDropUseTests.conditional and argument-order failure cannot strand Take`:
  one source case was admitted where the test expected rejection.
- `NativeTests.owned collections reclaim nested storage owners`: source 3 failed
  consumer verification with MIR046 (owned invoke result lacks an immediate
  disposition).

See [resource acceptance](history/core-resource-002.md), [explanation delivery](history/core-explain-001.md)
and [query accounting](history/core-query-001.md) for implementation, evidence and remaining
work. Query coverage is still partial across async preparation, recursive value
depth, imported authentication/decoding and LLVM; deferred work remains deferred.

## Phase 0 — design freeze

Freeze callable and pattern grammar, Panic continuation, StorageReclaim,
captured capability representation, fallible-Take disposition, the finite
boundary relation algebra and associated relation descriptors, stable keys,
the logical `.bki` bundle and trust law, Select/DrainSet, `Discharge[T]`, body
execution ceilings, interface boundary forms, scratch spelling, native `[T; N]`
fixed-array syntax/identity plus the SmallList/OwnedArray/List contiguous-family
split, and delivery dependencies. This corpus is the Phase 0 artifact.

The post-Phase-5 normal-source amendment is additionally design-cemented in
[Normal-Source Ergonomics](../language/source-ergonomics.md). It preserves all
semantic power while replacing allocator-specific lexical `using` with a
StorageDestination parameter role, adding finite common relation presentations,
sealed exact Iterator conformance inference, principal local generic application
inference, and an explicit Normal-Buk/AI canonical source doctrine. Phase 5 and
the mandatory Phase 5R gate below are completed historical checkpoints; the
current execution order above governs new work.

## Phase 1 — native spine

Compile a real minimal executable package from `buk.toml` and `src/main.buk`.
The source declares `module Main;` and
`export func Main(): i32 { return 42; }`. It travels through the one package,
source, lossless-syntax, binding, HIR, five-state MIR, ABI, LLVMSharp, object,
link, and run path on one host target. Unsupported manifest/source breadth
diagnoses; no file-to-LLVM shortcut exists. Queries and diagnostics are active.
Identity-like MIR transitions do no fake work.

## Phase 2 — semantic core

Deliver structs/enums/unions, patterns/control, ordinary generics, interfaces,
associated types, nominal conformance, Look/Change/Take, Copy, typed failure,
Panic/Trap, StorageReclaim, Allocator and `in:`/`into:`, MustDrop/use/defer, and
fallible-Take disposition.

Validated: ordinary functions/control, the closed algebraic core,
ordinary generics and named static interfaces, Look/Change/Take with structural
Copy and move retirement, typed failure as a distinct control edge with ordinary
Result data, Panic/Trap as separate fatal continuations, and allocation
destination routing through `using`, `in:`, and `into:` with source-order
evaluation, plus explicit process-root System injection through a compiler-owned
captured Allocator plan, real System heap allocation, and automatic final-owner
StorageReclaim transferred through `take Box[i32]`, plus validated concrete
MustDrop roots and transitivity, exact `@cleanup` roles, `use`, consuming
call-entry disarm, Unit/receivers, a unified static cleanup/defer stack, general
defer thunks, generic cleanup specialization, MustDrop return/product/sum
carrier disposition, authenticated fallible-Take failure edges with exact
Returned, Transferred, Discharged, or Committed outcomes, represented opaque
types, static opaque interface returns, scoped allocation-free erased dispatch,
and the dependency-ready public Buk source for Std.Kernel. Phase 2 is complete.

The allocator-specific lexical `using` surface described above is historical
validated evidence. Phase 5R replaces it atomically with the dedicated
StorageDestination role; future APIs use only the final spelling.

## Phase 3 — borrow core

Deliver NLL places/loans, two-phase Change, backing and invalidators, Arena
generations, boundary relation import/export, associated relation descriptors,
and lending Iterator basics. Add solver strata only when a vertical feature
needs them.

Validated: deterministic place-sensitive NLL and two-phase Change, typed backing
and generation invalidators, authenticated boundary and associated relation
application, exact lending relation normalization, source-linked diagnostics,
`u8`/`usize`, compiler-owned machine-address lowering, address-backed
`View`/`MutView` and `Span`/`MutableSpan`, checked access, stable shared and
exclusive lending iteration, owned consuming List iteration, and the
dependency-ready Std.Memory contracts. Safe source cannot fabricate views or
move through them, and raw HIR/MIR relation and source-map forgeries fail
closed. Phase 3 is complete.

Phase 3 deliberately shipped the correct one-solver foundation rather than
waiting for every precision feature. Its later precision closure is the
Phase-8 `BORROW-FINISH-001` gate described below; that gate extends the same
solver and does not invalidate Phase-3 evidence.

Current precision closeout: [CALLABLE-RESULT-BACKING-001](slices/CALLABLE-RESULT-BACKING-001.md)
landed as PR61 at `3ea58608`, repairing RR45 and both generated `C=gcall,K=idfn` disagreements. PR62 landed the INFER-MATCH-TUPLE-JOIN-001 prerequisite at `50b43756`. PR63 landed INFER-CALL-ANCHOR-001 including INFER-ARRAY-DISCOVERY-001 at `0cbfa430` after direct owner authorization on 7 October. PR64 landed CALLABLE-THUNK-LINK-001 at `a1a919b3` under D07; the original landed-main case is `ok`, compile0/native42, closing OOS-01. PR65 landed REVIEW-TIERS-001 at `4972dbcc`; MEMORY-SAFETY-003 is current. The unchanged read-before-write inputs execute 42;
the live mutation rejects with SEM202. Its sole generator exclusion is removed
after bounded execution of twelve cells and their available twins. The owner
delivery order above governs the subsequent work and preserves parked/frozen
and public-design gates.

## Phase 4 — projection core

Deliver stable cache-boundary keys, declaration index, relation chunks,
generic capsules closed over private dependencies, target overlays, tooling
companions, hostile decoding, authenticated receipts, source-free dependency
compilation, API diff, and LSP over the compiler service. Projection must carry
native `[T; N]` as canonical element type plus normalized N, never as a nominal
`Array` compatibility declaration, so Phase 5 can consume fixed-array contracts
source-free.

Validated: deterministic independently identified projection sections, stable
semantic keys rehydrated to local IDs, declaration and relation indexes,
authenticated source-free dependency compilation, exact ordinary and Iterator
relation contracts, generic capsules closed over private semantic dependencies,
separate target and tooling companions with lazy loading, hostile decode and
trust/hash/cohort rejection, semantic API diff, deterministic query cutoff,
compiler-service declaration/contract lookup without dependency source, and
canonical native `[T; N]` structural identity, hostile const/layout rejection,
target-neutral symbolic projection, source-free rehydration, ABI planning, and
canonical tooling synthesis. Phase 4 is complete.

Phase 5R extends the validated projection protocol with the StorageDestination
parameter role and source-shorthand origins while preserving fully explicit
normalized semantic truth for source-free consumers. `BORROW-FINISH-001` later
adds normalized `Disjoint(place,place)` relation truth and public callable
AccessSummary without exposing local path/partition/provenance proof state.

## Phase 5 — Std core and Rift dogfood

Deliver native `[T; N]` fixed arrays with canonical `[]` type/literal syntax,
SmallList inline bounded storage, OwnedArray runtime fixed-length ownership,
List growable storage, String/StringView, Span/MutableSpan, remaining core
collections, builders, Path/OsString/CString, formatting/sinks,
files/process/environment/arguments, JSON, testing, Instant/Duration, and
**Rift**, Buk's first public-only flagship dogfood application.

The array/collection implementation follows the frozen taxonomy: `[T; N]` is
inline and allocator-free; SmallList never spills; OwnedArray has one fixed
runtime Count and captures explicit storage; List alone provides general
growth. Inline array/SmallList views participate in owner-relocation backing
checks, and resource elements follow the ordinary MustDrop/Discharge law without
hidden recursive destruction.

Rift is rebuilt from scratch in Buk as a deterministic file/directory comparison
CLI. Earlier Rift source is not ported or treated as compiler truth; prior
behavior contracts/corpora may be used only as product-level reference. Rift
must build and test through public Buk package, Std, projection, diagnostics,
and tooling surfaces with no private compiler API or application-specific
intrinsic. Its purpose is to pressure ordinary native language ergonomics,
filesystem/path/text/collection behavior, typed failure, explicit storage,
serialization/JSON, deterministic algorithms/output, and black-box executable
contracts.

The public Std package graph, source-free consumer route, native collection and
resource behavior, and Rift black-box corpus are complete. The useful-core-alpha
closure and its nonclaims are recorded in
[the Phase 5 closure report](history/useful-core-alpha-report.md). Phase 5 is complete.

Phase 5 closes against the source surface admitted when its goal began. The
post-Phase-5 ergonomics amendment remains owned by Phase 5R, including migration
of the completed Std and Rift source.

Bombaster remains later high-pressure systems dogfood after the relevant async,
C/FFI, concurrency, SIMD/performance, and platform capabilities exist. It is not
a Phase 5 or useful-core-alpha blocker.

## Phase 5R — Normal-source ergonomics reconciliation

This is a mandatory dependency gate, not optional polish. Its complete execution
plan and acceptance are owned by
[ergonomics-reconciliation.md](history/ergonomics-reconciliation.md).

After Phase 5 publishes:

1. review the exact finished compiler/Std/Rift implementation;
2. obtain/merge independent implementation review findings under the current review-language policy;
3. implement the design-cemented Normal-Buk amendment vertically;
4. migrate all existing repository Buk source without compatibility paths;
5. reconcile every future-phase design owner/example to the final source model;
6. revalidate source-free `.bki`, native behavior, compiler performance, Std,
   Rift, and the useful-core alpha baseline.

Phase 5R includes:

- dedicated `StorageDestination`, spelled `in: Allocator storage`, with one
  authenticated forwarded destination and no allocator-specific lexical using;
- finite normal relation presentations over the unchanged exact atom algebra;
- sealed exact Iterator conformance inference from one body-bearing `Next`;
- principal local generic call inference with ambiguity falling back to explicit
  arguments;
- objective canonical source diagnostics/structured explain/fix schemas;
- Normal Buk and AI escalation doctrine;
- one collection construction road and the existing Iterator `.Collect(...)`
  materializer;
- migration/cleanup of Std and Rift based on real dogfood findings;
- future Phase-6+ doc/source-example reconciliation.

That reconciliation added no `for change`, free Collect alternate or
generator/yield. The later [generator amendment](generator-iterators-plan.md)
accepts a separately gated future source form for the same Iterator. General
associated-item inference and hidden allocation remain excluded; historical
Phase-5R evidence is unchanged.

The `stdlib-core` receipt records the published Phase-5R checkpoint. It remains
historical evidence for that tracked content, not a validation receipt for the
current inference-first compiler/Std tree. Phase 6 was admitted after that
checkpoint; its current implementation status is recorded below.

## Pre-Async compiler hardening gate

Validated after Phase 5R: ordinary integer arithmetic now reaches the normal
Panic cleanup path; `.bki` semantic trust uses non-derivable asymmetric producer
authority plus structural verification; compiler-known types/protocols/trusted
primitives use canonical semantic identities; generic/custom
StorageDestination survives specialization and source-free import; query keys
are result-typed; and the existing physical assembly DAG has smaller logical
owners. Hostile cleanup, projection, MIR, ABI, zero-sized, native, Rift, and
source-free evidence is bound by the terminal `stdlib-core` receipt.

This gate itself implemented no RuntimeHost, Scope/Child, Operation,
cancellation, async frame, or await lowering. Those capabilities were delivered
separately by Phase 6 after the gate closed.

## Phase 6 — async core

The Phase-6 receipt records a previously published checkpoint. Current tracked
content has production Direct/Suspending/Selectable inference, stackless
Suspending state machines, and an explicit bounded single-worker RuntimeHost.
The remaining Std surface—Scope/Child, Operation/ExternalCompleter,
Select/DrainSet, BlockingExecutor, runtime synchronization, Supervisor, and
ServiceHandle—is not production-complete and is not promoted by the Slice-4
state-machine evidence. Language Async Core is implemented; Std Async Core
remains implementation-active and unvalidated until its canonical containment
surface is settled.

All Phase-6 APIs/examples use the final Normal-Buk source model. Ownership
materialization uses StorageDestination; genuine non-storage lexical
capabilities may still use `using`; suspending Iterator implementations receive
the same sealed Iterator inference; retained buffers/Operations use inferred or
finite-presented relation contracts. Phase 6 must not reintroduce allocator
candidate search, Future/Task coloring or alternate Iterator families. The
later generator source form has its own CORE-GENERATOR-001 gate and is not a
new async protocol or retroactive Phase-6 implementation claim.

The compiler owns Direct/Suspending/Selectable inference, explicit await and
await-for admission, autonomous HIR execution facts, five-state MIR
specialization, exact cross-suspension liveness, and verified native frame
plans. Direct specialization removes await/frame/runtime machinery. The initial
Windows runtime is explicit, bounded, single-worker, and native; broader worker
topologies and the later concurrency surface remain future work.

## Phase 7 — C/FFI core

Deliver C ABI, native linking, C export/header generation, Clang Raw bindgen,
and the treaty schema/verifier. Smart wrapper automation waits for treaty proof.
Safe ownership-producing wrappers use the final StorageDestination role;
retained foreign borrowing uses the same normalized relation truth/presentation
rules. Source simplification never weakens exact C scalar identity, ABI layout,
unsafe authority, callback retention, or treaty verification.

This phase is validated by the Phase-7 C/FFI Core receipt. The admitted Windows
x64 core, source-free boundary, and native corpus are recorded in
`phase-7-c-ffi-core-report.md`.

## Phase 8+ — advanced power

Implement in dependency order:

1. HKT and constructor interfaces;
2. type lambdas only if dogfood still justifies them;
3. sealed specialization;
4. **`BORROW-FINISH-001` — advanced borrow precision gate**;
5. Shared/Weak;
6. broader channels, synchronization, native threads, atomics and lock-order
   analysis;
7. the frozen semantic-meta vertical from ordinary dual-use const evaluation
   through compiler-known derives/typed metadata, restricted
   `DeriveInput`/`TypeView`, typed quotation and `Declarations`, provider
   expressions, explicit `expand` with `PackageSet` indexed semantic queries,
   logical artifacts, exported/source-free compile-time executables, and Smart
   FFI generation;
8. open sums and generative domains;
9. TZDB/globalization;
10. portable/ISA SIMD and semantic vector planning;
11. parallel iteration;
12. measured LTO/PGO.

The current execution table schedules the ordinary LLVM pipeline and verified-
fact bridge earlier than this advanced breadth. SIMD/parallel/LTO stages above
retain their concrete prerequisites under the generated-program plan; basic
optimized emission does not depend on completing Meta or the full Runtime.

### BORROW-FINISH-001

This mandatory Phase-8 gate is frozen in
[Borrow Checker Finishing Story](borrow-checker-finishing.md). It keeps the
validated Phase-3 Polonius-family fixed-point solver and completes it with full
edge/path-sensitive conditional reborrowing; inferred/projected public
AccessSummary; bounded compiler-owned disjointness/partition proofs;
discriminant-sensitive payload places and strong updates; stable internal
backing without `Pin`; and static raw-pointer provenance continuity.

The public relation algebra gains only `Disjoint(place, place)`. AccessSummary
is a separate finite callable contract. No path predicate, partition ID,
provenance ID, solver graph, SMT theorem language, fractional permission syntax,
place-lifetime syntax, or runtime borrow state becomes normal source.

The gate occurs before Shared/Weak/concurrency so later ownership, retained
callbacks, partitioned parallelism, and semantic meta all reuse the one finished
borrow model rather than accumulating feature-specific alias checkers. Runtime
paranoid/sanitizer instrumentation is a separate later design question and is
not part of this zero-runtime-cost static gate.

HKT constructor abstraction, sealed nominal specialization, BORROW-FINISH-001,
and Shared/Weak are validated. The borrow gate has executable edge/path,
partition/range, discriminant, internal-backing, raw-provenance, native, and
source-free hostile evidence. Broader concurrency remains implementation-active
and blocked on production async/runtime execution, the canonical Thread
contract, and Channel's production capability-bound tuple-return implementation.
ADV-CONC-003 supersedes the blocked execution tail of ADV-CONC-002. Its Slice
0-4 repair seal is production-hardening work, not completion of advanced Std
async. Finite effects/Blocking, structural tuples, interface-typed lexical
capabilities, scoped Runtime domain truth, BORROW-FINISH provenance and bounded
affine proofs, stackless state-machine lowering, and the bounded single-worker
RuntimeHost now have executable evidence. The host consumes a verified
backend-independent physical/scheduler plan with authenticated async ABI
identity; `DriveExecution` is retired. Broader worker topology, the canonical
Thread and Channel surfaces, production Runtime containment, and source-free
library artifacts remain incomplete.
Channel is not on its frozen public surface and Beacon is absent. The Linux
Docker compiler build is green, but its test lane is 746/761;
the remaining 24 portability, ABI, and Windows-assumption failures are
nonterminal evidence and do not validate the Linux product lane.
The earlier checkpoint claims and their correction are recorded in
`phase-8-shared-weak-checkpoint-report.md`.

The meta architecture is frozen in
[Semantic Metaprogramming Architecture Freeze](meta-architecture-freeze.md).
There is no public `MetaValue[T]`, root `DeriveView`, broad `ProgramView`,
`DeclSet`, mirrored builder AST, general body/HIR/MIR reflection, or ambient
build-script authority. Ordinary const computation remains ordinary Buk;
provider `expr` is the bounded code-reification road; package expansion is
explicit/indexed/exact-read tracked; all generated declarations re-enter normal
semantic admission.

The post-Phase-5 source doctrine applies throughout: first-order generic calls
use principal local inference where unique; HKT/type-lambda ambiguity remains
explicit; generated Buk follows Normal Buk; compiler/user derives produce
ordinary nominal conformances; future compiler-known derive breadth includes the
design-cemented unambiguous unary-case `@derive(From)` target from real Rift
evidence. No advanced phase may resurrect old allocator `using` teaching or add
parallel failure/relation/Iterator syntax.

Native Spine begins on one host target. Other Tier targets then land as full
vertical lanes; portability and release gates retain the final target matrix.

Detailed owners are [compiler](compiler-milestones.md),
[Std (historical)](history/stdlib-milestones.md),
[tooling/optimization](tooling-optimization-milestones.md), and
[alpha](alpha-closure.md).

## CLion tooling: accepted independent delivery

The owner has adopted the [tooling product plan](tooling-product-plan.md) and
requested a complete Grok formatter assignment in its own worktree. Prompt
preparation does not establish a running/completed worker. Preserve the active
S13 integration owner and S14 early-exit successor. A tooling branch does not
publish main or block the next language slice merely because it is unfinished.

Accepted order: complete Buk formatting; compiler workspace services plus a
real CLion/LSP editing vertical; completion/navigation/explanations; then
proved dependency-aware refactoring. Debug information and real native stepping
are a separately coordinated backend lane; richer value/failure views precede
Runtime/Meta/generated and optimized/remote debugging. The plan's matrix names
required foundations, actual completion witnesses and platform/client limits.
This schedules designed work, not feature promotion or an additional optimizer
campaign. [Editor](../compiler/editor-services.md) and [debug](../compiler/debug-information.md)
contracts remain subordinate to the existing compiler/language owners.

## Sprint 4 integration closeout

[PERF-IDENTITY-001](slices/PERF-IDENTITY-001.md) lands through owner merge of
[PR77](https://github.com/RtlZeroMemory/Buk/pull/77), a ready-for-review PR. Its
[record](assessments/perf-identity-001/README.md) holds the evidence: final pre-check,
three Tier C reviews and S3 (11,067/11,067) passed on code candidate `a0be1b5c`; GT4 was
measured there, and host 50k and bsum edit, M5 pathology and the 50-cycle heap missed and
are carried to PERF-PARALLEL-001 T5.4/T5.5/T5.7/T5.8. A post-review fix round removed the
one-shot MIR family overhead. PERF-PARALLEL-001 follows with explicit priced carries;
QUERY-DRIVER-001 and COMPILE-SCALE-003 item 8 are closed only at the scoped serial
boundary. EXPLAIN-BORROW-QUERY-001 is the second explanation carry and stays
visible in lane C.

## Sprint 5 integration closeout

[PERF-PARALLEL-001](slices/PERF-PARALLEL-001.md) lands through owner merge of
[PR #78](https://github.com/RtlZeroMemory/Buk/pull/78). Its
[record](assessments/perf-parallel-001/README.md) holds the members, the integration
defects repaired before the candidate, the one golden transition and the gate. It is the
last sprint of the compiler performance plan. Its priced remainders are follow-up slices
in lane C:
[PERF-MIR-COLD-001](slices/PERF-MIR-COLD-001.md),
[PERF-MIR-IDENTITY-002](slices/PERF-MIR-IDENTITY-002.md),
[PERF-SUBSTITUTION-001](slices/PERF-SUBSTITUTION-001.md),
[PERF-RECEIPT-DEDUP-001](slices/PERF-RECEIPT-DEDUP-001.md),
[PERF-HIR-BODY-001](slices/PERF-HIR-BODY-001.md),
[PERF-FINE-READS-001](slices/PERF-FINE-READS-001.md),
[PERF-BIND-DEMAND-001](slices/PERF-BIND-DEMAND-001.md),
[PERF-HOST-HEAP-001](slices/PERF-HOST-HEAP-001.md),
[PERF-PATH-001](slices/PERF-PATH-001.md),
[NATIVE-IMAGE-DELAY-STATUS-001](slices/NATIVE-IMAGE-DELAY-STATUS-001.md),
[PERF-REUSE-GATES-001](slices/PERF-REUSE-GATES-001.md),
[PERF-HIR-SPAN-OWNER-001](slices/PERF-HIR-SPAN-OWNER-001.md),
[PERF-LLVM-COLD-001](slices/PERF-LLVM-COLD-001.md) and
[PERF-FRONT-COLD-001](slices/PERF-FRONT-COLD-001.md); lane H owns
[PERF-S3-WALL-001](slices/PERF-S3-WALL-001.md).
Before any new work, [BUILD-RUNTIME-PATCH-001](slices/BUILD-RUNTIME-PATCH-001.md)
updates the pinned .NET runtime pack, whose 10.0.11 advisories fail every fresh restore
(S5-R135).

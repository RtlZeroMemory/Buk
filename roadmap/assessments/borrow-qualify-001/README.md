# BORROW-QUALIFY-001: dated borrow-checker qualification (skeleton)

**Status: skeleton, not a qualification.** T5.6 fills this record on the final
integrated tree of the [Final Borrow Checker plan](../../borrow-final-plan.md).
Until then every gate is `open`, and nothing here claims an executed result.
When filled, it replaces (and does not extend) the
[BORROW-QUALIFICATION-001 assessment](../borrow-qualification-001/README.md),
and keeps its evidence conventions: exact commit and tree identities, the
production compiler digest, actual counts read from the TRX, and failed
executions preserved.

| Field | Value |
| --- | --- |
| Dated tree | open (commit, tree, compiler digest) |
| S3 receipt | open |
| Verification mode of the full run | `shadow-assert` (CORPUS1, BP-R80) |
| Trusted base | [compiler/trusted-base.md](../../../compiler/trusted-base.md) (T5.4) |

## Exit gates (plan §2)

Each gate names the artefact executed on the dated tree. No gate is satisfied
by a summary another sprint wrote (T5.6).

| # | Gate | Required artefact on this tree | Result | State |
| --- | --- | --- | --- | --- |
| 1 | Soundness census: 0 open rows | live census ledger and `BorrowBaselineLedgerTests` TRX | | open |
| 2 | Internal-error census: 0 open rows | live census ledger and its TRX | | open |
| 3 | False-rejection census: programme-owned open rows 0; residual and shrinkage counts | ledger partition counts; residual register agreeing with the ledger (Sprint-1 ledger test) | | open |
| 4 | Accepted-program regressions: 0 over corpus, matrix store and dogfood against the Sprint-1 baseline | verdict comparison output and TRX | | open |
| 5 | Source and source-free parity over the named subset (count published; single-package cases outside) | T5.1 full parity run record and the S3 sampled form | | open |
| 6 | Fuzz soak under the memory-error oracle, 0 unresolved crashes | T5.5 soak log (command, tree, budget, counts) | | open |
| 7 | Scaling: every gate-table workload within its time and memory ceilings; solver work metered into `mirWork` | benchmark output under the gate protocol | | open |
| 8 | Diagnostics: snapshot stable; bind-the-temporary fix family applied and recompiled; ambiguous cases offer no fix; DTO and CLI JSON identical | snapshot TRX, apply-and-recompile run, parity test | | open |
| 9 | Evidence: every sprint passed an authentic S3 | the five S3 receipts | | open |

Further acceptance lines of the spec, also `open`: forgery families without
evidence = 0 and the ratified cannot-forge count (T5.2); the FN7 `Disjoint`
pins (T5.3); the BA15 premise (below); no capability row claiming more than its
named tests executed.

## Named limits

Bounds the qualification states rather than hides. Each stays in the final
record with its evidence.

| Limit | Statement | Source | State |
| --- | --- | --- | --- |
| Memory-error oracle is heap-only | The T1.4 poison-and-quarantine oracle cannot see a dangling read of dead **stack** storage. The era1 n9 program read a dead stack array, exited 1 natively and under the oracle, and showed no oracle marker; it was found by native exit code. Runtime claims over stack storage need value-tagged native evidence, not the oracle alone. | journal entry of the soundness integration (n9 triage); n9 now SEM202 (TOTAL-MIR); stack-scope oracle owned by RUNTIME-ORACLE-STACK-001 (WITNESS, BP-R121; link pending until it lands) | open |
| MustDrop-walk exhaustion bound | When the MustDrop type walk exhausts its bound, both the binder and the verifier read the type as MustDrop (fail closed). A program at the bound may be rejected or charged as MustDrop although it is not. | BP-R83 (P3-5) | open |
| Async-carrier probe coverage | Async-carrier variants are covered only by the probes named in each ruling (for example CRS1's closure-capture and async-carrier variants, BP-R101), not by a generated matrix. | BP-R101 conditions | open |
| Parity scope | Gate 5 covers library-shaped corpus cases and cross-package matrix pairs only. | plan §2 gate 5 | open |
| Source-free cleanup export without `@must_drop` | A library exporting `@cleanup export func X(take self)` on a type without `@must_drop` fails its source-free consumer with an internal BKI201 (fail closed, not wrong code; already on main `6383be76b`). Census row `internal-error/cleanup-export-without-must-drop-BKI201`, REPAIR, open. | BP-R147; [BKI-CLEANUP-CONTRACT-001](../../slices/BKI-CLEANUP-CONTRACT-001.md) | open |
| VC1 trust boundary | Production verifies MIR once, at SemanticGeneric (VC1 and its amendments); every later transform is trusted in Production and checked only in the Paranoid and Shadow modes. S3 runs the full suite under `shadow-assert` (CORPUS1, BP-R80), so the qualification's executed evidence covers the post-SemanticGeneric transforms, while a Production build trusts them. | [trusted base §2](../../../compiler/trusted-base.md#2-production-transforms-after-semanticgeneric-vc1); VC1 (decision log) | open |
| FN7 residual trust assumption | A party holding the producer signing key can ship arbitrary native code; borrow contracts are as trusted as that code. A contract published for a native-only body is read as it is, so a re-signed weaker contract is admitted (the T5.2 fuzz soak admitted 41 such variants by design). Re-verifying shipped native bodies is DIST-001. | FN7; [trusted base, the producer signature](../../../compiler/trusted-base.md#the-producer-signature-fn7); rev-fuzz-2 r2 | open |
| Std-plan readiness facilities outside the programme | The readiness rows of [Std rewrite plan §4](../../stdlib-rewrite-plan.md#4-entry-gate-and-the-readiness-phase) that the borrow programme does not build (RELATION-SOURCE-001, VIEW-PLACES-001, PLACE-LOAN-001, OWNER-INDEX-001, ALLOC-PROTOCOL-001 with OWNER-FACTS-001 as one candidate) are Std-rewrite work on the qualified checker, under their own Tier-C gates (BO11). The table below states, per facility, whether this tree qualifies it. | BP-R70 (Std plan round 1); Std plan BO11 | open |

## Residuals (T5.6)

Each residual is carried with a REPAIR or NEW verdict, an owner and a trigger, and its census
row stays open and owned (plan §8). Soundness, internal-error and REPAIR false-rejection rows are
not carried (BP-R221); every row below is NEW unless it says otherwise. The census ledger and this
register must agree (Sprint-1 ledger test); counts are filled from the final runs.

| Residual | Verdict | Follow-up | Ruling | Census rows | State |
| --- | --- | --- | --- | --- | --- |
| Element-level backing for containers; payload reborrow backing at `is` | NEW | [BORROW-ELEMENT-BACKING-001](../../slices/BORROW-ELEMENT-BACKING-001.md) | BP-R230, BP-R232 | precision/element-backing-container-upper-bound, precision/is-bound-payload-reborrow-backing, (count) | open |
| A precompiled library's generic function whose result holds a generic-iterator element publishes no contract (valid source-free `Pair` use rejected) | NEW | [BORROW-TEMPLATE-DEFERRED-PATHS-001](../../slices/BORROW-TEMPLATE-DEFERRED-PATHS-001.md) | BP-R235, BP-R236 | false-rejection/source-free-undescribed-template-own-backing | open |
| Write-token overwrite (rr23, BA16b) | NEW | [BORROW-TOKEN-OVERWRITE-001](../../slices/BORROW-TOKEN-OVERWRITE-001.md) | BP-R221 | (rows) | open |
| Template part flow (PLACES S2; carried by the coordinator, no writer started) | REPAIR (carried; rows stay programme-owned) | [BORROW-TEMPLATE-PART-FLOW-001](../../slices/BORROW-TEMPLATE-PART-FLOW-001.md) | BP-R221 | (rows) | open |
| Callable retention: a closure's retention into its environment (FR-05), a consumed environment as transfer source (FR-06) | NEW | [BORROW-CALLABLE-RETENTION-001](../../slices/BORROW-CALLABLE-RETENTION-001.md) | BP-R221 | (rows) | open |
| OWNERSHIP BB1/BB2 remainders and Keep3 | NEW | [PARTIAL-MOVE-RECLAIM-001](../../slices/PARTIAL-MOVE-RECLAIM-001.md) (BB2 and Keep3, part B); BB1 remainder row `false-rejection/BB1/fallible-take-sound-false-rejections` | BP-R200, BP-R221 | (rows) | open |
| Boundary joins class D | NEW | [BORROW-TOKEN-REFERENT-RETENTION-001](../../slices/BORROW-TOKEN-REFERENT-RETENTION-001.md) | BP-R114, BP-R221 | (rows) | open |
| Nested-token retention z1, z2, z4 (CLOSEOUT-C) | NEW | [BORROW-TOKEN-REFERENT-RETENTION-001](../../slices/BORROW-TOKEN-REFERENT-RETENTION-001.md) | BP-R221 | (rows) | open |
| `explain borrow` E13 | NEW | Sprint 3 gate timing run (E13 is a measurement, BP-R141) | BP-R221 | (rows) | open |
| Diagnostic wording rows; BorrowDiagnosticTests token and call naming (BP-R211 report names region and function only); g4b2b3 SEM202 located at the Main declaration | REPAIR (diagnostics; no verdict) | [BORROW-DIAG-REPORT-SPANS-001](../../slices/BORROW-DIAG-REPORT-SPANS-001.md), [DIAG-INLINE-ORIGIN-001](../../slices/DIAG-INLINE-ORIGIN-001.md) | BP-R221 | (rows) | open |
| Failure-set parser defect (L1) | REPAIR (lane L1) | [FAILS-SET-PARSER-001](../../slices/FAILS-SET-PARSER-001.md) | | (rows) | open |
| Replay consumer breaks on any Std edit | NEW (tooling) | [BORROW-REPLAY-VERSIONED-001](../../slices/BORROW-REPLAY-VERSIONED-001.md) | BP-R234a | none | open |
| Closure failing with a borrow (IE-40) | NEW | [BORROW-CALLABLE-RETENTION-001](../../slices/BORROW-CALLABLE-RETENTION-001.md) | BP-R221 | (rows) | open |
| Source-free cleanup export without `@must_drop` (BKI201) | REPAIR | [BKI-CLEANUP-CONTRACT-001](../../slices/BKI-CLEANUP-CONTRACT-001.md) | BP-R147 | internal-error/cleanup-export-without-must-drop-BKI201 | open (named limit above; an internal error, so its carry needs the coordinator's ruling) |

## Deferred facilities

Each keeps its trigger in the final record (T5.6): BA15 pending Abandon, stable
escaping closures, Arena/Pool (ARENA-001), ExclusivePartition publication,
generators. State: open.

**BA15 premise.** At the dated tree, either no genuinely pending Operation
facility exists (evidenced), or BA15's rejecting counterpart runs. State: open.

## Std-rewrite readiness

The borrow facilities the [Std rewrite plan](../../stdlib-rewrite-plan.md)
relies on (plan §7). Each row says, on the dated tree, whether the facility is
qualified and by which evidence.

| Facility | Programme owner or readiness slice | Qualified | State |
| --- | --- | --- | --- |
| Place lending as a view | Std-rewrite readiness (plan §7) | | open |
| Views as places | Std-rewrite readiness (plan §7) | | open |
| Owner indexing | Std-rewrite readiness (plan §7) | | open |
| Generic iterator item relations (associated-item relation forwarding, `g2b2/rr15*`) | Sprint 4 adjudication (plan §5) | | open |
| Relation facts in source | RELATION-SOURCE-001 | | open |
| `Collect` over claim-retaining iterators (Change-source allocation backing) | CRS1, PRECISION RESIDUALS (BP-R101) | | open |
| Replace-result backing for the MutView token API | REPLACE-RESULT-BACKING-001 (FN2) | | open |
| Opaque Std results with mixed backing (SEM410 family) | FN3 stage 2 joins A, B, B0 (BP-R114) | | open |
| Partial-move and fallible-Take reclaim, MustDrop Panic edges | PRECISION OWNERSHIP (BB1-BB3) | | open |
| Arena | ARENA-001, scheduled by the Std rewrite | not programme scope | open |

## Truth reconciliation (T5.6)

Open: decision statuses, `status/language-capabilities.json` rows (only with
executed evidence IDs from the sprints' own S3 runs), BORROW-QUALIFICATION-001
marked superseded, and CONTEXT and the roadmap handing the order to the Std
rewrite.

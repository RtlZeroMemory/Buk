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

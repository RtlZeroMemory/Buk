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
| 1 | Soundness census: 0 open rows | live census ledger and `BorrowBaselineLedgerTests` TRX | final re-triage of `6b12fb819` (anchor `final-int-retriage-6b12fb819`): 67 applicable rows, 30 adjudicated; 37 open, none reproducing: 8 test-method rows executed by the full suite, 19 executed but not judgeable fixed (all rejected: no verdict header, a different located diagnostic, or only valid controls as references), 1 fixed with unreviewed unsafe twins, 9 programme-owned with evidence gaps (fallible-join/a pins, BP-R61, and the BP-R28 ABI002 row that closes only through a reviewed contract repair, BP-R32); FINAL-FIX-10's row soundness/closure-retention-frame-escape (BP-R271) adjudicated at `b2c71795a` (anchor `final-int-retriage-b2c71795a`) | open |
| 2 | Internal-error census: 0 open rows | live census ledger and its TRX | final re-triage of `6b12fb819` (anchor `final-int-retriage-6b12fb819`): 95 rows, 56 adjudicated; 2 reproduce, both unassigned BP-R257 (c) rows outside the programme (opaque-mutview-take-store MIR056, gi02 MIR032); 27 programme-owned open rows reproduce no internal error (3 test-method only; 12 fixed with unreviewed unsafe twins; 12 open for evidence gaps, residual register below) | open |
| 3 | False-rejection census: programme-owned open rows 0; residual and shrinkage counts | ledger partition counts; residual register agreeing with the ledger (Sprint-1 ledger test) | final re-triage of `6b12fb819` (anchor `final-int-retriage-6b12fb819`): 145 rows; programme-owned open 47 (1 still rejects: precision/replace-result-upper-bound-includes-replacing-value; 18 fixed with unreviewed unsafe twins; 28 lack a safety argument or unsafe twins), residual 24, shrinkage 0, unassigned 74 | open |
| 4 | Accepted-program regressions: 0 over corpus, matrix store and dogfood against the Sprint-1 baseline | verdict comparison output and TRX | | open |
| 5 | Source and source-free parity over the named subset (count published; single-package cases outside) | T5.1 full parity run record and the S3 sampled form | BP-R156 parity (shadow-assert, code as `eb2f40fee`): PASS, 5058/5058 subset cases (stored-pair 151, library-cell 385, corpus 4522), 0 divergences, 0 source-free acceptances of a source rejection; record: borrow-final-integration-001 integration-record.md, "Post-merge pre-check (FINAL-INT-12)" item 6. The run measured `eb2f40fee` code; the only later code change is FINAL-FIX-10 (BP-R271: `BorrowRecovery`, `BorrowForwarding`, `BorrowCalls`; rejection-only; 19 pins; its 207 BP-R233 probes moved only the target), `MirSummaryScheduler.fs` changed in comments only (`3ef4d764c`, the BP-R269 records), and S3 on the final tree ran the parity sample and the borrow-matrix sample shards over it. | open |
| 6 | Fuzz soak under the memory-error oracle, 0 unresolved crashes | T5.5 soak log (command, tree, budget, counts) | T5.5 soak (seed 1, tree `a7a7d4f0`, code as `eb2f40fee`): `relation` 100000/100000 clean; `bki-relation` 20000/20000 clean (FN7 figure: the native-only genuine twin admitted 41 weakened re-signed contracts of 400 resealed variants, the exchange twin none); `borrow-program` 500/500 clean; 0 unresolved crashes; record: integration-record.md item 5. The soak measured `eb2f40fee` code; the only later code change is FINAL-FIX-10 (BP-R271: `BorrowRecovery`, `BorrowForwarding`, `BorrowCalls`; rejection-only; 19 pins; its 207 BP-R233 probes moved only the target), `MirSummaryScheduler.fs` changed in comments only (`3ef4d764c`, the BP-R269 records), and S3 on the final tree ran the parity sample and the borrow-matrix sample shards over it. | open |
| 7 | Scaling: every gate-table workload within its time and memory ceilings; solver work metered into `mirWork` | benchmark output under the gate protocol | numeric-policy ceilings checked at S3 (validate's numeric-policy step on the final tree); the integrated mirWork against main with its per-merge attribution is carried to BORROW-CLOSEOUT-002 C10 (BP-R270) | open |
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
| VC1 trust boundary | Production verifies MIR once, at SemanticGeneric (VC1 and its amendments); every later transform is trusted in Production and checked only in the Paranoid and Shadow modes. S3 runs the full suite under `shadow-assert` (CORPUS1, BP-R80), so the qualification's executed evidence covers the post-SemanticGeneric transforms, while a Production build trusts them. | [trusted base §2](../../../compiler/trusted-base.md#2-production-transforms-after-semanticgeneric-vc1); VC1 (decision log) | open |
| FN7 residual trust assumption | A party holding the producer signing key can ship arbitrary native code; borrow contracts are as trusted as that code. A contract published for a native-only body is read as it is, so a re-signed weaker contract is admitted (by design: the T5.5 soak of BORROW-FINAL-INTEGRATION-001, `bki-relation` 20000 cases, seed 1, on `66134dc96`, native-only twin, admitted 41 such variants of 400 resealed, as the Sprint-2 `soak-bki-4.json` did; the exchange twin admitted none). A generic template's contract is cross-checked against its capsule for result facts (BKI253); its other kinds fail closed as the consumer's own diagnostic (trusted base, the producer signature). Re-verifying shipped native bodies is DIST-001. | FN7; [trusted base, the producer signature](../../../compiler/trusted-base.md#the-producer-signature-fn7); rev-fuzz-2 r2 | open |
| Std-plan readiness facilities outside the programme | The readiness rows of [Std rewrite plan §4](../../stdlib-rewrite-plan.md#4-entry-gate-and-the-readiness-phase) that the borrow programme does not build (RELATION-SOURCE-001, VIEW-PLACES-001, PLACE-LOAN-001, OWNER-INDEX-001, ALLOC-PROTOCOL-001 with OWNER-FACTS-001 as one candidate) are Std-rewrite work on the qualified checker, under their own Tier-C gates (BO11). The table below states, per facility, whether this tree qualifies it. | BP-R70 (Std plan round 1); Std plan BO11 | open |

## Residuals (T5.6)

Every residual is carried to one follow-up sprint, [BORROW-CLOSEOUT-002](../../slices/BORROW-CLOSEOUT-002.md) (decision CLOSEOUT-NEXT1, owner instruction BP-R242),
with a NEW verdict, an owner member, a ruling and a trigger. Its census row stays open in the
`residual` partition with case references and the pinned unsafe twins that must stay rejected
(plan §8). Soundness, internal-error and REPAIR false-rejection rows are not carried (BP-R221). The
census ledger and this register must agree (Sprint-1 ledger test); the counts come from the final
re-triage.

| Residual | Verdict | Member and stub | Ruling | Census rows | State |
| --- | --- | --- | --- | --- | --- |
| Element-level backing for containers; payload reborrow backing at `is` | NEW | C1, [BORROW-ELEMENT-BACKING-001](../../slices/BORROW-ELEMENT-BACKING-001.md) | BP-R230, BP-R232 | precision/element-backing-container-upper-bound, precision/is-bound-payload-reborrow-backing | open |
| A precompiled generic function whose result holds an open-typed element with no nameable source publishes no contract (valid source-free `Pair` use rejected) | NEW | C2, [BORROW-TEMPLATE-DEFERRED-PATHS-001](../../slices/BORROW-TEMPLATE-DEFERRED-PATHS-001.md) | BP-R235, BP-R236 | false-rejection/source-free-undescribed-template-own-backing | open |
| A flow-insensitive guard on parameter element writes: an element read before an in-body write, and a Replace's read of its own moved-out value, fail closed (`n6c-valid` SEM351; `r5-replace-spare-used-before` SEM358) | NEW | C4b (RESIDUALS area) | BP-R252, BP-R255 | none at `6b12fb819`: the guard's soundness side is soundness/fr04-element-read-after-in-body-write (adjudicated); its valid-form cost (`n6c-valid`, `r5-replace-spare-used-before`) has no row yet (C4b adds it) | open |
| Derived-write capacity: about 10 closures capturing one token, or very long single-token write sequences, end in the located capacity refusal (main accepts some) | NEW | C1, [BORROW-ELEMENT-BACKING-001](../../slices/BORROW-ELEMENT-BACKING-001.md) | BP-R238d, BP-R238e | none at `6b12fb819`: soundness/derived-token-write-backing is adjudicated; the capacity refusal has no row yet (C1 adds it) | open |
| Template part flow (PLACES S2) | NEW | C3, [BORROW-TEMPLATE-PART-FLOW-001](../../slices/BORROW-TEMPLATE-PART-FLOW-001.md) | BP-R222 | precision/tests/corpus/fail/relation-completion/parametric-tuple-swap-part-coarse.buk, …-tuple-swap-fresh-part-coarse.buk, …-method-part-coarse.buk | open |
| Write-token overwrite (rr23, BA16b) | NEW | C4, [BORROW-TOKEN-OVERWRITE-001](../../slices/BORROW-TOKEN-OVERWRITE-001.md) | BA16b, BP-R221 | plan-disposition/Precision queue: overwritten-carrier/reassignment survivors (rr23/PP-04) | open |
| Callable retention (FR-05), a consumed environment as transfer source (FR-06), a closure failing with a borrow (IE-40) | NEW | C5, [BORROW-CALLABLE-RETENTION-001](../../slices/BORROW-CALLABLE-RETENTION-001.md) | BP-R221 | backlog/FR-05, backlog/FR-06, backlog/IE-40, live-matrix-mark/… and qualification-residual/…/ie40-scope-fail-span-read-after.buk | open |
| OWNERSHIP BB2 partial move and Keep3; BB1 general disposition tracking | NEW | C6, [PARTIAL-MOVE-RECLAIM-001](../../slices/PARTIAL-MOVE-RECLAIM-001.md) | BP-R103, BP-R200, BP-R221 | false-rejection/BB2/partial-move-reclaim, false-rejection/keep3-aggregate-token-retention-sem174, false-rejection/BB1/fallible-take-sound-false-rejections | open |
| A generic policy-discharged `List[T]` (T: MustDrop): `use` refused (SEM164) and `return a;` accepted without the visible `take` the concrete twin requires (SEM120); one classification rule | NEW | C6 | BP-R261a, BP-R261b | false-rejection/generic-use-policy-discharged-list-SEM164, diagnostic/generic-return-take-list-without-visible-take-SEM120 | open |
| Boundary joins class D | NEW | C7, [BORROW-TOKEN-REFERENT-RETENTION-001](../../slices/BORROW-TOKEN-REFERENT-RETENTION-001.md) | BP-R114, BP-R221 | residual/joins-class-d-retention-into-token-referent | open |
| Nested-token retention z1, z2, z4 (CLOSEOUT-C) | NEW | C8, [BORROW-TOKEN-REFERENT-RETENTION-001](../../slices/BORROW-TOKEN-REFERENT-RETENTION-001.md) | BP-R92, BP-R194, BP-R221 | residual/token-inside-aggregate-callee-store | open |
| `explain borrow` E13 pricing window | NEW (measurement) | C9 | BP-R141 | residual/explain-e13-pricing | open |
| Diagnostic quality (no verdict change), entry by entry below | NEW (diagnostics) | C9, [BORROW-DIAG-REPORT-SPANS-001](../../slices/BORROW-DIAG-REPORT-SPANS-001.md), [DIAG-INLINE-ORIGIN-001](../../slices/DIAG-INLINE-ORIGIN-001.md) | BP-R221 | see the diagnostic register | open |
| Replay consumer breaks on any Std edit | NEW (tooling) | C10, [BORROW-REPLAY-VERSIONED-001](../../slices/BORROW-REPLAY-VERSIONED-001.md) | BP-R234a | none (test tooling) | open |
| Evidence gap of `fallible-join/d/r6` (no internal error on `6b12fb819`): its historical pin `.buk/product-workers/final-s1-r4/variants/r6.buk` is absent (r6 itself runs 42 through `run/control/fallible-take-join-d-commit-in-expression`) | NEW (evidence) | C10 | BP-R257(d) | fallible-join/d/r6 | open |
| Evidence gap of `internal/FALLIBLE-TAKE-RECLAIM-001` (no internal error on `6b12fb819`): variants join-a-eight, join-b-six (SEM174 joins), source-free and forged-HIR disposition (test methods) have no case reference | NEW (evidence) | C10 | BP-R257(d) | internal/FALLIBLE-TAKE-RECLAIM-001 | open |
| Evidence gap of `internal/GENERIC-PANIC-EDGE-001` (no internal error on `6b12fb819`): variants Set/span/place write disposition (generics/ pins outside the ledger affinity) and the source-free consumer (a MustDropUseTests method) have no case reference | NEW (evidence) | C10 | BP-R257(d) | internal/GENERIC-PANIC-EDGE-001 | open |
| Evidence gap of `internal/RAW-RECONSTRUCTION-DIAG-001` (no internal error on `6b12fb819`): the initialization variant is unreachable from source (diag.md argument), so it can have no case | NEW (evidence) | C10 | BP-R257(d) | internal/RAW-RECONSTRUCTION-DIAG-001 | open |
| Evidence gap of `internal/RELATION-ANY-SOURCE-002` (no internal error on `6b12fb819`): the original ra02b probe header predates the reconciled SEM019 verdict; represented-unknown-shape has no case | NEW (evidence) | C10 | BP-R257(d) | internal/RELATION-ANY-SOURCE-002 | open |
| Evidence gap of `internal/SPAN-INDEX-VIEW-COPY-001` (no internal error on `6b12fb819`): variants indexed-list Shared State Get Value and binding HIR validity have no case | NEW (evidence) | C10 | BP-R257(d) | internal/SPAN-INDEX-VIEW-COPY-001 | open |
| Evidence gap of `internal/TEMPLATE-SUSPENSION-FACTS-001` (no internal error on `6b12fb819`): no case references: reproduction route, source-free boundaries and three variants are unpinned | NEW (evidence) | C10 | BP-R257(d) | internal/TEMPLATE-SUSPENSION-FACTS-001 | open |
| Evidence gap of `internal/VERIFIER-CONFORMANCE-EMPTY-SLOT-001` (no internal error on `6b12fb819`): no case references: reproduction route, source-free boundaries and five variants are unpinned | NEW (evidence) | C10 | BP-R257(d) | internal/VERIFIER-CONFORMANCE-EMPTY-SLOT-001 | open |
| Evidence gap of `internal/closure-await-nonsuspends-HIR079` (no internal error on `6b12fb819`): its located-diagnostic variant is the callable-execution corpus (SEM229), outside the ledger affinity | NEW (evidence) | C10 | BP-R257(d) | internal/closure-await-nonsuspends-HIR079 | open |
| Evidence gap of `internal/generic-take-identity-view-struct-MIR061` (no internal error on `6b12fb819`): missing executable pin (valid generic Take identity at a view struct) | NEW (evidence) | C10 | BP-R257(d) | internal/generic-take-identity-view-struct-MIR061 | open |
| Evidence gap of `internal/look-holder-write-token-forward-MIR027` (no internal error on `6b12fb819`): missing executable pin (a token downgraded through a Look holder) | NEW (evidence) | C10 | BP-R257(d) | internal/look-holder-write-token-forward-MIR027 | open |
| Evidence gap of `internal/generic-closure-instance-whole-result-MIR079` (no internal error on `6b12fb819`): missing executable pin (rev-a g02 closure in a generic body) | NEW (evidence) | C10 | BP-R257(d) | internal/generic-closure-instance-whole-result-MIR079 | open |
| Integrated mirWork against main with its per-merge attribution (the numeric-policy ceilings themselves are checked at S3) | NEW (measurement) | C10 | BP-R270 | none (measurement) | open |
| BP-R150 classifier limits: parity goldens hold only hashes, so `classify-parity.py` classifies from render and capture dumps (BP-R258 hook); its attribution table is hand-written per tag; `--prev` catches rows moved since the last re-capture but not a move hidden under an older tag of the same row against main; T2.1/T3.13 need the ImportFacts/WireClosure render (`fi9-iw.ps1`); inline sealed lists are checked by count only | NEW (tooling) | C10 | BP-R258, BP-R269 | none (test tooling) | open |
| Further carried rows without a member tag in their owner (named by the final re-triage) | NEW | see each row | see each row | residual/token-allocator-or-look-claim-retained, residual/token-referent-buffer-backing | open |
| Further carried rows of C1 (named by the final re-triage) | NEW | C1 | see each row | precision/collect-into-list-template-iterator-backing, residual/derived-write-scan-uncharged-capacity | open |
| Further carried rows of C2 (named by the final re-triage) | NEW | C2 | see each row | false-rejection/concrete-look-source-stated-retention-read-as-access, precision/opaque-holder-mutview-take-slot-SEM351, residual/export-check-skips-non-explicit-backing, residual/stated-retention-look-source-read-as-access, residual/trusted-stub-trap-body-plain-reading | open |
| Further carried rows of C3 (named by the final re-triage) | NEW | C3 | see each row | precision/tests/corpus/fail/relation-completion/parametric-method-part-coarse.buk, precision/tests/corpus/fail/relation-completion/parametric-tuple-swap-fresh-part-coarse.buk | open |
| Further carried rows of C4b (named by the final re-triage) | NEW | C4b | see each row | precision/fail-exit-moved-take-input-landing-order, residual/budget-ceiling-mixed-change-look-drops-contract | open |
| Further carried rows of C5 (named by the final re-triage) | NEW | C5 | see each row | live-matrix-mark/tests/borrow-matrix/g1c/ie40-scope-fail-span-read-after.buk, qualification-residual/tests/borrow-matrix/g1c/ie40-scope-fail-span-read-after.buk | open |
| Further carried rows of C6 (named by the final re-triage) | NEW | C6 | see each row | false-rejection/free-function-generic-cleanup-lend-SEM095 | open |
| Further carried rows of C9 (named by the final re-triage) | NEW | C9 | see each row | diagnostic/thread-scope-spawn-loan-origin-unnamed | open |
| Further carried rows of Std note (named by the final re-triage) | NEW | Std note | see each row | residual/std-runtime-scope-spawn-contract-revisit | open |
| BKI253 covers result facts only: a re-signed contract dropping a retention or FR1 failure fact fails closed as the consumer's diagnostic (SEM351, SEM358); a forged `Disjoint` on a capsule and deferred-template contracts are not executed | NEW | C10 | BP-R244, rev-final-s3 r2 N5 | residual/bki253-extension-non-result-facts | open |

The failure-set parser defect (`fails A | B [noalloc]`) is not a borrow row and was not introduced
by the programme; it is lane L1's [FAILS-SET-PARSER-001](../../slices/FAILS-SET-PARSER-001.md).

**Ignored-path pins (fallible joins).** Sixteen `fallible-join/*` census rows (eight soundness
rows `fallible-join/a/p-*`, seven controls and one internal error) carry a
`missing-pin:.buk/product-workers/...` gap: their original inputs lived in an ignored worker
directory and are gone, the same on base `6560eba58`. The absence clears nothing. Each row's
clearance rests on its tracked reconstruction in `caseRefs`
(`roadmap/assessments/borrow-baseline-001/fallible-probes/join-*.buk`), executed at the census
triage with the verdict its row records and re-executed at the final re-triage. The
gap stays recorded as historical provenance, not as an open obligation.

**Diagnostic register** (diagnostic quality, no verdict change; carried to [BORROW-CLOSEOUT-002](../../slices/BORROW-CLOSEOUT-002.md) C9):

| Entry | Census row |
| --- | --- |
| BP-R211: the escape report no longer names the write token and the `Move` call that carried the retention | diagnostic/bp-r211-retention-token-and-call-unnamed |
| BP-R232: the located SEM351 says the payload escapes although nothing escapes (a11, `bp-r232-var-holder-box-get-is`) | diagnostic/bp-r232-reborrow-escape-wording |
| tv4: a source-free application of an imported default body reports SEM358 unlocated and names "a closure" | diagnostic/sf-default-body-application-unlocated |
| DQ-14: SEM117 versus SEM125 for one aliasing shape | backlog/DQ-14 |
| IO-1/IO-A: per-value origins of inline calls and BA13 panic-free operations | diagnostic/io-1-inline-call-origins |
| D3-6 shape 2: a located binder error beside PRJ032 for canonical Std packages | diagnostic/d3-6-prj032-attribution-shape-2 |
| J-1/J-5/J-6: the renderer rows whose pins BP-R192 removed with joins-o1/o5/o6 | diagnostic/j-renderer-pins-removed |
| g4b2b3: SEM202 located at the `F(change h) catch` expression (14:97, pinned), not at `W(e.Span)` | diagnostic/g4b2b3-fail-change-param-aggregate-unlocated |
| BP-R255: four `replace-span-payload-*` pins report SEM351 "escapes through this return" where the stated-contract SEM358 named the missing fact | diagnostic/bp-r255-replace-span-payload-escape-wording |
| `defer`: the SEM202 primary span lands on `let borrowed = Borrow(cell);`, not on the reset (IO-4; the goldens pin the current output) | diagnostic/defer-reset-primary-span |
| BP-R144: no forged-input pin per unlocated suspension-conflict arm | diagnostic/bp-r144-per-arm-forged-input-pins |
| rev-final-s2 r3: SEM351 names the allocator ("which outlives 'storage'") for a heap-owned local's escaping store, where main said "outlives what it borrows from" (DIAG-003 item 10) | diagnostic/sem351-heap-local-names-allocator-as-source |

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

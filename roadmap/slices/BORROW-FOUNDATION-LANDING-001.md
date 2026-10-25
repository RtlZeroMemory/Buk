# BORROW-FOUNDATION-LANDING-001: Stage 0, the landing of BORROW-CLOSEOUT-002

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (three surfaces at the final review) |
| Depends on | the branches as recorded on 25 October 2026: integration `c02c84907` (`slice/borrow-closeout-002-integration-001`), C1 `11692067a`, C3 `191cbf712`, C4b `693184606`, C11 `56d0e9862` (branch `c11-002`), C12 `53972e580`, C78 `23701a3e0`, C5 `50869e1fa` (branch `c5-fix-001`; its code `212faaeec` is already merged, integration row 18, so no card merges it) |
| Decisions | FOUNDATION-1; the CLOSEOUT-002 rulings CO-R1..CO-R176 stay binding where they concern this branch |
| Status | ready for the coordinator at the Claude weekly reset (2026-10-27 20:00 UTC); one medium writer at a time plus xhigh reviewers (CO-R169); Muse stopped |

Parent: [BORROW-FOUNDATION-001](BORROW-FOUNDATION-001.md) §2. Record: the integration's
`roadmap/assessments/borrow-closeout-002/README.md` (merge rows continue from row 30).

## Goal

Land the reviewed soundness fixes of BORROW-CLOSEOUT-002 on origin/main through the strict harness, so that main
carries no accepted-wrong-code program known on 25 October 2026 ([w4-defects §1](../assessments/borrow-audit-2026-10/findings/w4-defects.md):
all 22 reproduce on main; the integration rejects #1-#15 and still accepts #16-#22, fixed only on C1). Everything
unfinished is carried by name into Stage 1 (CO-R56).

## Invariants binding every card

Soundness first; fail closed; never less permissive for implementation ease; a regression that fails before each
fix plus its unsafe twin; oracle builds for every runtime claim; no shape list (BP-R236); one owner per mechanism;
every build and test through `machine.ps1`; no permission prompts (CO-R15). A second P1 of one class in one member
ends route fixes: QUESTION with data.

## Starting state (L-0, the coordinator)

`git -C F:/Buk fetch`; verify the heads above; create the Stage-0 worktrees from the integration branch (the
integration writer) and detached review copies; build the integration and run `BorrowBaselineLedgerTests` +
`BorrowBaselineReplayTests` in both modes (expected 102/102); disk >= 40 GB free; the agents registry empty.

## Task cards

### L-1: merge C1 `11692067a` into the integration (#16-#22 fixes)
| Field | Value |
| --- | --- |
| Member / owner role | LANDING / integration writer (CO-INT) |
| Depends on | L-0 |
| Size | M (L if the stop condition fires) |
| Review tier / surface | C / soundness (the merged element-write rooting), reviewed by L-2 |
| Files and functions | `src/Buk.Mir/MirRelationInference.fs` (`elementWriteSources`, `elementRootOf`, `tokenWriteFlows`, `partialRetentionFlowsAt`), `src/Buk.Mir/BorrowIssue.fs` (`valueViews`, `partitionOperand`, `writeTokenRetentions`), `src/Buk.Mir/BorrowModel.fs` (`callWrites`, `InferenceCallFacts`), `src/Buk.Mir/BorrowForms.fs` (`constructedParts`), `src/Buk.Mir/BorrowCalls.fs` (`inferenceCall`), `src/Buk.Mir/MirFacts.fs` (`typesHoldingWith`), `src/Buk.Mir/MirModel.fs` (`MirOperationElements`), `src/Buk.Mir/BorrowForwarding.fs` (103 lines of C1's delta), `src/Buk.Mir/Pipeline.fs`, the `c1-*` corpus pins (183 files) and `tests/borrow-matrix/c1` (22 entries) |

**Invariant.** Every value a MIR operation produces as a mutable view or write token into a receiver's element
storage roots at that receiver, set-valued over every reaching definition and aggregate part, by the operation's
loan classification, failing closed on an unnamed token (CO-R164, CO-R174).

**Design.** First measure: `git -C <int> merge-base slice/borrow-closeout-002-integration-001 11692067a` (expect
`f928aa9ce`, C1 branched from main) and `git -C <int> diff --stat c02c84907...11692067a -- src/Buk.Mir`. Then
`git merge --no-ff --no-commit 11692067a`. Resolve conflicts keeping both owners' code as the integration record did
for rows 23-27 (C2's `callerDefaultSource` readers, FIX-1's `entryStorageOrigins`/`callBoundaryOrigins`, C11's
element-copy arms stay; C1's scanner and `valueViews` arms join them). Keep the merge a merge (no rebase of C1).

**Acceptance cells** (all native + oracle, Production + shadow-assert):

| Program | Expected |
| --- | --- |
| audit `probes/W4/d16-itermut-m6.buk`, `d17-splitat-p01`, `d18-disjoint-p02d`, `d19-tokenwrite-call`, `d20 a01`, `d21 c06`, `d22 b04` (copies of the reviewers' witnesses) | rejected: SEM351 (d16, d17, d20, d21), SEM329 (d18, d19, d22); `d22b a11` stays a MIR057 internal error until L-3 (its cell is L-3's) |
| audit `probes/W4/d20b a02`, `d21b a07` and the rev-c1-5 valid twins `v00`, rev-c1-4 `v05` | a02/a07 rejected; v00/v05 run 42 |
| the 56 rev-c1-5 probes and 38 rev-c1-4 probes (`F:/Buk/.buk/orchestration/borrow-closeout-002/archive/review-probes/rev-c1-4|5/.buk/rev/`, copied from the live review worktrees), both library modes | as rev-c1-5-r1 recorded for the C1 head (every unsafe cell rejected, every valid twin 42) |
| `tests/borrow-matrix/c1` (22 x 2 x both library modes), the `c1-*` corpus pins | green |
| every integration pin for #1-#15 (`tests/corpus/fail/**` rows named in the integration record rows 2-24) | unchanged |
| `run/borrow-closeout-gates/gates-c1-i01-small-list-intoiter-direct-return-valid` | still the MIR057 internal error after this merge (expected: L-3 owns it; C11's exit-reclaim fix is on the integration, so L-3 turns it into 42) |

**Evidence commands.** E-A on the merge commit; then `test -Affected` under shadow-assert for the wave run (E-C).
Record the merge as row 31 with conflicts, the census step (L-10) and the TRX paths.

**Stop conditions (QUESTION).** The merge conflicts in the bodies of `elementWriteSources`, `tokenWriteFlows`,
`valueViews` or `partialRetentionFlowsAt`, or more than ten conflict hunks in the two files: do not resolve by
hand. Recommend re-implementing CO-R174's scanner on the integration from C1's commits (`07f6aa417`, `79cfb2622`,
`11692067a`) as one new change, with the same cells. Any cell that moves outside the table.

**Done when.** The cells hold, row 31 is recorded, and L-2 clears.

### L-2: recheck of the merged C1 code by the same reviewer (rev-c1-5)
| Field | Value |
| --- | --- |
| Member / owner role | LANDING / reviewer (Opus 5.5 `buk-reviewer`, xhigh) |
| Depends on | L-1 |
| Size | M |
| Review tier / surface | C / soundness of element-write rooting after CO-R174 (the recheck rev-c1-5 never ran at `11692067a`) |
| Files and functions | as L-1 |

**Invariant.** As L-1. **Design.** Resume the rev-c1-5 context (its report `reviews/rev-c1-5-r1.md`) with the
delta `bced16771..<merge>`; rerun its 56 probes and the rev-c1-4 set (BP-R233); probe the CO-R174 widening for
new routes across the escape lattice axes (backing x producer x multiplicity x holder x route x exit), at most
40 new programs. **Acceptance.** No P1; every F4-F7 P3 closed. **Stop.** A new P1 of the class: it is fixed
fail-closed on the integration (L-1b, same card shape) and its cell is recorded for GENERATOR G-1; no third
round of route fixes (the sprint's recheck rule). **Done when.** CLEAR with the identity addendum.

### L-3: the MIR057 interaction (binder take retention versus MIR derivation)
| Field | Value |
| --- | --- |
| Member / owner role | LANDING / writer (C6's area) |
| Depends on | L-1 |
| Size | M |
| Review tier / surface | C / ownership and take retention |
| Files and functions | `src/Buk.Semantics/Binding/TakeRetention.fs` (the may-flow walk: element reads of a Take input), `src/Buk.Mir/MirTakeRetention.fs` (`report`, the reference), `tests/Buk.Tests/TakeRetentionTests.fs` |

**Invariant.** The binder's published take-retention summary covers every hand-back MIR derives, element-of-take
hand-backs included; where they differ, MIR's derivation is the reference and the binder is widened, never MIR
narrowed (CO-R173).

**Design.** Two witnesses: `gates-c1-i01-small-list-intoiter-direct-return-valid` (`take s: SmallList`, `return
it.Next()`: published `handsBack=False`, derived `True`) and rev-c1-5's `a11-helper-first` (`take m: MutableSpan`,
returning `m.GetMutChecked(0)`). Make the binder walk treat an element read, an iterator step and a checked index
of a Take input as hand-back candidates of that input (the type fallback already used for unsummarized callees),
and keep MIR057 as the coverage check. FOUNDATION-5 (MIR owns the fact; the binder consumes) is Stage 1's
VERIFIERS X-1; this card only removes the disagreement.

**Acceptance cells.** The two witnesses: gates-c1-i01 runs 42 (valid), a11 is SEM351 at the caller (unsafe), both
modes, both library modes; `TakeRetentionTests` and the forged-summary MIR057 test still fire on a forged
`handsBack=False`; the C6 corpus (`take-retention`, `fallible-take`, `borrow-closeout-gates`) unchanged.

**Evidence.** E-A; the C6 focused selection (305 tests) once in both modes. **Stop.** The fix needs a `.bki`
format change or a weaker MIR057. **Done when.** Row 32 recorded; the two red pins green.

### L-4: C2's bounded-template false rejection (REPAIR)
| Field | Value |
| --- | --- |
| Member / owner role | LANDING / writer (C2's area) |
| Depends on | L-1 |
| Size | S-M |
| Review tier / surface | C / template contracts |
| Files and functions | `src/Buk.Mir/MirRelationCatalog.fs` (`callerDefaultSource`), `src/Buk.Mir/MirSummaryScheduler.fs` (`applicationRelations`, `slotUnstated`), `src/Buk.Base/BoundaryRelations.fs` (`describesResult`), the pin `tests/corpus/run/recursive-storage/bounded-template-async-consumed.buk` |

**Invariant.** A template application whose result type cannot hold a borrow drops the template relation on that
path (TEMPLATE-DROP1); the caller default never rejects a path it does not read.

**Design.** Bisect on the integration confirmed the C2 merge `6386e36c9` introduced the SEM358 (wave-8 (3)). Find
the predicate (`callerDefaultSource` versus `describesResult` versus the per-part reading) that now reads the
bounded template's consumed path, and repair it in the one predicate; no second predicate.

**Acceptance.** The pin runs 42 in both modes; `relation-completion`, `confref*`, `conformance-caller-default`
and `list-intoiter-next` corpus unchanged; matrix `closeout-b` 32/32 (the `sf-container-pull` case is L-5's).
**Evidence.** E-A. **Stop.** The repair would read an unstated slot as independence, or needs a new atom.

### L-5: merge C3 `191cbf712` after its recheck
Owner: integration writer; depends on the reviewer rev-c3-3 resuming its stopped recheck (CO-R165 option P: per-part
`BackedBy` completion from flow, per-template whole-result fallback, cross-check as backstop). **Acceptance.** The
described-exit pair `described-exit-beside-callable-result-generic-{valid,escape}` and matrix
`sf-container-pull-callable-valid` green both library modes; `SummaryProductionTests` and `relation-completion`
unchanged; closeout-c3 12/12. **Stop.** The recheck finds a P1. **Size** S (merge) + M (review).

### L-6: merge C4b `693184606` after rev-c4b-2 r2, with its owed re-pin
Owner: integration writer. C4b's five P3 fixes plus the wave-8 ceiling item (CO-R162) are rechecked by rev-c4b-2
(resume with order `rev-c4b-2-1-002.md`); C4b owes the `SummaryProductionTests` exhausted-component re-pin (row 25
bisect `cca1b458f`) and a REPAIR-versus-re-pin verdict. **Acceptance.** C4b corpus and matrix `c4b` both modes;
`SummaryProductionTests` green with the verdict recorded. **Size** S + M.

### L-7: C11's finished items
Owner: C11's area writer, then the integration writer. Items on `c11-002` `56d0e9862` and C11-8/9 WIP: the
chain-view REPAIR (`4d0ef3b4a`), the bp-r193 thread-join and ThreadHandle MIR062 (wave-8 reds, regressions of the
C11 merge at `896a9d814`), `g10-rr11` false SEM351, receiver ordering (CO-R162), rev-c11-4's T1/T2 pins, the
Replace-exchange template-part MIR062 (CO-R146, WIP `2e49f7a53`), the c1-f4 unsafe-twin experiment (CO-R160 b).
**Rule.** Only FIXED, reviewed items merge; WIP that cannot be finished in two writer rounds is carried to
RESIDUALS R-8 with its head. **Acceptance.** Each item's regression (failed before) and twin; the wave-8 C11 reds
green; `ProjectionFormatTests` stated-bit sighting checked. **Review.** rev-c11-4 recheck. **Size** M-L.

### L-8: C12 as a Shadow/Paranoid station
Owner: C12's writer. Finish step 3 (the nine untriaged Std shadow alarms, Sync 6 and Thread 3): each closed as a
verifier precision rule with a pin or as a true inference defect (then BLOCKED, census row, fixed by its owner);
fill the matrix's "TO FILL" sections (final counts, the d01-d07/d12-d14/m6 witness run). **Rule.** Merge only as
the Production-skipped `SemanticGeneric-result-contracts` station (no Production, no mirWork claim); steps 2, 4 and
5 (seeded suite, forwarding axis, Production) are VERIFIERS X-2. If the alarms are not zero after two rounds,
carry the whole member to X-2 with the head recorded. **Acceptance.** Zero untriaged alarms over corpus, matrix
store, Std and dogfood in Shadow; `ResultContractVerifierTests` green; the unseeded #15 fire reproduced. **Size** M.

### L-9: C78 phase 3 is not merged
Owner: integration writer. The branch `23701a3e0` is WIP, unbuilt, and accepts `u-z1` (wrong code) mid-flight;
its merged part (#9 fix `c4f8f3d06`, the CodegenReady divergence CO-R99) stays. The CompilerCli REPAIR `fba1fa4b5` is
NOT on the integration (re-check R2 F3: `git merge-base --is-ancestor fba1fa4b5 c02c84907` is false; the `when
isElementStep first` guard is still there and the `CompilerCliTests` embedded-path red of wave 8 stands): apply it as
its own commit (complete the or-pattern match without a guard; fallthrough behavior exactly as today) and rerun
`CompilerCliTests`.
Record the carry to RESIDUALS R-2: head, the `.buk/c78/p12` probe set (11/13 cells), the design
`c78-phase3.md`, the one-walk agreement test requirement. Confirm `internal-error/nested-token-store-codegenready-divergence`'s
state. **Size** S.

### L-10: census rows for #16-#22 and the census step of every merge
Owner: integration writer. No census row exists for #16-#22 (keys proposed in C1's matrix
`members/c1-matrix.md:109-143`: `soundness/iterator-token-element-write-escapes`, `splitat-element-write-escapes`,
`disjoint-token-element-write-escapes`, `token-write-call-inference-flow`, `element-roots-single-store`,
`element-roots-aggregate-token-parts`, `element-roots-call-result-relations`). Add them by script
(`merge-census.py`) with the pins as case references and the twins as unsafe twins; close by executed anchors
after L-1. Run the ledger in both modes after every census step (102/102 plus the new rows). **Size** S.

### L-11: the landing checklist
Owner: integration writer. (a) The single BP-R150 golden re-capture: 466 parent goldens + the wave-8 46, every
move classified by the classifier (decided-delta classes); no re-capture of a golden whose move is unexplained.
(b) The two FactProducerGate ratchets: `MirBorrow.collectBoundaryLoans` (154 lines, ceiling 150: extract one
helper as a pure move) and `BorrowIssue.inferredCallContract`'s new `| _ -> None` arm (an exhaustive match, or an
allowlist entry with a `closed:` reason that holds). (c) `ContractScheduleTests` work counts re-pinned once, with
digest and states unchanged. (d) `roadmap/borrow-final-plan.md` and `roadmap/slices/BORROW-PRECISION-001.md`
updated (landed state) and the census re-pinned by its owning script, ledger as evidence. (e) The dated record
header: "code landed; gates open; BORROW-FOUNDATION-001 QUALIFY closes them". (f) Decision-log rows owed by
members present on the integration (CONFREF1-U, BA16b, TEMPLATE-PART1, CLOSEOUT-C6-RETENTION1, PARITY-CEIL3 if
C10b's ceiling change merged). (g) `format`, `check`, `git diff --check` on `gates/batch-{1,2,3}.md`, the ledger in
a clean checkout. (h) E13 timing in a QUIET window (CO-R61) or carried to QUALIFY Q-4 with a record. (i) The `BorrowParitySampleTests`
ceiling: the sample grew past `SampleCeiling = 240` with the merged members' cases (wave-8 red (8)); raise it to the
measured count rounded to 20 with decision row PARITY-CEIL3 (C10b-3's order, CO-R166) when the parity run grows by at
most about two minutes, else QUESTION. **Size** L.

### L-12: the pre-check
Owner: integration writer, one authorized run (orchestration Phase 4): full suite under shadow-assert (counted
TRX), the full borrow-matrix snapshot against main `3cf422e1c` with every move attributed and every standing
non-ok class listed (CO-R26), the T5.5 soak budget, BP-R156 parity, the census re-triage with anchors on the
candidate, `harness-test`. Recorded in the integration README's pre-check section. **Size** M (compute: about 2.5
to 3 hours in a quiet window).

### L-13: final Tier C review, S3 and landing
Three distinct surfaces (Opus 5.5 `buk-reviewer`, xhigh): (1) soundness of the merged borrow code (C1, C2, C6,
C11, FIX-1 deltas against the contract's §2 rules); (2) diagnostics and ergonomics (C9, C4, the SEM texts, the
`buk-source-ergonomics` lens); (3) integration, harness and trust (C10b, projection-22, census and goldens,
`.bki` bits). `review.json` by `make_review_json.py`; `grants`, then `validate -Profile stdlib-core` (the one locked
full rebuild); `land -Rebase -Receipt`. Budget note: the coordinator checks usage before the review batch and
keeps the final-review share (CO-R169). **Size** L (review) + S3 compute.

### L-14: carry records
Every unlanded item, with its branch head, probe set and design note, into the
[absorption ledger](../assessments/borrow-audit-2026-10/absorption-ledger.md)'s disposition column and into the
CLOSEOUT-002 spec's status ("landed as BORROW-FOUNDATION-001 Stage 0; carried rows named"); the carried `.buk/trash`
gate pins recorded. **Size** S.

## Done when

Origin/main carries the integration with L-1..L-11 complete, L-12 recorded, L-13 clear and the receipt admitted;
every W4 witness program is rejected on main (the 41 programs of `probes/W4` natively and under the oracle) with
every valid twin at 42; the ledger is green in both modes; the carry records exist.

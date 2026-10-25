# 10. Diagnosis: why the borrow checker keeps producing the same class of defect

Written 2026-10-25 by the lead auditor from the Phase-1 findings (`findings/w2-architecture.md`,
`w3-fact-ownership.md`, `w4-defects.md` + `defects.csv`, `w5-testing.md` + `w5-defects-coverage.md`,
`w6-process.md`, `w7-catalog.md` + the two CSVs; `w1-semantics.md` is folded in where marked [W1]). Trees:
main `3cf422e1c`, `[int]` `c02c84907`, `[c1]` `11692067a`, `[c12]` `53972e580`. "run" = executed in this audit
(W2/W3/W4/W5 probes, 246 compilations for W4 alone); "read" = from code or records.

## Summary (five lines)

1. All 22 CLOSEOUT-002 soundness defects are on origin/main today (run, 41 witnesses x 3 trees x 2 modes); the
   integration fixes #1-#15 and still accepts #16-#22, whose fixes sit only on C1's branch, itself based on main.
2. The structural cause behind the latest class is that borrow *questions* have no owner: of 14 questions the
   checker asks, 2 have one producer, 5 have two, 7 have three or more (read, W3); the inference layer and the loan
   layer answer "which storage does this value view" with different models at fsproj slots 27 and 28. By mechanism
   (W4) 6 of the 22 defects are two producers disagreeing; by the counterfactual "one owner would have prevented
   it" (W3) 10 of 22; #15 was hidden because every verifier re-ran the producer.
3. The largest class by mechanism (8 of 22) is a single producer's hand-written list of IR forms missing the next
   form: rules are enumerations, not provenance rules over one catalog; 88 functions enumerate operator names and 6
   of them consult the one classifier; eight hand lists differ from it by 1-22 operations each; 314 allowlist
   entries (432 arms) are fail-open by their authors' labels; the gate counts arms, never owners. A further 7 of 22
   are facts no producer carried, and 1 is a phase-order bug.
4. The third cause is that no test layer *produces* programs over the escape lattice (backing x view producer x
   multiplicity x holder x route x exit x contract state): the generated matrix enumerates loan overlap in one
   frame; every one of the 22 was found by a human-written adversarial probe (writer 11, reviewer 11, tests 0).
5. The fourth cause is that no verifier is independent of inference (every re-derivation re-runs
   `MirRelationInference`; no verify mode can disagree by construction), so a producer gap is self-consistent in
   Production, Shadow and Paranoid; MIR090 (C12), the first independent model, is Shadow-only and does not yet
   model token writes into viewed storage.

The process amplified all four: the one hard member was fixed route by route for six review rounds (each fix a
wider list), rotations and quota-driven mode switches consumed the sprint, and 466 known golden reds made every
wave run a bisecting exercise. None of the 22 was caused by a merge; none was caused by Std.

## 1. Root causes, ranked

Ranking is by the number of the 22 defects each cause explains or would have prevented, then by how directly it
blocks the stated goal (a checker whose defects are found by gates, not reviewers).

### RC1. Borrow questions have several producers with different models (6 of 22 by mechanism, 10 by the counterfactual criterion; the structure hid #15)

- **Statement.** The checker answers one semantic question in several places, each with its own model of the IR,
  and nothing requires them to agree. Where they disagree, the permissive answer wins at the boundary.
- **Evidence (read, W3 `w3-producers.csv`).** Q1 viewed storage: `MirRelationInference.elementRootOf`
  (local-root map, single-valued, six-operation name list, `MirRelationInference.fs:134-198`) versus
  `BorrowIssue.valueViews` (place-based, part-selecting, call-relation-following, `BorrowIssue.fs:375-530`).
  Q2 caller default: three readings on main (`MirRelationInference.fs:1314,1336`,
  `BorrowRecovery.undescribedBacking:1983`, `BorrowExports.callerDefaultBacks:480`), one on [int] (CO-R78/R143).
  Q3 call writes: one private rule in the loan check, inference blind (CO-R171). Q4 take retention: three
  hand-maintained disposition copies plus, on [int], a binder producer and a MIR re-derivation whose first
  disagreement is the live MIR057 internal error (CO-R173; two witnesses run). Q8 places: `BorrowPlaces` plus
  three private walks (`MirRelationInference.fs:1449`, `MirFlowVerification.fs:402`, `[c12] MirResultOrigins.fs:404`).
  Q9 type-carry predicates: five or more, one name (`canCarryBorrow`) bound to two meanings. Q10 partition children:
  classified once in `MirModel`, named in four lists beside it, consulted by neither viewed-storage reader on main
  (W7 §3.2: `valueViews` roots no partition half either, `BorrowIssue.fs:498-499`).
- **Defects explained.** By mechanism (W4): #16, #17, #18, #20, #21, #22 (6; #17 and #18 lacked the arm on both
  sides, so one owner alone would not have prevented them: RC2's pattern inside RC1's structure). By the
  counterfactual criterion (W3 class A, one owner would have prevented it): #2, #7, #8, #12, #14, #16, #19, #20,
  #21, #22 (10); agreed by both criteria: #16, #20, #21, #22. #15 (`Owned` published over a borrowing body) was
  hidden because every verifier re-ran the producer (RC4); its cause was a missing projection arm (RC2). The two
  criteria are kept apart because the re-check (R1 F2) found the first draft's mixed count of 13 double-counted.
- **Run evidence.** `PutS`'s contract on main names only `z` (`SharedBorrow/BackedBy(result,[param 1])`) while the
  body writes `x` through a token into the returned array; C1 names `x` and `z`; the a01/a02 twins get one contract
  on main and differ on the first C1 head, the signature of a last-store-wins map (W3 Q1, `probes/W3`).
- **Why it survived the programme.** BORROW-OWNERS-001..007 unified the four duplications the September audit
  named and stopped at the inference boundary: the module map still lists "MirRelationInference and
  MirFlowVerification using BorrowPlaces instead of their own place walks" as deferred for fsproj order
  (`compiler/borrow-solver.md:196-200`), a reason that is stale on main (`BorrowPlaces` is slot 17,
  `MirRelationInference` slot 27, and the latter already calls `BorrowPlaces` at 10 sites, W2); the real order
  obstacle is only `BorrowIssue` (28) after `MirRelationInference` (27); the size gate covers `Borrow*` and `MirBorrow` only, so `inferFrom`
  (2,398 lines) is allowlisted oversized; the final plan's disposition matrix tracks no ownership item; new facts
  (element roots, token writes, caller default) were then added on both sides of the P3/P6 seam by different
  members, each ruling (CO-R78, CO-R164, CO-R171, CO-R174) reactive to a reviewer's witness (W3 history, W6 D3).

### RC2. Rules are shape lists over IR forms, not provenance rules over one catalog (8 of 22 by mechanism, the largest class)

- **Statement.** A borrow rule is written as "these operations do X", with a `| _ ->` default for the rest, instead
  of "a value derived by an operation with loan semantics L views what its operand views". The next operation
  nobody listed is the next defect.
- **Evidence (read, W7).** 117 operator cases are classified once and exhaustively by
  `MirOperation.valueClassification` (`MirModel.fs:1530`), but 88 functions enumerate operator names and only 6
  consult it; eight hand lists differ from the classifier by 1-22 operations (`TransparentBorrow` +7,
  `storageView` -11, `derivedMode` -4, main `elementRootOf` -20 including `SplitAt`, `GetDisjointMut`, `Next`,
  `mutablePlace` -4, `elementStorageCore` -22, `valueViews` override arms, `compilerKnownLoanSource`); the
  classifier itself lacks the columns the lists encode (element effect, stores, consumption, hand-back, result
  views, origin transparency) and does not see terminator operations (`MirSmallListSet/Add`, `MirListReserve`,
  `MirBoxCreate`, `MirCheckedBinary`). The FactProducerGate allowlist carries 533 catch-all entries, 314 open by
  the authors' own labels (432 open arms when counted per arm, W3), identical on main and [int] after 30 merges (W2 B3.1); the two `absent` arms of
  `elementRootOf/elementRoots` (`FactProducerGateAllowlist.fs:216,223`) are the #16/#20/#21 hole and passed the gate
  on the ratchet (W5 §5).
- **Defects explained.** Single producer, missing arm: #2, #4, #7, #9, #12, #13, #14, #15 (W4 class a, 8); and the
  scanner class's six rounds were six wider lists (W4 §3.6).
- **Recurrence of programme-era classes.** RR-08 (`compilerKnownLoan` lacked `MirMutableSpanSplitAt`, fixed
  September) recurred as #17 (`elementRootOf` lacked it); H-07 (empty access summary read as no access) recurred as
  #19; nine of 22 are a known class in a new route or a second producer (W4 §3.4). BP-R236 names the rule and
  nothing enforces it (W6 D3).

### RC3. No layer produces programs over the escape lattice (explains 0 catches of 22)

- **Statement.** The only generators enumerate loan overlap in one frame; every other layer judges a program a
  human wrote. Defects whose symptom is an escaping or understated fact at a boundary are outside the enumerated
  fragment by construction.
- **Evidence (read + run, W5).** `tools/generate-borrow-matrix.ps1:15-27,238-249`: C14 x K15 x W13 x X7 x U2 x B5
  = 191,100 rows whose verdict is loan overlap on one frame-local field (`b.Bytes`); no exit, backing, view
  producer, multiplicity or contract-state axis; the `borrow-program` fuzz target reuses the dimensions. The 22
  needed backing x producer x multiplicity x holder x route x exit x contract state (W5 C3 table). Finder counts:
  writer 11, reviewer 11, test layer / generator / fuzz / S3 / verifier 0 (W4 `defects.csv`); wave 8's 580 reds
  held 0 wrong code. The two systematic devices that worked, BP-R233 probe-set reruns and a01/a02 twin asymmetry,
  live in reviewer practice, not the harness. The expected verdict of a cell is acceptance, never a contract: a
  run that exits 42 with an understated contract is counted as a pass, so `wrong-contract` is not a class today.
- **Oracle blindness compounds it (run).** Heap oracle: 11 of 22 visible, 3 crashes, 4 stack-silent (#16, #17,
  #20, #21), 4 value-only; C10b's stack oracle on [int] makes #16/#17 visible (219 = 0xDB) and leaves #20/#21
  silent (W4 §1). Oracles judge programs; the missing layer is the producer of programs.
- **Why it survived.** The September audit designed the SplitAtMut/GetDisjointMut/iterator-item x element-write x
  helper/.bki cells (§6.1); the built generator "cannot express a field or element store" (re-review row :182,
  still open); the "seven nightly runs" exit criterion depended on NIGHTLY-001, never built (W6 D3).

### RC4. No verifier is independent of inference; verify modes cannot disagree by construction (hid #15; let #16-#22 pass every mode)

- **Statement.** The P6 "Verified equals re-derived" check (MIR062) and the Production-side result check both call
  `MirRelationInference`; Shadow and Paranoid rerun post-SemanticGeneric transforms, not a second borrow model.
- **Evidence (read + run, W2, W5).** `MirSummaryScheduler.fs:2825-2836`, `BorrowExports.fs:336-339`,
  `MirAdmission.fs:174-178` (VC1-R: re-derivation only under Paranoid/Shadow). Modes agree on wrong code: a00, a01,
  a07, a10, b04 identical in Production, shadow-assert and paranoid on main (run, W5 §4); rev-c1-5 wrote "a mode
  disagreement is not possible by construction". The only independent reconstructions are `MirCallContracts`
  (cleanup/exit/effect), `MirTakeRetention` [int] (binder vs MIR; its first disagreement is the MIR057 ICE) and
  `MirResultOrigins` [c12] (MIR090: fired unseeded on #15; Shadow-only; 9 untriaged Std alarms; token writes into
  viewed storage designed in §2/§6 but not implemented: `[c12] MirResultOrigins.fs:614,779-860` store only into the
  token argument's own place, W5 §6).
- **Consequence.** A producer gap reproduces in its own re-check, so S3 under shadow-assert certifies
  self-consistency, not correctness, for the boundary facts.

### RC5. Phase order: relation inference (P3) runs before access summaries (P5) exist, and P5 has no fixed point (explains #19; forces CO-R172)

- **Evidence (read, W2).** The design's well-foundedness premise "relation inference reads no access summary"
  (`compiler/borrow-solver.md:956-958`) is literally true on main (0 `AccessSummary` references in
  `MirRelationInference`), so P3 never asked whether a call writes through its token argument; #19 is an omission,
  not a catch-all. C1 adds the read and must treat a local callee's missing summary as "writes" (CO-R172, fail
  closed, open REPAIR). P5 as implemented is the binder's mode rule without the design's SCC fixed point
  (`MirSummaryScheduler.fs:1318-1323`), so every Change pass is a write. The design's "P4 passing finalization" does
  not exist (coordinator decision 1; the charter's "P4 inference" is the design's P3).
- **Feasibility note.** A callee-first access phase before relations is cycle-free today because P5 reads modes
  only; it becomes a cycle only if access ever reads relations (W2 B3.3).

### RC6. The semantics are specified at the boundary, not in the body (explains why writers decided by shape)

- **Statement.** The boundary algebra is one text and one module and the code matches it (W1: 14 of 15 boundary
  probes gave the documented verdict). The body side has no normative owner text: `language/borrowing.md:7-9`
  names seven sources of loans in prose and never enumerates the constructs (W1 D-03), so what creates, views,
  stores or hands back a loan is decided per shape by whoever writes the producer.
- **Evidence (W1, W7).** No document states, per MIR operation, what it views, loans, writes, stores, hands back or
  consumes; the pointer family, `MirSpanUtf8View`, `MirStringAsBytes`, `MirRangeIter*`, the scope/callback
  operations and the `Discharge*`/`Release` family have no owner-doc paragraph at all (W7 §2). No sentence in
  `language/*.md` states the soundness promise; W1 assembles it from five documents and the plan (D-13). Two
  atoms (`RetainedUntil`, `GenerationBound`) are dead vocabulary and two (`NoSuspendWhileLive`, stated only;
  `CrossingRequirement`, type-derived) are never body-inferred (no producer; a stated `generation_bound` is accepted vacuously, run p18, D-09); the
  `.ExclusivePartition` preset is admitted without the proof `iteration.md:70-74` demands (run p19h/p19i, D-10).
  W1 lists 25 discrepancies: 6 doc-versus-code, 5 doc-versus-doc, the rest gaps and bookkeeping; the ledger row
  `lang.borrow-core = validated` overstates the state (D-05). The sprint changed `language/borrowing.md` 52 times
  and the decision log 345 times since 2026-09-24, logged 26 QUESTIONs, and left 6 decision ids that exist only on
  branches (W1 H3). BP-R236 ("provenance invariants, not shape lists") is dated 2026-10-21 and post-dates most of
  the standing lists.
- **H3 verdict (W1): partial.** Refuted for the boundary algebra (readers agree; reviewer "disagreement" across 37
  reports is never reviewer-versus-spec). Confirmed for in-body construct semantics: three shape-based rules each
  left a use-after-free before a provenance rule was written (BP-R236's own record), and CO-R164/CO-R174 had to
  rule what a normative construct table would have stated.
- **H4 verdict (W1): partial.** Confirmed for over-conservative: the algebra grew by five atoms or readings in
  four weeks (BA1, BA8, CRS1, FN2, FR1), three more are designed on branches, and nine named expressiveness limits
  each reject a sound program fail-closed (no fact may name a `func take` environment; retention names whole
  inputs only; no element path in contracts; deferred templates reject precompiled consumers; ...). Refuted for
  fail-open as a consequence of the algebra: every fail-open defect came from body-side scanners or a missing
  access read, and the one algebra-level unsoundness found is D-10.

### RC7. The process fixed symptoms route by route and measured nothing structural (amplifier)

- **Evidence (read, W6).** The C1 loop: 6 reports, 6 blocked, 0 clear, 11 P1 headings, 8 writer generations;
  "not a name list" ruled at round 4 (CO-R164), unification at round 5 (CO-R174-176). 31 ROTATED, 10 CHECKPOINT,
  8 kills, 47 handoffs, >= 14 mid-order compactions, four rotation-limit changes in 32 h; five sessions and four
  quota-driven mode switches; 466 known golden reds in every wave run (66-80 min each), 113 reds hand-bisected in
  wave 8; CO-INT 19.5% of ended Muse writer hours. The end-of-merges table is empty and the pre-check never ran.
  The reviews that cost the most were the only effective defect finder (26 of 30 P1 headings from Claude xhigh
  reviewers). No gate ever tested "two producers for one question".

## 2. Hypotheses

| # | Hypothesis | Verdict | Evidence (workstream) |
| --- | --- | --- | --- |
| H1 | Several analyses answer one question with different models; dominant defect source | **Partial.** The largest class by the counterfactual criterion (10 of 22 one owner would have prevented, W3), the second by mechanism (6 of 22, behind the 8 missing-arm defects, W4); agreed by both: #16, #20, #21, #22; 12 of 14 questions have 2+ producers; the re-check (R1 F2, F8) corrected the first draft's mixed count | W3 (table, run probes), W4 (class counts), W2 (slot 27/28) |
| H2 | Rules are shape lists, not provenance invariants (against BP-R236) | **Confirmed on main; partially repaired on C1.** 88 enumerating functions, 6 consult the classifier; 8 lists differ by 1-22 ops; C1's `elementWriteSources` is classifier-driven and fail-closed, three lists untouched | W7 §3, W3 H2 |
| H3 | Semantics underspecified; writers decide locally, reviewers disagree | **Partial.** Refuted for the boundary algebra (one text, one module, 14/15 probes agree, no reviewer-vs-spec dispute in 37 reports); confirmed for in-body construct semantics (no normative construct table, D-03; shape rules until BP-R236/CO-R164/CO-R174) | W1 (run p04-p20), W7 §2 |
| H4 | Boundary summaries cannot express needed facts, forcing fail-open or over-conservative workarounds | **Partial.** Confirmed for over-conservative (five atoms added in four weeks, nine named fail-closed limits, the carried NEW rows); refuted for fail-open (every fail-open defect came from body-side scanners or a missing access read, never from an atom that could not say something; the one algebra-level hole is D-10) | W1 H4, W3 Q6/Q11, W4 §2.5 |
| H5 | Phase ordering (P3 before P5, verify-once) forces approximations | **Confirmed for P3/P5** (#19, CO-R172); verify-once is an assurance gap (H9), not an approximation | W2 |
| H6 | Testing finds defects only adversarially; nothing enumerates routes | **Confirmed.** 0 of 22 by any layer; the lattice has no exit/backing/producer/multiplicity/contract axis; nuance: the matrix did find September's overlap holes inside its fragment | W5, W4 |
| H7 | Parallel members on the same files cause merge-interaction defects | **Partial.** Refuted for the 22 (all on main); confirmed for 2 internal errors (NextOf MIR062, MIR057), several false rejections and 113 hand-bisected reds; the deeper cost is C1's #16-#22 fixes sitting on a main-based branch that must re-merge across C2's and FIX-1's rewrites | W4, W6 |
| H8 | File size and complexity hide coverage gaps | **Confirmed as a condition, not a cause.** `inferFrom` 2,398 lines allowlisted; duplicates 1,200-2,300 lines apart in one file and across files; the gate measures length and arms, not duplication | W2, W7 |
| H9 | Verify modes and VC1 single-pass assumptions hide disagreements | **Refuted literally, confirmed narrowly.** Modes cannot disagree because there is one model; real disagreements (wc-b5, r22) were found only by reviewers setting `BUK_VERIFY`; ModeParity pins 53 cases | W2, W5 (run) |
| H10 | Process costs more than engineering | **Partial.** Overhead large and quota-driven; the main cost (reviews) was the only effective finder; Claude tokens unrecorded so the ratio is uncomputable | W6 |
| H11 | Std stand-ins feed false requirements | **Refuted for soundness, partial for load.** 10 of 673 census rows name Std, one owned by the rewrite; C12's Std alarms were verifier precision gaps; Std rebuilds drive golden noise | W6 |
| H12a (own) | Fail-closed internal errors mask wrong code | **Confirmed.** Two ICE fixes exposed wrong code beneath (r22; `gates-c1-i01` runs 103 on C1 once the MIR062 is gone, D-03) | W4 §1, §3.3 |
| H12b (own) | The loan check hides the inference gap from direct-form pins | **Confirmed.** The loan check rejects the direct form, so a pin of the direct form passes while the helper/contract route escapes (W4 §3.5 class c) | W4 |

## 3. The defect taxonomy and what makes each class impossible or immediately detected

| Class (W4) | Count | Mechanism | Artefact or gate that removes recurrence | Where in the plan |
| --- | --- | --- | --- | --- |
| Two producers disagree | 6 by mechanism (10 by the counterfactual criterion) | two models of one question | one owner module per catalogued judgment placed before every reader in the fsproj; the one-owner architecture test; the escape family with value twins and the `wrong-contract` judge as the detector (MIR090 reads the same shared map, so it is not the detector for this class: re-check R2 F2/F14) | 12 §2 layers 1-2, §3 D-ARCH-1/2/7; VIEWED-STORAGE, GATES A-1, GENERATOR |
| Single producer, missing arm | 8 | hand list over IR forms | the operation catalog as the only source of per-operation borrow behavior, exhaustive by F# match in one place; a gate forbidding operator-name arms outside `MirModel`/the catalog; the eight lists deleted with set-difference evidence | contract §2, 12 §3 D-ARCH-4; CATALOG K-1..K-4 |
| Missing fact | 7 | no fact carried the information | the contract's fact vocabulary (11 §1) with the semantics-change checklist (11 §6): a construct enters the generator lattice and the catalog before the checker; the carried NEW rows (callable environment facts, EB at the boundary) become facts, not fail-closed refusals | contract §1, §7; CONTRACT C-1/C-2, RESIDUALS R-1/R-5 |
| Not enumerated by any test layer | 22 | overlap-only generator | the spec-derived `escape` family with contract-derived expected verdicts and a `wrong-contract` judge; value twins; forwarding-chain and callable-contract families; S3 sample | 13 §2-3; GENERATOR G-1..G-6 |
| Oracle-blind frame-local stale read | 4 | heap-only oracle | value-discriminating cells in every generated program; the stack oracle as an S3 build for cross-frame cells | 13 §2; GENERATOR G-4 |
| Internal error masking wrong code | 2 | fail-closed verifier in front of a gap | every ICE pin gets a valid run twin in the generator; MIR090 covers the sink | 13; GENERATOR G-6, VERIFIERS X-4 |
| Phase-order approximation | 1 (+1 REPAIR) | P3 before P5 | callee-first access phase before relations (D-ARCH-5) | 12 §3; PROVENANCE P-1 |
| Merge interaction (ICE/false rejection) | 2 + several | parallel edits of one owner file | one owner module per mechanism and one writer per module per wave | 14 §2 |

## 4. What this means for the §5 decision (summary; the full argument is in the plan)

- The integration carries the fixes for 15 of the 22 main wrong-code defects and 11 internal errors (run); it
  still accepts #16-#22, whose fixes exist only on C1 (main-based; re-merge across C2/FIX-1 rewrites needed).
  Landing it, with C1 merged and the MIR057/SEM358 interactions fixed, is the fastest path to a main with no
  known wrong code. Its landing checklist is entirely open (end-of-merges table empty, pre-check never run).
- The architecture work (one owner per question, catalog, generator, independent verifier, splits) is weeks, not
  days, and must be built against the integration's code. Doing it inside the integration branch delays the
  landing of reviewed soundness fixes by those weeks and keeps a 1,300-file divergence alive.
- Therefore: land the integration as a stabilization step (CLOSEOUT-002's closing landing), then a new sprint that
  builds the foundation first and implements the carried NEW rows on it (decision (b); the owner's CO-R176
  "unification in-sprint" is honored as the first code member of the new sprint, built against the generator that
  makes it verifiable, with the reasoning recorded as a proposed decision row).

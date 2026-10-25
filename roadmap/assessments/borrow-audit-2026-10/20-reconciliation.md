# 20. Reconciliation of the adversarial re-check

Two independent reviewers on Fable 5.1 at high effort, not Opus 5.5: when the plan was complete the shared
all-models weekly limit stood at 96% against the audit prompt's 98% stop (83% at the start; the seven Fable
workstreams also drew on it), so the fallback fixed in `00-orientation.md` applied and is recorded here as the
deviation. The two surfaces combine the prompt's four (R1 = O1 semantics + O3 diagnosis; R2 = O2 architecture + O4
executability). Reports verbatim: [R1](opus-recheck/R1-semantics-diagnosis.md), [R2](opus-recheck/R2-architecture-plan.md).
Both reviewers blocked on sentence- or card-level findings and both state the direction holds; every finding is
disposed below. Recommended before merge: one Opus 5.5 xhigh re-check of the contract and the plan after the
weekly reset (2026-10-27 20:00 UTC), posted on the PR.

## R1 (semantics and diagnosis): 2 P1, 6 P2, 6 P3

| Finding | Disposition | Where |
| --- | --- | --- |
| F1 P1: R3 classed the mutable-span iterator's `Next` as a partition; the catalog and `iteration.md` say exclusive loan; two items live across a second `Next` run 42 on every tree (probe r3) | **accepted, changed.** R3 now covers `SplitAtMut`/`GetDisjointMut` only and states `Next`'s classification; new discrepancy D-27 (owner item) and proposed row CONTRACT-6 (compiler-owned partition in the catalog, documented beside CONTRACT-4, replaced by the partition proof) | contract §2 R3, §8; decision log CONTRACT-6; CONTRACT C-1 |
| F2 P1: the class counts mixed criteria and summed to 27 | **accepted, changed.** The headline is W4's mechanism partition (8 missing arm, 7 missing fact, 6 two producers, 1 phase order = 22) with W3's counterfactual count (10) stated separately; RC1/RC2 headings and "defects explained", the §3 table, the README, the contract §0, the decision-log section and the final report all corrected | diagnosis §Summary, RC1, RC2, §2 H1, §3; README; contract §0 |
| F3 P2: `ExclusiveBorrow` sources listed "writable Take transfers" | **accepted, changed** (admitted sources are Change inputs and Look write tokens; a Take transfer makes the EL1 path backed-only) | contract §1.1 |
| F4 P2: `NoSuspendWhileLive` called type-derived; "four atoms dead" | **accepted, changed** (stated only, never inferred; the `await` check consumes `NoSuspendRequired`; two atoms dead, two never body-inferred) | contract §1.1; CONTRACT-2 row; diagnosis RC6 |
| F5 P2: one `preserves_place` bit cannot replace three different sets; existing record fields omitted; operand-type authority | **accepted, changed** (columns `origin_transparency` and `operand_authority` added; the existing fields `Loan.HasBacking/ResultPath`, `ExclusiveUse`, `Backing.PreservePayloadDependencies`, `ReceiverChange`, `PreservesPlace` named as staying; each set difference decided in K-3, never folded) | contract §5 |
| F6 P2: FFI "results borrow nothing" is a trust default against BA1, unstated as such | **accepted, changed** (R14 names it a trust assumption; D-28; §4 trust list) | contract §2 R14, §4, §8 |
| F7 P2: D-22 is an owner item (narrows OD2b); D-10/CONTRACT-4 must say what `Mut()` is today | **accepted, changed** (D-22 marked owner; D-27/CONTRACT-6 state today's behavior beside CONTRACT-4) | contract §8 |
| F8 P2: H1 "confirmed as the largest cause" overstates W3's "partial" | **accepted, changed** (H1 partial: largest by the counterfactual criterion, second by mechanism) | diagnosis §2 |
| F9 P3: R9 omits `SharedBorrow` and reads `V(arg)` for backing sources | **accepted, changed** (`storage(arg)` for every lending or backing source, continuing into transfers) | contract §2 R9 |
| F10 P3: rule parentheticals enumerate shapes | **accepted, changed** (R2/R3/R5/R10 now say the catalog's column decides; the examples are marked as today's members) | contract §2 |
| F11 P3: "trusted exactly like a stated one" beside "the bit differs for callers" | **accepted, changed** ("trusted, not read alike") | contract §3 |
| F12 P3: (c) wording; cross-context accesses; authority-grant root | **accepted, changed** | contract §4 |
| F13 P3: 314 versus 432 fail-open counts | **accepted, changed** (314 allowlist entries, 432 arms, stated together wherever the number appears) | README, diagnosis, contract §0, final report |
| F14 P3: four contract states | **accepted, changed** (three in the code type; Provisional scheduler-private) | contract §1.1 |

The reviewer's probes r11 (a reassigned token local, #20 route) and r5 (a tuple holder, #21 route) are two further
routes accepted on main and on the integration and rejected on C1; GENERATOR G-6 pins them with the audit witnesses.

## R2 (architecture and plan executability): 3 P1, 12 P2, 4 P3

| Finding | Disposition | Where |
| --- | --- | --- |
| F1 P1: wave 2's "disjoint owner files" premise is false (eight cards of two members edit `MirRelationInference.fs`) | **accepted, changed.** Wave 2 split into 2a (VIEWED-STORAGE; VERIFIERS X-2/X-4/X-5 on their own files) and 2b (PROVENANCE; X-1 after P-1; X-3) with an explicit file-ownership table per half | sprint §4, §10 |
| F2 P1: MIR090 cannot detect a seed in the shared viewed-storage map it reads; X-2/G-5 cells unsatisfiable; G13 has no detector for the #16-#22 class | **accepted, changed.** The escape family and the `wrong-contract` judge are the detector for that class; MIR090 detects the forwarding, storage-backing, stated-empty and retention seeds and must stay silent on the map seeds (asserted); G13, D-ARCH-7, the diagnosis §3 row and FOUNDATION-7 state it | sprint §6 G13; VERIFIERS X-2; GENERATOR G-5; 12 §3; diagnosis §3; decision log FOUNDATION-7 |
| F3 P1: two standing wave-8 reds without a Stage-0 executor (`BorrowParitySampleTests` ceiling; the C78 CompilerCli REPAIR `fba1fa4b5` is not on the integration) | **accepted, changed.** L-11 (i) raises the parity ceiling (PARITY-CEIL3); L-9 applies the REPAIR as its own commit; ledger A24/A27 corrected | LANDING L-9, L-11; ledger |
| F4 P2: CONTRACT-2's deletion has no code card | **accepted, changed** (VERIFIERS X-6: the atoms, the stated attributes, the `.bki` decoder as one CO-R98 step, the compiler readers; migration step 5b; CONTRACT C-1 points at it) | VERIFIERS X-6; 12 §4; CONTRACT C-1; sprint §9 |
| F5 P2: V-2 and A-1 name the wrong readers | **accepted, changed** (`BorrowForwarding.fs` and `BorrowAccesses.fs`; the two files added to VIEWED-STORAGE's ownership) | VIEWED-STORAGE V-2; GATES A-1; sprint §4 |
| F6 P2: V-1/V-3 leave design to the writer (tagged result, `payloadTypeAt`/`unboxedType` above the slot, two call-reader shapes) | **accepted, changed** (three items settled by the architect in the design note before V-1: the `Views | DerivedFrom` tag, the helpers moved to `BorrowPlaces`, one `ViewedCallFacts` record, the repoint inputs) | VIEWED-STORAGE V-1 |
| F7 P2: two L-1 cells belong to L-3 | **accepted, changed** (both cells expect MIR057 until L-3; L-3 owns the 42/SEM351 outcomes) | LANDING L-1 |
| F8 P2: rev-c1-1..3 probe sets had no location; G-6 pinned only rev-c1-4/5 | **accepted, changed** (archive paths named; all five sets pinned by G-6; E-B names the locations) | VIEWED-STORAGE V-2; GENERATOR G-6; sprint §5 |
| F9 P2: G-1 needs a design note; the full-family time ignored twins and modes | **accepted, changed** (G-0 design note ruled before G-1; 30,000-60,000 builds, 40-80 minutes in a quiet window; the S3 sample stays bounded) | GENERATOR G-1 |
| F10 P2: wave-2 critical path serial; totals below the sum of rows; budget duty assumption | **accepted, changed** (wave 2a+2b 10-14 days; total 33-48 working days, 7-10 weeks; 3-4 weeklies at 60-80% duty with the measured rate) | sprint §10 |
| F11 P2: Stage 0 under-priced | **accepted, changed** (5-8 working days, 30-45% of a weekly, with the items named) | sprint §10 |
| F12 P2: absorption gaps (A30 lost; R-8 over-absorbing; Q-2 over-absorbing; q14v unnamed) | **accepted, changed** (A30 ruled in X-2 design item 6; R-8 split into R-8a/b/c; Q-0 triage in wave 1 by the architect; R-5 names q14v) | VERIFIERS X-2; RESIDUALS R-5, R-8a-c; QUALIFY Q-2; ledger |
| F13 P2: FOUNDATION-8 silent on the Std readiness slices; the Std plan's §4 not in the change list | **accepted, changed** (the readiness slices that edit borrow owner files start after wave 2b as members under the one-owner gate; Q-3 updates the Std plan's §4; §9 lists it; FOUNDATION-8's row says so) | sprint §6, §9; decision log FOUNDATION-8 |
| F14 P2: D-ARCH-7's residual understated | **accepted, changed** (12 §3 and the sprint §6 state plainly that the viewed-storage class is covered by enumeration plus value twins, not by an independent verifier) | 12 §3; sprint §6; FOUNDATION-7 |
| F15 P2: G14 measured by the syntactic allowlist only | **accepted, changed** (G14 names the allowlist count plus the one-owner gate's denied shapes and the three invisible classes) | sprint §6 |
| F16 P3: line numbers (P-1 `inferAccess`; K-3 wording) | **accepted, changed** for P-1 (:1743 main, :1879 integration); K-3's "partition fallback :493-499" already describes main's `compilerKnownLoan` fallback where a partition result falls to `[]` (W7 §3.2): wording kept, no change | PROVENANCE P-1 |
| F17 P3: L-1 file list; C5 in Depends-on | **accepted, changed** (`BorrowForwarding.fs`, `Pipeline.fs` added; C5's code recorded as merged at row 18, no card) | LANDING |
| F18 P3: D-ARCH-5's description incomplete; "per SCC" unnecessary | **accepted, changed** (access reads modes, token-copy paths, callable types' stated `AccessSummary` and the classifier's `BorrowShape`, never a relation; body-local, so the phase simply runs before P3) | 12 §3; PROVENANCE P-1 |
| F19 P3: wording items | **accepted, changed** where they bind: nine lists (12 §5), the FFI treaty property noted (CONTRACT-2, contract §1.1), G12's executors are cards (G-1..G-4, G-6), G15 admits owner-pending rows, E-B names the library-mode cover; "one viewed-storage map" kept as the name of one function with two call-reader inputs (V-1 says so) | sprint §6, §5; 12 §5; contract; VIEWED-STORAGE V-1 |

Also from R2's Q3: the read-only merge simulation (`git merge-tree f928aa9ce c02c84907 11692067a`: ten files changed
in both, one conflict hunk in `BorrowIssue.fs` at the `callWrites` region) says L-1's stop condition does not fire;
the risk is semantic and L-2 covers it. From Q2: step 3 of the migration is where a verdict could move unseen if V-2
and V-3 landed beside P-2..P-7; the wave split (F1) removes that.

## Delta recheck

Not run: the budget (the all-models weekly at 96% with a 98% stop) does not allow another reviewer pass in this
session. Every change above is a text correction of the kind both reviewers called sentence- or card-level; the
Tier A docs review of the slice (R3) re-reads the corrected documents and this table.

## R3 (the Tier A docs review, round 1): 1 P1, 4 P2, 3 P3, all accepted and changed

F1 (the record and the slice spec still named an Opus 5.5 review): the README's first paragraph, index row and
section heading and the slice's deliverable and acceptance lines now name Fable 5.1 under the recorded fallback and
require the Opus re-check on the PR before merge. F2 (CONTRACT-6 missing from the enumerations): added to G15, the
decision-log preamble, the sprint §8 table and the six headers; the row reordered after CONTRACT-5 (F8). F3
(CONTRACT-2's two summaries): corrected. F4 (the wave split not carried into 14, 12 §6 and the PROVENANCE card):
corrected. F5 (the diagnosis table's stale document and task ids): corrected to the contract sections and card ids.
F6 (#5 and #7 without a named cell): a `Change-callee store` producer value added to the escape family for #5, a
mixed-exit template cell in the forwarding family for #7, stated in 13 §3. F7 (ledger rows still naming R-8):
corrected to R-8a/R-8b. F8 (the live reviewer worktrees as the regression base): the rev-c1-4 and rev-c1-5 probe
sets (1,196 programs) were copied into `F:/Buk/.buk/orchestration/borrow-closeout-002/archive/review-probes/` and the
three cards name that path. Delta recheck: the same reviewer, on the re-frozen identity.

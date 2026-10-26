# W4: defect inventory (B4) and defect archaeology (C2), 2026-10-25

Written by the W4 Fable subagent of the borrow audit. Companion data: `defects.csv` (58 rows: D-01..D-22 the
sprint's main soundness defects, S-01..S-08 sprint-introduced soundness defects, IE-01..IE-16 internal errors,
P-01..P-12 programme-era samples) and the executed probe table `probes/W4/results-table.md` (41 programs x 3
trees x 2 modes). Default tree for citations is origin/main `3cf422e1c`; `[int]` = `c02c84907`, `[c1]` =
`11692067a`. Records cited by file name live under `F:/Buk/.buk/orchestration/borrow-closeout-002/`
(`journal.md` by line, `reviews/*.md`, `decisions-summary.md`, `handoff-coordinator-2026-10-25.md`,
`takeover-prompt.md`).

## Summary

1. **All 22 main soundness defects reproduce on main `3cf422e1c` (run).** The W4 probes compiled one witness per
   defect with main's compiler: 19 accepted wrong-code programs (exit 1/7/42/44/47 natively; poison or 221/125
   under the heap oracle for 11 of them, native = oracle for the other 8) and 3 crashes (#3 valid program
   0xC0000374; #8 and #14 0xC0000005). Of the 11 internal-error witnesses, 10 ICE on main (MIR062 x5, MIR061,
   MIR056, MIR032, HIR023, CMP001) and the NextOf one crashes (D-03's class). Table in section 1. The witnesses
   for #1-#15 are the integration's corpus pins (written by the fixing members after the finds), not the
   reviewers' original programs, except #9 (C78's `u-body-plain`) and #16 (rev-c3-2's `m6-for-mut`); #17-#22
   are the reviewers' programs.
2. **The integration `c02c84907` rejects #1-#15 and still accepts #16-#22 (run).** Seven wrong-code programs
   (iterator/SplitAtMut/GetDisjointMut/token-call/multi-root/aggregate/helper-token routes) compile and run on
   the integration exactly as on main. Their fixes exist only on C1 `11692067a`, whose merge-base with the
   integration is C1's own `f928aa9ce`: C1 is based on main, so it carries none of the other members' fixes
   (#3-#9, #11-#15 still reproduce on C1, run) and its MirRelationInference/BorrowIssue edits must be merged
   across C2's and FIX-1's rewrites of the same files (CO-R133 "lane collision").
3. **Who found them:** 11 by writers probing their own class maps on base, 11 by reviewers writing adversarial
   programs (9 in a first round, 2 in a second); **0 by a test layer, a verifier, the oracle alone or the
   integration runs** (`defects.csv` `found_by`; wave 8's 580 reds held 0 wrong code, `[int]`
   `roadmap/assessments/borrow-closeout-002/README.md:57`). The one soundness item a test caught (S-06) was a
   sprint-introduced regression that flipped an existing fail pin (journal.md:163).
4. **Mechanism classes (22):** single-producer-missing-arm 8, missing-fact 7, two-producers-disagree 6 (#16-#22
   minus #19, the inference scanner versus `BorrowIssue.valueViews`), wrong-phase-order 1 (#3). No main defect
   is a merge interaction. Fix kind: 21 invariant repairs, 1 fail-closed (#6).
5. **Convergence: breadth yes, depth no.** 13 defects on day 1 (12 distinct classes), 5 on day 2, 4 on day 3.
   Recurrence share (a find in a class already fixed once in the sprint): day 1 1/13, day 2 4/5, day 3 4/4;
   overall 9/22. The viewed-storage/token-write class alone produced #10, #16, #17, #18, #19, #20, #21, #22 over
   six review rounds in 36 hours, each fix a wider shape list that the next reviewer broke, until CO-R174 made
   it provenance-based, set-valued and fail-closed on C1 (its recheck was not run at `11692067a`; unverified).
   Seven of the 22 recur programme-era classes (section 3.4).
6. **Oracle blindness (run, main's witnesses):** 11 oracle-visible, 3 crashes, 4 stack-silent (#16, #17, #20,
   #21: dead-stack reads exit 1 natively and under the heap oracle; #22's a10/a11 routes too) and 4 value-only
   (#5 7/7, #6 7/7, #10 47/47, #15 44/44). On the integration, C10b's stack oracle (`poisonDeadFrames`, dead
   frames hold 0xDB) turns #16 and #17 into 1 versus 219 and leaves #20 and #21 at 1 versus 1 (run).
7. **H6 confirmed, H7 partial** (section 4): testing finds defects only adversarially because nothing enumerates
   routes from the operation catalog or the relation shapes; parallel same-file work caused 2 internal errors,
   several false rejections and 113 bisected reds, but none of the 22 wrong-code acceptances.
8. **Open on the integration today (B4):** #16-#22 (7, fixed only on C1), the C1 REPAIR
   `repair/local-callee-access-in-relation-phase`, the in-sprint `repair/viewed-storage-one-owner` (CO-R176),
   the MIR057 merge interaction (two witnesses: gates-c1-i01 and rev-c1-5's a11, run), C2's bounded-template
   SEM358, C3's `sf-container-pull` SEM358 (fix on C3 `191cbf712`, unmerged), C11's bp-r193/ThreadHandle MIR062
   and g10-rr11, the Replace-exchange MIR062 (C11-8 WIP), C9's IO-1 gap, C12's untriaged Std alarms, plus the 47
   carried NEW rows of the spec and the sprint's new NEW rows (sections 2.3-2.5).

## 1. Executed state of the defects on three trees (run, 2026-10-25)

Command: `probes/W4/run_w4.ps1` -> `probes/probe.ps1` (native, then `-Oracle` = `BUK_RUNTIME_ORACLE=poison-quarantine-v1`
in the probe build). Programs and their sources: `probes/W4/README.md`. Exit `-572662266` = 0xDDDDDDDD + 41 and
`-572662306` = 0xDDDDDDDD + 1 are poisoned reads; 221 and 125 are the oracle's violation exits; "run 1" is the
dead frame's `[1; 4]` head byte (a sound compiler must reject).

| # | Program | main native / oracle | int native / oracle | c1 native / oracle | Fix location |
| --- | --- | --- | --- | --- | --- |
| 1 | d01-oa-init-temp | run 42 / poison | SEM329 | SEM329 | int row 2 |
| 2 | d02-elem-moveout | run 42 / poison | SEM329 | SEM329 | int rows 5, 7, 12 |
| 3 | d03-exit-reclaim-valid (valid, expects 42) | crash 0xC0000374 / 0xC0000005 | run 42 | crash | int row 4 (absent on C1) |
| 4 | d04-viewstruct-fieldstore | run 42 / 221 | SEM202 | run 42 / 221 | int row 13 |
| 5 | d05-change-rearrange | run 7 / 7 | SEM202 | run 7 / 7 | int row 13 |
| 6 | d06-callable-env | run 7 / 7 | SEM311 | run 7 / 7 | int row 18 (fail-closed) |
| 7 | d07-mixed-exits | run 42 / poison | SEM329 | run 42 / poison | int row 20 |
| 8 | d08-look-owner-view | crash 0xC0000005 | SEM351 | crash | int row 18 |
| 9 | d09-nested-token, d09b (C78 witness) | run 42 / poison | SEM329 | run 42 / poison | int row 16 |
| 10 | d10-elem-view-change | run 47 / 47 | SEM351 | SEM351 | int row 19 (partial); C1 rest |
| 11 | d11-closure-token-store | run 7 / 221 | SEM351 | run 7 / 221 | int row 18 |
| 12 | d12-described-callable | run 42 / 125 | SEM351 | run 42 / 125 | int row 20 |
| 13 | d13-param-mutator | run 42 / 221 | SEM202 | run 42 / 221 | int row 21 |
| 14 | d14-return-owner-view | crash 0xC0000005 | SEM351 | crash | int rows 17, 24 |
| 15 | d15-forwarded-origin | run 44 / 44 | SEM351 | run 44 / 44 | int row 24 |
| 16 | d16-itermut-m6, d16b | run 1 / 1 | **run 1 / 219**, run 1 / 1 | SEM351 | C1 `64dd4ffab` only |
| 17 | d17-splitat-p01 | run 1 / 1 | **run 1 / 219** | SEM351 | C1 `bced16771` only |
| 18 | d18-disjoint-p02d | run 42 / poison | **run 42 / poison** | SEM329 | C1 `bced16771` only |
| 19 | d19-tokenwrite-call | run 42 / poison | **run 42 / poison** | SEM329 | C1 `bced16771` only |
| 20 | d20 a01, d20b a02 twin | run 1 / 1 | **run 1 / 1** | SEM351 | C1 `11692067a` only |
| 21 | d21 c06, d21b a07 | run 1 / 1 | **run 1 / 1**, SEM202 | SEM351 | C1 `11692067a` only |
| 22 | d22 b04, d22b a11 | run 42 / poison, run 1 | **run 42 / poison**, ICE MIR057 | SEM329, SEM351 | C1 `11692067a` only |
| v | v01 splitat, v03 roots control (valid) | run 42 | run 42 | run 42 | twins hold |
| v | v02 disjoint valid (rev-c1-4 v06) | SEM351 | SEM351 | SEM351 | rejected everywhere (read as not a defect claim) |

Internal errors: ie01 (gates-c1-i01, valid) = MIR062 on main, **MIR057 on int** (IE-13), **run 103 on C1** (a
wrong value: C1 lacks C11's exit-reclaim fix, the pin header says it "needs C11's exit-reclaim fix to run"), so
removing the ICE on C1 exposed D-03's wrong code; ie02 elem-copy, ie04 MIR061, ie05 user-map, ie06 h03, ie08
HIR023, ie09 CMP001, ie10 MIR056, ie11 MIR032 ICE on main and C1, run 42 (ie11: SEM207) on int; ie03 NextOf
crashes on main and C1 (D-03 class) and runs 42 on int; ie07 SmallList remove ICEs on main, 42 on int and C1.

## 2. B4: the open defect and REPAIR inventory

### 2.1 Census counts, main versus integration (`probes/W4/census_count.py`, run)

The census `roadmap/assessments/borrow-baseline-001/census.json` keeps `status` in {open, adjudicated}; a fixed
CLOSEOUT-002 row stays `open` with `mechanism.verdict = REPAIR`, a "Fixed by ..." reason and
`openGaps = [integration-executed-observation]` until the integration observes it (example `[int]` row
`soundness/owned-array-initializer-element-backing`). "Open" therefore does not mean unfixed; the table counts
by id prefix and then reads the verdicts.

| Prefix | main 3cf422e1c (open / adjudicated) | int c02c84907 (open / adjudicated) | C1 11692067a |
| --- | --- | --- | --- |
| soundness | 7 / 15 | 26 / 15 | = main (C1 never edited the census) |
| wrong-code | 0 | 1 / 0 | = main |
| internal-error | 10 / 5 | 18 / 5 | = main |
| false-rejection | 12 / 0 | 25 / 0 | = main |
| precision | 30 / 2 | 34 / 2 | = main |
| residual | 17 / 1 | 24 / 1 | = main |
| verifier-gap | 1 / 0 | 1 / 0 | = main |
| all rows | 673 (555 / 118) | 727 (609 / 118) | 673 |

The integration adds 19 soundness rows and 1 wrong-code row for the sprint (`probes/W4/census-int-rows.txt`):
#1 `owned-array-initializer-element-backing`, #2 `element-move-out-drops-allocation-backing`, #3
`wrong-code/concrete-list-intoiter-next-return-reclaim`, #4 `view-struct-field-store-call-result-loan`, #5
`change-call-field-rearrangement-carrier`, #6 `callable-stated-environment-retention-not-carried`, #7
`template-application-exit-beside-described-exit`, #8 `look-owner-storage-view-escape-through-call`, #9
`nested-token-store-lands-at-outer-referent`, #10 `element-moved-out-view-escapes-into-change-input` (openGaps
`repair-owner-BORROW-CLOSEOUT-002-C1`: the only partially fixed row), #11
`closure-capture-store-not-applied-at-invocation`, #12 `described-exit-beside-callable-result-unbacked`, #13
`param-mutator-store-element-copied-retention`, #14 `borrow-capable-owner-storage-view-escapes-through-return` and
`view-struct-inline-storage-view-escapes-through-helper-return`, #15
`forwarded-call-result-drops-parameter-storage-origin`, and the sprint-introduced S-01/S-02/S-03/S-05
(`partial-move-stale-split-after-reassignment`, `hands-back-carrier-false-discharged`,
`partial-move-loop-restored-split-stale-routing`, `take-helper-moved-out-element-loses-element-backing`). All
carry verdict REPAIR. **Not in any census:** #16-#22; their keys exist only as "proposed census" rows in
`[c1] roadmap/assessments/borrow-closeout-002/members/c1-matrix.md:109-143` (`soundness/iterator-token-element-write-escapes`,
`splitat-element-write-escapes`, `disjoint-token-element-write-escapes`, `token-write-call-inference-flow`,
`element-roots-single-store`, `element-roots-aggregate-token-parts`, `element-roots-call-result-relations`).

The 7 programme-owned soundness rows still `open` on main (`closure-take-capture-scratch-backing`,
`era1-n9-list-token-for-take`, `look-indexed-element-copy-dangling-stack`, `look-indexed-element-store-sink`,
`template-open-field-beside-allocation`, `template-open-item-backing-production`,
`token-aggregate-sibling-allocation-backing`) are rows that "no longer reproduce but lack reviewed twins, pins or
variant executions" (`.buk/orchestration/borrow-programme/final-report.md` "Qualification verdict"); I did not
re-execute them.

### 2.2 Soundness and wrong code, by where the fix is

| State | Defects | Evidence |
| --- | --- | --- |
| On main, unfixed | all 22 | section 1 (run) |
| Fixed on the integration | #1-#9, #11-#15, #10's probed route; S-01..S-05, S-07 | section 1 (run); `[int]` README rows 2-24 |
| Fixed only on C1 `11692067a` | #16-#22, #10's fixed-array and helper-returned routes | section 1 (run); `[c1]` c1-matrix.md:97-143 |
| Open on C1 | REPAIR `repair/local-callee-access-in-relation-phase` (r2 same-package read-only token helper rejected SEM329, CO-R172); `repair/viewed-storage-one-owner` (CO-R175/R176, design `[c1] designs/c1-viewed-storage-unify.md`) | `[c1]` c1-matrix.md:119-143 (read) |
| Open on a branch, never merge | C78 phase 3 stage A accepts u-z1 (S-08) | handoff section 4 (read) |
| Wrong-code exposure to watch | C1 runs ie01 (valid) with exit 103: D-03's wrong code appears once C1's element table removes the MIR062 (run) | section 1 |

### 2.3 Internal errors

| Id | Where it stands | Evidence |
| --- | --- | --- |
| CMP001, HIR023, MIR056, MIR032 (C11, pre-existing) | ICE on main and C1; fixed on int (rows 1, 6) | run (ie08-ie11) |
| MIR062 element family (SmallList IntoIter/Remove/FixedC) | ICE on main; fixed int row 5 (SmallRemove runs 42 on int and C1) | run (ie07) |
| MIR062 element-copy return (CO-R117) | ICE on main and C1; run 42 on int (row 23) | run (ie02) |
| MIR062 user-map view transform (C2) | ICE on main and C1; run 42 on int (row 20) | run (ie05) |
| MIR062 h03 generic callable application (C11 E2) | ICE on main and C1; run 42 on int (row 23) | run (ie06) |
| MIR062 NextOf empty contract (introduced by the C2 merge, bisect `6386e36c9`) | fixed int row 27 (runs 42); the same program crashes on main and C1 (D-03) | run (ie03); README wave-8 (3) |
| MIR061 change-call const-index field store (FIX-1, CO-R52) | ICE on main and C1; run 42 on int (row 13) | run (ie04) |
| MIR062 Replace-exchange template part (CO-R146) | fix in C11-8 WIP `2e49f7a53` on `c11-002`, unmerged | journal.md:506 (read) |
| MIR062 bp-r193 thread-join payload + ThreadHandle (C11 delta, wave 8) | open on int, C11-9 WIP | README wave-8 (4); CO-R162 (read) |
| MIR057 gates-c1-i01 (C6 merge x C1/C11 element facts, CO-R173) | open on int; W4 found a second witness, rev-c1-5's a11-helper-first, ICE MIR057 on int | run (ie01, d22b) |
| MIR057 false alarms class (view-replace taint, 29 corpus) | fixed at MirTakeRetention before C6 merged | journal.md:481 (read) |
| C3 F1 MIR062 narrowed contracts (C3-caused) | fixed, int row 25 | rev-c3-2-r2.md (read) |
| BKI201 generic opaque library Put (base too) | fixed int row 10 | rev-c11-1-r1.md "Elsewhere" (read) |
| `internal-error/nested-token-store-codegenready-divergence` (C78, CO-R99) | open row on int, owner C78 | census (read) |

### 2.4 False rejections and REPAIR rows open today (never carried under CO-R51/R77)

| Owner | Item | Source |
| --- | --- | --- |
| C1 | `repair/local-callee-access-in-relation-phase` (r2); `repair/viewed-storage-one-owner` (in-sprint, CO-R176) | `[c1]` c1-matrix.md:119-143 |
| C2 | `bounded-template-async-consumed` SEM358 (wave-8 (3), bisect `6386e36c9`, still red after row 27); phase 2 NEW rows (opaque-holder, BP-R257e, lr, og2v) paused | README:42, :57; handoff section 4 |
| C3 | `described-exit-beside-callable-result-generic-{valid,escape}` and matrix `sf-container-pull-callable-valid` SEM358 under per-part narrowing (CO-R165 option P); fixed on C3 `191cbf712`, review rev-c3-2 r3 not rerun, unmerged | README:57 (5); handoff section 4 |
| C4b | `SummaryProductionTests` exhausted-component ceiling moved by the one ceiling rule (bisect `cca1b458f`) | README:40 |
| C6 | MIR057 element-of-take (CO-R173); rev-c6-4 doc nit | README:43; handoff |
| C9 | IO-1 REPAIR gap: BA13 panic-free index operations and rule-violation points as operand nodes | README:44 |
| C11 | g10-rr11 false SEM351, chain-view REPAIR (done `4d0ef3b4a` on `c11-002`, unmerged), c1-f4 experiment, receiver ordering (CO-R162), bp-r193/ThreadHandle MIR062 | handoff section 4; CO-R160, CO-R162 |
| C12 | nine untriaged Std shadow alarms (Sync 6, Thread 3) in WIP; `[c12] members/c12.md` claims every class -> 0 but its "Final counts" and "Witness evidence" sections read "TO FILL" | handoff section 4; `[c12]` c12.md:43-48 |
| C78 | phase 3 (class D, C8 z1/z2/z4, vB2, U3) open; branch accepts u-z1 | `[c78]` c78-matrix.md rows C7-D, C8-*, U3 |
| CO-INT | two FactProducerGate ratchets (`MirBorrow.collectBoundaryLoans`, `BorrowIssue.inferredCallContract`), 466-golden BP-R150 re-capture, parity ceiling (CO-R166/PARITY-CEIL3), ContractScheduleTests re-pins, CO-R4 split, census-pinned docs, E13 timing, T5.6 record | handoff section 6 |

### 2.5 Carried NEW precision rows and named limits

The spec's 47 "Census list at landing" rows (`roadmap/slices/BORROW-CLOSEOUT-002.md:232`) are the residual
partition; on the integration 24 `residual/*` rows stay open and 7 new `BORROW phase 2 (carried NEW from
BORROW-CLOSEOUT-002 C1/C2/C4/C5/C6/FIX-1)` rows were added (`probes/W4/census-int.txt`): C1 v70/vF2z EB(C)
separation (CO-R39, EB-SOUNDNESS-COST1), C2 DeferredOpen form (CO-R31), BP-R257e and opaque-holder (CO-R40),
C4 derivation-after-overwrite (CO-R137, a named limit widened to copies and derivations), C5 (b)-(d) callable
retention (CO-R55), C6 Keep3 (CO-R30), ClosureInvoke, F4 carrier arm (CO-R50), FIX-1 q14v
`precision/token-from-span-local-field-read-escape-SEM351`. Member matrices on their own branches (`git show
HEAD:roadmap/assessments/borrow-closeout-002/members/<m>-matrix.md`, read; counts are grep hits on table rows for
`open`, `REPAIR`, `NEW` and `named limit`, not verdict-parsed):

| Member (head) | Table rows | open | REPAIR | NEW | named limit |
| --- | --- | --- | --- | --- | --- |
| C1 (`11692067a`) | 68 | 2 | 8 | 4 | 0 |
| C2 (`84f90d71b`) | 29 | 0 | 9 | 2 | 0 |
| C3 (`191cbf712`) | 5 | 0 | 0 | 0 | 0 |
| C4 (`fc473f3eb`) | 6 | 0 | 0 | 0 | 2 |
| C4b (`693184606`) | 11 | 0 | 1 | 0 | 0 |
| C5 (`50869e1fa`, branch c5-fix-001) | 13 | 3 | 5 | 0 | 2 |
| C6 (`34ba561d0`) | 26 | 0 | 3 | 0 | 0 |
| C78 (`23701a3e0`) | 13 | 4 | 0 | 0 | 0 |
| C9 (`02ac335fa`) | 29 | 0 | 2 | 0 | 0 |
| C10b (`fc3aaa7ef`) | 11 | 0 | 0 | 0 | 3 |
| C11 (`56d0e9862`, c11-002) | 8 | 0 | 0 | 0 | 0 |
| C12 (`53972e580`, `c12.md`) | 17 | 0 | 0 | 0 | 0 |
| FIX-1 (`c27482912`) | 72 | 0 | 8 | 2 | 0 |

Named limits in force (`roadmap/assessments/borrow-qualify-001/README.md:41-56`): heap-only memory-error oracle
(stack escapes judged by exit values); MustDrop-walk exhaustion bound (fail closed); async-carrier probe
coverage (named probes, no generated matrix); parity scope; VC1 trust boundary (Production verifies once at
SemanticGeneric); FN7 signing-key trust; Std-plan readiness facilities outside the programme. Added by the
sprint: C4's derivation-after-overwrite limit (CO-R137); C5 r03 `FirstOf` (c5-matrix.md); C10b's three
(`[c10b] members/c10b-matrix.md:28-36`, read: the stack-lifetime oracle `poisonDeadFrames` fills every escaping
dead stack slot with 0xDB in oracle builds; merged int row 26). Run: on the integration the W4 oracle runs show
D-16/D-17 as "run 1 / 219" (0xDB = 219, the poison byte, so the stack oracle makes these two visible as a value
divergence) and D-20/D-21 as "run 1 / 1" (silent: their dead slot is not in the oracle's escaping set or is
reused, the named limit at c10b-matrix.md:45-47); no `BUK_RUNTIME_ORACLE_VIOLATION_V1` line is printed for
stack poison, only for heap violations (the two such lines in the W4 logs belong to D-11's 221 exits);
FIX-1's "no independent stated-vs-body check exists for inferred contracts" (journal.md:440), which became C12's
MIR090.

## 3. C2: defect archaeology

### 3.1 Numbering

Two numberings exist. The journal numbers finds as they happen ("WRONG CODE ON MAIN #2" at journal.md:84 is
the FirstBox crash; "#3" at :93 is the rev-gates-1 field store; "#4" at :105 the Change-call rearrangement;
"#5" is never used; "#6" at :157 is C5's callable type). The coordinator's consolidated list
(`takeover-prompt.md:90-98`, carried by the handoff and the CO-R rulings for #15-#22) inserts "element
move-out drops allocation backing" as (2) and shifts the journal's #2/#3/#4 to (3)/(4)/(5). This file and
`defects.csv` use the consolidated numbering; the charter's anchors (CO-R21 = #3 FIX-1) are journal numbering.

### 3.2 The 22 main defects (one paragraph each; fields in `defects.csv`)

**#1 OwnedArray initializer elements in temp** (D-01). Writer C1 found it on base while building its class map
(journal.md:71): element backing recovery ignored what an initializer builds; `StorageDestination` covered only
the buffer. Missing fact, fixed as an invariant (EB includes construction arguments and initializer results;
`BorrowCalls.ownerBackingCall`, CO-R12). No test crossed construction route x element allocator x exit; the
soak and matrix generators "miss the two-allocator element" shapes (CO-R16).

**#2 element move-out drops allocation backing** (D-02). Writer C1's class map (journal.md:75); the reviewer then
broke the class map three times in one report (rev-c1-1-r1.md F-1a fixed-array consuming iteration, F-1b
`SmallList.Drain` "class map denies the primitive exists", F-1c initializer whose result is a template
application) and once more in r2 (N-1 `Set` returns the old element unbacked). A single producer
(`BorrowRecovery.recoverAggregate`) lacked arms for primitives that were enumerated by hand; the fix made
`MirModel`'s element table the one owner (CO-R28). Nothing derived test cases from the MIR operation catalog.

**#3 exit reclaim before the returned value is read** (D-03). Writer C1 (journal.md:84): the concrete
`FirstBox(take l)` crashes while the generic twin runs 42. A valid-program crash is wrong code the fail-pin
corpus cannot express; only a run pin finds it, and none existed for the concrete form. Phase-order fix
(`MirTransforms.addReclaims` post-solve with the recorded `ExitSpills` fact, CO-R18/R25), whose first version
left the verify modes disagreeing (rev-c11-1-r1.md F1, IE-16). Still absent on C1 (ie01 runs 103 there).

**#4 view-struct field store loses its loan through a Look call result** (D-04). Reviewer rev-gates-1 r1 F1,
checking the soundness argument of gate batch 1 (rev-gates-1-r1.md:37): FIELD-STORE-LOAN-001 (PR85) kept the
loan on a plain holder place but not when a Look call's result reads the field. The programme's own pins
covered plain holders only.

**#5 Change call rearranges the caller's fields (WC-15)** (D-05). Writer FIX-1 while fixing #4
(journal.md:105). Three review rounds then found the directly-invoked-closure-literal exemption unsound on the
same class: a Change call or token pass inside the literal (rev-fix-1-r1.md F1), an opaque change of a body
local stored back into a capture and a deferred Change inside the literal (rev-fix-1-2-r1.md F1/F2, "base 7
too"). Each fix narrowed an exemption; the class closed only when the exemption became "no opaque root, no
deferred Change" (`bodyChangesCaptures`).

**#6 callable type's stated environment retention** (D-06). Writer C5 (journal.md:157): a stated fact with no
consumer (the creation-site carrier never existed). Closed fail-closed (SEM311/BKI223, CO-R41); the real
mechanism is carried as C5 (b) NEW.

**#7 described exit beside a template-application exit** (D-07). Reviewer rev-c1-1 r2 N-2
(rev-c1-1-r2.md:76), answering CO-R16's open question: `undescribedIndependent` published the application exit
as owned. The mixed-exit cross product was never enumerated; F-1c's fix had patched one consumer. Closed by C2's
one caller-default predicate (CO-R78, int row 20).

**#8 view of a Look-passed owner escapes through a call (store exit)** (D-08). Reviewer rev-c5-1 r1 F4
(rev-c5-1-r1.md:81), outside C5's surface: `View2(arr)` of a Look-passed frame-local `[Span[i32]; 2]` stored
into a Change parameter crashes. Owner kind x escape sink was not an axis anywhere. Closed by C5's
`storesBorrowedResult` storage arm (int row 18); the return-exit sibling is #14.

**#9 store through a nested write token** (D-09). Writer C78-1 (journal.md:264): `BorrowPlaces.placeWith`
dropped the field step through the held MutView, so the retention landed on the outer referent. Nested-token
referents were a carried NEW precision row (C8) whose soundness side had no unsafe twin at depth two. Fixed by
`BorrowIssue.heldTokenPlace` with an unresolvable-step-rejects rule (CO-R66, int row 16); the programme's
`held-token-sibling-part-store` (P-11) was the same family one level up.

**#10 element moved out of a local collection escapes into a Change input** (D-10). Reviewer rev-c1-2 r1 F1
(rev-c1-2-r1.md:52) on main; the next round (rev-c1-3-r1.md:32) found the fixed-array-literal, index-store and
helper-returned-collection routes still open; CO-R128 named the fail-open recovery; the last routes closed on C1
`bced16771`. STORE-ESCAPE1 had been pinned for direct stores only; the route list was hand-written and wrong
twice.

**#11 closure body store through a captured token applied at no invocation** (D-11). Writer C4b-1
(journal.md:273-274); rev-c5-1 r2 F1 found two holes (token held in a captured struct, copied owner capture).
No model of closure-invocation effects existed (cf. programme H-08, BP-R271). The C4b witness exits 3 natively
and under the oracle (value-only); the corpus pin W4 ran is oracle-visible (221).

**#12 described result beside an invoked callable's part** (D-12). Writer C2-3 during its phase-2
re-verification (journal.md:278); rev-c2-1 r1 F1 found the callable route of #7 still open after the first fix.
Root: BA11 misread as excluding callable arguments from caller-default sources (CO-R72 -> CO-R78).

**#13 parameter filled through a mutator, elements copied into another Change parameter** (D-13). Writer C4b-1
(journal.md:302), correcting its own CO-R81 answer: BP-R252's guard saw token writes and Change passes, not
mutator calls on the parameter. A shape-listed guard; the mutator route was not among the generated shapes.

**#14 return exit treats a borrow-capable owner as a view** (D-14). Reviewer rev-c5-1 r2 F2
(rev-c5-1-r2.md:46): `return arr.AsSpan()` of a frame-local `[Span[i32]; 2]` crashes; three rounds later
rev-fix-1-2 r3 F1 found the view-struct inline-storage route (`holdsNoViewableStorage` tested the whole type,
CO-R126). The shadow verifier re-runs the same inference and stayed silent (journal.md:440).

**#15 forwarded call result drops a parameter-storage origin through a projection** (D-15). Writer FIX-1-4
(Muse, medium) while closing #14's two-helper cell m5 (journal.md:399): `Arr2`'s summary was `Owned` over a
borrowing body. Fixed at the producer (CO-R133, `callBoundaryOrigins`/`entryStorageOrigins`) with a fail-closed
guard. Exits 44/44: the oracle cannot see it. Its lesson, "no independent stated-vs-body check exists for
inferred contracts", created C12's MIR090.

**#16 iterator-token write into a local fixed array** (D-16). Reviewer rev-c3-2 r1 F2 (Muse xhigh,
rev-c3-2-r1.md:46), outside C3's surface, the day after #10's "one write scanner" fix: `MirRelationInference`'s
element scanner did not see `while it.Next() is .Some(v) { v.Replace(x) }`, while the borrow side rejects the
direct forms. Oracle-silent (frame-local). First of the two-producers class.

**#17 SplitAtMut halves, #18 GetDisjointMut tokens** (D-17, D-18). Reviewer rev-c1-4 r1 F1/F2 (Muse xhigh,
rev-c1-4-r1.md:33-75) on the recheck of #16's fix: `elementRootOf` was an operation-name list; checked
terminators (`MirMutableSpanSplitAt`, `MirMutableSpanGetDisjointMut`) were absent, F3 named `MirMutableSpanSlice`
as the next unlisted member. CO-R164 ordered rooting "derived from the operation's own loan semantics, not a
list of operation names". The programme had fixed the same SplitAtMut omission in another list
(`compilerKnownLoan`, RR-08, P-05) a month earlier.

**#19 call writing through a token argument** (D-19). Writer C1-8 (Claude Opus medium) while fixing #18: the
p02d write "needed #19" (CO-R171). A Look write token is never a retention target, so relation inference got no
flow from `SetB(a: MutView[Pair], take t)`. Fixed with the one shared `callWrites` predicate; local callees
read `Access = None` at inference because P4 runs before P5 writes access summaries (CO-R172, REPAIR open).
Programme H-07 ("an empty imported access summary is trusted as no access") is the same shape.

**#20 one root per view local, #21 aggregates holding a token, #22 call-result tokens via one ExclusiveBorrow**
(D-20..D-22). Reviewer rev-c1-5 r1 F1-F3 (Claude Opus xhigh, rev-c1-5-r1.md:41-130) on the recheck of
#17-#19: `elementRoots` was `Map.ofList` (last store wins), `MirProduct`/`MirSumCase`/`MirFixedArrayValue` fell
to `| _ -> None`, and `lent` matched exactly one `ExclusiveBorrow` root. Each is a place where
`BorrowIssue.valueViews` already had the wider answer (F4: "two owners of which storage does this token
view"). CO-R174 made the scanner set-valued, aggregate-aware over `BorrowForms.constructedParts`, relation-shape
complete and fail-closed; CO-R176 made full unification in-sprint.

### 3.3 Internal errors, briefly

Eleven of sixteen were on main (IE-01..IE-10, IE-15): C11's four pre-existing ICEs from the programme's FINAL-ICE
table, five MIR062 "inference failed / contract not produced" cases on valid element, template and callable
routes, one MIR061 and one BKI201. Their class is overwhelmingly single-producer-missing-arm: a valid route the
relation inference had no arm for (`defects.csv` IE rows). Five were sprint-introduced: C3's narrowed contracts
(IE-14, caught r1), C11's mode disagreement (IE-16, caught r1), and three found only by the integrated full run
or a merge: the NextOf MIR062 at the C2 merge (IE-11), the thread-join MIR062 in C11's delta (IE-12) and the
MIR057 binder-versus-MIR disagreement at the C6 merge (IE-13; W4 found a second witness, rev-c1-5's a11). Two
ICE fixes exposed wrong code underneath (r22 "now compiles to wrong code at the return exit (was ICE)",
journal.md:352; ie01 on C1 runs 103): an internal error on a valid program is often a fail-closed verifier
standing in front of a soundness gap.

### 3.4 Programme-era sample and recurrence

| Programme defect (P-xx) | Recurs in CLOSEOUT-002 as |
| --- | --- |
| H-07 empty imported access summary trusted as "no access" (P-02) | #19 / CO-R172: empty local-callee summary read as no access at inference |
| H-08 callable-value calls apply no Change/Take access; BP-R271 closure frame escape (P-03, P-09) | #11 closure stores at invocation; #6 stated environment retention |
| H-10 generic callable result read as independent (P-04) | #12 callable part of a described result; #7 template exits |
| RR-08 `compilerKnownLoan` lacks `MirMutableSpanSplitAt` (P-05) | #17 `elementRootOf` lacks `MirMutableSpanSplitAt` |
| RR-04 compiler-owned Take operands enumerated by hand (P-06) | #2 / IE-05 element primitives outside the element table |
| BP-R256/R265 projection of a call result (P-07) | #15 projection depth of a forwarded result |
| BP-R236h/i open-typed input through a stated retention, "three shape gaps" (P-08) | #7, #12 |
| CORE EXITS derived-token-write-backing (P-10) | #16-#22 token-write routes |
| CLOSEOUT-C held-token-sibling-part-store (P-11) | #9 nested token |
| era1 n9 dead stack read, oracle silent (P-12) | the oracle still hides #16, #17, #20, #21 |

Nine of the 22 sprint defects are a known programme class in a new route or a second producer. The audit of
26 September already named the mechanism: 10 of 70 rules "implemented more than once by producers that can
disagree" (`roadmap/assessments/borrow-audit-2026-09.md` summary); the programme's final report lists as a lesson
"rules about open values are provenance invariants, not type-shape shortcuts (three BP-R236 holes were shape
gaps)" (final-report.md "Process lessons"). CLOSEOUT-002 relearned both.

### 3.5 Taxonomy

Three mechanisms account for 21 of 22. (a) **Single producer, missing arm** (8: #2, #4, #7, #9, #12, #13, #14,
#15): one owner exists, but its enumeration of MIR operations, exit kinds or relation shapes is a hand-written
list, and the route a reviewer writes next is not on it. (b) **Missing fact** (7: #1, #5, #6, #8, #10, #11, #19):
no fact carried the information at all (construction backing, caller-side carriers, closure invocation effects,
token-argument write flow), so no consumer could reject; fixes added a fact and an invariant, one closed
fail-closed. (c) **Two producers disagree** (6: #16, #17, #18, #20, #21, #22): `MirRelationInference`'s element
scanner and `BorrowIssue.valueViews` answer "which storage does this view or token view" with different models;
the borrow side rejects the direct form, which hides the inference side's gap from every direct-form pin, and
the scanner sits at fsproj slot 27 before BorrowIssue at 28, so they could not share code. The remaining one
(#3) is a phase-order bug in exit lowering. #19 is filed under missing-fact rather than with the scanner class
because no producer carried the token-argument write flow at all (a Look write token is never a retention
target); its fix shares the `callWrites` predicate with the borrow side (CO-R171), which is why the audit prompt
groups it with #16-#22, and a reader may count it as a seventh two-producers case. Every main defect was fixed
as an invariant repair except #6. Oracle visibility by the run witnesses: 11 visible, 3 crashes, 4 stack-silent,
4 value-only. Finder: 11 writer, 11 reviewer, 0 test/verifier.

### 3.6 Is the stream converging? Numbers

Finds in time order, with the class state at the time of the find:

| Window | Finds | New class | Same class as a fix already made in the sprint | Finder split (writer / reviewer) |
| --- | --- | --- | --- | --- |
| 2026-10-23 09:00-24:00 | 13 (#1-#13) | 12 | 1 (#12 = #7's callable route) | 9 / 4 |
| 2026-10-24 | 5 (#14-#18) | 1 (#15) | 4 (#14 = #8's return exit; #16, #17, #18 = the scanner after #10's fix) | 1 / 4 |
| 2026-10-25 to 11:30 | 4 (#19-#22) | 0 | 4 (all the scanner) | 1 / 3 |

Review rounds: 37 reports (25 Claude Opus xhigh, 12 Muse xhigh, by their model lines); 23 are first rounds. 9 of
the 11 reviewer-found main defects came in a first round, 2 in a second (#7, #14), and 8 more report findings
were "same class, new route" rechecks (rev-c1-1 r1 F-1a/b/c, rev-c1-3 r1 F1, rev-c2-1 r1 F1, rev-fix-1 r1 F1,
rev-fix-1-2 r1 F1/F2 and r3 F1, rev-c5-1 r2 F1). The scanner class alone: #10 (r1, 10-23 21:17) -> routes (r1,
10-24 ~00:xx) -> #16 (10-24 ~11:00) -> #17/#18 (10-24 22:02) -> #19 (10-25 ~07:00) -> #20-#22 (10-25 10:1x):
six rounds, each fix a wider enumeration, each recheck a new route, until the fix became provenance-based,
set-valued and fail-closed (CO-R174). Rate: 0.9 finds/hour on day 1, 0.2 on day 2, 0.35 on day 3; by class, 12
new classes on day 1 and 1 since. Verdict: **the stream converged in breadth (no new mechanism class after #15)
and did not converge in depth**: a class fixed by enumeration re-opened on every recheck, and the only
observed closure of a class came from changing the fix kind (invariant over the operation catalog plus fail
closed), not from more rounds. Whether CO-R174 closed the class is unverified: no recheck ran at `11692067a`,
and its fixes are not on the integration.

## 4. Hypotheses

**H6 (testing finds defects only adversarially, because nothing systematically enumerates routes): confirmed.**
Evidence: `found_by` is writer 11 / reviewer 11 / test 0 / verifier 0 / CO-INT 0 for the 22 (defects.csv); the
two integrated full runs found 0 wrong code among 580 reds (`[int]` README:57); the matrix generator
(`tools/borrow-matrix.ps1`) and the soak are templates, not an enumeration of the MIR operation catalog
(`MirOperation.valueClassification`, 14 read sites) against exits and sinks, so the writer's class maps were
hand-written and wrong three times for one class (rev-c1-1-r1.md F-1b, rev-c1-3-r1.md F1, rev-c1-4-r1.md F3
naming the next unlisted operation); the oracle is stack-blind for 5 of 22 and value-blind for 2; the shadow
verifier re-ran the same inference (#15); 5 of 22 are valid-program crashes or value-only exits that only a
run pin with a discriminating exit catches. The one test-caught soundness item (S-06) shows the regression layer
works when a pin already exists; discovery has no layer. A second-order confirmation: ICE pins hid wrong code
(r22, ie01 on C1), so "no internal error" was read as evidence where it was a fail-closed mask.

**H7 (parallel members touching the same files cause merge-interaction defects): partial.** Refuted for
soundness: every one of the 22 reproduces on main (section 1, run), and the 7 sprint-introduced soundness
defects (S-01..S-07) were lane-internal and caught by the member's own review before or at merge. Confirmed for
internal errors and false rejections: the NextOf MIR062 appeared at the C2 merge onto C11's element-copy arms
(IE-11, bisect `6386e36c9`), the MIR057 appeared when C6's binder-side `TakeRetention` met C1/C11's MIR-side
element facts (IE-13, CO-R173, two witnesses run here), C3's per-part narrowing turned C2's #12 pins into
SEM358, C4b's ceiling rule moved a SummaryProduction pin, C11's delta moved C2's chain-view and c1-f4 pins, and
wave 8 needed 113 hand bisects in a 1 h 6 m run (`[int]` README:57). The deeper cost is structural: C2 rewrote
`MirRelationInference.fs` while FIX-1 fixed #15 in it (CO-R133 "lane collision"), and C1's #16-#22 fixes to the
same file and to `BorrowIssue.fs` sit on a branch based on main, not on the integration (merge-base
`f928aa9ce`), so the seven open wrong-code routes must be re-merged across both rewrites.

## Confidence and gaps

Verified by probe (run): the 22 defects' state on main, integration and C1 (41 programs, 246 compilations);
the 11 internal-error witnesses on all three trees; the C1 branch's ancestry (`git merge-base`); the census
counts on main, integration and C1; the stack-oracle exit (219 = 0xDB) on the integration. Witness provenance:
for #1-#15 I ran the fixing members' corpus pins from the integration tree (one fail pin per census row), not the
reviewers' original programs (the charter preferred those where a probe set exists, e.g. rev-c5-1's a02/r17 in
`archive/review-probes/rev-c5-1/.buk/rev/`); the two exceptions are #9 (C78's live `u-body-plain.buk`) and #16
(rev-c3-2's live `m6-for-mut.buk`), and #17-#22 are the reviewers' own programs from the live rev-c1-4 and
rev-c1-5 worktrees. "All 22 reproduce on main" therefore holds for the pinned shapes; the reviewers' recorded
verdicts (section 3.2) cover their original shapes and agree. Read only: the per-defect finder, round, date and mechanism (journal lines,
review reports, decisions summary, member matrices); the integration record's merge rows and wave-8 block; the
qualify record's named limits; C12's and C78's state. Not checked: whether rev-c1-5's recheck of `11692067a`
closes the scanner class (no report exists); the C11-8 Replace-exchange fix (WIP, unbuilt here); the 7
programme-owned soundness rows that stay `open` on main (not re-executed); the exact counts behind C12's "9
untriaged alarms" versus its matrix's "-> 0" claims; v02-disjoint-valid's rejection on all trees (the
reviewer's twin may be invalid under today's contract). With more time I would (1) run the full rev-c1-5 and
rev-c1-4 probe sets on the integration to count every open route rather than one witness each; (2) run C1's
`c1-*` fail pins on the integration (expect accepts) to size the merge; (3) diff `MirRelationInference.fs`
between C1 `11692067a` and the integration `c02c84907` to price the re-merge; (4) re-execute the 7 open
programme soundness rows; (5) enumerate `MirOperation.valueClassification` arms against `elementWriteRoot` and
`valueViews` to list the operations neither scanner names (the next #17).

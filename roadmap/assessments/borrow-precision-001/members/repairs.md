# BORROW-PRECISION-REPAIRS-001 (REPAIRS) completion matrix

Member of Sprint 4 (BORROW-PRECISION-001), spec task T4.2 (REPAIR rows), ruling BP-R133.
Branch `slice/borrow-precision-repairs-001`, base `6383be76b` (holds the soundness bundle `ffe430cce`).
Writers: REPAIRS-W1 (stopped at the usage limit, 2026-10-16), REPAIRS-W2 (BP-R138), REPAIRS-W3 (rev-repairs-r1 fixes). R4 added by BP-R137; R2 reclassified by BP-R148.

## Rows

| # | Row | Kind | Evidence required | State |
| --- | --- | --- | --- | --- |
| R1 | `g2b2/rr15b-generic-iterator-pull` accepted (SEM202 false rejection) | REPAIR | MirSummaryScheduler.copyForwarded: a bare-type-parameter Change input reached only through bounds whose exact conformances lend nothing exclusively is a shared item source; probes 42 native + oracle build, Production and shadow-assert; source-free test `artifact-only generic Pull ...` | done (probe; tests at READY) |
| R1a | `g2b2/rr15d-generic-iterator-first-item` accepted | REPAIR | as R1 | done (probe) |
| R1t | `g2b2/rr15b-pull-item-kept-across-write` stays rejected | twin | SEM202 both modes; AwaitFactTests routed row kept | done (probe) |
| R1n | neighbours `rr15a-*`, `a6-iter-07b`, `a6-iter-10` keep their verdicts | neighbour | E3 full snapshot (BP-R157, superseding the sample under BP-R166): every rr15a, a6-iter-07b and a6-iter-10 case keeps its verdict; the only R1 moves are rr15b/rr15d (accepted) and rr15b-pull-item-kept-across-write (SEM202 kept at the real conflict) | done (rev-repairs-r1 P3-1) |
| R1u | new twins: rr15d-write-before-read, rr15b-change-cursor-while-item, rr15b-exclusive-lend-read-cursor, rr15b-owned-cursor-grow-while-item (corpus fail, SEM202); valid read-cursor-while-item, owned-cursor-item-then-grow (run 42) | twin | probes | done (probe) |
| R2 | `g10b2/g10b2-overwritten-in-block-valid`: reclassified (BP-R148) from REPAIR to correct rejection: the Panic exit of the overwriting `Mk()` leaves the scratch List in `out`, and the caller's cleanup drops it through the freed allocator | ADJUDICATED | matrix verdict `reject SEM351`, header adjudication, census row closed as correct rejection; no compiler change | done |
| R2t | `g10b2/g10b2-overwritten-after-block-escapes` stays rejected | twin | SEM351, unchanged | done (probe) |
| R2b | `g10b2-overwritten-one-branch-escapes` (matrix + corpus fail) | twin | SEM351 on ffe430cce and here | done (probe) |
| R2l | `g10b2-overwritten-in-loop-escapes`: hand-derived SEM351 (zero-iteration path keeps the scratch List at the region end) | twin | SEM351 | done (probe) |
| R2r | `g10b2-overwritten-read-before-valid` and `g10b2-overwritten-in-block-nopanic-valid` (matrix + corpus run) | twin (valid) | 42 native and oracle build, already on ffe430cce | done (probe) |
| R4 | g4-direct-wrap (BP-R137): `BorrowExports.scanLocalBacking` read a BackedBy source whose argument lends nothing (an owner moved into the call) as callee-local storage | REPAIR | g4, g4-wrap-only, g5 and g1 run 42 native + oracle build in both modes (g1 needs the EXITS 728524c42 merge); twins r4-direct-wrap-result-views-take-parameter, -local-view-escapes, -scratch-list-escapes stay SEM351; neighbour r4-wrap-outer-list-valid: row R4n | done (probe) |
| R4n | R4 neighbour `r4-wrap-outer-list-valid` (rev-repairs-r1 P2; BP-R167 bans the carry): Wrap allocates the List in its caller's storage and returns `P(take l, a)`. Wrap's inferred relation already states `BackedBy(result.L, storage)` (traced; not an inference gap). Two readings lost it: `BorrowExports.authenticatesReturnedLoan` matched a result path only against an aggregate's places (fix: `returnedCallPaths` routes the loan through the returned call's result relations to every path whose source argument holds it, each must be authenticated, none found fails closed), and `BorrowForwarding.scalarBorrowedSource` read the Take-moved List as an inexact scalar source (fix: an argument the call's relations transfer into its result is not one) | REPAIR | corpus run `r4-wrap-outer-list-valid` 42 native + oracle build; fail twins (located) `r4-wrap-outer-list-scratch-caller` SEM329, `r4-scratch-list-stored-outer` SEM329 (r4u1), `-local-then-return` SEM351 (r4u2), `-into-change-param` SEM351 (r4u3); 45-probe sweep (reviewer probes, g1-g10, r4cases) moves only this case. Extended (main's order after r2): the same result moved through a single-store local (`let q = P(take l, a); return q;`, SEM351 on base 6383be76b): `scanLocalBacking` reads a moved local (`MirTransfer`) as its value and `returnedCallPaths` sees the call through the move and the initializer; runs: `r4-wrap-local-then-return-valid`, `r4-wrap-take-param-local-then-return-valid`, reviewer q9 `r4-wrap-outer-two-moved-fields-valid` (42 native + oracle build; all SEM351 on base); located fail twins `r4-local-then-return-own-view`, `r4-reassigned-local-own-view`, `r4-local-aggregate-own-view` (SEM351), reviewer q1 `r4-stated-partial-view-path` and q2b `r4-stated-omits-take-transfer-path` (SEM358). r2 P3-1: result relations are read through one projection, `RelationDescriptor.resultSources` (authenticatesReturnedLoan, returnedCallPaths, scanLocalBacking) | done |
| R3 | BP-R22 plus-chain accepted (SEM351 false rejection) | REPAIR | BorrowForwarding.exactMaterialization (not BorrowSolve): a scalar projection of the borrowed result beside operands that do not hold it consumes it exactly (the checked `+` reads both operands); chain and three-term chain run 42 native + oracle build both modes; source-free test `artifact-only plus chain and direct wrap forward ...` | done (probe) |
| R3t | twins r3-plus-chain-view-stored-past-source, -returned-past-source (SEM351), -kept-across-write (SEM202); reviewer twins r3-plus-chain-change-source-view-live (SEM202 @ 11:144, r3u1) and r3-nonscalar-projection-stored (SEM351 @ 18:5, r3u2) | twin | both modes | done (probe) |
| DQ13 | DQ-13 (routed from DIAG): `Two(Pass(take Ex(change a)), View(a))` and its twin with `View(b)` were both SEM351 at Pass's argument entry. `BorrowForwarding.argumentConsumesTake` admitted a Take argument only when the callee neither transfers nor retains it; a transfer at an invoke now counts when the invoke's success value materializes the borrowed result again, so every entry reading Pass's result checks the borrow | REPAIR | d12 one located SEM125 @ 13:5 (corpus fail `dq13-take-transfer-argument-conflict`); run `dq13-take-transfer-then-look-valid`, `dq13-nested-take-transfer-valid` 42 native + oracle build; twins `dq13-nested-take-transfer-conflict` SEM125, `dq13-take-transfer-returned-local` SEM351; stored-then-View(a) SEM202 and change-while-live SEM125 unchanged from base | done |
| R5 | internal-error/replace-return-explicit-contract-MIR062 (BP-R153): after MERGE-BASE FINAL-INT 6765b2112 the probe gave SEM358 (no longer MIR062): inference named `spare` beside `from` as a source of the Replace result, since BP-R175 dropped a Take parameter only when the Replace was its single use, and `spare` is also closed in the None arm. `MirRelationInference.replacingParameter` now asks whether any other use can reach the Replace's block (CFG reachability) | REPAIR | converged inside the 45 min box; run `r5-replace-return-explicit-contract` 42 native + oracle build; twin `r5-replace-spare-used-before` (spare read on the path) SEM358 @ 58:5 | done |
| C1 | census: `members/repairs-census.py ffe430cce` (recorded, idempotent): re-pins, R1/R3 REPAIR, R2 adjudicated correct rejection, case pins and twins, `repairs-residual/r4-wrap-outer-list-valid-SEM351` adjudicated REPAIR (R4n; the member probe moved into the corpus); R4 row is RELATIONS' (absent here) | census | BorrowBaselineLedger in both focused runs | done |
| E1 | focused selection (`.buk/rep/focused.ps1`: R-corpus, BorrowRelationNativeTests, AwaitFactTests, SummaryProductionTests, BorrowRelationTests, BorrowDiagnosticTests, BorrowBaselineLedger) | evidence | Production 811/811 (TRX .buk/test-results/82a7b250.../2026-10-17_04_37_01); shadow-assert 811/811 (.../c60dc3bb.../04_44_28); oracle-build corpus 27/27 (.../5132c95a.../06_56_20) | done |
| E2 | corpus + BorrowMatrixSample under shadow-assert (BP-R142) | evidence | 5057/5067 (.../4e47d81b.../05_13_39); the 10 failures are DirectoryNotFound on native-link-evidence.json from the BP-R161 test-artifact prune during the run (infrastructure), rerun once: 12/12 (.../790dbab3.../06_55_00) | done |
| E3 | full borrow-matrix snapshot vs int2/snap-base (BP-R157) | evidence | 3186 cases, 3 diffs: fx02 and runtime-v-body (base tool-error -> ok), rr15b-pull-item-kept-across-write (SEM202 kept; only the real conflict 31:5 remains); the 7 header-changed or new matrix cases of this branch compared through a base supplement (base -Bukc 6383be76b vs candidate, .buk/rep/snap-*-sup): 2 moves, rr15b and rr15d rejected/false-rejection -> accepted/ok (R1); g10b2 in-block, nopanic, read-before, one-branch, loop identical on both. The 11 total-verify cases in snap-base are int2-only (absent from this tree). No undocumented move | done |
| R3n | rev-repairs r3 P3 pins: `dq13-transfer-into-field-conflict` SEM125 @ 12:60 (d5b), `dq13-transfer-into-field-valid` 42 (d5c), `r4-local-two-path-stores` SEM351 @ 18:5 (l1), `r4-local-partial-overwrite-view` SEM351 @ 18:5 (l2), `r4-local-scratch-field-overwrite` SEM329 @ 18:9 (l8) | twin | probes | done |
| E4 | job-count parity | evidence | not run: no width-dependent change (local predicates in copyForwarded, scanLocalBacking, exactMaterialization; the memo invalidation is keyed on the conformance list reference) | n/a |
| E5 | `Slice=architecture`, `check` | evidence | architecture 192/192 (.../b4c965c0.../06_57_53); check PASS after two behavior-neutral gate fixes (functionsNow split into scheduledVisits; readsContract names every terminator form, the catch-all the fact-producer gate refuses, inherited with EXITS 728524c42 and fixed differently on CORE-INT 3d2c8af0c) | done |
| E6 | W3 evidence at 85568ecd4 (R4n, DQ13, r2 P3s) | evidence | focused (`.buk/res/w3/focused.ps1`, E1 plus dq13- and r3-nonscalar) Production 831/831 (.buk/test-results/677a3dbb.../2026-10-17_22_00_14), shadow-assert 831/831 (.../7cfc43e2.../22_04_43); oracle-build corpus 41/41 (.../695f874f.../22_08_49); architecture 192/192 (.../a8f01463.../22_09_20); check PASS; 62-probe sweep (reviewer probes 1-5, g1-g10, r4cases, dq13): no verdict move beyond the targeted cases. Pending (heavy, held until Sprint 2 lands): BP-R157 full matrix snapshot, corpus under shadow-assert | partial |

## Design note

- R1 owner: `MirRelationInference.inferMaterializedRelationsWithWork` (specialized result relation of
  generic Pull/FirstItem over a Change iterator). The materialized item relation must come from the
  conformance's associated ItemRelation (rr15b: `.StableShared` = shared borrow of the iterator's
  authenticated source; rr15d: Next's inferred contract, item = copy of `self.Items`, borrowing `a`),
  not from reading the Change parameter's field as an exclusive source. Trace first; repair in place.
- R2 owner: `storesLocalAllocation` (BorrowForwarding / MirStoreRecovery store survival). A later
  whole overwrite of the stored target on every path to the region exit kills the scratch-backed
  store. Must-kill (all paths), never may-kill: the one-branch twin stays rejected.
- R3 owner: temporary liveness inside one expression (non-let operand carrier of a view result). If
  the fix lands in BorrowSolve (Sprint 2 SOLVER owner), QUESTION before editing.
- Contracts needed: none from other members; no `.bki` atom or published contract changes expected
  (if one is needed, T4.3/FN3 stage 2 or a decision row, via QUESTION).
- KILL (plan §8): two failed approaches to one row stop that row; report data as a QUESTION.
- Evidence plan: probe each case with base and candidate hosts (native + oracle), focused tests in
  both modes, corpus + matrix sample through `machine.ps1 -Class heavy`, census re-pin script.


BP-R190 (FINAL-INT, integrated tree 27cd5c66d, `.buk/r190/no-r1`): with REPAIRS R1's associated-relation read
(`MirSummaryScheduler.copyForwarded` `forwardsAssociated`) disabled, the matrix cells rr15b-generic-iterator-pull
and rr15d-generic-iterator-first-item still accept 42 (RELATIONS T4.1 admits them on its own, as on its branch) and
the twin rr15b-pull-item-kept-across-write stays SEM202; but `run/borrow-fix-g2b2/rr15b-read-cursor-while-item`
becomes SEM202 (reading the cursor while the shared item lives). R1 alone admits both cells (REPAIRS branch). Split:
R1 owns RR-15's associated-relation reading of a bound's Change input (the cursor stays readable while the item
lives); RELATIONS's general T4.1 completion also admits the two cells as a side effect and serves its own pins.
Both mechanisms stay.


BP-R195 (FINAL-INT, integration fix): R4's BorrowExports skip (`backing && not (canCarryBorrow ...)`) made the
BA11 unsafe twin `fail/borrow-precision/ba11-generic-from-take-self-leak` an internal MIR062 on the integrated tree
(bisected to the REPAIRS merge e09f8c042 in `F:/Buk-worktrees/fi2-bisect`): in the generic template `Leak[T]`, `t: T`
is a type parameter, which `canCarryBorrow` reads as borrow-free, so the template read `t.Get()` as owned while the
instance inferred `backed_by`. The skip now applies only to a concrete type: a template type parameter or a type
with no layout here (an associated projection such as I.Item) counts as possibly borrow-carrying (local
`openTemplateType`). When the landed CORE-INT (Sprint 2, TEMPLATE) is re-merged, R4's condition calls
`MirFacts.openTemplateType` and the local test is deleted, so one definition remains.

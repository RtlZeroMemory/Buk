# Handoff C2-2 -> next C2 writer (CHECKPOINT, owner weekly limit, 2026-10-23 ~19:00 GST)

Worktree `F:/Buk-worktrees/borrow-closeout-002-c2-001`, branch `slice/borrow-closeout-002-c2-001`. Head: see `git log -1`
(the commit that adds this file's matrix update). Base 3cf422e1c; MERGE-BASE f5961acdb (merge ebcaa323c) and 6f7d031d5
(merge ba345e517). Compiler built from ba345e517+pins (all code is committed; build stamp current), grants issued.
Read: writer-addendum (CO-R15: no rm/stash/reset/checkout --, batch probes in .buk/c2/*.ps1), role card roles/c2.md,
matrix `roadmap/assessments/borrow-closeout-002/members/c2-matrix.md` (complete, all rows dispositioned).

## Remaining for READY (short)
1. `pwsh ./tools/buk.ps1 format` (Fantomas: `src/Buk.Mir/BorrowExports.fs needs formatting`; check failed only on that),
   commit "format", rebuild (`pwsh -NoProfile -File .buk/c2/build.ps1`), then
   `machine.ps1 -Class light -Command "pwsh ./tools/buk.ps1 check"` must PASS (truth PASSED already).
2. `pwsh ./tools/buk.ps1 identity` -> treeIdentity; push; send `READY C2 <sha> tree=<id>` with the evidence below.

## Done (commits) and evidence
- 8b269e72e SwapSlot REPAIR; e7a7799ed Look-source retention reading + in-package application comparison (R236h).
- f6a483d64 + 4deb67710: open generic application (GatherX[I] in Relay[I]) defers like its template (fixes my own
  e7a7799ed ICE); corpus open-generic-application-relay-{storage,scratch-escape}; closeout-b sf-open-generic-application-relay-*.
- 881c29e9f: application whose body bound refuses the mixed-authority pair takes the plain EL1 reading
  (rows internal-error/user-map-view-transform-MIR062, false-rejection/std-map-view-transform-SEM358).
- 21d67e49d: CO-R31(b) strip of the DeferredOpen atom + projection-22/relation-4 (revert of a11b41abc).
- 2b1accb3d: N-2 (CO-R33): MirRelationInference.undescribedCallDefault + BorrowRecovery.callerDefaultFollows (one
  predicate for recovery + BorrowExports.callerDefaultBacks); callable-only args excluded (BA11). F-1c not subsumed.
- pins commit (retention-two-fields-view-*, lend-mutate-step-change-holder-field, default-body-through-generic-*).
- 855c1cbb1 + this commit: matrix, design outcome.
- Evidence (shadow-assert): BP-R233 corpus borrow-closeout|memory-safety|relations 2821/2821
  (TRX .buk/test-results/c082cb0f1a6a4ce395d32666ea04e366/); closeout-b matrix 38/38 ok both modes (.buk/c2/mx-r233-*);
  BorrowMatrixSample 4/4 (TRX .buk/test-results/bc5198afdb874feaa0cb8963244a8cce/); Std explain-borrow 0 moves / 20
  packages vs base (.buk/c2/std-n2 vs std-base). No golden moves (cohort goldens back to base with the strip).
- Census rows for CO-INT (in the matrix): internal-error/user-map-view-transform-MIR062 (fixed),
  false-rejection/std-map-view-transform-SEM358 (fixed), soundness/template-application-exit-beside-described-exit
  (fixed), residual/template-deferred-open-paths (carried NEW), opaque-holder and BP-R257e (carried NEW),
  trusted-stub (closed, no change), collect (carried precision).

## Carried rows and records (rulings)
- DeferredOpen producer/completion: NEW, no executed false rejection depends on it; Std impact none found (CO-R31a).
- BKI253 extension dropped (CO-R37 Q1 (b)): forged result fact on a deferring capsule template is fail-closed at the
  consumer (applications inherit Explicit; SEM358 at the first concrete application); only the code is the consumer's.
  TrustBoundary re-seal cell infeasible: a deferring template publishes no relation section.
- BP-R257e: NEW: inferRetentions names whole-parameter retention targets (debug retained=[(p2 [], [p0;p1])]);
  case = probe .buk/c2/pk/f2b (f2-mutB SEM202).
- Opaque-holder: NEW: retention target cut at the opaque (publicPath/place stop at MirOpaque); cases C11's
  mir056-opaque-mutview-take-store-valid and tw-r1-...-interface-valid (located SEM351, fail-closed). No FIX round now.
- Trusted stub (BP-R269): closed, no change (CO-R37 Q2).

## Rulings (verbatim essentials)
- CO-R31: carry DeferredOpen as NEW residual (row closes on pins + SwapSlot REPAIR); strip atom+codec AND the
  projection-22/relation-4 bump; (c) superseded by CO-R37.
- CO-R33: N-2 top priority; fix at the owner; pins uM1-uM3 + twins + sf pair; say whether F-1c is subsumed.
- CO-R37: Q1 (b) drop BKI253 extension, record residual; Q2 trusted-stub no change; N-2 approach accepted.
- CO-R40: READY first; BP-R257e carry NEW (pin f2-valid/f2-mutA, f2-mutB as carried case); opaque-holder carry NEW
  with C11's two probes; READY before ~480k context or ROTATE.

## Probes (.buk/c2/pk/, run with .buk/c2/run.ps1 -Pkg <dir> [-Bukc <exe>])
gc (generic caller), um/umlive/umdead/umd2/umstd/inv (Map view transform), m3 (N-2), f2v/f2a/f2b (BP-R257e),
oq/os (opaque vs struct holder), n2/ (copies of rev-c1-1 uM1-3/vM1-3).

## Runs in flight
None.

## Cautions
- Never rebuild while a test run of yours is active. quick.ps1 filters by DisplayName (truncated ~50 chars).
- python writes via heredoc: use chr(92) for backslashes in generated F# string literals.

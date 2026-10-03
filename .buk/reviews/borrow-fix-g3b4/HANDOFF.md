# BORROW-FIX-G3B4 HANDOFF (lander 1, 2026-10-03; finisher 2 update at the top)

## Finisher 2 (2026-10-03 evening)
- Rebased onto origin/main dd7845e9 as branch slice/borrow-fix-g3b4-wip3 (conflict: the G3B4 row vs G3C's row, kept both).
- Root cause of the land2 regressions: the bindOrdinaryTransferInto final arm passed EVERY explicit take of a non-MustDrop
  temporary (calls, index, grouped operands) as the bare value, dropping the BoundTransfer wrapper lowering relies on.
  Narrowed to `| _ when value.Kind.IsBoundMatch -> Ok value` (a match result, incl. the with-update rebuild match); no
  catch-all. All listed failing classes pass (121 + 213 tests), the listed corpus cases give their expectations.
- The land2 hang: lld on g4b2d-branch-field-dead; the rebased compiler emits byte-identical objects that link in seconds
  (scratch\f2-hang1): an lld/host stall, not compiler output.
- Review d (one reviewer, delta since a/b/c): blocked on F1 only (generic cases needed `requires T: MustDrop` after G3C),
  fixed; generic-take-match-result added (base MIR032). g3b4 matrix: ok 41, known-failure 1 (scratch\f2-matrix-g3b4-1).
- Ladder land3 against snap-dd7845e9: scratch\ladder-<label>\summary.txt.

Branch slice/borrow-fix-g3b4, rebased on origin/main fbfadf1f (G3B3); WIP commits on top (squash at landing).
Scratch F:\Buk-worktrees\borrow-fix-g3b4-scratch (base compiler base-bukc\ = 8f05349f; probe.ps1; probes q1..q14).
Baseline snapshot: F:\Buk-worktrees\coord-20261002\snap-e5a1d202\snapshot.json. Base supplement of every g3b4 case:
scratch\base-supplement-4\snapshot.json.

## Item 3 (possible wrong code): resolved
- The first candidate let a replaced field of ANY non-Copy type reach arm-end disposal: MustDrop/Shared fields gave
  HIR046 internal errors (not wrong code). Now a replaced field with `not canImplicitlyRetire` (MustDrop, Shared,
  callables; same predicate as field assignment) is a located SEM118 at the replacement (md-replace-* cases).
- Exactly-once evidence: fr27-moved-mustdrop-closes-once and fr27-return-moved-mustdrop (51 = one Close of a moved
  Handle), md-copy-only-update-closes-once (51), w03-keep-field-closes-once (42), fr27-generic-two-mustdrop (52);
  List retirement: LLVM of scratch\q2\lb.ll (@buk_fn_2: one reclaim of the old List, none of the retired source)
  and storage-balance exits (mainCRTStartup exits 102 when unbalanced; review a) for nested/loop/failure cases.
  Box fields in user structs are SEM150 (unreachable).

## Other fixes this round
- Source transferred before the rebuild checks: a rejected update consumes its source (no SEM170 cascade; review c F1).
- Explicit `take` of a non-MustDrop temporary, or of any `match` result, binds as the value (BodyBinding
  bindOrdinaryTransferInto final arm): fixes MIR032 on `return take match ...` (base too) and `return take c with`
  (item 1; review c F2). fr27-return-take-with unmarked.
- Source order (coordinator ruling, types.md): replacements evaluate in source order; those before the first non-Copy
  one are bound before the destructure (may read the source); from the first non-Copy one on they run in the product
  after the destructure: reading the source there is SEM118, a transfer then an exit there SEM173. Reason: HIR rejects
  a storage-owner temporary as a match subject (HirExpressionVerification guard `not (isBox subject.Type)`). Backlog G8:
  a with-update binding form. Cases: fr27-order-source (23), fr27-order-copy-reversed (12),
  fr27-early-copy-reads-source (42), fr27-late-copy-reads-source (SEM118), fr27-late-exit-after-transfer (SEM173).
- Item 2 (loop-carried SEM123): general loop-retire rule; base rejects the carrier form in a loop too. Stays marked.
- Generic may-panic MustDrop rebuild: MIR055 (IE-12 class, base SEM118), marked known-failure under BF-G3.
- corpus fail/ownership-ice/with-update-{replace-move-only-field,two-move-only-fields} were rewritten in place into
  still-rejected neighbours; the former programs are accepted matrix cases fr27-move-only-*.
- Docs: language/types.md with-update paragraph; G3B4 row in BORROW-FIX-ROUND-001.md; IE-35/FR-27 in the consolidated
  table. Reviews: review-a.md (clear), review-b.md (clear), review-c.md (blocked: F1, F2 fixed above); backlog file.

## What ran
- g3b4 matrix on the rebased build: ok 39, known-failure 2 (scratch\matrix-g3b4-7). Base supplement taken.
- Ladder land1 (pre-fix, invalid now): 8 corpus failures, all addressed (4 md SEM170 cascade, 2 look-transfer
  passed on rebuild, 2 ownership-ice rewritten).
- Ladder land2 (head 9313b2bd, rebased) was RUNNING at hand-off: scratch\ladder-g3b4-land2\summary.txt. The doc-row
  commit after it touches only roadmap files.

## Must show / next steps
1. Read ladder-g3b4-land2\summary.txt: tests green; compare: classify vs e5a1d202 (G3B3 changes are not ours).
   Expected ours: w03 accepted->SEM118; w03p, md-replace-all-no-cleanup, md-replace-nested, return-take-match-temporary
   internal->SEM118/accept; newly accepted FR-27 (base SEM118 -> accept): fr27-two-moves-local, -take-param,
   -copy-replacement-reads-source, -may-panic-replacement, -moved-mustdrop-closes-once, -return-take-with,
   -return-moved-mustdrop, -consumer-{aggregate-field,tuple,case-payload,assignment,capture-result,inside-closure,
   take-closure-source}, -consumers-mixed, -nested-scope-and-loop, -generic-two-mustdrop, -fail-exits, -order-*,
   -early-copy-reads-source, -move-only-*; md-no-cleanup-replace-all-copy (internal->42).
2. If green: squash onto origin/main (message `G3B4 BORROW-FIX-G3B4 BORROW-FIX-ROUND-001 w03 IE-35 FR-27: ...` with the
   guardrail list above), push as slice/borrow-fix-g3b4-land, report. Do NOT push main.

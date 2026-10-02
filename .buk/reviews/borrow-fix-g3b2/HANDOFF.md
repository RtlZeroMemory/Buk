# BORROW-FIX-G3B2 handoff (implementer -> lander)

Base 38582dcc (origin/main is now 48d4e03f, tests only). Branch slice/borrow-fix-g3b2.
Scratch F:\Buk-worktrees\borrow-fix-g3b2-scratch (base-bukc = 38582dcc; base supplement
snapshot of the new cases: snap-base-g3b2\snapshot.json). Coordinator base snapshot:
F:\Buk-worktrees\coord-20261002\snap-38582dcc\snapshot.json.

## Done (this slice)

1. u02 (`MkU() is .Nothing`): NOT wrong code on base. The base LLVM calls Close on the
   unmatched `.Has` path (residual-pattern cleanup). Pinned observably (Close counted once):
   g3b2/u02, u03 (negated), corpus twins.
2. md08, md11 (and respellings u04, md13): BodyBinding.patternTemporaryProblem. A MustDrop
   temporary (no place root) as an `is` or `match` subject is SEM166 unless its patterns
   discharge it on every path: an `is` on a sum without exact cleanup whose payload fields
   are Copy or exact cleanup owners (MIR's residual cleanup: for-loop desugaring,
   `Make(v) is not .Have(r)`), or every pattern consumes the complete owner cleanup-safely
   (irrefutably for `is`). For match it runs after the existing SEM170/SEM207 checks, so md07
   stays SEM170. `irrefutablePattern` hoisted out of takenFieldResidueFree (one owner).
   Neighbours accepted: md12 (use-bound), md14 (binding arm), u05 (all arms consume),
   u06 (Option[Cell] `is .Some(c)`).
3. Closure Unit fallthrough: BodyState.validateFallthroughTakeParameters is shared by
   function and closure completion; `|take h| { }` is SEM170 (was HIR046). cl01/cl02.

Marks removed: g3b1 md08, md11. Known-failure marks added (G3b-3): g3b2 st01, st02, st05,
st06, st07; g3b1 s06, v05 retargeted to G3b-3.

## Guardrail (expected compare)

- Newly accepted: none.
- Newly rejected (all internal on base): md08 MIR055->SEM166, md11 MIR055->SEM166,
  u04 MIR055->SEM166, md13 MIR013->SEM166, cl01 HIR046->SEM170.
- Anything else in the compare is a (c) bug. Watch: `catch` arms on a MustDrop failure value
  (catch binds through the match path) and match on `take x` of a MustDrop local (a transfer
  has no place root, so it counts as a temporary).

## Ran

- build green; matrix g3b1+g3b2 with the candidate: ok 46, known-failure 9, 0 other (run-new2).
- focused: BooleanTests|FfiTests|BindingHir|Closure|ForLoop|Pattern|Catch 561/561 (focused2.log).
  Two tests that pinned internal errors now pin the located diagnostic: BooleanTests
  "transitive MustDrop residual fields ..." MIR055 -> SEM166 at binding; BlockClosureTests
  "block callbacks cannot strand ..." `|take item| { }` HIR046 -> SEM170.
- Residual rule: a non-MustDrop payload (e.g. a @move_only Token) keeps its ordinary
  disposal, as MIR's validCaseFieldCleanup admits it.
- NOT run: ladder (corpus, smoke, gates, store, snapshot/compare), reviews.

## Remaining for the lander

Ladder (PowerShell, absolute paths), three-review round, rebase on origin/main, squash,
push slice/borrow-fix-g3b2-land; update the G3 row in BORROW-FIX-ROUND-001 execution status
(G3b-2 partial; IE-35/FR-27 and the statement reclaim open in G3b-3).

## Split to G3b-3 (not started)

- Statement-scoped reclaim (s06, v05, st01-st07). ownership.md 54-55 allows a computed
  non-Copy argument to lend within its call statement, so accept them. Sketch: in
  MirLowering, push a statement scope frame around each statement's expressions (let
  initializer, assignment, return, expression statement; for if/while conditions end the
  frame on both edges like lowerConditionalOperand) and let lowerOperands store a temporary
  for a view-carrying call when the call is itself an operand of a consumer whose result
  holds no view (or materialize always and rely on the borrow solver seeing MirStorageDead
  of the hidden local as a kill: check that `let s = View(Mk())` and `s = View(Mk())` still
  give SEM354 (st03, st04) and never a use after free). Move G3b-1's hidden locals to the
  statement frame too (no extension past the statement).
- IE-35 / FR-27 (BA14): with-update moving several fields. ConstructionBinding.completeWithUpdate
  + BodyBinding WithUpdateExpression(Take, ...) (~line 5590); route via the tuple aggregate
  retirement (projection pairs then retire marker, MirCleanupVerification.aggregateRetirementShape);
  replaced non-Copy fields disposed as an assignment would; all-replaced with a take
  parameter is HIR046 today (w03p); a `use` source replaced entirely may Close twice (w03:
  check with an observable). Probes: F:\Buk-worktrees\borrow-fix-g3-scratch\p0\fr27-*, w03*.

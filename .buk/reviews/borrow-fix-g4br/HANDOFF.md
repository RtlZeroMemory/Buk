# BORROW-FIX-G4BR hand-off (writer stopped at ~325k tokens, 2026-09-30)

> Finisher (2026-09-30): findings 1-5 repaired in the binder (`moved` flag, `canImplicitlyRetire`,
> no-borrow field type, `takenFieldResidueFree`); cases i1 i2 j1 j2 k1 g1v y1 added; f4 g1 g2 q4 q7
> are SEM207. The state below is the writer's, before those repairs.

Branch `slice/borrow-fix-g4br`, one commit on origin/main `5fd8945d` (G9B). Base compiler for compares:
`F:\Buk-worktrees\borrow-fix-g4br-scratch\base-5fd8945d\src\Buk.Compiler\bin\Release\net10.0\win-x64\bukc.exe`
(detached worktree at 5fd8945d, built). `scratch\base-bukc` is the OLD 97e8287d build: do not use it.

## State
- Rule implemented for `is`/`is not` only (`takenFieldSubject` in BodyBinding.fs after `patternBorrowsField`):
  an explicit take pattern over a DIRECT field of an owned local (not Look/Change/borrowed) is
  `wholeOwnerFieldRoot` + `StorageBinding.transferOwner` (BF-G4A proof and retirement), then a match of
  the moved value; MustDrop fields excluded. `match` over a field stays SEM207 (MIR026/MIR013 when tried).
  HIR placement (HirTypes.fs) admits `HirIs(HirTransfer(true,_,HirField))` via the transfer arm's re-proof.
  MirLowering `observePatternSubject` now records a source point (conflicts located at the subject).
- Cases: `tests/borrow-matrix/g4br/` (41) + corpus mirrors `g4br-*`; g4b a7/q4 flipped to run, q7 -> SEM117.
- Evidence on 601c970f (pre-review): corpus 1,853/1,853 passed; matrix run ok 1008 / unsupported 58 /
  known-failure 46 / 0 stale; compare vs 5fd8945d: 52 records, 14 newly accepted (g4b a7 q4; g4br a1 a2 a3
  a4 a7 a8 a9 a10 e8 f1 f4 g1), 3 same-verdict note/location changes (audit/b3/a21b,
  exclusive-subslice-span-write, split-source-span-write: new source point), 1 path-only (t1 closure).
  Smoke set and ArchitectureGate NOT run on the final build.

## Blocking review findings (reports in this folder) — NOT yet fixed
1. (b) FactProducerGateTests will fail: `isTakenFieldSubject` has a `| _ -> false` catch-all in BodyBinding
   (gated producer). Fix: return `(subject, moved)` from the first `Result.bind` of the `IsExpression`
   arm and use the flag at the SEM207 check and the partial-decomposition check; delete `isTakenFieldSubject`.
2. (c) ICE MIR013 (base: SEM207) when the `if` falls through and the moved union has a second non-Copy
   case or the pattern is nested: `union Slot { Empty, Left(Token), Right(Token) } struct SH { S: Slot; }`
   `let h = SH { S: .Right(Token { Value: 7 }) }; var n: i32 = 42; if h.S is .Left(take x) { n = Own(take x); } return n;`
   Also `.A(.Some(take t))` over `union Outer2 { A(Maybe), B }`. Recommended fail-closed fix in the binder:
   admit only when the unmatched residue needs no drop: a case pattern whose payload sub-patterns are
   irrefutable (binding/wildcard/product of those) and whose other cases have only Copy fields, or an
   irrefutable pattern. f4 then becomes a SEM207 case (move its mirror back to fail/).
3. (a) UNSOUND: a Change parameter's token stored into a Take holder's field, then `x.O is .Some(take t)`
   and `Both(take t, change c)` -> two exclusive tokens (exit 9). Root cause pre-existing (owned tuple local
   `x is (take t, k)` does it on base), in TokenReach's carrier closure; G4BR widens it. Recommended: exclude
   field types that reach a write token/view (transitively, via `SemanticBorrowTypes.describe`) from the
   take-pattern move; q4 and g1 go back to SEM207 (restore q4/q7 files from origin/main), g2 -> SEM207.
   Probe: `F:\Buk-worktrees\borrow-fix-g4br-scratch\rev-a\src7\x01-two-tokens-in-callee.buk`.
4. (a) ICE MIR056 (base SEM207): `var h = OS { O: .Some(c.Span) }` from a Change param, then `h.O is .Some(take t)`
   (`rev-a\src7\x04-ice-ctor-write.buk`). Fixed by 3.
5. (a) ICE MIR055 (base SEM207): generic `struct GH[T] { F: Option[T]; }` with `Pull[Leaf]` (MustDrop Leaf):
   `isMustDrop` cannot see T. Fix: require `canImplicitlyRetire subject.Type` (rejects unproven generics)
   instead of `not (isMustDrop ...)`. Probe `rev-a\src11\r01-generic-option-mustdrop.buk`.
Add each repro as a g4br case (+ corpus mirror), with a valid neighbour.

## Remaining steps
Fix 1-5; build; probe cases (`scratch\probe.ps1 -Run <new> -Cases ...`, no-deps only); ladder through the
gate: `scratch\ladder1.ps1` (snapshots against base-5fd8945d, compare, matrix run) then `scratch\ladder2.ps1`
(corpus, smoke incl. BooleanTests+BindingHir, ArchitectureGate); format; update the decision-log sentence
(BF-G4A row, added text) and the roadmap row (RESULTS-PLACEHOLDER) to the narrowed rule; squash with message
`G4BR BORROW-FIX-G4BR BORROW-FIX-ROUND-001 <findings>: ...` listing the newly accepted programs; land.

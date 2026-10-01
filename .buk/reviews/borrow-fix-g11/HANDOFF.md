# BORROW-FIX-G11 hand-off (implementation stage 1, 2026-10-01)

> Superseded: the finisher completed the ladder, the review round (review-a/b/c-*.md) and the
> landing on 2026-10-01; open items are in backlog-borrow-fix-g11.md.

Branch `slice/borrow-fix-g11`, base origin/main `05a787af` (rebased; the WIP case
commit replayed cleanly). Worktree `F:\Buk-worktrees\borrow-fix-g11`. Scratch
`F:\Buk-worktrees\borrow-fix-g11-scratch\impl1\`. Stopped on the coordinator's
heads-up (context ~295k), before the ladder and the reviews. No run is active.

## Design as built

- **Window markers** (STEER checked): no existing loan-issuing MIR form expresses the
  window for an arbitrary place. The only carrier-based reservation
  (`addIndexedReservations`) needs a MutView carrier, which exists only for a checked
  fixed-array element; MIR has no general address-of value. So two instructions:
  `MirReserveArgument of int * MirValue` and `MirReleaseArgument of int` (`MirModel.fs`),
  classified in every BA3 selector (`values` = [] : they evaluate nothing), plus
  `MirInstruction.argumentWindow` and `MirValue.argumentWindowRoot` (one owner of
  "an operand still names a frame place"). They exist only in SemanticGeneric MIR:
  `MirTransforms.withoutArgumentWindows` replaces them by `MirEvaluate unit` at the
  start of `instantiateWithWork` (indices kept for source points); MIR013
  (`MirFlowVerification`) admits them only at SemanticGeneric with a declared root;
  LLVM emission `invalidOp`s. Materialization maps the value.
- **Lowering** (`MirLowering.lowerExpressionsWithLending`): after an operand is
  lowered and sequenced, if sequencing left it unchanged, it names a place
  (`argumentWindowRoot`) and a later operand `runsCode` (not a constant, local, field
  or Look pass of those), emit a reserve (no source point); after the rest, emit a
  release (or retract the reserve via `retractInstruction` when nothing was emitted
  in between; no release when a later operand diverged). Applies to every user of the
  function (calls, callable calls, captures, aggregates).
- **RR-06c**: `mayWriteRoot` treats a Change/Take pass whose place mentions the root
  (`mentionsRoot`; an element Change is `HirPass(Change, HirUnary(_, a[0]))`) as a write.
- **Solver** (`BorrowAccesses.addArgumentWindows`, called in `generateAccesses` after
  `addStructuredChildReservations`; its uses appended to `LoanUses`): per reserve, a
  carrier-less SharedLoan on the place AND on its stable owned sources (an owned array's
  elements; needed for `rr07-look-owned-array-alias-write`), live on
  forward(reserve, stop at releases) ∩ backward(releases, stop at reserve), used at the
  releases, killed on every edge leaving that region. A reserve naming no place sets
  MIR061 (fail closed).
- **Last argument BR-60** (`BorrowArguments.transientFacts`): a nested pass of a
  compiler-known view formed there (`W(a.AsMutableSpan())`) is a transient fact with
  the view's authority; the view-borrow computation is shared with `createdOrdinary`
  (`knownViewBorrow`).
- Docs: `compiler/borrow-solver.md` (argument-passing row, "P2 without P4", the false
  SEM125 value-equivalence sentence, the facts table, the refinements bullet).

## State

- Build: `pwsh ./tools/buk.ps1 build` green on the current tree (incremental, 0 errors).
- `borrow-matrix run -Path tests/borrow-matrix/g11`: **38/38 ok** (base: 19 ok, 19 wrong
  code). Diagnostics: window conflicts SEM202; `created-token-write` (sequenced and
  last) and the last-argument forms SEM125. Corpus headers of the two created-token
  cases changed to SEM125.
- Before snapshot (base compiler copy `impl1\base-bukc`, 2,632 cases over
  tests/borrow-matrix, the three assessment probe dirs, corpus run/fail memory-safety):
  `impl1\snap-before\snapshot.json`.
- NOT run yet: after snapshot + compare, corpus, smoke set, ArchitectureGate,
  FactProducerGate, matrix store run, format, focused F# tests (ArgumentAuthority,
  MirBorrow), reviews.

## Remaining steps

1. `format`; build; after snapshot with the same `-Path` list (current bukc), then
   `borrow-matrix.ps1 compare -Baseline impl1\snap-before\snapshot.json`; classify every
   difference (a/b/c). Expect new rejections in Std-free probes that write a reserved
   place in a later argument; newly accepted: rr06c (3 cases, 7 -> 42 is a value fix).
2. Corpus (background) + three foreground reviewers; smoke set with all notes'
   additions; ArchitectureGate; matrix store run; fix blocking only.
3. Consider adding focused F# tests (window issue/liveness, failing later argument,
   nested calls) if reviewers ask.
4. Update the G11 row of the Execution status table and RR-06/RR-07 rows (group
   column "fixed"; note RR-06c and the alias-free BR-60 form as respellings) in the
   same squashed commit; land per the notes.

## Open questions / risks

- Std breakage from new rejections and solver cost (one loan per window, plus owned
  sources) are untested; the corpus decides.
- A non-Copy view formed inline as a non-last operand (`F(a.AsMutableSpan(), g())`)
  opens no window (`argumentWindowRoot` does not look through `MirUnary`): a lost
  rejection, not wrong code; backlog candidate.
- An index expression inside a reserved place (`change a[i]` with `i` written by a
  later argument) is read at the call; not covered.
- `parameterOrdered` (G10 backlog): `BorrowArguments.callFacts` sees arguments in
  parameter order; the window follows source order. Not addressed.

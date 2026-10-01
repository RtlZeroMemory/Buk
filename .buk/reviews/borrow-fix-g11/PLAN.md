# BORROW-FIX-G11 plan (argument evaluation: RR-06, RR-07, RR-40's argument sentences)

Prep stage, 2026-09-30. Base `b52324b3`. Worktree `F:\Buk-worktrees\borrow-fix-g11`,
branch `slice/borrow-fix-g11`. No compiler source is edited in this stage.

## 1. What is wrong (reproduced on the base)

38 cases in `tests/borrow-matrix/g11/` (and the same programs as corpus cases
`tests/corpus/{fail,run}/memory-safety/g11-*.buk`). On the base: 19 wrong code, 19 ok,
no internal error.

| Class | Cases (matrix names) | Base |
| --- | --- | --- |
| RR-06: a kept Look place, by-value final contract, written through an alias by a later sequenced argument | `rr06a` (closure), `rr06b` (token), `rr06-kept-look-method-receiver-write`, `-match-argument-write`, `-nested-call-write`, `-field-place-write` | accepted, exit 7 |
| RR-07: a Change place or a lent (by-address) Look place written through an alias before entry | `rr07a`, `rr07b`, `rr07-change-argument-closure-write`, `-method-receiver-write`, `-match-argument-write`, `rr07-lent-look-closure-write`, `rr07-erased-pack-closure-write`, `rr07-look-owned-array-alias-write` | accepted, exit 7 or 21 |
| BR-60 without any alias (new, same rule): a later argument creates a write token of the reserved Change place and writes through it | `rr07-change-argument-created-token-write` (sequenced), `-created-token-write-last` (last argument) | accepted, exit 7 |
| RR-06c (new, found here): `mayWriteRoot` reads a Change pass of a projection of the root as a field or element read, so the place is kept and the by-name write is seen | `rr06c-copy-sequence-element-change-valid` (`F(a, Bump1(change a[0]), 0)`), `-field-change-valid`, `-whole-look-field-change-valid` | accepted, exit 7; must exit 42 |
| Already right (controls) | last-argument forms (SEM125/SEM202), closure literal after Change (SEM125), `lent-look-field-change-before-entry` (SEM125), Astra `p01`–`p03` (42, 42, 7), `copy-sequence-created-token-valid` (42), the FR-08 shape sequenced (42), Change-then-Look of the same root (49, 49), dead-alias and shared-read twins, the three-argument two-phase receiver | ok |

The last-argument FR-08 form (`BL/f09`) is SEM125 on the base and stays as it is
(FR-08 is queued outside the round); only the sequenced form is a guardrail here.

## 2. Design chosen

**The second design, made exact: keep the place, and hold it in the solver from its
evaluation to call entry (one argument window).** Not the P2/P4 snapshot design.

Why not P2/P4:
- P4 needs a new MIR rewrite pass after the summary scheduler and a pending mark. Its
  own soundness sentence ("eliding the snapshot of a lent place is value-equivalent,
  because a later argument that writes ... a lent place is SEM125") is exactly what
  RR-07 disproves, so P4 would still need the window below for every by-address place
  and for every Change place. The window alone also closes RR-06: a kept by-value
  place that nothing may write before entry holds, at entry, the value it had at
  evaluation. One mechanism instead of two.
- The rejections are the same set: P2's snapshot read at the evaluation point meets
  the same live exclusive loan that the window meets.

Why a window and not more argument-rule facts (`carriedFacts` through temporaries):
the argument rule is flow-insensitive and walks sequencing temporaries only. A write in
one arm of a `match` argument (`-match-argument-write`) has no temporary chain to walk.
The solver's liveness covers every shape by construction.

The rule, in one sentence: **a Change argument's place and a kept Look argument's place
are held shared from the argument's evaluation until the last later argument is
evaluated**; later arguments may read the place (two-phase reservation, FR-08), and
nothing may write it, move it or hold live exclusive authority over it in the window.
Call entry itself is unchanged (the existing call accesses and MIR066).

The solver already has what this needs: `Relations` checks `WriteAccess` and live
exclusive loans against a live `SharedLoan`, and `BorrowAccesses.addIndexedReservations`
already builds the same window for a dynamically indexed `change v[i]` (through its view
temporary). A direct place has no carrier temporary, so lowering marks the window.

## 3. Changes, by function

1. `MirModel.fs` (after G10's rewrite): two instruction forms that emit no code,
   `MirReserveArgument of <id> * MirValue` (the place an argument names, at its
   evaluation point) and `MirReleaseArgument of <id>` (after the last argument of that
   call is lowered). Classified in every BA3 selector (`values`: the reserved place is
   evaluated there; `store`, `declaration`, …: none). Every exhaustive match over
   `MirInstruction` gets an explicit arm (about 30 sites: Mir verification and
   transforms, materialization, async, cleanup and flow verification, relation
   inference, the summary scheduler, `Provenance`, `RuntimePlan`, `NativeThreadPlan`,
   `LlvmFunctions` (emit nothing)). MIR contract check: ids unique per function, the
   reserved value is a place, every release names a reserve.
2. `MirLowering.fs`
   - `lowerExpressionsWithLending`: for a non-last argument whose sequenced value still
     names an addressable place (a Change pass, a kept Look pass (`keepLentPlace`), a
     non-Copy Look place, an erased pack of a place), emit `MirReserveArgument` when a
     later argument can run code (not a literal or a plain place read), and emit the
     matching `MirReleaseArgument`s after the last argument is lowered (none when the
     block ended). The last argument stays inline, as today.
   - `mayWriteRoot` stays, as the rule that chooses the snapshot when a later argument
     names the root (so `p01`–`p03` and `copy-sequence-*` keep their values). Fix RR-06c
     in it: a Change or Take pass of any place rooted at `root` writes it (today only
     the whole local does). Soundness no longer rests on it: a by-name write it misses
     now meets the window and is rejected instead of miscompiled.
   - `bodyPassing`, `functionPassing`, `keepLentPlace`: unchanged (S1a's "P2 without
     P4" stays; the window is what makes the kept place sound).
3. `MirParameterPassing.fs` `undetermined`: unchanged.
4. `BorrowAccesses.fs` (after G10): one new producer `addArgumentWindows`, called from
   `generateAccesses` beside `addIndexedReservations`: per reserve instruction, a
   `SharedLoan` issue on `argumentPlace [] value` at the reserve point, with no carrier
   and one explicit loan use at its release point (so it is live exactly on the paths
   from the reserve that reach the release; a failing later argument leaves it). A
   reserve whose value names no place, or without a release, is an invariant problem
   (fail closed). `readArguments`: unchanged (the by-value read stays at the call).
5. `BorrowSolve.fs`: passes the extra loan uses to `solveBoundaryLoans`; nothing else.
6. `BorrowArguments.fs`: `transientFacts` gains one fact: an exclusive view created
   inside an argument's evaluation and consumed there (`W(a.AsMutableSpan())`) is a
   transient Exclusive fact on its source, like a nested `change` pass, so the
   last-argument BR-60 form is SEM125 by rule 1 (the window cannot see a last argument:
   it is evaluated at the call point). `carriedFacts`, `lentFacts`: unchanged; the
   finding's "look through temporaries" is what the window replaces.
7. Docs (RR-40's argument sentences): `compiler/borrow-solver.md` lines 481, 531–538
   (P2 without P4 and its claim), 690–696 (the false SEM125 sentence), 922–925 and
   1019–1022 (kept and snapshotted places); `language/borrowing.md` only if its
   two-phase paragraph lacks the kept Look place (then a one-line notice to "main").

Deleted: no production path is replaced, so nothing but the false sentences (the S1a
comment above `lowerExpressionsWithLending`, the borrow-solver claims). No second
route: the snapshot choice stays in lowering, the window in the solver.

## 4. The BR-60 window, precisely

- Opens at the reserve point (after the argument's own evaluation), closes at the
  release point (after the last sequenced later argument). Live on paths between.
- In the window: `ReadAccess` and shared loans of the place are admitted (FR-08,
  `x.Grow(Len(x))`); `WriteAccess`, `MoveAccess` and any live exclusive loan overlapping
  the place conflict (SEM202 at the later argument, witness the reserving argument).
- At the call point: unchanged. The last argument is covered by loan liveness (an alias
  token used there is live through the window) and by MIR066 (rule 1, with the new
  transient fact).
- A dynamically indexed `change v[i]` keeps its existing indexed reservation.

## 5. Risks

- **Std breakage.** New rejections are: an exclusive loan live across a window, or a
  by-name write of a reserved Change place that MIR066 missed. Both are BR-60
  violations, but Std may contain one; the corpus and the smoke set decide. If Std has
  a valid two-phase shape the window rejects, that is a finding to report, not a reason
  to weaken the window.
- **FR-08.** Guarded by `fr08-sequenced-shared-loan-before-entry-valid`,
  `change-receiver-reads-self-in-argument-valid`, `kept-look-shared-alias-read-valid`,
  `lent-look-shared-alias-read-valid` and the existing
  `argument-authority-nested-look-during-reservation`.
- **Solver cost.** One loan per window. Mitigated by opening a window only when a later
  argument can run code; no `scale` run unless the corpus time moves visibly.
- **Blast radius of a new instruction** (about 30 match sites, templates, async).
  Mechanical; FS0025 finds every exhaustive site. Wildcard sites are read one by one.
- **The gap between the release and the call instruction.** By construction nothing of
  the program runs there except the inline last argument (covered above); the MIR
  contract check asserts that a release is followed, in its block, only by the
  consuming instruction or terminator, or by another release.
- **Rebase on G10.** G10 rewrites `BorrowAccesses.fs` (565 lines), `MirModel.fs` (the
  operator classification, not `MirInstruction`), `BorrowArguments.createdFacts`
  (exhaustive arms) and `BorrowIssue.fs`. My edits are one new function in
  `BorrowAccesses`, two instruction cases and one fact in `transientFacts`; G1a touches
  other functions of `BorrowAccesses` and `MirLowering`.
- **Diagnostic IDs.** The 19 corpus `fail` cases for open findings carry a provisional
  `expect-error: SEM202` (no position); the implementation stage sets the real ID and
  position per case.

## 6. Ordered steps (implementation stage)

1. `git fetch`, rebase on origin/main (G10 landed), build. Base snapshot for the
   guardrail: the one the coordinator names, else my own.
2. `mayWriteRoot` fix (RR-06c); the three `rr06c` cases exit 42.
3. The two instruction forms and every match site; build; `MirEvaluate`-style tests
   stay green (focused: `MirBorrow`, `FactProducerGate`, `ArchitectureGate`).
4. Lowering emits reserve and release; `addArgumentWindows`; the RR-06 and RR-07
   sequenced cases are rejected; FR-08 and the two-phase controls stay accepted.
5. `transientFacts`: the consumed exclusive view; the `-created-token-write-last` case.
6. Set each corpus case's final `expect-error`; focused F# tests (ArgumentAuthority,
   MirBorrow: window issue and liveness, a failing later argument, nested calls).
7. Docs (RR-40 sentences), the execution-status row, the consolidated table rows.
8. The ladder of the writer notes: matrix store, snapshot and compare (classify every
   difference), corpus in the background with the three reviewers, smoke set, gate,
   format; land.

## 7. Open questions

- The window closes before the inline last argument. Sequencing the last argument too
  would make the window exact up to entry, but changes the MIR of every call with a
  Change receiver and an argument; I plan not to, and to rely on MIR066 at the call
  point. The coordinator may overrule.
- SEM202 or SEM125 for a window conflict: I plan SEM202 (the solver's conflict, located
  at the later argument); both are in the cases' expected sets.
- RR-06c and the alias-free BR-60 forms are not in the consolidated table; I treat them
  as RR-06 and RR-07 respellings of this group.

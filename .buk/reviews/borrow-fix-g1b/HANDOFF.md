# G1b hand-off (BORROW-FIX-G1B, 2026-10-01)

Branch `slice/borrow-fix-g1b`, base origin/main `8f8132d5` (rebased; no landing yet). The
WIP commit on the branch is buildable (`buk.ps1 build` green, formatted); this file is
committed with it (force-added, like the other groups' hand-offs). Scratch:
`F:\Buk-worktrees\borrow-fix-g1b-scratch\` (base compiler copy in `base-bukc\`, built at
8f8132d5 BEFORE any edit). No process of mine is running.

## Findings on the base (8f8132d5, base-bukc)

- RR-09a `rr09a-helper-spawn-dead-frame`: accepted, exit 0 (wrong code; child reads a dead
  helper frame). RR-09b `rr09b-helper-spawn-race`: accepted, exit 42 (race).
- WC-08 fx01/fx02 (body-local Look/Change capture): accepted, exit 42 (dead body frame).
- RR-25 `rr25-sem039-helper-spawn`: SEM039 (helper without `fails`: the work literal took
  the helper's ambient failure type). After the RR-25 fix alone it ran with garbage (exit
  32758): it IS a dead-frame program and must stay rejected (by SEM351; coordinator ruling).
- Extra wrong code found: a helper that Look-captures its BY-VALUE span parameter captures
  the address of its own parameter slot (scratch probe `probe-slot-1\slot-look-span-param.buk`
  crashed 0xC0000005). Change parameters are by address (that probe ran 42).

## Why not the stated `[backed_by(self, work)]` on Spawn

Prototyped (Std.Thread ThreadScope.Spawn + Std.Runtime Scope.Spawn stated, plus a reader in
BorrowIssue.callRetentions for the MirStructuredChildStart/MirScopeSpawn primitives;
BorrowForms.call does not classify them as calls, so without a reader the statement had no
effect at all). Result: every valid body spawn became SEM351 (fx01-n, fx02-n, loop-n,
nested-n, the [copy] neighbour): BorrowForwarding.unretained treats a body capture retained
into the body's declared `scope` parameter as an escape (`capturedTogether` needs both to be
captures), and BA8 forbids a Change input as a retention source, so helper param captures
cannot be published either. Prototype reverted completely; Std unchanged (no `.bki` change;
the G2a thread `Spawn` was not touched). So: the MIR fallback.

## What is implemented (uncommitted to main; in the WIP commit)

1. RR-25 (`src/Buk.Semantics/Binding/ConcurrencyBinding.fs: structuredCallback`, replacing
   `structuredWorkType`; caller `BodyBinding.fs`, named-receiver `"Spawn"` arm ~6855): the
   expected work contract (`target.ParameterTypes = [scope; work]`, CallableType with no
   parameters) is resolved BEFORE binding the literal, and the literal is bound with
   `scopedCallback contract.FailureType`. Runtime Spawn path unchanged (ambient type).
2. Scope-body fact: `MirFacts.structuredScopeBodies` (closure literals reaching an invoke of a
   `StructuredCallbackScope` primitive, through stored locals), new total classifiers
   `MirModel.MirValue.closureSource` and `MirModel.MirTerminator.directInvoke` (no catch-all,
   FactProducerGate). `BorrowModel.BoundaryLoanProgram.ScopeBodies`;
   `BorrowRecoveryFacts.ScopeBodyCaptures` (Some capture params when the function is a scope
   body), set in `MirBorrow.fs` (recovery facts construction).
3. The rule: `BorrowAccesses.rejectEscapingChildBorrows`, called from
   `addStructuredChildReservations` (literal arm, plus a new non-literal
   `MirBinary(scope, MirStructuredChildStart _, work)` arm). Every place a structured child
   borrows (Look/Change capture place, loans the capture carries, a Take-captured parameter
   value's incoming borrow; parameter allocator backing excluded) must be a capture parameter
   of a scope body that starts the child on its own declared scope parameter; otherwise
   `BorrowedResultEscape` (SEM351). Skipped in the trusted Spawn declaration's own body
   (`ConcurrencyPrimitive = StructuredChildStart`).
   Consequence (choice, notify coordinator): a helper whose child borrows ANY of its
   parameters is SEM351 (rr09b is SEM351, not the spec's SEM202): BA8 cannot carry a Change
   input into the Change scope, so the helper fails closed. Runtime Scope (MirScopeSpawn) is
   NOT covered: its direct work completes inside Spawn (compiler/borrow-solver.md,
   RuntimePlanModel) — the spec asked for Std.Runtime too; needs the owner if the language's
   concurrent Runtime scope (language/syntax.md) should be enforced now.

## Cases (tests/borrow-matrix/g1b/, 31 files; corpus copies NOT yet written)

Latest run `run-rule-4` (this WIP, before the last header fix): all ok except the header
tool-error in `runtime-change-capture-write-before-finish.buk` (fixed since, not rerun) and
two `known-failure` HIR058 marks (`generic-helper-*`: HIR verifier wants Send for a generic
E; separate follow-up). Rejections (SEM351): rr09a, rr09a-n-helper-parent-backed (now a
reject case), rr09b x2, rr25 original, fx01, fx02, loop-body-local (was SEM202 on base),
nested-inner-body-local-on-outer-scope, helper-forward-span-of-helper-local,
helper-forward-span-of-parent-array (real slot bug), helper-span-write-before-join,
take-span-of-body-local, named-work-body-local (aggregate), scope-closure-outside-scope.
Accepts (42): fx01-n, fx02-n, loop-n, nested-n, rr09b-n (body spawn, write after join),
rr25-n-copy-capture-no-fails, rr25-n-helper-parent-backed-no-fails (captures nothing),
take-span-n, named-work-n, scope-closure-n, runtime-* (4, Runtime unchanged).
Base supplement `snap-base-g1b-2` is STALE for the files rewritten afterwards: retake it
(`borrow-matrix.ps1 snapshot -Path tests/borrow-matrix/g1b -Jobs 2 -Bukc <scratch>\base-bukc\bukc.exe`; lib is at base).

## Remaining steps

1. `borrow-matrix.ps1 run -Path tests/borrow-matrix/g1b -Jobs 2`: all ok.
2. Corpus copies `tests/corpus/{fail,run}/memory-safety/g1b-*.buk` (`// corpus: fail|run`,
   `// deps:`, `// expect-error: SEM351 @ l:c` from the matrix outcome, `// expect-exit: 42`);
   skip the two HIR058 known-failure cases in the corpus.
3. Ladder via `heavy.ps1`: whole corpus (expect some existing ThreadScope corpus/F# cases to
   change if they capture helper parameters: classify each), smoke set with ALL writer-notes
   additions (+ `ThreadScope|RuntimeScope|NativeConcurrency`), ArchitectureGate (incl.
   FactProducerGateTests: BorrowAccesses has no new catch-all; check function size of
   `rejectEscapingChildBorrows`), whole matrix `run -Path tests/borrow-matrix`, format.
4. Snapshot after (scope: tests/borrow-matrix + the three probe dirs) and `compare` against
   `F:\Buk-worktrees\coord-20261001\snap-2e06e46e\snapshot.json` + the retaken supplement;
   expect G11B's own differences (main moved 2e06e46e -> 8f8132d5) besides ours.
5. One review round (3 foreground buk-reviewers; (a) hunts missed retention: the Apply/
   closure-outside-Scope family, Take/copy of views, nested scopes; and lost acceptances:
   helper param captures are now rejected), blocking fixes, squash, land; update only the
   G1b row of the Execution status table and the RR-09/WC-08/RR-25 rows.
6. Follow-ups to queue: HIR058 for generic ThreadScope helpers; Runtime Scope retention
   (owner decision); the BA8 gap (helper Change-param capture is fail-closed SEM351).

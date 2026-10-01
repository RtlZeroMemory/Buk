# BORROW-FIX-G1C hand-off (writer 1, 2026-09-30)

Stopped at the 300k-token boundary before the review round, as the coordinator's
budget rule requires. Branch `slice/borrow-fix-g1c`, base `origin/main` `97e8287d`.
Worktree `F:\Buk-worktrees\borrow-fix-g1c`, scratch `F:\Buk-worktrees\borrow-fix-g1c-scratch`.

## State of each finding

| Finding | State | Detail |
| --- | --- | --- |
| WC-17 | **fixed, probe-verified** | Root cause: `RuntimePlan` sized a scope slot's capture storage from instruction roots only, so a child start nested in a call argument (`Handle(take scope.Spawn(...))`, a terminator operand) got no storage and its environment was written past the slot. Fix: `RuntimePlan.structuredChildStarts` walks every instruction and terminator value transitively (`MirInstruction.values`, `MirTerminator.blockValues`, `Pipeline.valueChildren`); `RuntimePlan.structuredCaptureEnvironment` is the one owner of the environment shape; `LlvmConcurrency` (`MirStructuredChildStart`) now fails closed (`invalidOp`) when the slot plan has no storage for a closed work's environment. |
| CS-24 | **fixed (fail closed), control verified** | `LlvmConcurrency` retained `Thread.Spawn`: `captureArgument` reads `unit.Abi.ParameterPassing[target]` and refuses (`invalidOp`) a capture the work takes by address. No ABI change: `MirParameterPassing` and `AbiPlan` are untouched; `[copy]` and `[take]` captures stay by value. |
| WC-18 | **open, root cause located** | Not specific to `ThreadScopeOutcome`: any generic function with `use x = <List of a MustDrop generic element>` leaks the list backing (exit 103 = the allocator's leak trap). Minimal repro: `src-probes\g2b.buk` in the scratch (`func Drain[E](take events: List[ThreadScopeEvent[E]]) { use owned = take events; }`). In the non-generic copy the `use` cleanup is `MirStaticCleanup` calling the list type's synthesized cleanup function (element discharge + `MirStorageReclaim`, see `llvm.txt` fn_212 in `probes\b1-wc18-nongeneric`). In the generic instance `MirMaterialization.fs` about line 2575 (`MirRegisterCleanup(cleanupId, MirStaticCleanup ...)`) replaces the static cleanup by `MirIntrinsicCleanup(.., MirListDischargeRemaining)` when the concrete owner is `MirList`/`MirOwnedArray`; its expansion (`MirTransforms.fs` about 2789) is `MirUnary(op, MirTransfer(true, ..owner))`, which retires the owner for the reclaim pass (`primitiveWithWork`, `retirements` about 1865), so no `MirStorageReclaim` follows (see `probes\b1-wc18-generic-consume-empty-body\llvm.txt` fn_216). Fix candidates: (1) in materialization keep a static cleanup and point it at the concrete list type's cleanup function when one exists; (2) make the intrinsic list discharge keep the storage owner live so the reclaim pass reclaims it (check `MirLowering.fs` 3328, which can produce the same intrinsic cleanup for non-generic code, and `MirCleanupVerification`). Decide which after checking whether a non-generic `MirIntrinsicCleanup(MirListDischargeRemaining)` reclaims today. |
| IE-31 | open, reproduced | Four programs: HIR058 (`HirExpressionVerification.fs` 2372-2428, Runtime `Scope.Spawn` with a Change capture), HIR046 (MustDrop `Child` across a panic edge), HIR010 twice (2931-2935, `change h.F` of a `func change` field). Binder/HIR disagreements; the binder either rejects with a source diagnostic or HIR admits. Not triaged further. |
| IE-39 | open, reproduced | HIR026 "invalid call signature" (`HirExpressionVerification.fs` 1330-1380) for `func Wrap(take f: func take()): func take()`; the control (no borrow conflict) fails the same way. |
| IE-40 (MIR062) | open, reproduced | `MIR062 relation contract of function#206 was not produced` for a `Scope[Span[u8]]` body `fail a.AsSpan()`; the control fails the same way. Its producer is probably `MirRelationInference.fs`, which G2a owns: if so, keep the cases with their marks and tell the coordinator G2a must take it. |

## Cases

- `tests/borrow-matrix/g1c/` (16 programs): `wc17-*` (3) and `cs24-*` (2) pass; the other 11
  carry `known-failure` marks (WC-18 wrong-code, IE-31/39/40 internal-error). Remove a mark
  with its fix (a stale mark fails the run).
- `tests/corpus/run/borrow-fix-g1c/` (4) and `tests/corpus/fail/borrow-fix-g1c/` (1): the WC-17
  and CS-24 cases. Corpus cases for WC-18 and the IE findings are NOT written yet (they would
  fail); derive them from the matrix cases when fixed.

## What ran, on which build

- Base compiler copy: `<scratch>\base-bukc\bukc.exe` (built from `97e8287d`).
- One-program probes (`<scratch>\probe.ps1 -Case <file> -Name <new dir> [-Bukc <exe>]`):
  - base: wc17 two-handles-look 0xC0000005, two-handles-change-disjoint 0xC0000374, one-handle 42;
    wc18 x3 exit 103; ie31 HIR058 / HIR046 / HIR010 x2; ie39 HIR026 x2; ie40 MIR062 x2;
    cs24 control 42, cs24 look-capture SEM227.
  - candidate (before Fantomas): wc17 x3 exit 42; cs24 control 42, look-capture SEM227;
    wc18 still 103.
- `pwsh ./tools/buk.ps1 build`: green before `format`; rebuilt after `format` (see the commit).
- NOT run (the gate was saturated for over an hour; two queued runs of mine never got a
  slot and I stopped them by PID): the before/after snapshot and `compare`, the matrix run
  of `tests/borrow-matrix`, the corpus, the smoke set, `Category=ArchitectureGate`.
  No before snapshot exists: take it with `-Bukc <scratch>\base-bukc\bukc.exe`.

## Remaining steps

1. WC-18 (P1): choose and implement the fix above; remove the three marks; add corpus run cases.
2. IE-31, IE-39, IE-40: triage each owner; fix or hand to the owning slice with the marks kept.
3. Before snapshot on the base copy, after snapshot, `compare`, classify every difference
   (expected: only the g1c cases change; no newly accepted program so far, because WC-17 and
   CS-24 change no verdict).
4. Test ladder of the writer notes (corpus once, smoke set plus
   `ThreadScope|RuntimeScope|NativeConcurrency|NativeCallable|ThreadBoundary`, architecture
   gate, matrix run, format). `ThreadBoundaryTests` lines 140-160 build a `StructuredSlots`
   plan by hand and must still pass.
5. One review round (three foreground reviewers), blocking fixes, backlog file, then update
   the G1c row of the Execution status table and the findings' rows, squash, rebase, land.

## Risks

- `RuntimePlan`'s slot layout now includes the environments of nested starts, so
  `CaptureEnvironments` can hold more entries than before for existing programs (layout only
  grows; `structuredSlotTypes` still checks the offsets against LLVM).
- The fail-closed checks are `invalidOp` in the backend (an internal error, never silent
  wrong code); no test reaches them because the plan and SEM227 prevent the states.

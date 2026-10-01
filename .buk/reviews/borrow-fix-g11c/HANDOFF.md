# G11C / BORROW-FIX-G11C handoff (2026-10-02)

Branch `slice/borrow-fix-g11c`, base origin/main `03a74854`. Scratch: `F:\Buk-worktrees\borrow-fix-g11c-scratch\`
(base compiler copy `base-bukc\bukc.exe`; probe helper `probe.sh <newdir> <base|cand> <file.buk>`; snapshot summarizer `cmp.py`).

## State of the findings

- Item 1 (exclusive checked subslice / borrowing MoveOnly result in a non-last argument, wrong code): fixed for
  MutableSpan/MutView results, view structs, plain structs, Option and tuple results (probes in
  `review-a/src1`, `review-c/src6`, `cases3/ctl-*`: change forms SEM202, controls 42).
  - `src/Buk.Mir/MirLowering.fs`: `isBuiltinView`, `requiresCleanupWith` (requiresCleanup = requiresCleanupWith false),
    `borrowedMoveOnly` (not Copy, carriesView, no cleanup when builtin views own nothing), `snapshotValue` (new arm moves a
    borrowedMoveOnly `MirInvokeSuccess` into a carrier local), `sequenceValue` (a Take of the fresh carrier is a retiring
    pass; the three non-Copy call arms route their InvokeSuccess through `snapshotValue`).
  - `src/Buk.Mir/BorrowArguments.fs` `carriedFacts`: places rooted at an invoke-result carrier (non-snapshot
    ArgumentTemporary whose value is `ValueCall.InvokedCall`) are not observed as carried (they are created facts);
    this fixes the self-conflict SEM125, also inside aggregates (`.Some(carrier)`, tuple, struct literal: review a F2, now 42).
- Item 2 (List GetDisjointMut selection after `Touch(change values)`): NOT wrong code. Touch's body accesses nothing;
  a Touch that writes (AddReserved) is SEM202 on base. Marks replaced by `accept 42`
  (g11c/list-selected-reuse-after, g11b/exclusive-slice-list-later-change). Coordinator notified.
  Review c F3 / a: the headers say "access summary is a read (BA9 item 17)"; reword to "Touch's body accesses
  nothing, so its summary is empty" (a read-only Touch, e.g. `v.Count()`, is SEM202). Add that read neighbour as a case.

## BLOCKING, open (found after the reviews, current build)

- **MIR056 internal error (new):** a Take-retiring carrier of a NON-builtin-view type (Holder struct, Option[MutableSpan])
  followed by a LAST argument that is a non-panicking call: `TO(WO((change m)[0..2]), Zero())`, `TH(WH(...), Zero())`
  -> `internal: MIR056 invalid storage transfer placement` (base: accepted 42). Probes:
  `F:\Buk-worktrees\borrow-fix-g11c-scratch\cases3\z-TO.buk`, `z-TH.buk`, `review-b\probes\m3\v5-option-mutspan-control.buk`.
  With `Bump(change b)` as the last argument (an invoke) all 8 controls `cases3\ctl-*.buk` run 42.
  Cause: MirCleanupVerification.invalidTransferPlacement / validTransferValue: a retiring transfer of an owner-shaped value
  before a later argument that may exit (the unsequenced last MirCall) is rejected. Check the MutableSpan form too
  (`z-MS.buk` has a typo: write `FM((change m)[0..2], Zero())`).
  Candidate fixes: restrict `borrowedMoveOnly` carriers to what MIR treats as non-owning (retirementCopy in
  MirCleanupVerification) or sequence the later operand; keep the fix in snapshotValue/sequenceValue.
- **Review b F1 (leak) is closed** by `requiresCleanupWith`: `review-b\probes\m4\w1-viewstruct-owned-look-const.buk`
  is back to base's fail-closed MIR046 (base parity, not new).

## What ran (on commit 37ecbcb5 unless stated; the working tree has later changes, committed as the handoff commit)

- Build green; format clean.
- Shared snapshot base (base-bukc) `snap-base2`, candidate `snap-cand2` (37ecbcb5 + predicate whitelist version):
  13 diffs / 1,703: 12 base-unsafe acceptances -> SEM202, i22-nested-subslice internal MIR061 -> accept 42 (its
  expect-verdict; IE-19, G2 group: tell the coordinator). The current predicate has NOT been snapshotted.
- Whole corpus: started on 37ecbcb5 but the binaries were rebuilt during the run; its log
  `borrow-fix-g11c-scratch\corpus1.log` is not valid evidence. Rerun.
- Not run yet: smoke set (+ notes' additions), ArchitectureGate (FactProducerGate passed in review b on 37ecbcb5),
  matrix run with 0 stale marks.

## Reviews (one round done, on 37ecbcb5): all three BLOCKED

- a (rules): F1 Option/tuple/union wrong code (now fixed), F2 aggregate self-conflict lost acceptance (now fixed),
  F3 diagnostic wording. Confirmed excl-later-read rejection and i22 acceptance; catch-path SEM125 false rejections
  newly accepted (`review-a/src6/catch-ctrl.buk`, `src8/catchl-ctrl.buk`): list them as newly accepted.
- b (code): F1 view struct with an owned field leaked (now fail-closed), F2 predicate too narrow (now carriesView-based),
  F3 `retires` inferred from shape (minor), F4 comments (minor).
- c (tests): F1 holder/Option (now fixed), F2 callable-result and interface-result carrier cases missing, F3 header
  wording, F4 missing controls (match-arm, match-value, inner-call, three-middle, generic-callee, later-read,
  element-array), corpus mirror for the direct Take, two-subslice cases (`FML((change m)[0..2], At((change m)[1..3]))`
  newly SEM202, base 42), F5 SEM202 text names the callee.

## Remaining steps

1. Fix MIR056 above; add `cases3` controls (ctl-*, z-*) and the change forms (holder, Option, tuple, view struct,
   view struct with owned field as fail-closed or run case) to `tests/borrow-matrix/g11c` + corpus mirrors.
2. Add review c F2/F4 cases and reword the F3 headers.
3. Rebuild; small matrix run of g11c; shared snapshot (or use `F:\Buk-worktrees\coord-20261001\snap-03a74854\snapshot.json`
   as base) and compare; classify (list catch-ctrl acceptances and two-subslice rejection).
4. Ladder: whole corpus, smoke set with all notes' additions, ArchitectureGate, matrix run (0 stale), format.
5. Backlog file `.buk/reviews/borrow-fix-g11c/backlog-borrow-fix-g11c.md` (minor findings above), Execution status row
   "2 (follow-up) | G11C / BORROW-FIX-G11C" after the G11B row, squash, land.

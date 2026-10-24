# C1-7 handoff (from C1-6, Muse; rotation at CO-R149 gate mid F1/F2/F3 fix)

> Addendum (same session resumed, then re-rotated): session
> `f3e998bd-b8c2-4a8b-8a46-242389112ace` was resumed with a continue order,
> but `machine.ps1` still refuses every run for this uuid
> (`compactions=1 -> ROTATE`, verified 2026-10-24 22:3x GST on an attempted
> rebuild). CO-R15 forbids building/testing any other way, so this session
> cannot execute the fix. **The coordinator must spawn C1-7 in a NEW
> session** (fresh uuid, ctx 0). Nothing else changed: the trace print was
> re-added and removed again; `git diff 64dd4ffab -- src/` is still empty;
> all steps below stand as written. First action for the new session:
> re-add the `C17DBG` print (verbatim in git history of this file's
> sibling scratch `.buk/c1/tools/c17-build-dbg.ps1` flow: print at
> `MirRelationInference.fs` inside the `MirInitializeLocal|MirStoreLocal`
> arm, before the `match`; the exact block is in the C1-6 transcript and
> trivially retyped from the "Trace note" section), `buk.ps1 build` +
> `grants` + `.buk/c1/tools/c17-dbg3.ps1`, read the `hh`/`tt` store shapes,
> remove the print, then implement per "Design".

## Identity and state

- Writer C1-6 (Muse, session `f3e998bd-b8c2-4a8b-8a46-242389112ace`), rotated at
  the CO-R149 gate (1 compaction) during the rev-c1-4 fix order (CO-R164).
- Branch `slice/borrow-closeout-002-c1-001`, worktree
  `F:/Buk-worktrees/borrow-closeout-002-c1-001`. Pushed head before this
  checkpoint: `64dd4ffab` (FIXED #10+#16, see below). This checkpoint commit
  adds only this handoff; the tracked source tree is otherwise exactly
  `64dd4ffab` (a temporary `C17DBG` trace print in `MirRelationInference.fs`
  was removed before committing; verify with `git diff 64dd4ffab -- src/` =
  empty). Untracked scratch under `.buk/c1/` is preserved in the worktree.
- Built status: the worktree compiler was rebuilt once WITH the since-removed
  `C17DBG` print (env-gated, inert without `C17DBG=1`); rebuild at the
  checkpoint head before trusting any binary (`buk.ps1 build` + `grants`).

## #10 / CO-R128 + #16 / CO-R135 (landed at 64dd4ffab, FIXED sent)

- #16 final mechanism = the one scanner arm only:
  `MirRelationInference.elementRootOf` roots
  `MirSpanIter|MirMutableSpanMut|MirSpanNext|MirMutableSpanNext` at the span
  local, merged into the checked-token `MirUnary` arm (span back under the
  60-line ceiling; formatted). Checkpoint part (a) (borrow-side derived-write
  join in `BorrowRecovery.recoverLoadedLocal`) was REMOVED: flow-insensitive,
  it over-rejected 4 FN2 valids with SEM202 (`fn2-forward-change-token`,
  `fn2-stated-prior-payload`, `exchange-old-payload-backing`,
  `bp-r262a-callable-input-writes-token-storage-valid`); ablation proved every
  #16 cell still SEM351 native+oracle without it (incl. new direct-read probe
  uY4). rev-c1-4 independently confirmed the removal non-load-bearing.
- Evidence at `64dd4ffab`: focused shadow 333/333 (TRX
  `.buk/test-results/63a9829638794f3eae6f11eb9a201906`), Production 143/143
  (TRX `c6f4c737da0047bca4426665dc3b72be`), corpus shadow 6018/6018 (TRX
  `a99ca0834fe6400babe21bb10ffa119d`, run pre-format on identical semantics;
  formatted tree re-verified by focused+`check` PASS), tracked matrix c1
  44/44, BP-R233 identical (118 set recorded 11; 139+169 sets 0 differing
  native+oracle via `.buk/c1/tools/c16-diffres.py` vs `old-*.json`
  snapshots). Census #16 + #10 rows in
  `roadmap/assessments/borrow-closeout-002/members/c1-matrix.md`.

## Current order: FIX F1, F2, F3 (CO-R164) — state

Report: `F:/Buk/.buk/orchestration/borrow-closeout-002/reviews/rev-c1-4-r1.md`.
Probes: `F:/Buk-worktrees/rev-c1-4/.buk/rev/{p,q,v,sf}`.

- F1 [P1] **#17 SplitAtMut**: `let (hh,tt)=m.SplitAtMut(1)`, writes through
  `hh`/`tt` (iterator or GetMutChecked) are not element writes of the
  scanner; frame view escapes a returned/Change/param local collection.
  ToString path, on main too, shadow-assert accepts.
- F2 [P1] **#18 GetDisjointMut**: `var arr=m.GetDisjointMut(ind)` tokens not
  rooted; temp Box written through `arr[0]` escapes (reviewer native 42,
  oracle poison; on my borrow-matrix run BOTH ran -572662306 — accepted
  wrong code either way).
- F3 [P3] **MirMutableSpanSlice family**: my new probe uZ1
  (`(change m)[0..1]` then iterator Replace, return array) runs **1**
  native+oracle at `64dd4ffab` — reachable and unsound, same class. Slice
  surface = change bracket range `(change m)[0..1]`
  (RangeBinding `boundSpanSlice`, exclusive via `Change` passing).

### Regression-before-fix: DONE (at 64dd4ffab, log `.buk/c1/c17pre.log`)

Staged `.buk/c1/c17x/` (reviewer p01, p14, p02b, p19, p19b, p20, p02d with
`// deps:` headers added by `.buk/c1/tools/c17-stage.py`; v05; my uZ1 slice,
vZ1 slice-valid, vZ2 disjoint storage-Box valid) + `.buk/c1/c17sf/`
(split-u/v). Run via `.buk/c1/tools/c17-probes.ps1 -Tag c17pre`
(results `.buk/c1/runs/c17pre{n,o}*`):

- native: p01 run 1, p14 run 1, p02b run 1, p19 run 47, p19b run 47,
  p20 run 145 (=42 expected: stale), p02d run -572662306, uZ1 run 1;
  twins v05/vZ1/vZ2 run 42. Oracle: same acceptances; p20 run 0
  (native/oracle diverge), p02d -572662306 both.
- sf split-u wrong-code run 1 in BOTH library modes native+oracle;
  split-v 42 everywhere.

Acceptance after fix: every u probe rejected (SEM351 at caller, per #16
shape) native+oracle; v05/vZ1/vZ2/split-v run 42; sf-u rejected both modes.

### Design (researched, NOT implemented)

Order invariant (BP-R236): provenance from the operation's own borrow
semantics, NOT an op-name list. The MIR model CAN express it today — no
QUESTION needed — via `MirOperation.valueClassification typeDefinitions value`
(`src/Buk.Mir/MirModel.fs:1655`; returns `{Operand; Classification}` with
`Loan`, `ExclusiveUse` (`ExclusiveLoanUse|ReceiverMutationUse|ExclusivePartitionUse`),
`PreservesPlace`, `Backing`). Key table rows: unary ~1294-1381, binary
~1383-1543, `classifyPartition` 1286 (`ExclusivePartitionUse`, no loan),
`classifyMutation` 1278 (`ReceiverMutationUse`), `classifyLoan` 1213.

Current `elementRootOf` (`MirRelationInference.fs:134-199`, span of nested
`elementRoots` is 54/60 — little headroom): follows
`checkedPredecessorValue blocks stored |> defaultValue stored |> unwrapped`,
then matches op-name arms. `checkedPredecessorValue` (`MirFacts.fs:2065`)
ALREADY reconstructs `MirBinary` for checked terminators incl. an explicit
GetDisjointMut arm (2093). `rootLocal`/`operandOrigin` (lines 33-52) already
root the raw SplitAt/GetDisjointMut/Slice binary operands via SameOrigin —
the gap is purely (i) no arm in `elementRootOf` matches
partition/slice binaries, and (ii) tuple destructure projections
(`hh`/`tt` stores, shape UNCONFIRMED — see trace note).

Proposed rule (replace the two op-name arms in `elementRootOf`):

1. Classification arm: match
   `MirOperation.valueClassification typeDefinitions followed`:
   yield `local, rootLocal (unwrapped usage.Operand)` when
   `Classification.ExclusiveUse ∈ {ExclusiveLoanUse, ExclusivePartitionUse}`
   (covers AsMutableSpan, Mut, MutableSpanNext, GetMutChecked,
   FixedArrayIndex-MutView via result type, BoxGetMut, SplitAt,
   GetDisjointMut, MutableSpanSlice/Prefix/Suffix with MutableSpan result)
   OR (`PreservesPlace && Loan.IsSome && holdsWriteToken followed.Type`)
   (covers MutableSpanIter: Shared loan + preserves place; iterator struct
   holds a MutableSpan field). Excludes ViewReplace/ListNext
   (`ReceiverMutationUse` — result is old/moved payload; FN2-critical),
   SpanNext/SpanIter/GetChecked shared results (can't write; today's
   SpanIter/SpanNext rooting is inert — verify against focused+corpus).
   `holdsWriteToken`: local recursive walk over `typeDefinitions`
   (fields/cases/tuples) for `MirMutView|MirMutableSpan`, visited-set
   guarded. (`RelationInferenceCatalog.WriteTokenHolderTypes`,
   `MirRelationCatalog.fs:29`, exists but `elementRootOf` has no catalog or
   `fixedArrays`; partition arm needs no type test, so fixed-array result
   of GetDisjointMut needs neither. Thread the catalog only if the local
   walk proves insufficient.)
2. Projection arm (destructure): stored value `MirField(operand, _)` (after
   `unwrapped`; check also `MirCasePayload` — already a separate arm) whose
   type holds a write token (hh: MutableSpan directly,
   `MirParameterPassing.writeToken`) → yield `local, rootLocal operand`.
   Chain then resolves tuple local → split operand root. CONFIRM the actual
   destructure store shape first (trace below); if hh is instead stored
   from an invoke-success/tuple pattern in one step, adapt the arm to that
   shape — do not guess.
3. Keep: FixedArrayIndex-MutView special arm becomes subsumed by rule 1
   (binaryClassification by result type) — delete only after probes show
   identical verdicts; keep `MirLoadLocal`-writeToken and `MirCasePayload`
   arms unchanged.

Risks to watch (reviewer's): do not regress valid twins v05/v06 or corpus
split/disjoint pins; FN2 prior-payload valids (part (a) lesson); span
ceiling (`elementRoots` 54/60 — extracting a helper like
`elementWriteRoot blocks typeDefinitions stored` frees room; previous
extraction pattern `loadedDefinitions`). Run `buk.ps1 format` before
evidence, then re-check spans (fantomas collapsed the #16 pattern line).

### Trace note (why destructure shape unconfirmed)

`bukc emit mir` on fs packages prints only a CodegenReady summary
(func#/terminators). A temporary env-gated `C17DBG` print inside
`elementRootOf` was built, but three trace attempts produced no lines:
package build cache layers (`BUK_CACHE_DIR`/`BUK_CACHE_KEY_DIR` fresh dirs +
moving `out/` via `.buk/c1/tools/c17-dbg3.ps1`) and a moved `.buk` grant
dir (re-grant inside the script) — the last attempt was stopped by the
rotation gate before running. Next: rerun
`pwsh ./tools/buk.ps1 build` (after re-adding the print) +
`.buk/c1/tools/c17-dbg3.ps1` via machine.ps1 light; read
`.buk/c1/fs/f1p01/dbg.log` for PutS (func with `checked-MirMutableSpanSplitAt`)
and `f2p02d` for PutD. fs packages: `.buk/c1/fs/f1p01`, `f2p02d` (staged by
`.buk/c1/tools/c17-mirdump.ps1`). Remove the print before any evidence run.

### Remaining steps for C1-7 (exact)

1. Rebuild checkpoint head + grants; rerun
   `.buk/c1/tools/c17-probes.ps1 -Tag c17pre` sanity (optional, results
   exist), confirm destructure shape via trace above.
2. Implement the rule in `elementRootOf` (+ helper extraction if span
   needs), `format`, build+grants.
3. Rerun `c17-probes.ps1 -Tag c17fix`: all u SEM351 native+oracle, twins 42,
   sf-u rejected both modes. If a cell still runs: trace that function
   (name the missing reader); if a valid rejects: CO-R164 says stop only if
   fix would touch do-not-touch (C2 caller-default, FIX-1 forwarding,
   C11 element-copy arms) — otherwise refine the rule within
   `elementRootOf` (likely suspects: BoxGetMut new rooting, dropped
   SpanIter rooting, projection arm overreach).
4. Pins via `.buk/c1/tools/mkpins.py` (stage dir pattern
   `.buk/c1/c16pins-a|b/spec.txt`): fail pins p01 (iterator), p14 (tt),
   p02b (checked token), p19/p19b (Change), p20 (param), p02d (#18),
   uZ1 (#17-class slice); run twins v05, vZ1, vZ2; matrix cases
   `tests/borrow-matrix/c1/r3f1-sf-u-splitat-iter-local` +
   `r3f1-sf-v-splitat-iter-valid` from `.buk/c1/c17sf/split-{u,v}` (headers
   already carry expect-verdict SEM351 / run 42). Naming: `c1-splitat-*`,
   `c1-disjoint-*`, `c1-slice-*`.
5. Evidence (serialized, machine.ps1): #10/#16 sets
   (`.buk/c1/tools/c16-step1.ps1`, `c15-r233.ps1`, `rev4.ps1`,
   `r233all.ps1` — BP-R233 tables must match baselines: 118 set recorded
   11, 139+169 0 differing via `c16-diffres.py` vs
   `.buk/c1/runs/old-{rev4n,rev4o,r233n,r233o}.json`; reviewer sets re-run
   by rev-c1-4, but diff them locally if time permits), tracked matrix c1
   (`c16-matrixc1.ps1`), focused shadow+Production (`c15-focused.ps1`;
   expect 333+new pins), ONE corpus shadow (`c15-corpus.ps1`, ~17 min
   heavy), `check`.
6. Census rows #17/#18 + fix rows in `c1-matrix.md` (propose keys
   `soundness/splitat-element-write-escapes`,
   `soundness/disjoint-token-element-write-escapes`; owner C1, found on
   main; members never edit census.json). Commit
   `BORROW-CLOSEOUT-002-C1-001: ...` + `Co-Authored-By: Muse Code
   (muse-wonder-full-1.0)`, push, append FIXED to
   `F:/Buk/.buk/orchestration/borrow-closeout-002/muse/events/c1.md`,
   end turn: `FIXED c1: #17 SplitAtMut + #18 GetDisjointMut + slice family
   | head <sha> | ctx ~<n>k`.

## Scratch map (`.buk/c1/`)

- `c17x/` (probes above), `c17sf/` (split-u/v), `runs/c17pre*`, `c17pre.log`.
- `tools/c17-stage.py`, `tools/c17-probes.ps1`, `tools/c17-mirdump.ps1`,
  `tools/c17-dbg*.ps1` (trace attempts), `fs/f1p01`, `fs/f2p02d`.
- #16 scratch retained: `c15m16*`, `c16pins-a|b`, `tools/c16-*.ps1`,
  `tools/mkpins.py`, `tools/sum.py`, `tools/r233.py`.
- No runs, monitors or `bukc-host` processes of mine remain (rotation-time
  check: work list empty). Probes that need same-depth fs packages:
  `tools/c15-fs.ps1`.

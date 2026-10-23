# C2 completion matrix (BORROW-CLOSEOUT-002-C2-001)

Base `3cf422e1c`. Design: [c2-design.md](c2-design.md). Status values: open, pinned, fixed, carried.
"Base" = executed on the base compiler by C2-1 (light runs, borrow-matrix tool, both library modes).

| Row / item | Verdict | Base result | Regression (fails before) | Unsafe twin | Evidence | Status |
| --- | --- | --- | --- | --- | --- | --- |
| `false-rejection/source-free-undescribed-template-own-backing` (Pair probe) | already closed on base (R236f-i) | `sf-open-element-pair-valid` 42 both modes (matrix, oracle build) | probe stays the case ref | `closeout-b/sf-open-element-pair-escape` SEM351 both modes | `.buk/c2/mx-r1-*` | open (pin to add) |
| same row, SwapSlot cell (FfiTests BP-R263b) | REPAIR (fact 1: the instance spills the Replace exchange into two single-use locals, so `replacedBacking` missed it and recovery's upper bound named `next`; MirRelationInference.spilledExchange) | SEM358 cross-package both modes (base); in-package 42 (comparison skipped) | `closeout-b/sf-generic-replace-slot-valid` (SEM358 on base, 42 both modes + oracle after); FfiTests cell re-pinned to 42 cross-package | `closeout-b/sf-generic-replace-slot-scratch-escape` SEM351 both modes | focused 2985/2985 shadow-assert (TRX `.buk/test-results/0e9bf04ed9ca44c68bd5947cfd16d875/`); Std explain-borrow diff 0 over 20 packages; closeout-b matrix 14/14 ok both modes | fixed |
| `false-rejection/slot-box-option-open-item-sem351` | already closed on base (FIX-5) | storage probe 42 both modes (matrix, oracle build) | `run/borrow-closeout/open-element-slot-box-option-storage` (42, oracle) | `fail/borrow-closeout/open-element-slot-box-option-scratch-escape` SEM351 @ 91:9 | focused TRX above | pinned |
| BP-R236a callable-only open results (Map/Filter-like user templates) | NEW (DeferredOpen) | to probe | user Map/Filter template valid twin | open-element callable escape | | open |
| `precision/collect-into-list-template-iterator-backing` (BP-R268, CO-R12 Q1) | NEW (DeferredOpen on `result`, or C1 element segment) | template `BackedBy(result,[iterator,storage])` | SharedWeakTests re-pin to `BackedBy(result,[storage])` + DeferredOpen | `fail/memory-safety/bp-r245-collect-view-items-write` | fallback: carry with record | open |
| BP-R236 invariant as assembly backstop | NEW | | forged `.bki` without the D entry refused | forged with extra D runs | ProjectionHostile/TrustBoundary cell | open |
| `.bki` cohort step relation-4 / projection-22 | NEW | | codec round-trip test | malformed atom refused | focused projection/import classes | open |
| `false-rejection/concrete-look-source-stated-retention-read-as-access` | REPAIR (with next row) | SEM351 on probe `fix5-concrete-look-source-retention-valid` | pin `run/` | `fail/memory-safety/generic-interface-retention-open-input-escape` | | open |
| `residual/stated-retention-look-source-read-as-access` | NEW (reading) | | `fix5-template-stated-retention-read-as-access` | same as above | | open |
| `residual/export-check-skips-non-explicit-backing` | NEW (check), after SwapSlot fact | | instance with BackedBy extra located | same as above | | open |
| `residual/trusted-stub-trap-body-plain-reading` (BP-R269) | NEW | | fi12-spawn-s1/s2 pins | `fail/borrow-fix-g1c2/ie31-runtime-spawn-change-capture-parent-write` | | open |
| `precision/opaque-holder-mutview-take-slot-SEM351` | NEW | SEM351 (probe `tw-r2-opaque-struct-mutview-valid`) | pin `run/` | scratch twin (today MIR056 row, C11) | | open |
| BP-R257e per-path retention union (f2-mutB SEM202) | REPAIR | to probe | f2-mutB valid | f2 escape twin | closure route after C11 HIR023 (MERGE-BASE) | open |
| Test adequacy: `lendh-mutate`, `dl1`, `dl2` (+ `dl3` valid) | pin | reconstruct from rev-closeout-b r4 (probe dir gone) | corpus pins | twins | | open |
| BP-R233 rerun (closeout-b, rev-closeout-b, rev-fix-5 pins) | evidence | | | | before IMPLEMENTED of any relaxing fix | open |
| Borrow-matrix sample once before READY | evidence | | | | heavy | open |

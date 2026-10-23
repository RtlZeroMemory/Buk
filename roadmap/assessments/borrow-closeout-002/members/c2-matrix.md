# C2 completion matrix (BORROW-CLOSEOUT-002-C2-001)

Base `3cf422e1c`. Design: [c2-design.md](c2-design.md). Status values: open, pinned, fixed, carried.
"Base" = executed on the base compiler by C2-1 (light runs, borrow-matrix tool, both library modes).

| Row / item | Verdict | Base result | Regression (fails before) | Unsafe twin | Evidence | Status |
| --- | --- | --- | --- | --- | --- | --- |
| `false-rejection/source-free-undescribed-template-own-backing` (Pair probe) | pin | `sf-open-element-pair-valid` 42 both modes | pin as `tests/borrow-matrix/closeout-b/sf-open-element-pair-valid` | `closeout-b/sf-open-element-pair-escape` (rejected both modes) | oracle build owed | open |
| same row, SwapSlot cell (FfiTests BP-R263b) | REPAIR or NEW, pending design fact 1 | SEM358 cross-package both modes; in-package 42 (comparison skipped) | FfiTests cell re-pinned to run 42 cross-package | scratch-slot SwapSlot escape (to write) | | open |
| `false-rejection/slot-box-option-open-item-sem351` | pin | storage probe 42 both modes | `run/borrow-closeout/open-element-slot-box-option-storage` | `fail/borrow-closeout/open-element-template-scratch-escape` | oracle build owed | open |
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

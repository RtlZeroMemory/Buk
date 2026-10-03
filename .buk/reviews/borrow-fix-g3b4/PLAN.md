# G3B4 plan (with-update: w03, IE-35 w03p, FR-27)

Owner: `ConstructionBinding` (carriesWithUpdate / completeWithUpdate / rebuildWithUpdate), called from
`BodyBinding` WithUpdateExpression(Take, ...). No HIR/MIR change: the rebuild shape reuses the
verified destructuring `match`.

| Item | Base outcome (probe) | Decision / fix |
| --- | --- | --- |
| w03 `use k = take h with {all fields}`, `h` an exact cleanup owner | accepted; LLVM runs Close on the retired `h` AND on `k` (two Closes; the carrier form closes once) | located SEM118: replacing every field of a cleanup owner keeps nothing of it (no field carries the obligation); a match destructure would be SEM170 too |
| w03p same on a Take parameter | HIR046 internal | located SEM118 (+ SEM170 on the parameter) |
| FR-27 several non-Copy fields move / non-Copy field replaced / all replaced (non-cleanup owner) | SEM118 | rebuild: Copy replacements bound first (single-arm matches, may read `p`), then `match transfer p { complete product pattern }`, non-Copy replacements in the arm (SEM118 if one reads `p`; SEM173 if a transfer precedes an exit), then the bindings move |
| fr27-two-list-fields original | SEM118 + SEM173 | the SEM173 is the construction `Cfg { A: Mk(), B: Mk(), ... }` (may-panic operands after a transfer), a separate fail-closed rule; the case binds the Lists first |

Consumers probed: local, Take parameter, `use` value (carrier keeps one Close: observable case),
partial vs total replacement, Copy vs non-Copy replacement reading the source, loop, may-panic
replacement, `return take p with` (see HANDOFF), Look parameter (SEM207 unchanged), field chain
(SEM118 "owned local source", unchanged).

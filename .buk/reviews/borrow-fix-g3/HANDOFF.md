# BORROW-FIX-G3 handoff: G3a landed scope, G3b remaining

Base of G3a: origin/main 0b8d48bd (G11C). Branch slice/borrow-fix-g3. Scratch: F:\Buk-worktrees\borrow-fix-g3-scratch\ (base compilers base-bukc = 00f81d0e, base2-bukc = 0b8d48bd; probe batches p0..p4; reviewer probes rev-a, rev-b, rev-c).

## G3a (this slice)

- WC-09: a Box reclaim or a Shared payload whose backend discharge (LlvmCleanup.dischargeOwnedValue / reclaimOwnedValue) would reach a MustDrop root without an exact @cleanup is MIR055 (`dischargeLosesObligation` in src/Buk.Mir/MirFlowVerification.fs). Those programs were accepted with the obligation lost. A payload WITH an exact cleanup is closed by the discharge (LLVM checked; observable cases wc09-generic-*-close-observed) and stays accepted. The lost shapes stay known-failure MIR055 pending the generic MustDrop model.
- IE-12 twin: `func Drop(take x: Handle) { }` is SEM170 (was infrastructure HIR046): BodyBinding decides fallthrough before the synthetic Unit return.
- Proposed decision row BF-G3 (development/decision-log.md): the generic MustDrop model, recommended option (3), a structural bound in GC4's family. Needs the owner's explicit ratification. Do not implement before it.
- IE-12 (gp01, gp02) and IE-36 (generic let) stay MIR055, marked known-failure in tests/borrow-matrix/g3 and pending BF-G3.
- Backlog: .buk/reviews/borrow-fix-g3/backlog-borrow-fix-g3.md. Its first item, the closure sibling of the SEM170 fix, is cheap.

## G3b (next writer): remaining findings, all non-generic

1. IE-35 and FR-27 (BA14 ratified) share one mechanism, the with-update transfer.
   - Code: BodyBinding.fs `WithUpdateExpression(Take, …)` (about line 5495) and ConstructionBinding.completeWithUpdate.
   - Today: one non-Copy unchanged field is moved as a carrier (`BoundTransfer(true, disarm, p.f)`), which consumes `p` whole. Two or more moved fields, or a replaced non-Copy field, give SEM118. With every field replaced, the product never reads `p`: a take parameter gives infrastructure HIR046, and a `use` source keeps its own Close.
   - BA14: one transfer, all remaining non-Copy fields move, and replaced non-Copy fields are disposed of as an assignment would dispose of them.
   - Suggested route: reuse the aggregate retirement that tuple destructuring already has (ConstructionBinding.completeTupleBinding; MirCleanupVerification.aggregateRetirementShape, which expects projection pairs followed by a retire marker), so the with-update moves each non-Copy field out and then retires `p` once.
   - Probes (scratch p0): fr27-two-list-fields (SEM118 SEM173), fr27-replace-list-field (SEM014; check the probe first), w03-use-with-replace-all (accepted; check that Close runs once), w03p-param-with-replace-all (HIR046). R5 probes: F:\Buk-worktrees\ownership-ice-001-scratch\r5c-tests\cases\w01..w12 and rv-a\w4*.
2. IE-13 and the non-generic IE-37: the MIR disposition of owned temporaries (MIR046 at MirFlowVerification "owned invoke result requires/lacks an immediate disposition"; the MIR lowering of temporaries owns the fix).
   - Probes in scratch p0, MIR046: md01, md02, p01-look-temp, p02-look-tuple, s03-temp-field-read, s06-look-arg-temp-field, ie37-keep-makel-binary.
   - a02-async-aggregate-arg is MIR052.
   - The generic discards p12 and ie37-generic-discard belong with BF-G3: mark them, do not fix them.
   - p10 and ie37-generic-wrap-discard give SEM149 (correct; a probe header issue only).
   - Spec: roadmap/slices/MUSTDROP-INLINE-TAKE-ARG-001.md.
3. Process (fix-round writer notes): cases first; base snapshot of the current main (shared scope); every probe as a corpus case plus a matrix case under tests/borrow-matrix/g3b; ladder; one review round; land.

Probe harness: `pwsh ./tools/borrow-matrix.ps1 run -Path <dir> -Jobs 2 -Output <F: dir> [-Bukc <base bukc>]`. Single-package MIR/LLVM: the helper F:\Buk-worktrees\borrow-fix-g3-scratch\mk.sh, then `bukc authority grant buk.toml Buk.Std.Kernel Buk.Std.Memory` and `bukc emit llvm buk.toml`, with BUK_CACHE_DIR and BUK_CACHE_KEY_DIR set to scratch.

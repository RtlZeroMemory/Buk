# S13 closure inventory

This is the bounded publication record for S13-CLOSURE. It records executed
evidence, not a promotion of the remaining callable, partition, resource or
fresh-process work described by the wider S13 scope.

| Acceptance surface | Owning change | Executed evidence | Disposition |
| --- | --- | --- | --- |
| Checked disjoint validation has one ordinary owner | `src/Buk.Mir/MirTransforms.fs` materializes finite bounds/distinctness predicates after concrete specialization; `src/Buk.Mir/MirModel.fs` transports them as typed MIR values | `BorrowRelationNativeTests`: request order, K=0, K=1, out-of-bounds and duplicate cases | Implemented for concrete fixed extents; O(K²) is the ratified small-K algorithm |
| LLVM is not the checked algorithm owner | `src/Buk.Backend.Llvm/LlvmTerminators.fs` consumes the typed checked operation after the ordinary source validator has completed and materializes request-ordered views; `LlvmPrimitives.fs` emits only authenticated constant fixed-array projections used by MIR proof metadata | `pwsh ./tools/buk.ps1 build`; native disjoint tests pass | Implemented; source owns validation and typed failure mapping, while LLVM performs no collection-specific validation or predicate recomputation |
| Typed MIR transport and hostile identity rejection | MIR arity transport updated through facts, flow, authority, cleanup, relation, async, codegen and verifier paths; canonical owner identity is retained through specialization and authority capture; exact imported declaration identity is required by source binding | `pwsh ./tools/buk.ps1 test -Filter "FullyQualifiedName~CompilerPrimitiveInventoryTests|FullyQualifiedName~ProjectionConcurrencyTests|FullyQualifiedName~ProjectionFormatTests|FullyQualifiedName~BorrowRelationNativeTests|FullyQualifiedName~IteratorTests|FullyQualifiedName~MIR verifier rejects forged typed disjoint failure identity"` — 154/154, plus `MirVerifierTests` 59/59 | Implemented and green |
| MustDrop collection consumer | `tests/Buk.Tests/IteratorTests.fs` checks that the explicit Discharge policy materializes two items in source order and routes each item through its selected cleanup owner | `pwsh ./tools/buk.ps1 test -Filter "Collect materializes MustDrop"` — 1/1 | Focused regression green; cleanup remains intentionally owned by the selected policy |
| File/read/parse/collect consumer | `IteratorTests.fs` compares direct `Error = AppError`, `MapError`, and explicit loop routes over valid and malformed files, with source-present and same-process source-free reruns | `pwsh ./tools/buk.ps1 test -Filter "file read parse Collect"` — 1/1 | Focused regression green; success result 42 and independently observed malformed payloads 254 and 255 on both source-present and same-process source-free runs. The existing real cleanup-counter test is cited separately; no fresh-process claim |
| Documentation/tooling overlays | Four accepted S13 documentation batches integrated in manifest order | Staged-file SHA-256 checks matched each accepted manifest; coordinator callback sent `TOOLING DESIGN INTEGRATED` | Integrated; drafts and source semantics were not changed |
| Capability/state reconciliation | `status/stdlib-capabilities.json`, `status/project-state.json` | This inventory plus final strict receipt | Bounded `std.disjoint-mutable-access` implementation evidence recorded; broader S13 remains limited |

## Findings and dispositions

- COORD-S13-01: the MustDrop test no longer returns an unconditional constant;
  it checks that both collected items materialize before returning the observed
  count-derived result. The selected `Discharge` implementation remains the
  cleanup owner.
- COORD-S13-02: the file experiment now includes a typed parse failure,
  direct `Error = AppError`, `MapError` conversion and explicit loop routes.
  Its success result is 42; malformed payloads 254 and 255 are independently
  observed in source-present and same-process source-free runs. The cleanup
  counter is established by the separate real MustDrop collection test, not by
  this parse-result oracle.
- COORD-S13-03: the protocol inventory already names the canonical
  `Buk.Std.Kernel/Std.Kernel/interface/Discharge` identity; no compatibility
  alias was added.
- COORD-S13-04: earlier review suspicions about ordinary-function relocation and
  same-named foreign imports were confirmed against the pre-fix tree, then
  closed at their owners. `CanonicalDisjointFunctionIds` now survives
  specialization/authority capture, and source binding requires the exact
  authenticated declaration key. `MirVerifierTests` covers relocation of a
  valid typed term into an ordinary function.
- COORD-S13-05: the final bounded record does not claim the wider S13 matrix.
  ZST runtime, growth/removal/reset/release, panic/allocator-failure cleanup,
  source-deleted/fresh-process distribution, Linux qualification and the
  remaining partition/resource lanes remain explicit follow-on work rather
  than unresolved defects in this closure.
- The original coordinator reports under `.buk/product-workers/S13/reviewers/`
  remain immutable. Fresh strict review reports and the publication receipt are
  appended to the private S13-CLOSURE handoff, not substituted for this record.

## Explicit limits

This closure does not claim full callable-result inference, all partition and
lending consumers, fresh-process distribution, Linux native qualification, or
completion of the remaining Runtime/Pool/Clone lanes.

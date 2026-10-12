# FRONT5 source-coordinate transport, S5-R21

12 October 2026 (Asia/Tbilisi). This is the minimal active HIR metadata seam,
after import checkpoint `0dd12965`, for MIR5's total identity/range transport.
Per-body HIR lowering/admission remains open. No golden recapture is authorized.

Exact production regions for the coordinator's verbatim MIR5 copy:

- `Binding/BodyReuse.fs`: public `Coordinates` with `Spans` and optional own-body
  span; `remapCoordinates` retains equal canonical owners and drops conflicts.
  Existing `spans`, `holds`, `span`, `encode` and `decode` algorithms are unchanged.
- `SemanticModel.fs`: `DeclarationModuleTable.SourceBodies` stores raw known
  ordinary body spans, avoiding a model dependency on later BodyReuse types.
- `Binding/Binding.fs`: initializes that field and derives spans from existing
  explicit declaration/template headers through `BodyReuse.span`. Generated
  functions are excluded here and retain their existing ID1 declaring owner.
- `Hir/HirModel.fs`: `HirProgram.SourceCoordinates` carries the typed descriptor map.
- `Hir/HirLowering.fs`: reconstructs one table through `BodyReuse.spans`, accepts
  only held spans, assigns generated closure/defer descriptors through
  `GeneratedOrigin.Declaration`, and local instances through their explicit
  template identity. The source-free builtin fixture has an empty map.
- `Imports/ImportedGenericHir.fs`: remaps existing descriptors at both current
  canonical function-completion boundaries. It invents no imported origin.

Unknown/imported origins and header-affecting bare-fails bodies have no descriptor;
conflicting canonical owners lose theirs. Missing entries require reuse refusal.
No display name, counter or range containment infers an enclosing source owner.
MIR5 owns UncheckedMir transport and typed identity/source-table rewriting.

Final focused execution: 6/6, zero skips, TRX
`b4ae4a10726442279ad1587ee381a5ff`; raw log
`.buk/front5-g2/coordinate-final-focus.log`. Four HIR rows cover moved bodies,
other-body positions, closure/defer ownership, missing/header-affecting sources
and equal/conflicting canonical owners. One existing BodyReplay positions row
and one real imported generic-completion/refusal row also pass. Release rebuild
has zero warnings/errors; Fantomas passes. The earlier five-row seam execution
also passed (`7d24e6d2ad1c41099f104e3125c665b0`). An initial qualified record-label
build error was corrected with a type annotation before these executions.

The 5,320-row corpus/import/replay run and numeric/host sample belong to the
preceding import checkpoint, not to this later metadata delta. This seam has
focused evidence and its final check; it is not READY, S3, a heap gate, jobs
parity or a new timing claim. S5-R22 orders generation-2 rotation here.

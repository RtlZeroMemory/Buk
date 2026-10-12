# FRONT5 source-coordinate transport, S5-R21

12 October 2026 (Asia/Tbilisi). This is the minimal active HIR metadata seam,
after import checkpoint `0dd12965`, for MIR5's total identity/range transport.
Per-body HIR lowering/admission remains open. No golden recapture is authorized.

S5-R24 adds the declaration/application domain repair in generation 3. Before
repair, the actual relocating-application fixture loses Main's declaration
descriptor (0/1, zero skips, TRX `436aa986325540bcb0b6b5c0a5d7d341`). The
failure is preserved in `.buk/front5-g3/coordinate-alias-before.log`. The new
finite matrix below passes on the settled repair; generation-2 evidence is
separate provenance.

| Contract | Scenario | Exact expected outcome | Evidence |
| --- | --- | --- | --- |
| Declaration/application domains | Relocate an application onto Main, before and after an earlier declaration and generated closure/defer; nested generic completion | Main and every declaration/generated header retain their own descriptors; relocated and discovered applications equal their explicit templates and fresh completion; HIR admission passes | Relocation theory, four rows passed |
| Unknown origin refuses | Remove the actual template descriptor while an old application descriptor exists | Main retained; template and completed application descriptors absent; HIR admission unchanged | Same theory, all four passed |
| Conflict refusal | Equal and unequal owners for one application; absent and application-only template origins | Equal owners merge; unequal/unknown application absent; original declarations retained | Coordinate collision row passed |
| Position translation | Shift earlier ordinary body; own-body, declaration and other-body positions | Existing encode/decode translates own/declaration positions and refuses another body | Existing coordinate and BodyReplay rows passed |
| Imported origin refusal | Real admitted imported generic completion | Imported template/application descriptors absent, local descriptors present | Existing ImportFacts whole-layer row passed |

Exact production regions for the coordinator's verbatim MIR5 copy:

- `Binding/BodyReuse.fs`: public `Coordinates` with `Spans` and optional own-body
  span; `withApplications` inherits explicit template owners and drops conflicts.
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
  template identity using `withApplications`. The source-free builtin fixture
  has an empty map.
- `Imports/ImportedGenericHir.fs`: preserves descriptors on actual declaration
  and generated headers, discards stale application entries and derives the
  final applications through `withApplications` from their completed template
  origins. Neither application-alias boundary remaps declaration metadata.

Unknown/imported origins and header-affecting bare-fails bodies have no descriptor;
conflicting canonical owners lose theirs. Missing entries require reuse refusal.
No display name, counter or range containment infers an enclosing source owner.
MIR5 owns UncheckedMir transport and typed identity/source-table rewriting.

Generation-3 final focused execution: 10/10, zero skips, TRX
`76b2f0b76a584c72ac6d6b8a7042b552`; raw log
`.buk/front5-g3/coordinate-focus-settled.log`. The earlier selections are
preserved: `14122fde2dfe46958a2c8ec6f1bda49d` (6/7; added empty defer fixture
rejected SEM154) and `b85b084bfa9042bd923a3d532d2d4673` (9/10; added nested
generic fixture omitted explicit take and was rejected SEM120). Both fixture
errors were corrected; neither was a production invariant failure. Compiler
and test Release builds have zero warnings/errors; Fantomas passes. Repository
check passes, with architecture 33/33, zero skips; raw log
`.buk/front5-g3/coordinate-check.log`.

Generation-2 focused execution: 6/6, zero skips, TRX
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

S5-R29/S5-R31, 13 October 2026: the sole Binding SourceBodies producer now
checks the existing reuse input's Queries.Retained. Ordinary one-shot maps stay
empty. HirLowering and ImportedGenericHir return Map.empty before descriptor
preparation when no source map exists; no new signature, flag or lowering route.
Coordinate fixtures explicitly use retained binding. BodyReplay's fresh oracle
uses a newly empty retained executor and asserts zero prior entries/hits/replays
and every demand computed; all full-field comparisons remain. The actual driver
one-shot test checks empty raw maps/no Body records, complete native outputs,
diagnostics/work versus fresh retained/reused, emitted BKI bytes/work, ordinary
admission and equal hostile effect-claim rejection. SOURCE-COORDINATE-TRANSPORT1
records the deliberate internal metadata/stamp difference by mode; full hashes
and MIR5 classification remain mandatory before goldens.

Final guarded source selection 23/23, zero skips: TRX
`95ecaacdbc0545fca6bb0b5db14c4dfd`, including all 13 BodyReplay facts (their
corpus full-field assertions and edit/refusal sequences), eight coordinate rows,
one actual imported completion/refusal and one direct one-shot parity fact.
Earlier focused 11/11 TRX `16dcdf9ae01a4c50b2841506dca45180` predates the added
emitted BKI/work assertion. Release builds have zero warnings/errors. An initial
ImportFacts fixture indentation/format error is preserved and corrected.
Exact guarded regions are the prior seam plus Binding SourceBodies guard,
HirLowering's empty-source fast path and ImportedGenericHir's empty-map fast path;
MIR5 retains its sole stable-key producer and all own transport regions. No
R28 walker has been copied into this branch yet; successor consumes it verbatim.

Guarded checkpoint `check` passes with architecture 33/33, zero skips, TRX
`39f5b2dde8e74eca95145d780a4616d0`; raw `.buk/front5-g3/guard-check.log`.
Exact current source regions: Binding SourceBodies guard at 1930–1946;
HirLowering sourceCoordinates 398–430 (empty check 401), constructor field 597;
ImportedGenericHir sourceCoordinates 1261–1277 (empty check 1262), field 1299.
The prior BodyReuse.Coordinates/withApplications API and model fields remain
unchanged. MIR5 copies these exact FRONT-owned regions without its own second
producer or replacement of the mandatory stable-key map. S5-R35 closes this
generation at the guarded checkpoint; no larger HIR migration has started.

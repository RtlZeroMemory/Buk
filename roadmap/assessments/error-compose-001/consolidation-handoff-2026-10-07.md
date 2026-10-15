# Worker C consolidation handoff — 7 October 2026

## Frozen state and authorization

This is an **incomplete implementation handoff**, covering DERIVE-001,
ERROR-COMPOSE-001, TRY-MARKER-001 and EXEC-ERGO-001. Passing focused evidence
does not complete these slices. No final reviewer, review attestation or S3
receipt exists for this candidate. No capability ledger is promoted by this
handoff. Astra alone handles interim integration.

The human asked the coordinator to have workers open PRs without completing
all checks or bugs, report their state, integrate the progress, then use one
consolidation worker to complete functionality, tests and closeout. Worker C
verified that authorization in coordinator chat
`01a10c05-e046-7782-a881-b4529be9fe50`, human turn
`01a116eb-3c7a-7030-a620-205e4c3834a8`. It authorizes this incomplete draft and
interim integration; it supplies no final validation evidence.

- Worktree: `F:/Buk-worktrees/error-compose-001`.
- Branch: `slice/error-compose-001`.
- Base and pre-handoff HEAD: `4972dbcc5f7c74685849201647009906e4d4f860`.
- Frozen implementation tree before handoff documentation:
  `7df36c76ae6d20910e5bea93ab1d63e3da01cb95`.
- That tree's content digest:
  `95d7fe2d322042c897dbad42107a2bcdd39bfd29f75dacd1d1dbd8f5fa30eb15`.
- Harness-computed review tier: **C**.
- Final commit, tree and clean tracked status are reported in the PR and the
  HANDOFF message after this file is committed; a file cannot contain its own
  containing commit hash.
- No implementation or review subagents were spawned. No invocation remains
  active. No implementation change follows the final eighteen-case run.

The last executed validation command was:

```powershell
pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~FailureSetTests|DisplayName~failure-set-'
```

It executed **18 cases: 18 passed, 0 failed, 0 skipped**, and exited 0.
The incremental Release builds and ReadyToRun user-compiler publication
succeeded with zero warnings/errors. Log:
[failure-set-partial-catch.log](F:/Buk-worktrees/error-compose-001/.buk/failure-set-partial-catch.log).
TRX:
[final focused results](F:/Buk-worktrees/error-compose-001/.buk/test-results/9342bed05d78420e852402d407c9c3ea/k3nig_NULLPTRXDE_2026-10-07_19_09_02_net10.0.trx).

## Decisions and canonical contracts

The [decision log](../../../development/decision-log.md) contains the accepted
owner-delegated choices; retain them when reconciling the combined tree.

- **D13:** vacuous From is SEM382 with CAN014 removing only that selector;
  unary generic producers are not vacuous merely because an instance lacks a
  requirement. Explicit `fail` marks its own edge, but failing calls computing
  its operand still need `try`. Proven `Never` calls are exempt. Redundant
  `try` is judged at visible template-contract checking, with no new warning
  solely because an instance substitutes Never. D12's closure boundary and
  two-step Result re-entry remain authoritative.
- **D15/D17:** worker A owns empty-product construction. Zero-case unions are
  admitted but current derives are vacuous; fieldless struct Eq/Hash/Ord are
  meaningful. Scalar Hash stays SC8/HASH-001 work. Six ordinary conditional
  Box/List Eq/Hash/Ord conformances in Std.Memory belong to C. Observe logical
  contents, lexicographic order and ordered hashing; exclude addresses,
  providers, capacity, spare/moved storage, implicit Copy/Clone/allocation or
  privileged representation access. Prove ordinary recursion first, then the
  actual published wrappers with sources deleted.
- **D19:** remove only temporary Box Look/Change parameter bans across
  source/imported binder, interfaces, HIR and MIR. Look is shared and Change
  exclusive; neither transfers/reclaims the caller's Box. The precision
  worker owns the separate nested-storage SEM150 mechanism. Other SEM149 and
  SEM153 restrictions remain owned and checked.

The four slice specs and their named canonical language/compiler/Std owners
remain the acceptance checklist. In particular ERROR-COMPOSE-001 explicitly
requires generic duplicate typed-arm diagnosis, bare private `fails`, nested
Result member arms, API-diff behavior, adapter migration and native pipeline
acceptance. These are not optional follow-ups.

## Implemented and actually exercised

Evidence below is bounded to the fixtures that ran, at their recorded states.
The complete retained TRX inventory is in
[execution evidence](execution-evidence-2026-10-07.md); the
[manifest](README.md) gives the chronological diagnoses for major rounds.

- **Derive:** ordinary consuming From, generic wrapping, duplicate aliases,
  vacuous-selector diagnostics, structural Eq/Ord, represented-enum ordering,
  missing field/prerequisite diagnostics. A derived generic conformance was
  executed natively and through an actual source-deleted consumer. Ordinary
  non-Copy Box Eq/Ord observation ran natively using independent allocations,
  then reused the owners after comparison. Recursive Box/List proof and the
  production Std.Memory wrappers are still absent.
- **Markers:** dedicated missing/redundant marker, nested-call, explicit-fail,
  Never, closure boundary and Result re-entry cases ran. The valid generic
  Selectable canonical repair/fingerprint case passed. Early fixture errors
  are recorded as failures rather than acceptance.
- **Box authority:** direct shared read and Change ran natively. Generic
  interface use and a returned View ran through a source-deleted consumer.
  A native Resource counter proved caller cleanup once for its fixture. This
  does not cover the entire conflict/escape/consumption matrix.
- **Execution:** four dedicated cases passed, including concrete Direct
  selection, warning/fix, generic specialization and a source-deleted
  Readers.SelectableSlot/Run[R] library with a consumer-owned Direct
  conformance returning 42. The builtin fixed-array/range redundant-await
  fix also passed after a focused repair.
- **Failure sets:** flattening, stable ordering, deduplication, authenticated
  Never elimination, singleton collapse, scalar injection and subset failure
  diagnostics passed. Native set-to-nominal per-member direct From,
  generic collapse, typed member arms, merged captures and partial-catch
  forwarding passed. A generic library with `fails E | A` executed as 42,
  deleted library and consumer sources, then compiled and executed its
  published consumer as 42, exercising both singleton collapse and reorder.
  The final focused eighteen cases all passed.

No current claim covers owned failure payload destruction, all authority
boundaries, every ABI target, malformed projection budgets or the full repo.

## Implemented mechanisms with incomplete verification

The code below is committed progress; its full contract remains unqualified.

**Derivation:** new `Binding/CompilerDerivation.fs` expands ordinary
conformances before normal resolution. Requirement synthesis uses a finite
least fixed point and `TypeNormalization.provesPrerequisites` shared by binder,
HIR and MIR. `MirTransforms` retains selected prerequisite/ancestor producers.
Borrowed generic union pattern locals retain Look authority without Take or
copy spills. GR1 growing-recipe rejection and complete explain provenance
remain unfinished.

**Try/await:** `BodyState` owns handling/propagation scopes and closure edges;
call admission emits SEM410 and await admission SEM411. CAN019/CAN020 insert
or remove the precise marker through AST/fingerprint edits. Execution bodies
carry selected calls, demands, callable types, intrinsic/runtime facts in
`SemanticModel`, `BoundFlow`, `ImportedGenericHir` and `HirFacts`.
`DeclarationCompletion` supplies source/imported application dependencies
through the existing selection/SCC owners. HIR independently checks those
facts; the published execution ceiling remains distinct from concrete
selection. `Execution.redundantAwaitFix` supplies CAN021 to ordinary and
builtin iteration paths.

**Failure identity/catalog:** new `StableIdentity.fs` owns the finite stable
key grammar, extracted from projection. The semantic catalog supplies one
structural identity walker, including positional generic conformance heads;
the former projection-only head walker is deleted. Actual parameters retain
their conformance/member owners. Standalone source uses `buk.source` identity
when there is no RawFfi package name; actual authority is unchanged.
The catalog iteratively flattens and deduplicates sets, rejects cycles,
removes authenticated Never and sorts ordinal stable keys. Bounds are 65,536
work units and depth 128. Zero members produce Never, one collapses, two or
more produce ordinary unary tagged-sum cases using the semantic allocator.
Frozen HIR/MIR lookup never allocates missing products.

**Failure handling:** `Syntax.fs` carries the type syntax and typed patterns;
closure parameter parsing preserves closing `|`. `PatternBinding` translates
typed selection into ordinary case/binding patterns, applies SEM386 for a
nonmember and preserves member authority. Ordinary coverage checks explicit
source duplicates/unreachable arms. `BodyBinding` merges captured failures,
computes residual members and uses `FailureBinding.forwardingMemberArms` to
build ordinary generated fail arms. Partial capture keeps the outer `try`
obligation. `BodyCapturedFailure`, HIR and MIR use their phase catalogs for
the same normalized capture identity. MIR's common `captureFailure` injects
all supported call/explicit-fail/Result/storage primitive edges into their
canonical capture target. Closure propagation now uses the ordinary failure
conversion selector instead of an identity-only rule.

**Conversion/materialization:** `BoundFailureSet` and
`HirFailureSetConversion` hold flat identity/direct-From member plans.
`DeclarationCompletion.resolveFailureConversion` is the only conversion
selector; it never searches a From chain. HIR checks endpoints/member rows
independently. MIR dispatch tests every source tag, including the final one,
then ordinary payload consumption/construction and cleanup; invalid final
tags end in MirUnreachable. Materialization remaps tags/tests/payloads after
canonical reorder/collapse, preserves consume transfer, folds constant
branches and uses existing unreachable-block pruning.

**Projection/layout:** set contracts and member conversion rows are encoded,
verified and imported. Current cohort is
`buk-0.1|projection-19|generic-ir-9|relation-2|async-abi-1`.
`ProjectionTypeIndex.declarationTypeReferences` is the shared dependency
owner; symbolic layout coverage follows canonical dependency closure rather
than a blanket application fallback. `PackageCompilation` resolves structural
sets through actual stable keys. Generic source-free acceptance now passes;
broader malformed/import/layout regression matrices have not run.

## Confirmed unresolved failure

### C01 — Direct Map/Filter/Collect pipeline

- Reproducer: `test -Filter 'Category=Corpus&DisplayName~iterator-direct-pipeline'`;
  fixture `tests/corpus/run/iterator-direct-pipeline.buk`, retained
  [failure-set-build.log](F:/Buk-worktrees/error-compose-001/.buk/failure-set-build.log).
- Expected: the ordinary Counter Map(+1)/Filter(even)/Collect pipeline compiles
  with `try`, without `await`, and returns 42 (logical sum 12).
- Actual at the last run: SEM095 says type argument `i32` for
  `InvokeMapTransform.SourceItem` carries cleanup and requires MustDrop.
  This fixture has not been rerun after later failure-set repairs.
- Owners: `DeclarationCompletion` available constraint/application mapping,
  `TypeNormalization`, `FunctionApplications`, `OwnershipObligations`, and
  Std.Kernel Map helper item cleanup facts.
- Latest diagnosis: a generic/associated item cleanup fact is retained while
  display says i32. Trace the canonical selected argument and its constraint
  substitution. Adding speculative Copy/MustDrop bounds or changing the
  callback's Look mode is not a demonstrated repair; IT10 is outside scope.

## Missing functionality and unfinished contract work

Each item states a successor reproducer or filter; proposed fixtures below
were **not executed** and are not confirmed runtime failures.

### C02 — Bare private function and closure `fails`

- Reproducer: add private `func F(): i32 fails { return try ReadA(); }` and
  a bare-fails closure; add the public/bodyless/interface/trusted/foreign/unsafe
  rejection matrix. Start with `FailureSetTests` and `TryMarkerTests`.
- Expected: private bodies infer a normalized set, including generic/SCC
  dependencies; forbidden boundary forms fail with a located diagnostic.
- Actual: parser always expects a type after `fails`; no inference syntax,
  header state or body/SCC inference mechanism was implemented.
- Owners: `Syntax.fs`, declaration signatures/completion, BodyState/closure
  binding, failure summaries, HIR and projection boundary contracts.
- Diagnosis: this is absent functionality, not a marker workaround. No
  alternative hypothesis or patch has been tried.

### C03 — Generic duplicate typed arms and residual collapse

- Reproducer: generic `fails E | A`, catch arms `error: E` and `error: A`,
  instantiate `E = A`; also partial `error: A` with residual `E` and instantiate
  `E = A`. Repeat with library sources deleted.
- Expected: the first reports an explicit now-duplicate arm; generated
  forwarding arms in the second may become unreachable without an error.
- Actual: source arms lower to ordinary case patterns, losing explicit typed
  selection provenance; specialization currently folds/prunes collapsed
  branches. Dedicated cases have not been implemented or run.
- Owners: PatternBinding, Bound/Hir pattern models, imported generic capsules,
  application normalization/diagnostics and MirMaterialization.
- Diagnosis: retain semantic typed-selection facts through authentic capsules
  and check them at specialization. A wrapper proposal was researched only;
  it is not implemented. Source-span heuristics cannot classify imported
  synthetic patterns, and an unchecked privileged flag is not acceptable.

### C04 — Set shape inference/unification

- Reproducer: inferred generic arguments from set-bearing callable/function
  signatures with reordered, repeated and collapsing members; `FailureSetTests`.
- Expected: inference agrees with explicit application normalization.
- Actual: `matchShape`/`tryUnify` have no FailureSet shape support; current
  tests use explicit arguments. Order can change under substitution.
- Owners: `Types/TypeNormalization.fs`, FunctionApplications and callable
  signature inference.
- Diagnosis: do not zip unordered symbolic sets as if their order were fixed;
  no inference algorithm or new reproducer has run.

### C05 — Nested Result member arms, attempt and closure capture matrix

- Reproducer: `match` over `Result[T, A | B]` with nested typed member arms;
  attempt merging A/B; multi-failure closures, source-deleted variants and
  partial-catch canonical fixes. Extend FailureSetTests/TryMarkerTests.
- Expected: the same normalized member selection/coverage and marker contracts
  apply at every handler/re-entry boundary.
- Actual: common capture/closure conversion code exists, but this acceptance
  matrix and nested-Result pattern plumbing are not demonstrated.
- Owners: PatternBinding, BodyBinding, ClosureBinding, FailureBinding,
  HirExpressionVerification, MirLowering and generic projection.
- Diagnosis: ordinary capture and partial-catch fixtures passed; do not infer
  nested pattern, closure, native or source-free acceptance from them.

### C06 — Owned failure cleanup and canonical ABI/authority contracts

- Reproducer: native counters for non-Copy failure members through injection,
  subset/per-member From, catch/attempt/partial forwarding and generic collapse;
  source-deleted equivalents and malformed HIR/MIR/projection negatives.
- Expected: every payload is moved/destroyed exactly once, authority/backing
  stays explicit, set tags/layout match canonical ordinary sum contracts.
- Actual: current native failure fixtures use small enum payloads. Generated
  set MoveOnlyRoot/MustDropRoot flags are false and rely on payload cleanup;
  root-admission/representation behavior has not been fully qualified.
- Owners: SemanticTypeCatalog/OwnershipObligations, HIR ownership/contracts,
  MIR flow/cleanup/borrow/materialization, LayoutPlan/RuntimePlan, projections.
- Diagnosis: the previous final-tag MIR026 gap is repaired and scalar native
  tests pass. That does not prove resource cleanup or all ABI targets. Keep
  verifiers independent and strengthen malformed canonical-order/Never/nested
  set/case-name/discriminant/root-flag coverage; never weaken them.

### C07 — Stable identity, projection and layout completeness

- Reproducer: Projection/Generic/NativePublished tests with associated types,
  const/constructor parameters, generated capability/witness parameters,
  external conformance heads, deep/cyclic malformed contracts and set layouts.
- Expected: every admitted generic identity has its actual owner, finite
  budgets, canonical structural graph and complete source-free contracts.
- Actual: cohort-19 head identity and cohort-9 plans pass the current generic
  source-deleted case; the broader paths and rejection matrix are untested.
- Owners: StableIdentity, SemanticTypeCatalog, ConformanceDeclarations,
  ProjectionSourceIndex/IndexVerify/TypeIndex/GenericVerify,
  ImportedTypeCatalog/ImportedGenericHir, PackageCompilation.
- Diagnosis: standalone-package and conformance-parameter missing-owner gaps,
  BKI216 structural ownership and BKI504 symbolic layout failures were repaired.
  Audit remaining early generated parameter owners and final imported wiring.
  Do not fall back to TypeId, global `$0`, source offsets or blanket layouts.

### C08 — Missing-member fix, explain and conversion dependency audit

- Reproducer: missing member-to-nominal From canonical repair, explain output
  for generated conformances/field requirements/set member plans, and
  conversion targets with execution/cleanup/address effects.
- Expected: actual fix offers the eligible derived From case; explain lists
  human-readable semantic provenance; every effect/type/call walker sees plans.
- Actual: SEM137 names missing member/target and contains suggestion text, but
  no derived-From canonical edit is implemented. Explain member plans still
  include raw TypeIds; complete provenance is absent. Some older direct-From
  special-case walkers have not been audited for set targets.
- Owners: CanonicalFixes, SemanticExplanations/Operations, CompilerDerivation,
  DeclarationCompletion, BoundFlow/FunctionSummaries/HirFacts and call-site facts.
- Diagnosis: flat shared plans exist; fix/explain/dependency completeness was
  not reached. No audit clearance exists.

### C09 — Failure API diff and presentation

- Reproducer: projected generic public set signature; add/remove one member
  and compare API; inspect rendered failure spelling. Extend projection tests.
- Expected: canonical member spelling and a breaking API diff for either change.
- Actual: projection presentation still renders function failure using its
  raw key; dedicated breaking-diff tests are absent.
- Owners: ProjectionPresentation, ProjectionIdentity/type contracts and API
  comparison consumers.
- Diagnosis: wire identity passing is insufficient for display/diff acceptance;
  no competing presentation fix was tried.

### C10 — Std adapter error algebra and adoption

- Reproducer: existing IteratorTests plus IO-source/parsing-Map/Collect pipeline
  whose failure is IoError | ParseError | AllocError; compile-fail old named
  `Map[Error = E]`/`Collect[..., Error = E]` selection.
- Expected: Map/Filter/MapError/Collect have no extra Error parameter or From
  constraint pairs; old output-error selection is removed; nominal wrappers
  can still be selected at an explicit boundary. Adopt LineReader and flagship.
- Actual: adapter error signatures/algebra and gated selection remain. Only
  some explicit Try markers were added to existing Kernel bodies. No complete
  error adoption or LineError removal was performed.
- Owners: lib/Std.Kernel/src/kernel.buk, iterator binding/normalization,
  language/iteration.md and generics docs; worker A's IO/LineReader surface.
- Diagnosis: this is missing implementation. MapError's capture-owned source
  call intentionally stays unmarked. Preserve IT10 callback modes and resolve
  C01 rather than bypassing generic cleanup.

### C11 — Recursive/mutual derive requirements and GR1

- Reproducer: `Category=Corpus&DisplayName~derive-recursive-box`; add List,
  mutual-recursive and growing generic-recipe cases for Eq/Hash/Ord.
- Expected: least requirements terminate; deep comparisons/hashes execute;
  unsupported growing recipes receive a bounded semantic diagnostic.
- Actual: recursive Box fixture remains a dependency-backed pending probe.
  GR1 growing-recipe rejection is not implemented; mutual/List/Hash runtime
  acceptance and source-free recursion are absent.
- Owners: CompilerDerivation requirement synthesis, ordinary conformance
  completion, TypeNormalization and borrow precision's nested-storage owner.
- Diagnosis: initial SEM149 bans were removed by D19; nested SEM150 depends on
  precision integration. Earlier generic derive MIR027 producer metadata was
  repaired in MirTransforms and ordinary generic source-free tests passed;
  that is not a proof of recursive wrappers. No special derive intrinsic/shim.

### C12 — Six actual Std.Memory Eq/Hash/Ord wrappers

- Reproducer: actual published Box/List wrappers with sources deleted; missing
  element protocols, non-Copy elements, unequal contents/prefixes, same contents
  across independent providers/capacities, moved/spare storage exclusion.
- Expected: D17 logical protocols with no implicit consumption/allocation.
- Actual: all six production conformances are absent. Test-local Box Eq/Ord
  observation passed; no production Hash or List acceptance exists.
- Owners: Std.Memory source, existing HashState protocol, CompilerDerivation,
  Std ledgers and HASH-001's later wrapper adoption.
- Diagnosis: ordinary recursive proof precedes production wrappers. Scalar
  Hash remains out of this bundle; missing scalar field Hash stays a negative.

### C13 — Empty and zero-case derive matrix

- Reproducer: fieldless struct Eq/Hash/Ord native/source-free tests and
  zero-case union selector-removal cases, mixed derive lists, generic vacuity.
- Expected: D15/D17's fieldless value semantics and vacuous union diagnostics.
- Actual: native empty construction waits worker A's grammar-context repair;
  full selector matrix and source-free empties are unfinished.
- Owners: worker A Syntax empty-product contexts; CompilerDerivation and
  CanonicalFixes selector ranges; language/derivation.md.
- Diagnosis: do not turn an ordinary empty union into authenticated Never or
  treat a missing generic requirement as vacuity.

### C14 — Box authority matrix and old parameter-ban negatives

- Reproducer: BoxParameterTests, native box-parameter fixtures, full borrow
  conflict/escape tests; old `rr16-box-*` mirrors in tests/corpus/fail/
  borrow-fix-g6a and tests/borrow-matrix/g6a, plus the three historical
  SEM149 InlineData parameter-ban cases in the semantic suite.
- Expected: D19 admits ordinary Look/Change while rejecting consumption,
  shared mutation, live conflicts and escapes; caller cleanup is exactly once.
- Actual: bounded admission and representative native/source-free cases pass.
  Added negative tests only establish rejection/no old-ban message, not each
  exact authority diagnostic. Full matrix and old-negative migration are absent.
- Owners: TypeDefinitions/InterfaceBinding, HirTypes, MirContracts/Flow,
  MirRelationInference BoxGet/GetMut places, borrow owners and test subjects.
- Diagnosis: BoxGet is transparent shared readonly storage and GetMut exclusive;
  IntoInner ownership is unchanged. Migrate old signature negatives only after
  contract proof; preserve all unrelated SEM149/SEM153 tests.

### C15 — Execution final contract matrix

- Reproducer: ExecutionErgonomicsTests, AsyncExecutionTests,
  ProjectionExecutionTests, genuinely Suspending and unresolved generic
  Iterator calls/await-for, recursive/default/interface/callable selections.
- Expected: concrete Direct permits omission; unresolved/Suspending still
  requires await; warnings/fixes are precise; published ceiling stays stable.
- Actual: four focused cases and builtin fixes pass. Full negative/default/SCC
  and published-ceiling regression matrix is not completed; C01 pipeline fails.
- Owners: ExecutionBinding/FunctionSummaries/DeclarationCompletion,
  imported execution bodies, independent HIR checks and canonical fixes.
- Diagnosis: actual selected-body facts replace the former ceiling-only call
  treatment. Preserve one selector/SCC mechanism; do not redesign async runtime.

## Dependency failures and integration overlaps

### C16 — Memory/borrow dependency not integrated

- Reproducer after integration: recursive derive/Box authority cases and all
  source-bearing generated pattern/cleanup tests from MEMORY-SAFETY.
- Expected: combined source origins, initialization and nested-storage rules
  preserve preceding owner fixes.
- Actual: worktree remains on base 4972dbcc. Reported MEMORY-SAFETY PR66 landed
  at `5b05b3e56f74cf82538adcd1763d7945bb3edd65`, but was not integrated here.
- Owners: preceding memory slice's MirInitializeLocal and Bound/HirBinding
  patterns; C's Syntax/PatternBinding/BodyBinding/HirModels/MirLowering;
  precision group's nested storage/borrow mechanisms.
- Diagnosis: retain enclosing source origins on generated with-update/try/
  pattern bindings; imported source-free paths use their canonical imported
  origin. Preserve MirInitializeLocal. A textual merge alone is insufficient.

### C17 — Workers A/B and shared ownership

- Reproducer after integration: syntax empty products/returned failures;
  callable/local-ID/conformance-generic applications; generic capsule and
  materialization regression filters.
- Expected: all owners' new semantic fields and contracts survive integration.
- Actual: no sibling branches were rebased/merged into C. A owns empty product
  and IO/LineReader adoption; B's callable/context/local-ID/conformance work
  overlaps C's declaration completion, TypeNormalization, ImportedGenericHir,
  MirMaterialization and body/IR models.
- Owners: Astra coordinates shared files and semantic reconciliation, then the
  combined successor verifies behavior. C remains the single frozen writer.
- Diagnosis: do not restore an older whole-file version, discard capsule
  metadata or introduce parallel owners to resolve conflicts.

### C18 — Std.Sync marker dependency

- Reproducer: the four failed cases in
  [execution-tests.log](F:/Buk-worktrees/error-compose-001/.buk/execution-tests.log),
  especially native async/sync paths from its 36-case round.
- Expected: those tests reach their original runtime/execution subjects.
- Actual: four stopped at unmarked failing calls in lib/Std.Sync. Std.Sync was
  not migrated; later eighteen-case failure filter does not include them.
- Owners: source calls in lib/Std.Sync plus TryMarker admission/fix owners.
- Diagnosis: the failure precedes intended runtime behavior. Apply source-aware
  migration without rewriting the original assertions or weakening markers.

## Whole-repository migration and closeout

### C19 — Try/await migration remains explicitly deferred

- Reproducer: run syntax-aware canonical-fix migration over lib/, dogfood/,
  fixtures/corpus and Buk source embedded in tests/Buk.Tests; then preserve
  every negative test's original diagnostic subject with focused filters.
- Expected: first-party examples follow settled marker/selected-execution
  contracts, including implicit iteration and closure boundaries.
- Actual: only lib/Std.Kernel/src/kernel.buk and format.buk were partly
  migrated. Kernel edits cover GetDisjointMut, CollectDefault, Map.Next,
  Filter.Next, CollectStep and CollectIntoList; format has seventeen writer
  call markers. No repo-wide pass, Std.Sync pass, dogfood adoption, adapter
  algebra replacement or historical Box negative migration was done.
- Owners: canonical AST/fingerprint fixes and each original source/test owner;
  coordinate worker A/B changes before migration.
- Diagnosis: no text-wide prefix substitution. Some negatives now fail earlier
  at SEM410/SEM230 instead of their intended subject. These are migration debt,
  not permission to weaken compiler contracts. No migration was started after
  the handoff request.

### C20 — Canonical documents, fixtures, ledgers and final gates

- Reproducer: after completing behavior, use harness check/test -Affected,
  then the required tier-C reviews and authentic S3 profile for the exact
  combined candidate.
- Expected: canonical language/Std/projection docs and cohort fixtures agree;
  evidence-led ledger states and final publication gates are authentic.
- Actual: derivation/failure docs, slice decisions and compiler architecture
  have partial edits. Grammar/iteration/generics/source ergonomics/async docs,
  AI.md/normal-buk, projection cohort fixtures and capability ledgers are not
  fully reconciled. No final check, affected/full suite, truth, current format
  check, architecture/locks/scalars/numeric-policy/Linux final pass, final
  reviews or S3 validation exists for the frozen candidate.
- Owners: named slice canonical owners, harness profiles and review policy.
- Diagnosis: historical format/build passes are not current closeout. Final
  combined success requires three independent Sol 6.1 XHIGH reviewers on
  distinct tier-C surfaces, resolved findings and exact-identity S3 evidence.
  Do not label this draft READY/REVIEWED or use old unrelated receipts.

## Retained evidence, reviewers and execution limits

All ignored evidence remains in this worktree; preserve it before any cleanup.
The [execution inventory](execution-evidence-2026-10-07.md) records every local
TRX's exact counts and absolute link. Runs are repeated observations of evolving
states, so their counts must not be summed into a unique-case coverage claim.
The zero-case invocation was rejected by the harness and supplies no evidence.

Earlier Release builds and formatting succeeded. Three later build-only
failures executed **no tests**: typed-pattern argument plumbing
(`failure-set-type-arms.log`), MIR FS1182 (`failure-set-capture-recheck.log`),
and stable-owner access/schema-adapter mistakes (`failure-set-stable-owners.log`).
They were corrected before the final passing build/run. Historical logs are
retained to explain that sequence; they do not override the final focused run
or qualify unrelated acceptance.

No C reviewer reports or reviewed commit identities exist. The existing
`.buk/reviews/borrow-*` files are inherited evidence from other slices; none
attests this bundle. No active review request exists. No measurements were
run for this handoff. Final builds/tests/checks/reviews/S3 were deliberately
not started after the human requested freeze.

Use the harness for future execution. Earlier processes used:

```powershell
$env:DOTNET_PROCESSOR_COUNT = '1'
$env:DOTNET_DefaultStackSize = '2000000'
$env:COMPlus_DefaultStackSize = '2000000'
```

## True out-of-scope work

General Meta, async runtime redesign, failure-root borrow algebra, callback
parameter-mode IT10, new/opaque adapter families, generators, stage attribution,
open sums/source constructors, scalar Hash SC8/HASH-001 expansion, HashMap/Arena
and unrelated broad numeric/format work remain outside this bundle. This does
not exclude D17's six wrappers, D19's bounded authority matrix, or any missing
acceptance item listed above.

Worker C stops after committing this handoff, opening/attaching the draft and
sending exact identity/status to Astra. No merge, rebase, migration or further
validation is authorized in this worker's freeze phase.

# Buk compiler modularization: settled target and migration plan

CORE-ARCH-001 follows the [parallel execution plan](parallel-execution-plan.md).
The user authorizes private implementation workers under ignored
`.buk/parallel-refactor/`; root remains the sole tracked integration writer
and harness publisher. R02–R11 ordering governs integration and qualification,
while independent private implementation may overlap. Formal reviewers remain
independent and read-only. Group coherent owner migrations before focused checks;
retain exactly the A/B/C publication gates and keep supervision off.

## Remaining execution schedule — 9 September 2026

Exactly three large implementation/publication batches govern this refactor. A and B are published; C remains. This supersedes
all older per-sub-slice schedules and publication-checkpoint suggestions below;
historical receipts remain evidence for their actual published trees.

- **A — Frontend and HIR:** preserve the uncommitted AtomicBinding work; complete
  all remaining R02 families, direct declaration demands, prepared body/initializer
  runners, summaries and Binding orchestration; delete BodyBindingServices. Close
  R02 before R03 schema/facts/lowering/normalization, independent verifiers and
  opaque VerifiedHir admission. Include these scheduling edits in A.
- **B — MIR, projection and compiler services:** R04 raw workers/materialization/
  borrow, R05 verification and opaque admission, R06 projection identity/source
  graph/bundle/trust/capsule/rehydration, then R07 imported adapters and host services.
- **C — Codegen, LLVM and final settlement:** R08 layout/ABI/runtime/link planning
  and native input admission; R09 LLVM module/function decomposition; R10 removal
  of backend semantic recovery with producer/verifier/consumer changes together;
  R11 all architecture/documentation obligations, empty header ratchet and current
  subset qualification. Publish, then stop without deferred feature work.

R00/R01 and R02a1/R02a2 are closed. R02–R11 are internal architecture milestones,
not individual release units. Work directly in the saved F:\Buk checkout with one
writer. Never reset, clean, autostash or replay applied extraction scripts.
Implement the WHOLE batch, then obtain at least three independent read-only reports
collectively covering required correctness/architecture/evidence/ergonomics and
maintainer-documentation lenses. Fix confirmed findings; obtain only targeted
rereview. Run one matching terminal S3 with actual triggered obligations, commit
and non-force push through the existing harness, then continue to the next batch.
No routine preview review, full-suite/verifier/native tower, S3, commit or push per
helper, file, owner or stage. Builds and focused existing regressions maintain
buildability internally; full towers belong at the batch terminal gate. Repair
failed checks; never skip or relabel them. Do not alter executable harness validation
semantics to reduce cycles. No LOC/time/token threshold creates another batch.
### Current Batch C milestone

Batch A (R02/R03) published as `a907fb78c3b71cf4ee3ee3fc7362f715e3b20109` after
three independent clear final reports and matching semantic-core S3: 2059 full-suite,
157 HIR, 221 MIR and 30 LLVM tests passed with zero skips; native exit 42.
Batch B (R04-R07) published as `e7132311cbb70f14993937644cd9f361a41e02ed` after
three independent clear rereviews and matching semantic-core S3: 2065 full-suite,
161 HIR, 227 MIR and 30 LLVM tests passed with zero skips; native exit 42.
Batch C's Codegen/LLVM owners and physical admission contracts are integrated.
The solution builds cleanly; architecture and its mutation self-tests pass.
Whole-C independent reviews, terminal S3 and publication remain required.
See the final integration evidence in the compiler-modularization C qualification
record. No deferred feature is admitted; stop after C publishes.

### Earlier Batch A internal implementation progress

MemberBinding also owns pair-guarded cleanup matching, generic owner candidate
inference and explicit-argument completion, partial static selection, lazy owned-header
index construction and opaque/erased packing checks. Driver-owned declaration, cache,
application and resource-demand sequencing remains in place.

MemberBinding now owns direct failure conversion selection over existing interface,
conformance and signature facts. Identity skips candidate scans; explicit conformance
methods suppress inherent fallback before contract filtering; local/imported candidates
retain order and identity deduplication. Build and 243 focused semantic/failure tests
passed with zero skips; repository truth passed. This is internal Batch A progress.


AtomicBinding is preserved from the handoff. PatternBinding now owns scalar,
tuple, product and case shape admission plus ordered child facts and binding
presence. The driver retains declaration/view demands and eager child recursion;
pattern ownership completion remains to move. ExpressionInference owns the
existing selected-function contextual inference and open-generic containment,
using live catalog/application facts and caller-adopted constructor identity
advances. No whole-call inference feature is added. Builds passed with zero
warnings/errors; 26 pattern/tuple and 237 HKT/inference/closure regressions passed
with zero skips. These are focused internal checks, not whole-batch clearance.
R02 and R03 remain incomplete; no Batch A review/S3/publication has run.
ArgumentBinding now owns selected-call label/role layout, local passing checks,
scoped/Copy/field-owner demand facts, successful pass/retirement construction and
the private per-call access table with overlap and implicit-candidate selection.
ConstructionBinding owns known sum/product admission and completion, tuple shape
checks and fixed-array/repeat admission and completion. The driver retains all
ordered value, declaration, Copy, transfer and identity demands. The combined
change builds with zero warnings/errors; 472 existing semantic foundation,
MustDrop, resource construction and contextual callback regressions passed with
zero skips. This is internal Batch A evidence, not terminal clearance.
PlaceBinding now owns shared local/field mutability and Look-root facts,
whole-owner field preparation, view-field traversal facts, Copy-view construction,
fixed-array index admission and typed field/index construction. PatternBinding
also owns owner-child preparation, cleanup eligibility and pending owner/parameter
exit facts and diagnostics. The driver retains ordered declaration and Copy
queries, including unconditional cleanup demand for owner-pattern leaves.
Builds and truth checks passed; 431 place/memory/ownership regressions and then
141 pattern/MustDrop regressions passed with zero skips. These remain internal
Batch A checks; source-level checked method families and the larger body/HIR
closure are still open.
FailureBinding now owns Result shape completion, failure-local transfer/disarm,
consuming Result retirement, failure/catch/attempt/try expression construction and
CAN001 forwarding-catch recognition. BodyState owns catch-local registration and
availability/cleanup joins. The driver preserves declaration/Copy/conversion
queries, ownership-consistency demand order and ID allocation. The combined
build and truth check passed; 414 focused resource, failure, ownership and
forwarding-diagnostic tests passed with zero skips. Remaining source failure
admission and selected conversion/member work stay open within Batch A.


**Design reconciled 8 September 2026 against `b53f2ebc`. Execution status: R00 and R01 published; R02 body binding and summaries are active.**

## Execution checkpoint

R00 adds the current 59-file inventory to the existing architecture ledger,
with ordered implementation families, dependency permissions, state lifetimes
and current constructor locations. These describe today's owners; the target
map remains planning input. The checker covers explicit source/signature items,
one file family, group direction, binding-family ID rules and native handle
confinement. Architecture fixtures now copy `.fsi` and the ledger inputs.

The documentation ratchet starts from the fixed b53f2ebc path/hash inventory.
Only unchanged original files may remain exempt; published exemptions cannot
return, and documented files leave the set. The checker tests header presence,
not module coverage or prose quality, which remain independent review duties.
R00 includes no compiler source changes or capability promotions. It reuses the
published compiler baseline described in reconciliation.md; its own gate is
foundation with the architecture checks included in harness self-tests.

R00 published as `888bf8e44ea1f43fefba3a5a37632b207f18caa9` after three
independent clear reviews and a matching foundation S3. The remote identity was
verified through the harness.

R01a now has one SemanticTypeCatalog for structural/application identity and one
TypeNormalization owner for substitution, associated selection and prerequisite
normalization. Binding supplies completed semantic facts and maps failure facts
to source diagnostics. Both Service import paths use the shared traversal;
canonical wire-key encoding and HIR product conversion remain adapters in Service
until R07. The displaced walks and late normalization callbacks are deleted.

Source completion order, represented field/case discovery, per-reconstruction
work limits and canonical key reservations retain their existing behavior. Source
duplicate-shape admission and represented last-row indexes remain distinct.
Focused source/import tests include deep projection chains, nominal duplicate
indexing, and reserved structural keys reaching the existing HIR011 rejection.
No source/API capability or numeric-policy qualification is promoted.

R01a published as `71ed381038e44b28e5e775b4bb61747214d51d3e` after three
independent clear reviews and its `semantic-generics-interfaces` S3: 2039 full-suite
tests, 148 HIR, 221 MIR and 30 LLVM checks passed with zero skips; native exit 42.
Numeric reporting retained 518 violations and made no compliance claim.
At that R01a checkpoint, declaration states/preparation, the declaration driver
and the body adapter still awaited the bounded publications recorded below.

R01b1 published as `69ca1f330e8639ec4b40508ebee919ee097dcf1b` after three
independent clear reviews, targeted rereview of the exact identity-admission path
inventory, and matching S3: 2039 full-suite tests, 148 HIR, 221 MIR, 30 LLVM,
zero skips and native exit 42. Numeric reporting retains 518 violations.

R01b1 is the first buildable declaration-state checkpoint within R01b. It moves
shared source facts and the finite BindingImports DTO, identity/name admission,
alias cache/token preparation, nominal representation preparation and completion
stores, interface/signature/extern/conformance completion stores, and function
application indexes to their prescribed owners. BoundFlow owns the existing
application dependency collectors; the distinct execution walk remains local.
The driver preserves demand positions, ordered publication, active-set cleanup,
shared context advances and live application draining. TypeDefinitions also owns
materialized representation and containment caches with the unchanged work bound.

R01b2 published as `6a864bc258661b71be1a2272763f2ef1d0cc5fa0` after three
independent clear reviews and matching S3: 2039 full-suite tests, 148 HIR, 221 MIR,
30 LLVM, zero skips and native exit 42. Numeric reporting retains 518 violations.
ConstantBinding now owns
named completion and initializer preparation/evaluation; DeclarationIndex owns
constant source admission. InterfaceBinding owns associated member and method
preparation/finalization around the driver's type and relation demands.
FunctionSignatures owns declaration-local diagnostics, capability witnesses and
declaration-form checks. These are behavior-preserving owner moves, not new const
admission.

R01b3 moves header type/effect/relation preparation to FunctionSignatures and the
suspension contract check to DeclarationContracts. DeclarationContracts also owns
opaque/erased admission and their module state, immutable opaque selection updates,
and extern diagnostics at each ABI demand boundary. FunctionSignatures adapts the
extern header. Existing Binding demand/allocation glue remains until R01c; body
packing/resource checks and other declaration algorithms remain scheduled work.
R01b3 published as `e673d69b0e9dca06797550b8734db083e42c9bdf` after three
independent reviews, repair/rereview of the declaration-contract owner inventory,
and matching S3: 2039 full-suite tests, 148 HIR, 221 MIR, 30 LLVM, zero skips and
native exit 42. Numeric reporting retains 518 violations.

R01b4 conformance, alias and type-name preparation is published. ConformanceDeclarations
owns target/method preparation and local diagnostics across driver demands.
TypeSyntaxBinding owns name classification, alias reconstruction facts and distinct
alias/declared argument admission. The driver preserves eager child demand and
identity order, including SmallList capacity before its element and fixed storage.
R01b4 published as `6359dd4a7c046404ff440865ba3ff80068fc718f` after three
independent clear reviews and matching S3: 2039 full-suite tests, 148 HIR, 221 MIR,
30 LLVM, zero skips and native exit 42. Numeric reporting retains 518 violations.

R01b5 type contract and constraint preparation is published. TypeSyntaxBinding prepares
foreign conventions and completes foreign/callable contracts and associated type
applications. InterfaceBinding checks constraint kinds and prepares associated scope
candidates. Binding retains ordered child/interface demands and identity requests;
the moved functions receive concrete facts without resolver callbacks. R01b5 published
as `d90d6750bdc43e8aacf09b90f9a73f42c68582c2` after three independent clear
reviews and matching S3: 2039 full-suite tests, 148 HIR, 221 MIR, 30 LLVM, zero skips
and native exit 42. Numeric reporting retains 518 violations.

R01b6 materialization and relation-path preparation is published. TypeDefinitions owns
builtin representation publication and private member-mapping drafts. The driver
adopts prepared field/case IDs before normalization, then publishes mappings before
the opaque representation demand. TypeDefinitions also returns ordered path candidates;
the driver tries explicit fields before the existing implicit single-field fallback.
Focused relation fixtures cover both successful paths and missing-member rejection.
R01b6 published as `ad9cc1cd255297f761bf7500a4b64af340e1a1cd` after three
independent reviews, repair/rereview of the prescribed boundary-path owner, and
matching S3: 2039 full-suite tests, 148 HIR, 221 MIR, 30 LLVM, zero skips and native
exit 42. Numeric reporting retains 518 violations.

R01b7 function-application preparation is published. FunctionApplications owns structural
owner-argument matching, shared generic-kind inspection, interface application
preparation and applied-header completion. It also selects allocator-parameter
allowance and default-Noop payload evidence from concrete facts. Binding retains
ordered normalization, completion demands and evidence reads at the original call
sites. R01b7 published as `cca2334ece3eb1d5a022408f83439a2ca6446696` after
three independent clear reviews and matching S3: 2039 full-suite tests, 148 HIR,
221 MIR, 30 LLVM, zero skips and native exit 42. Numeric reporting retains 518 violations.

R01b8 default-witness and cleanup-contract preparation is published. ConformanceDeclarations
owns default-Noop admission and its later function-binding index; Binding checks
value-specific payload evidence before cache admission. Fresh defaults retain
conformance allocation, draft/rule publication and default registration order.
DeclarationContracts prepares cleanup-group diagnostics around the driver's owner
demands, with local errors before captured dependency errors. Both cleanup consumers
use the same contract predicate. R01b8 published as `c849f0df02ffb93495d68a8590dd941ce61553ed` after three independent clear reviews and matching S3: 2039 full-suite tests, 148 HIR, 221 MIR, 30 LLVM, zero skips and native exit 42. Numeric reporting retains 518 violations.

R01b9 imported-header preparation is published. FunctionSignatures adapts ordinary and
imported generic headers using their existing distinct metadata, and supplies the
empty syntax used by generated cleanup headers. DeclarationIndex builds module
function-name lookup with template rows after ordinary rows and unchanged last-row
precedence. No semantic IDs are allocated by these adapters. R01b9 published as
`6bb07fb6c85053aad97ac9ee78494752c001c4a8` after three independent reviews,
banner and formatting repair/rereview, and matching S3: 2039 full-suite tests,
148 HIR, 221 MIR, 30 LLVM, zero skips and native exit 42. Numeric reporting retains
518 violations.

R01b10 type-obligation preparation is published. TypeDefinitions classifies builtin
and applied obligation shapes and performs the existing callable/tuple/fixed-array
fallback lookup. Zero-length arrays still have no element obligation. Binding
retains declaration demands and ordered field/case/opaque substitution; the helpers
allocate no semantic IDs or persistent definitions. TypeDefinitions also owns the
shared stored-field ordering and declaration cleanup-aggregate facts. The distinct
body storage-disposition check remains scheduled in R02. R01b10 published as
`7cd893aa0468fc56e3dd9d06ccf188a49826e4c6` after three independent clear reviews
and matching S3: 2039 full-suite tests, 148 HIR, 221 MIR, 30 LLVM, zero skips and
native exit 42. Numeric reporting retains 518 violations.

R01b11 conformance-pattern preparation is published. TypeNormalization owns the
directional raw-head matcher and symmetric overlap/occurs check. Both consume
shared catalog facts after source registration and normalization adoption;
Binding retains candidate order, parent selection and source diagnostics. The
existing represented matching budget and traversal remain unchanged. R01b11
published as `b1e52c6426406ef19ca1cd59111567550e0a340e` after three independent
clear reviews and matching S3: 2039 full-suite tests, 148 HIR, 221 MIR, 30 LLVM,
zero skips and native exit 42. Numeric reporting retains 518 violations.

R01b12 conformance-parent validation is published. ConformanceDeclarations owns
imported/declaration candidate order, overlap classification, immediate-parent
selection and ordered SEM293–SEM295 diagnostics. It retains the existing parent
publication rules, including recording an imported parent after SEM295. Binding
invokes validation after conformance completion and appends its diagnostics before
associated-type resolution. R01b12 published as `7f65ecde61ea3c00f0293f338476e5c3f3bf57c5`
after three independent clear reviews and matching S3: 2039 full-suite tests,
148 HIR, 221 MIR, 30 LLVM, zero skips and native exit 42. Numeric reporting
retains 518 violations.

R01b13 attribute and trusted-contract validation is published. DeclarationContracts
owns attribute groups and allowed names, explicit execution diagnostics and
authenticated primitive declaration-shape classification. Binding preserves
generative-check timing and records resolved-graph authority evidence after
successful classification. No authentication rule, type identity or source
capability changes. R01b13 published as `b6e36a337de3efc3a56874836fcf57adbfe74523`
after three independent clear reviews and matching S3: 2039 full-suite tests,
148 HIR, 221 MIR, 30 LLVM, zero skips and native exit 42. Numeric reporting
retains 518 violations.

R01b14 final type checks are published. TypeDefinitions owns value-layout cycle
roots and edges, per-definition storage diagnostics, concrete-type and closed
generic-argument queries, and final scoped-callable/carrier queries. The driver
supplies the same definition and generic-parameter snapshots, with live catalog
and application facts at each query. Existing traversal distinctions, cycle
handling and diagnostic order remain unchanged. R01b14 published as
`49faaf47537675eb8e4097f8cafc2709bc1ff66c` after three independent clear reviews
and matching S3: 2039 full-suite tests, 148 HIR, 221 MIR, 30 LLVM, zero skips
and native exit 42. Numeric reporting retains 518 violations.

R01b15 signature storage and C-export checks are published. TypeDefinitions owns
signature storage restrictions using the existing definition snapshot and live
application facts. DeclarationContracts owns C-export header, parameter and result
diagnostics; Binding still requests each ABI representation and appends its
diagnostic before the next demand. Existing constraints, authority modes and
C-export requirements are unchanged. R01b15 published as
`58fff0b4bd42a93f98957f6b2fb6a7f7e1a9ae76` after three independent clear reviews
and matching S3: 2039 full-suite tests, 148 HIR, 221 MIR, 30 LLVM, zero skips
and native exit 42. Numeric reporting retains 518 violations.

R01b16 concrete containment state is published. SemanticTypeGraph owns the same
reverse graph, per-needle cache and cumulative work counter in a private concrete
state instead of a returned closure. Binding, HIR and MIR retain their construction
and query points; HIR's substitution-keyed cache now stores those state values.
This prepares declaration graph ownership without callback fields. File/module
overviews were added for the three touched graph/HIR/MIR files and their exact
documentation exemptions removed. This does not complete R03/R04 decomposition
or declaration graph extraction. R01b16 published as
`a0e8b13a21e69cc202b003666b8522b18372d8d6` after three independent clear reviews
and matching S3: 2039 full-suite tests, 148 HIR, 221 MIR, 30 LLVM, zero skips
and native exit 42. Numeric reporting retains 518 violations.

R01b17 generative graph and contract checks are published. TypeDefinitions owns the
generative definition snapshot and concrete containment state. DeclarationContracts
owns carrier-shape and generative-attribute checks, retaining their per-header scan
of current callable/tuple collections. Binding constructs the graph at the existing
phase and shares the same cache and cumulative budget with later failure-disposition
checks. Authority predicates, diagnostic order and snapshot boundaries are unchanged.
R01b17 published as `51cdb8eded20a194954eb7f994473f6fd712feb0` after three
independent clear reviews and matching S3: 2039 full-suite tests, 148 HIR,
221 MIR, 30 LLVM, zero skips and native exit 42. Numeric reporting retains 518 violations.

R01b18 cleanup indexes and disposition-copy facts are published. DeclarationContracts
owns the completed cleanup index and declared/imported map preparation. Binding
retains ordered specialization demands, the live declared application enumeration,
the imported application snapshot and final collection-cleanup precedence.
TypeDefinitions supplies the existing disposition builtin/shape facts from the
same definition snapshot and live fixed-array fallback. OwnershipObligations
retains traversal and its budget. No imported cleanup restrictions are added.
R01b18 published as `937b03c2bfcf918885e8a8a52e1e0ee0ba7438a2` after three
independent clear reviews and matching S3: 2039 full-suite tests, 148 HIR,
221 MIR, 30 LLVM, zero skips and native exit 42. Numeric reporting retains 518 violations.

R01b19 signature and live declaration facts are published. FunctionSignatures classifies
capability witnesses and result/parameter type demands before driver-owned resolution.
TypeDefinitions prepares containment children after each definition demand;
DeclarationContracts classifies live allocator and scoped-callable facts while the
driver preserves recursive demands, visitation, budgets and cache publication.
DeclarationIndex checks completed duplicate function names at the existing late phase,
retaining group order and second-occurrence diagnostics. The frontend audit clarifies
its broad historical range against the explicit name owner's responsibility; no phase
or physical owner is added. These live queries remain distinct from final snapshots.
R01b19 published as `acbd66f43ad4e14f29207fc7422df088e5c55ea7` after three
independent clear reviews and matching S3: 2039 full-suite tests, 148 HIR,
221 MIR, 30 LLVM, zero skips and native exit 42. Numeric reporting retains 518 violations.

R01b20 function-application admission facts are published. FunctionApplications owns
kind diagnostic selection, allocator/Box argument admission, source substitution,
live default-Noop classification, lexical constraint matching and final rejection
or publication. Binding retains constraint expansion, ordered allocator and conformance
demands, normalization, cache lookup and function/body identity allocation. Existing
short-circuit order and pre-publication scoped-result queries remain unchanged.
The source substitution reuses the existing applied-substitution helper.
R01b20 published as `8964a458c517225c74387d9f78ceedd296422468` after three
independent clear reviews and matching S3: 2039 full-suite tests, 148 HIR,
221 MIR, 30 LLVM, zero skips and native exit 42. Numeric reporting retains 518 violations.

R01b21 source type requests and crossing facts are published. TypeSyntaxBinding owns
finite source-type request classification, tuple admission and normalization-failure
presentation. Its existing ordered result collector now serves all former local
callers. Binding retains child-resolution order and adopts normalization context and
generated applications before presenting failures. TypeDefinitions owns live nominal
and structural membership facts around the driver-owned erased-boundary lookup, plus
crossing builtin/shape facts after definition completion. Concurrency still owns the
crossing traversal and state; fixed-array precedence and payload rules are unchanged.
R01b21 published as `f13938a70f6764d5a18d6416f8a0e1f1386f8ebc` after three
independent clear reviews and matching S3: 2039 full-suite tests, 148 HIR,
221 MIR, 30 LLVM, zero skips and native exit 42. Numeric reporting retains 518 violations.

R01b22 source registration ownership is published. DeclarationIndex owns source
application and template indexes, ordered generic-parameter registration, imported
application registration and generated-application adoption. Read-only views stay
live for the growing outer drains; imported, builtin and generated publication
retain their existing distinct catalog/index/row order. TypeDefinitions prepares
imported builtin application rows with the original representation and concreteness
classification. Binding retains phase order, context adoption and generated-header
identity allocation. R01b22 published as `92bc2c70e858902d841ab72fc90cde1b871416a0`
after three independent clear reviews and matching S3: 2039 full-suite tests,
148 HIR, 221 MIR, 30 LLVM, zero skips and native exit 42. Numeric reporting
retains 518 violations. The independent applied-code inventory found no further
R01b state/preparation prerequisite before the prescribed driver move.

R01b prerequisites and R01c concrete declaration completion are qualified.
DeclarationCompletion now contains the actual recursive declaration-demand group,
private header-demand sequencing and concrete shared owner state. BindingModel
carries its sole typed ordinary-initializer request/result and shared source-range
facts. Binding closes the initializer runner knot and retains its existing body
adapter, which delegates declaration operations to the new owner. Preparation
returns before execution; context synchronization and dependency diagnostic ordering
retain their existing boundaries. The facade still owns outer phases and growing
application drains. Remaining member/cleanup algorithms in the declaration driver
and the body services are explicitly scheduled for R02. R01c published as
`49c5701d6d9cb3dba30028ed4c7ee3251736e1ed` after three independent clear reviews and matching S3:
2039 full-suite tests, 148 HIR, 221 MIR, 30 LLVM, zero skips and native exit 42.
Numeric reporting retains 518 violations. This closes R01's required kernel,
state and concrete declaration-demand owner; it does not close the deferred
body-family decomposition or promote source capabilities.

R02a1 body state and finite flow facts is published. BodyState owns the current body
and local records, fresh state construction, local admission, lexical constant
masks, availability/retirement/local-membership snapshots and capture/expected-type scope entry/restoration. The driver
retains evaluation, context synchronization, post-bind view conversion and remaining nested-body/branch semantics. Scope restoration still follows an ordinary return, including Error, without adding finally behavior.
BoundFlow owns the displaced local-use, application-local remapping, captured-failure, storage-exit, divergence
and Boolean-return facts, retaining each walk's original cases and selective
catch/attempt/match behavior. Application-local collectors retain their distinct pattern/result identities; Binding still selects ordered distinct locals and allocates replacements. Declaration-dependent transfer checks remain in
the driver. No binder callback or generic visitor is added. R02a1 published as
`67091e5a144307dc8364d20ba990c60be407a2cd` after three clear reviews and matching
semantic-core S3: 2039 full-suite tests, 148 HIR, 221 MIR, 30 LLVM, zero skips
and native exit 42. Review found and repaired a duplicate pattern-only leaf;
BoundFlow now owns it once for body ownership and application remapping.

R02a2 typed numeric expression ownership is published. NumericBinding owns current
literal width checks and decoding, signed-minimum recognition and negation,
primitive binary admission and divergent operand retagging, selected Eq/Ord
contract and Ordering-case checks, comparison construction and exact numeric
conversion forms. It consumes selected facts without body state or callbacks.
Binding retains contextual/default type choice, actual operand evaluation
(including right-first leading-literal inference), view/copy and declaration
demands, and SemanticContext allocation after successful Ordering admission.
String expected-type rejection still precedes decoding; unsupported integer
expectations retain the current I32 fallback. No inference, const or conversion
capability is added. R02a2 published as `ee9c9431a75c2079954b2d01a7083077afd86851` after three clear
reviews and matching semantic-core S3: 2039 full-suite tests, 148 HIR, 221 MIR,
30 LLVM, zero skips and native exit 42.

R02a3 atomic source admission is active. AtomicBinding prepares the current
instance method argument and result requirements, interprets bound order values,
checks order combinations through AtomicSemantics, prepares result-case facts
and constructs bound operations. It also owns the shared static payload check
and Create/IsAlwaysLockFree forms. Binding retains receiver routes, authenticated
result-application requests, ordinary argument binding and eager definition
demands. Both comparison order operands remain inspected; invalid orders skip
the result-definition demand, while valid orders demand it even for noncomparison
operations. Existing malformed result cases remain absent plan facts. No static
payload restriction is added to instance operations. This candidate is preserved in Batch A, whose complete frontend/HIR boundary needs settled
reviews, semantic-core validation and publication; the rest of R02 and R03-R11
remain open. No source capability or numeric debt is promoted.

The owner has stopped the feature executor after the bounded named-extents constituent and commissioned refactoring first. Constants, indexing, inference, IO, conformance/conversion, callable, storage/Scratch and whole-Std outcomes remain incomplete and retain their order after this program. Their completion is not a prerequisite or hidden objective here.

This is the canonical repository plan. Every compiler file/module and difficult algorithm receives maintainer documentation under the F# standard; documentation is a required part of R00–R11. The [reconciliation](reconciliation.md) supplies publication evidence, exact current anchors and the declaration-completion delta. The [saved execution goal](../autonomous-product-execution-goal.md) owns the autonomous R00-R11 loop. Historical external plans/reviews are prior design input; this handoff has its own review and foundation receipt. Actual module truth changes only as code moves in `status/compiler-architecture.json`.

## 1. Outcome and scope

Make the compiler understandable by semantic responsibility and phase contract. A developer changing closure inference, generic normalization, borrow checking, projection or native calls should find one implementation owner and a short list of consumers, without reading a 20,000-line captured scope. A new feature must extend the appropriate owner instead of accumulating another branch and mutable table in a coordinator.

This is one comprehensive refactor program completed in exactly the three remaining batches above. It is not one enormous unreviewable commit. Each moved algorithm is deleted from its former location in the same settled slice. Intermediate coordinators may delegate to already moved owners; two implementations of a rule may not coexist.

Scope covers all eight production assemblies and all 59 F# files observed for this plan. The main restructuring concerns Binding, HIR, MIR, Projection, LLVM and Service; healthy smaller owners remain intact. It includes the real state/recursion changes needed to make the split meaningful, opaque phase/trust admission, physical-plan ownership corrections, host SDK discovery placement and architecture enforcement. It includes no new language syntax, F# rewrite, optimizer, incremental query engine, runtime completion, distribution feature or Std redesign.

A refactor cannot guarantee that architecture will never need adjustment. This target removes the identified causes of the present concentration and defines enforceable rules for subsequent growth. Success is ownership, independent verification and local reasoning, not a promised maximum file size.

## 2. Evidence and reading order

The current baseline contains **122,619 physical F# lines in 59 compiled files**. The main concentrations are Binding 24,253; MIR core 22,713; HIR 13,191; Projection 11,774; LLVM lowering 11,373; Service 7,580. These are physical counts, not complexity scores.

`source-inventory.json` records the clean b53f2ebc project lists, hashes and sizes. Component numeric ranges originated in an earlier observed working tree at bc232367; `source-anchor-map.json` gives current symbol locations and line alignment. The reconciliation explicitly replaces the old declaration/body-cycle prescription. Never copy historical source over current code.

Read this document first, then the relevant component specifications. The component move tables are normative parts of this plan, not optional research notes:

| Specification | Exact coverage |
|---|---|
| [Frontend and binding](frontend-audit.md) | Binding symbol/range disposition, state, normalization/conformance/constant cycles, typed preparation/completion and final logical file order. |
| [HIR and MIR](ir-audit.md) | Model/lowering/verification/materialization/borrow/flow moves, exact trust strength, phase construction and compile order. |
| [Projection, Codegen and LLVM](projection-backend-audit.md) | Canonical identity, source projection, archive/trust/rehydration, physical plans, native lowering families and lifetimes. |
| [Compiler host and imported semantics](service-architecture.md) | Exact Service moves, shared imported type/HIR ownership, host dependency order and request/build/report routes. |
| [Module map](compiler-module-map.json) | Final physical paths, explicit compile lists, whole-source dispositions and allowed family dependencies. |

This document owns program order and cross-component decisions. The module map owns physical paths and compile order; component tables use logical file names within their assembly and retain old source anchors. If a component says a new source file may be placed elsewhere, use the mapped path. There is no implementer choice of architecture left implicit in such wording. The map is a planning artifact, not a second live compiler ledger; transfer implemented facts to the existing architecture ledger during execution.

## 3. Fixed architectural decisions

### Eight assemblies, one compiler

Keep the current project references and dependency direction. Arrows in the diagram mean “uses the project to the left”; the corresponding `.fsproj` reference points backward.

```mermaid
flowchart LR
  B["Buk.Base<br/>IDs · hashes · relation vocabulary"] --> S["Buk.SourceSyntax<br/>text · lexer · parser"]
  S --> P["Buk.Project<br/>manifest · snapshots · loader"]
  P --> T["Buk.Semantics<br/>binding · HIR · projection · imports"]
  T --> M["Buk.Mir<br/>lowering · analyses · phase admission"]
  M --> C["Buk.Codegen<br/>layout · ABI · runtime · link plans"]
  C --> L["Buk.Backend.Llvm<br/>planned operation → LLVM"]
  L --> H["Buk.Compiler<br/>requests · packages · tools · CLI"]
  classDef base fill:#172554,color:#fff,stroke:#60a5fa
  classDef sem fill:#134e4a,color:#fff,stroke:#2dd4bf
  classDef native fill:#4c1d95,color:#fff,stroke:#c4b5fd
  classDef host fill:#78350f,color:#fff,stroke:#fbbf24
  class B,S,P base
  class T,M sem
  class C,L native
  class H host
```

Do not add projects to obtain smaller files. Do not add a backend abstraction, visitor framework, generic compiler graph, pass registry, service locator, handler object or compatibility pipeline. Plain F# modules, concrete records, finite discriminated unions and explicit compile order suffice. No `module rec`, `AutoOpen` or function-record dependency inversion to conceal a phase cycle.

### Semantic folders and stable module identities

Within Buk.Semantics use `Types/`, `Binding/`, `Hir/`, `Projection/` and `Imports/` for the corresponding families. Keep F# namespace and type identities unless a named admission change requires relocation; moving a file is not a namespace redesign. Shared existing semantic algebra owners remain at the assembly root. The other assemblies retain their concise flat file layouts: their domain is already explicit and their final file counts do not justify extra hierarchy.

Retain cohesive SourceSyntax and Project owners in their current files. Syntax already has distinct lexer/parser modules and a real recursive syntax algebra. Project already has the actual bounded loader and target/manifest owners. Splitting either now contributes little to the hard ownership work. They receive dependency/call-site corrections if needed, not a speculative loader or parser redesign.

### One rule owner; independent consumer checks

Reuse SemanticTypeGraph, Hkt, Specialization, Meta, OwnershipObligations, Effects, Execution, AtomicSemantics, Concurrency, Ffi and the existing Relations/Provenance algorithms. Share finite semantic algebra and exact representation inventories where they are actually identical.

Do not merge HIR and MIR verification into one generic visitor. A producer's summary, cleanup plan, generic recipe, unsafe identity or frame plan cannot certify its own correctness. HIR and MIR independently reconstruct the behavior represented at their boundary. Borrowing and raw-pointer provenance remain distinct analyses. Codegen and LLVM verify physical obligations even after semantic IR admission.

### Coordinators sequence; owners decide

`Binding` sequences declarations, signatures, body work and final summaries. `BodyBinding` retains only genuine syntax recursion, evaluation order and preparation/completion sequencing. `HirVerification` and `MirVerification` sequence invariant families. `MirAdmission` owns phase transitions. `Projection` is the public semantic facade; `ProjectionBundle` owns archive/trust transitions. `LlvmLowering` schedules declarations/helpers/functions. `Service` is a public host facade.

None of these is a destination for another domain algorithm because the caller happens to have all its inputs. A coordinator containing an unrelated worklist, cache or 2,000-line analysis is a confirmed architecture finding even if its file is shorter than the predecessor.

## 4. The actual cycles and their prescribed resolution

| Present coupling | Required resolution | Forbidden shortcut |
|---|---|---|
| Binder expression -> closure body -> statement -> expression | Keep one small BodyBinding recursive driver. Closure/arguments/patterns/construction/storage return typed preparation and completion facts. Evaluate each source operand once in lexical order. | Copy the mega-closure to BodyBinding, or replace BodyBindingServices with another vtable. |
| Type substitution -> associated normalization -> prerequisite proof -> substitution | SemanticTypeCatalog owns representations/interning; TypeNormalization owns the genuine normalization/proof recursion. Source syntax and imported wire keys adapt into semantic IDs before it. | Mutable late-installed normalization callback or source headers retained in the semantic catalog. |
| Conformance finalization requests function applications; applications require default witnesses | Separate earlier conformance declaration/witness facts from later method finalization, with the exact frontend order. Pass completed drafts as data. | ConformanceBinding <-> FunctionApplications module cycle or hidden callback. |
| Constant initializer uses ordinary body binding, which resolves constants | ConstantBinding owns evaluation states; DeclarationCompletion sequences demands through one typed initializer callback wired by Binding to the ordinary BodyBinding prepared runner; Meta evaluates the bound scalar. | Second constant-expression binder/evaluator or loss of lexical generic/Self/prerequisite scope. |
| Declared type extents/capacities need named constants before signatures complete | TypeSyntaxBinding prepares exact dependency facts; DeclarationCompletion obtains them through the same ordinary initializer/Meta path and completes the declaration. Follow declaration-completion.md for the full genuine recursion and context synchronization. | Upward module imports, guessed extents, independent evaluator, or general late-installed service callbacks. |
| HIR relation normalization changes the program used by later checks | Prepare preliminary type facts, normalize, then re-index the normalized program before call/body admission. | Verify stale pre-normalized facts or allow inferred facts to certify themselves. |
| MIR verifier materializes generic bodies; transforms invoke verification | Raw relation inference/materialization compile before verifier and transforms. MirAdmission invokes both. Borrow receives effective raw facts and does not call higher transforms. | Move materialization into the later transform owner and introduce an upward edge. |
| MIR value checks need CFG/call facts that later flow checking constructs | Declare immutable function/call fact types early, build facts before checking values, then run explicit instruction/terminator/exit flow checks. | Value checker calls the flow coordinator or shared mutable point state escapes a function. |
| Projection canonical keys, generic bodies and closure hashes refer to each other | SourceIndex creates canonical keys first, GenericBody emits body data, Closure attaches completed capsule hashes. | Keys based on content still under construction or duplicated closure scans behind getters. |
| Lazy generic loading depends on archive trust and semantic checks | Pure GenericVerify returns checked raw capsule data. Bundle owns I/O, authenticated association and all capsule/selected-definition tokens. Rehydration compiles after Bundle; Bundle never calls it. | Structural index verification alone mints authenticated import authority, or GenericVerify depends on VerifiedBundle. |
| LLVM values can emit callable helper functions | Keep addressOf/emitValue recursion together. Pass the two narrow recursion operations where necessary; each helper uses a separate FunctionState/builder. | Ambient currentFunctionId/save-restore state or stored handler registry. |
| Service import semantics and backend emission share a huge scope | Return semantic import/catalog/HIR data from the three late Semantics adapters; Compiler sequences ordinary binding/admission/emission. | Move the whole closure, including Codegen/backend/CompilerFailure, into Semantics. |

Narrow callbacks are justified only where the table identifies real recursion or existing work/lookup capabilities: the ordinary-initializer reentry parameter, the LLVM value driver, bundle relation lookup, and explicit cancellation/work callbacks. They are direct parameters, not an ambient object retained in facts. Lower modules otherwise return data and call earlier semantic owners.

## 5. State and trust contracts

Every mutable table must have one named owner, an identity domain and an end of lifetime. Moving hundreds of captured variables into a single `CompilerContext` record fails this requirement.

| State | Sole owner and lifetime | May escape as |
|---|---|---|
| Semantic IDs and builtins | SemanticContext; preserve existing fork/merge/allocation order across declarations, bodies and imports | Immutable context and exact semantic IDs; public identity uses StableKey/content contracts |
| Type/application interning | SemanticTypeCatalog in one semantic compilation; no independent counter | Frozen semantic facts or explicitly threaded updated catalog/context |
| Source declarations and lexical scopes | DeclarationIndex / FunctionSignatures for one module | Typed drafts, exact origins and constraints; no syntax references inside shared type normalization |
| Body locals/availability/cleanup/capture demand | BodyState and ClosureBinding for one body/nested-body operation | Bound body plus named summaries; branch snapshots are separate values |
| Constant pending/evaluating/completed state | ConstantBinding per current compilation and lexical owner | Completed semantic constants or exact failure; never partially evaluated value |
| HIR/MIR worklists | The respective analysis invocation | Immutable summary/facts, not queues, cancellation tokens or prior compiler sessions |
| Borrow/provenance/point identities | One current function/effective-program analysis | Validated result for that exact input; never cross-query cache IDs |
| Query entries and request accounting | Existing QueryExecutor/CompilerSession/CompilationWork policy | Existing immutable query products; preserve key/counter/failure/retention behavior |
| Projection loaded-section observation | One bundle owner with current lazy-load policy | Snapshot observation; loaded is not a trust proof |
| Ephemeral signer/trust pair | CompilationHost, process lifetime as today | The paired authority handles through existing API; no per-library recreation |
| Compiled dependency dictionary | PackageCompilation's one build invocation | Artifacts for that build, no daemon cache |
| LLVM context/module, type/symbol caches | LlvmModule / one module emission | Text/object bytes only |
| LLVM builder, locals, blocks, invoke slots | One FunctionState, including separately emitted helpers | No mutable function state retained by sibling functions |

Opaque representation is required at actual accepted-product boundaries, using `.fsi` beside the sole constructor/transition owner. A `private` keyword in a separate namespace-level model is not adequate evidence of constructor confinement. Keep raw schemas constructible for negative tests; they carry no accepted claim.

Preserve exact proof strength:

- VerifiedHir contains the current normalized HIR admitted by executable/library verification.
- The initial `MirBody<SemanticGenericState>` is a trusted-lowering witness from VerifiedHir, with captured authority. It is **not** a claim that the full MIR verifier already ran. Its first full SemanticGeneric check stays at instantiation.
- Later phase wrappers retain the same source/target/authority checks and timing. VerifiedCodegenReady is the current final checked phase.
- Parsed/Authenticated/VerifiedBundle remain distinct. A verified public bundle does not imply that every lazy companion has been loaded or checked. Selected generic definitions used for production rehydration retain verified capsule provenance.
- Add opaque VerifiedCodegenUnit behind the existing raw public Backend entry boundary. `Abi.plan` remains the raw planner; `Abi.admit` performs the current recomputation/equality admission once where Backend presently verifies. BackendApi adapts raw input; LlvmModule/Lowering consume only the token. Do not add a full pass at plan creation and another at emission.
- VerifiedLinkPlan retains its current exact plan checks. Host-discovered paths/hashes are supplied data, and external inputs are revalidated before process launch.

Preserve original primitive/source/unsafe seals; never manufacture a new seal from a caller's altered candidate. This plan seals accepted phase products without pretending all existing raw-schema authority types have been redesigned. Any further representation tightening needs its actual producer/model dependencies resolved, not a widened constructor.

## 6. Long-term placement of current and future work

The published subset is the input. The table defines destinations for existing and future work; extract only implemented code now. It does not authorize finishing the feature amendments:

| Feature/domain | Semantic owner | Downstream responsibilities |
|---|---|---|
| Const and associated initializer lexical scope | ConstantBinding + ordinary BodyBinding + existing Meta; FunctionSignatures supplies lexical scope | HIR/Projection preserve completed constants and declaration identities |
| Checked index/native arrays | PlaceBinding, ConstructionBinding and StorageBinding using `[T; N]` facts | MIR controlled failure, Codegen checked layout, LLVM planned operations |
| Principal local inference and callback consequences | ExpressionInference + ArgumentBinding/ClosureBinding | NumericBinding consumes solved types; constraints validate exact candidates |
| Conformance, associated bindings, generic From | TypeNormalization + staged ConformanceBinding/FunctionApplications | HIR/MIR and projected adapters independently verify represented contracts |
| Direct callables, Thread bodies, Discharge | ClosureBinding/ConcurrencyBinding/DeclarationContracts | Call summaries, MIR ownership/cleanup and exact native runtime plans |
| StorageDestination and Scratch | StorageBinding, signatures and current ownership algebra | MIR retention/resource checks and Codegen storage facts |
| Writer/WriteAll, Copy and clean Std source | Ordinary language owners above, source/Std standards | Preserve the implemented subset and actual numeric report/qualification state |
| Future full meta/derive | Existing Meta expanded according to ratified stage contract; ordinary source binding consumes its results | Later-stage executor orchestration belongs above HIR; do not create Binding -> evaluator -> HIR -> Binding cycle |
| Future optimizer | Existing MIR transforms for phase-correct rewrites; measured additional module only with real pass | Re-run the same phase admission; no second MIR/LLVM route |
| Future query incrementality | Existing QueryExecutor and CompilerSession with exact dependency keys | Module extraction alone does not claim body queries or invalidation completeness |
| Future Runtime/platform/distribution | Existing runtime, Codegen, Projection and host owners for their actual obligations | Independent native/fresh-process qualification; no capability completion from file movement |

No files, states, callback schedulers or stubs are created for any absent feature in this table. ExpressionInference may extract existing inference; it does not implement the deferred whole-call/ready-callback or delayed-defaulting amendments. Scratch remains absent until its separate goal. The existing restricted-if human evidence gate and all language freezes remain in force. Refactor inconvenience is not a reason to reopen them.

## 7. Ordered implementation program

Execute R00 through R11 in order under the saved goal. The reconciliation's declaration-completion driver and documentation requirements override earlier mechanical range suggestions. Each row is an internal architecture workstream with named substeps. Only A, B and C are remaining formal review/S3/publication boundaries; listed checkpoints are private buildable steps. No checkpoint permits a dormant replacement path. These are architectural tasks, not five arbitrary line-count batches.

| ID | Work and exact completion condition | Dependency / internal buildable checkpoints | Root profile and focused evidence |
|---|---|---|---|
| **R00 — final baseline and enforcement foundation** | Reuse the adopted plan and published baseline receipt; extend architecture inventory/checks and the documentation ratchet. Capture only missing comparison artifacts needed for actual upcoming moves. No repeated compiler tower just to recertify this unchanged baseline; no algorithm moves yet. | This published handoff. One bounded harness publication including checker mutation cases; the planning publication is already done. | `foundation` for only docs/harness, existing harness tests. Baseline compiler evidence uses the unchanged current compiler profile; it is not a substitute for later S3. |
| **R01 — semantic catalogs and declaration staging** | Move SemanticTypeCatalog/TypeNormalization/BindingModel and declaration/type/interface/signature/conformance-declaration/application/contract owners per frontend map. Switch both Binding and the current Service import normalization callers to the shared kernel in this same workstream; their representation adapters can remain in Service until R07. Remove both displaced normalization algorithms and the late normalization callback. Preserve constant lexical scope and context fork/merge. Follow the reconciliation: extract pure leaves while the current declaration SCC stays in Binding, then create DeclarationCompletion with one initializer callback in R01c; R02 replaces the remaining body adapter and removes its service record. Do not attempt independent declaration moves before their preparation contracts exist. | R00. First catalog+normalization with all source/import consumers; then declaration/signature/application staging. Each moved function deleted immediately. | `semantic-generics-interfaces`; const/conformance/inference/checked arithmetic tests and source/import parity. Preserve then-current numeric modes (report at this baseline) and debt; no strict upgrade in this refactor. |
| **R02 — body binding and module summaries** | Extract body state, finite bound facts and semantic expression families. Implement typed prepare/complete, one operand evaluation and the narrow constant/body knot. Move summaries/execution; reduce Binding to module sequencing and BodyBinding to the real syntax recursion. Delete BodyBindingServices. Finish the DeclarationCompletion owner introduced in R01c, before BodyBinding and preserve prepare-then-run stack depth, completion caching, canonical application priority and idempotent cleanup as the reconciliation specifies. | R01. Family extractions are private buildable steps; final state/driver/summary closure is mandatory before R03 in Batch A. | `semantic-core`, conditional borrow/typed failure/closure/concurrency/FFI evidence. Include current inference and Std source integration cases. |
| **R03 — HIR boundaries and independent checks** | Split schema/facts/authority/lowering/types/relations/call contracts/expression/ownership/admission. Re-index after normalization; seal VerifiedHir with its constructor. Preserve diagnostics and entry/library policy. | R02. Raw model/lowering/facts, then normalization/summaries, then body/admission closure. | `semantic-core`; HIR mutation, cleanup/call/array/closure, projected generic and source-map cases. |
| **R04 — MIR raw workers and borrow ownership** | Extract facts/authority/relation inference/materialization. Move loan graph and borrow diagnostics into one raw owner and move staged suspension orchestration above it. Remove verifier/transform/borrow cycle. | R03. Materialization first, then borrow/authority. No change to request work counts. | `borrow-core`; recipe substitution, stored/returned/callback loan, Shared backing, disjointness, provenance and query work cases. |
| **R05 — MIR verifier and phase admission** | Split contracts/call facts/cleanup/value/CFG-flow; make instruction/terminator/merge/exit state explicit. Strip typed shells from raw transforms, place opaque wrappers/transitions in MirAdmission and delete Mir.fs/MirCore. | R04. Invariant families, then one atomic wrapper/caller/compile-order settlement. | `semantic-core` with borrow/async/projection/FFI/native conditional lanes; preserve five-phase admission and malformed IR rejection. |
| **R06 — projection and checked rehydration** | Extract identity/type index/shared verification, source index/declarations/generic bodies/closure, then bundle/trust/generic verification/rehydration/presentation. Preserve one codec, hashes, symbols and lazy companion policy. Remove incomplete ParsedBundle construction. | R03 and R05 in this program. Index; source projection; then bundle/token/rehydration with all callers updated. | `projection-core`; source-deleted generic/private/helper/conformance consumers, exact identities, invalid archive/index/authority, lazy loading and native package chain. |
| **R07 — imported semantics and host services** | Move imported type/declaration/generic HIR logic down into Semantics; the normalization adapters already use the shared R01 kernel. Split Service according to exact host compile list; remove captured optional bound result and remaining misplaced semantic adaptation. Keep one existing query/session/build route. | R01-R06. Imported semantic move, then host package/build/report/operation extraction. | `projection-core`; QueryTests/SemanticTests/NumericPolicyTests and package cases in NativeTests/ProjectionTests, source/import equivalence and supported native dependency build. Preserve and execute the actual configured numeric mode when triggered; do not upgrade report to strict in this refactor. |
| **R08 — physical planning and native input boundary** | Split Layout/ABI/native-thread/runtime program/verifier/link owners. Introduce Codegen admission at the existing Backend boundary. Move host SDK discovery to CompilationHost; LinkPlan receives resolved immutable paths/hashes and host revalidates before launch. | R07. Physical/raw/admission extraction, then host link-input move with all callers. | `native-spine` plus `c-ffi-core` obligations: malformed layout/runtime/link plans, external input changes, source-free target agreement and native fixtures. |
| **R09 — LLVM decomposition and lifetime isolation** | Move concrete LLVM families in mapped compile order; give helpers separate function builders/state. LlvmModule owns all native lifetimes; LlvmLowering only sequences. Delete Backend.fs after its last live section moves. | R08. Types/declarations/physical programs; then value families; then function/terminator/startup/lifetime closure. | `native-spine`; LLVM verifier/native fixtures, nested helper insertion point, repeated unrelated-context emission after failure, cleanup/async/FFI regression set. |
| **R10 — finish Codegen ownership of physical decisions** | Atomically move each remaining LLVM scalar/C call-piece, cleanup dependency, structured scope/case/field/slot/environment layout decision into existing verified Codegen plans. Update producer, verifier and consumer in the same slice; remove the old decision. | R09. Scalar/call pieces; then cleanup and structured runtime facts. These are explicit owner corrections with negative-plan tests, not mechanical moves or runtime completion. | `c-ffi-core` for scalar/calls; `advanced-concurrency` for structured/runtime facts; actual conditional native/LLVM/projection/platform lanes. |
| **R11 — architectural settlement and qualification** | Account for every original/new compiled file and moved symbol, close remaining coordinator state, update canonical docs/standards/harness ownership, remove stale paths and references. Verify the existing Std/native/source-free subset, close documentation for every retained file/module and difficult algorithm, and empty the documentation ratchet. Preserve current report mode/debt; whole-Std modernization and strict-mode upgrade belong to the later feature goal. | R00-R10. One final integration publication; no “cleanup later” list of displaced implementations. | `semantic-core` with actually triggered projection/borrow/native/platform lanes. Reuse report-mode historical debt honestly; execute numeric policy only when the chosen profile/changed invariant requires it. One final settled S3; no skipped required lane. |

Profiles in the table are from the inspected harness. The executor must resolve any profile renaming or newly strict requirements before execution. Never downgrade an existing mode or choose foundation for compiler changes. One root profile plus its genuinely triggered conditional lanes is selected for each actual settled slice; the table does not demand two terminal S3 runs for one tree.

### Internal work and terminal batch procedure

1. Read the bounded component map, reconciliation override and exact current callers. Identify inputs/state/output before editing; this is execution validation, not a new architecture planning exercise.
2. Move leaf data/functions first. Replace captured values with named domain data. Preserve source order, error precedence and semantic ID allocation. Update every caller and explicit project compile item in the same coherent change.
3. Delete displaced declarations immediately. Public facades may forward to the sole new owner; no obsolete helper or compatibility alias remains merely to avoid updating tests.
4. Use the repository's S0/S1 routes and the smallest relevant existing test set while editing. Add only missing boundary/defect regressions; file moves alone do not need mirror tests.
5. Only after the whole A, B or C batch is implemented, freeze its candidate. Obtain at least three independent read-only reports using neutral invariant-specific requests and all required lenses. Apply fixes, obtain targeted rereview and settle truthful documentation and status. Steps 5–6 never run per internal workstream or helper.
6. Run exactly one S3 on the settled identity, retain the real receipt, publish through the harness, then select the next batch under the saved refactor goal. Never hand-author success evidence or skip failed tests.

Expected command forms, using the supported entry point:

```powershell
pwsh ./tools/buk.ps1 status
pwsh ./tools/buk.ps1 identity
pwsh ./tools/buk.ps1 check -Stage S0
pwsh ./tools/buk.ps1 test -Filter '<existing test filter for the moved invariant>'
pwsh ./tools/buk.ps1 validate -Profile <selected-profile> -ReviewReport .buk/reviews/<slice>/review.json
pwsh ./tools/buk.ps1 publish -Receipt <real-emitted-receipt.json> -Message '<completed architectural outcome>'
```

Resolve filter names from actual declarations in the published-baseline inventory; do not execute placeholders or invent test categories. A fresh failed test is investigated before expanding testing. A stale identity or external input invalidates its evidence and is handled by the existing workflow.

## 8. Enforcement that prevents concentration returning

Extend the current `status/compiler-architecture.json`, `tools/buk.ps1` architecture check/self-tests, F# standard and workflow/review checklist. Do not create a competing architecture database or install a new analyzer package solely for this refactor.

### Machine-checkable rules

1. **Inventory and project direction.** Each compiled `.fs`/`.fsi` occurs in the declared implementation inventory with one primary file family. Existing logical owner IDs remain available to capability ledgers; subordinate implementation groups live in this same ledger. Every reference is real, every declared implementation file exists, compile items are explicit and assemblies retain the eight-project DAG. New empty/reserved files fail.
2. **Physical grouping and exact order.** Ledger implementation groups record `id`, `ownerIds`, `files`, `uses`, `stateLifetime` and `constructs`. `files` is an ordered path list; `.fsi` immediately precedes its `.fs`. `uses` names permitted group dependencies and must be acyclic, except recursion internal to a single named owner. Changing a permission is a reviewed architecture change, not an auto-generated blessing of current imports.
3. **Constructor boundaries.** The specified `.fsi` files hide accepted products. Add finite downstream compilation checks that accepted union cases/unchecked factories are inaccessible while genuine admission APIs compile. Include same-assembly later compile units, not only external test assemblies. The normal compiler build enforces signature/type/compile-order validity.
4. **Binding rules follow moved ownership.** Today Test-Architecture reads only Binding.fs for direct semantic ID creation, Main policy and SEM099 checks. Apply those rules to the entire declared binding family and the lower catalog/import ID boundaries where relevant. SemanticContext remains the semantic allocator. EntryPoint policy is explicitly a separate owner. Scanning the vacated facade alone is not a passing gate.
5. **Native firewall.** LLVMSharp/libLLVM/handle types remain only in Buk.Backend.Llvm. After R10, prohibit named backend calls to semantic scalar/contract recovery and the displaced structured shape helpers; Codegen owns their replacement facts. Backend raw admission occurs once in BackendApi; lowering cannot accept raw CodegenUnit directly.
6. **No alternate paths.** Preserve existing single parser/loader/backend checks and add absence of displaced MirCore, BodyBindingServices, late-installed normalization dispatch and known removed recovery helpers. Check real live source, not comments or a hand-maintained count alone. Do not prohibit legitimate identifiers simply because their English names resemble a deprecated concept.
7. **Maintainer documentation.** Every production `.fs`/`.fsi` has the F# standard’s what/does/why-and-how overview; every top-level module is covered and difficult algorithms explain invariants locally. Extend the existing architecture ledger/check with a fixed baseline path/hash ratchet: only byte-unchanged original files can wait temporarily. New/moved/edited files comply immediately. The baseline set shrinks and is empty at R11. Check header presence mechanically; use existing independent review for accuracy/module coverage, without a prose analyzer or fourth reviewer.
8. **Guard the checker.** New-ArchitectureTestRoot currently copies `.fs` and `.fsproj`. Include `.fsi` and the exact ledger inputs in isolated fixtures. Add mutation cases for a moved binder allocating IDs, missing `.fsi`, unclassified file, upward group permission, duplicate owner, LLVM reference leak and a reintroduced displaced route. All fixtures use the existing harness and safe task-owned temporary directories.

The inventory permission graph is a declared design contract. Regex over `open` statements is **not** proof of the complete F# dependency graph. Actual compilation/signatures enforce order and representation; narrow source checks enforce named prohibitions; independent review checks semantic dependencies and mutation authority. Do not claim more than these mechanisms establish, and do not build a new whole-language dependency analyzer in this scope.

### Required review and F# rules

- Every new rule, mutable cache and recursive function declares its semantic owner in the slice description. A coordinator cannot acquire a new algorithm just because wiring a typed input would take more work.
- Records contain facts and real state, not dozens of optional service callbacks. An input fact cannot mutate its producing pass. Output facts do not retain syntax/session/previous-phase objects without a specific existing contract.
- Dependency cycles are resolved by moving shared facts lower, splitting preparation/completion or retaining actual local recursion. No empty abstractions, default invalid states or `Unchecked.defaultof` to force compile order.
- Function/file size is telemetry for reviewer attention, not a hard numeric quota. The decisive check is whether an invariant can be understood and changed in its owner without reading an unrelated module's local variables. Inspect the largest closures after every relevant slice.
- A semantic addition must update the matching HIR/MIR/projection/Codegen consumer when its invariant crosses that boundary. “All tests passed” does not excuse a missing consumer check.
- All reviewers read and acknowledge exact then-current general Buk and Std code-standard hashes; F# changes also acknowledge the F# standard. Any production Buk/API/fixture change receives the required independent Buk-source ergonomics lens. Avoidable ceremony is a finding; strict meaningful numeric constants in Std remain required.
- Reports collectively cover semantics/correctness, dependency/state/trust architecture, and evidence/harness/platform impact. Three identities are independent; no permanent identity is the only person allowed to assess a lens.

## 9. Behavior and cost preservation matrix

| Boundary | Preserve / compare | Insufficient evidence |
|---|---|---|
| Source and diagnostics | Same accepted/rejected programs, inferred normalized authority/type/result, diagnostic IDs/severity/ranges/order and canonical repairs | A successful hello-world compile |
| HIR/MIR | Existing normalized dumps/fingerprints and independent malformed-IR outcomes, exact controlled exit/ownership/cleanup behavior | Matching source acceptance without consumer mutation checks |
| Projection | Canonical public contract, semantic section/capsule hashes, stable code symbols, source-deleted consumer result and lazy load set | Byte-comparing complete signed archives with ephemeral trust/timestamps, or comparing public hash alone |
| Codegen/LLVM | Exact layout/call/runtime facts, target agreement, verified IR, native exit/output/resource behavior and failure-before-emission for invalid plans | LLVM validity or native exit42 as the whole claim |
| Queries and memory | Same request keys, charged units/limits/checkpoints, sticky errors and lifetime; baseline repeated/cold operations and retained memory | Assuming smaller files make the compiler faster or introduce real incremental queries |
| Host/files/native resources | Existing target discovery policy, resolved input identity checks, build/package ordering and temporary/native handle cleanup | Windows-only success claimed as Linux/fresh-process qualification |
| Std integration | Current complete source inventory, strict numeric admission/target qualification if completed, ordinary clean source through normal compiler | Numeric report mode or equivalent test counts presented as compliance |

Capture before/after on identical inputs and pinned toolchains. Normalize only known nonsemantic nondeterminism such as temporary paths or archive authority material; document each normalization. Do not normalize away changed symbols, diagnostic ranges, resource outcomes or semantic hashes. A measured regression is investigated; a performance improvement is claimed only from measurements. Avoid adding extra full traversals/copies while making captured state explicit.

Known follow-on reliability work remains visible: several current HIR/borrow/provenance/async loops do not participate in full request cancellation/accounting. This refactor preserves existing work units, ceilings and check timing; it does not claim complete bounded cancellation or implement the broader query roadmap. Document exact gaps from the IR specification for the next reliability slice. A new reproducible correctness defect found during implementation gets a named repair and failing regression rather than being silently mixed into a move.

## 10. Definition of done and handoff preparation

The program is complete only when all of these hold:

- Every original and newly landed production source has a final disposition and accurate maintainer documentation; every moved major declaration occurs once under its mapped owner; emptied predecessors are deleted.
- Binding, HIR/MIR verification, Projection, LLVM and Service have the stated data/state boundaries. No giant captured algorithm is merely renamed or moved into an object.
- Shared source/import normalization is below both adapters. Host code contains no type/conformance/HIR semantic implementation; Semantics contains no host/backend policy.
- All specified admission products are opaque at the intended boundary, with current proof strength and check timing. The actual compiler has one accepted route and independent consumer checks.
- Codegen supplies physical call/scalar/cleanup/structured-runtime facts; LLVM translates and verifies target agreement without rebuilding those contracts.
- Existing request/identity/resource behavior and all required source/IR/projection/native/Std evidence remain valid, with actual platform limits stated.
- Architecture machine checks and reviewer standards track the new files and fail their deliberate violations. Actual ledgers/docs reflect implemented owners only.
- Each settled slice has real independent reviews, one matching S3 and a valid harness publication receipt. No known confirmed finding is hidden as “refactor follow-up.”
- Every original/new production file and top-level module has an accurate maintainer overview; difficult algorithms explain their invariant/approach. The documentation ratchet is empty and its mutation checks pass.

The saved goal is ready against b53f2ebc plus this documentation-only handoff. A fresh executor checks the actual checkout identity once; it does not repeat the full architecture exploration or wait for unfinished features. Follow the named source anchors and declaration delta. Ordinary code reading/debugging and narrow same-owner adjustments remain authorized, while semantic changes outside this program remain deferred.

## Plan validation record

The [reconciliation](reconciliation.md) records the real published compiler evidence and this handoff's limited scope. The initial design had three independent plan reviews; the changed baseline, goal and documentation standard receive targeted independent reviews under `.buk/reviews/refactor-handoff/`, followed by the existing foundation gate. No compiler test run or refactor completion is claimed by adopting these files.

# R02 implementation qualification — 9 September 2026

At this pre-HIR checkpoint, R02 was closed as the internal frontend ownership milestone. R03 HIR integration
was next within Batch A. The current plan supersedes this dated implementation status; review findings still require repair before publication. This checkpoint is the writer's implementation audit;
it is not an independent review, terminal receipt, or publication clearance.
The three-batch schedule in [the plan](plan.md) remains authoritative.

## Ownership boundaries

The actual compile order in `src/Buk.Semantics/Buk.Semantics.fsproj` places the
shared type catalog and normalization before declaration owners, body-family
owners before DeclarationCompletion and BodyBinding, then FunctionSummaries,
ExecutionBinding and the Binding facade. There is one source binding route.
Only Binding calls BodyBinding. BodyBindingServices and module recursion are
absent; ModuleState contains shared data owners and output collections.

DeclarationIndex owns declaration identities and indexes. TypeSyntaxBinding,
TypeDefinitions, InterfaceBinding, FunctionSignatures, DeclarationContracts and
ConformanceDeclarations own admission and completion facts. FunctionApplications
owns application identities and selected requests. DeclarationCompletion drives
recursive substitution, definition/constant demands, conformance fulfillment,
associated-type resolution, nested application dependencies and cleanup target
publication through those owners. It receives the one typed initializer callback.

Binding constructs that callback by preparing an ordinary initializer runner,
returning from preparation, then executing it. BodyBinding synchronizes semantic
contexts before declaration demands and again in finally. The facade retains the
growing application queues, original snapshot boundaries, post-body local-ID
allocation, summary phase order and final BoundModule assembly.

BodyState owns local/capture state, joins, retirement, body completion and ordinary
function publication. PatternBinding owns pattern admission and owner-child/exit
facts; the driver retains declaration/view demands and eager sibling recursion.
ExpressionInference owns selected contextual inference. ArgumentBinding owns
argument layout, authority, overlap and implicit selection. NumericBinding,
PlaceBinding and ConstructionBinding own typed operators, place checks and
aggregate admission/completion. StorageBinding owns collection intrinsics,
cleanup construction, ownership transitions and iterator expansion.

ForeignExpressionBinding and AtomicBinding own unsafe/atomic admission facts.
FailureBinding owns Result and failure transitions. ClosureBinding owns principal
capture demand, validation, remapping, failure transport and thunk construction.
ConcurrencyBinding owns authenticated callback and primitive contracts. The
remaining driver branches bind syntax and sequence these concrete facts with
ordered declaration, Copy, MustDrop, crossing and failure-conversion demands.
They do not contain replacement family solvers or callback service records.

FunctionSummaries owns dependency collection, recursive cleanup/exit/effect
fixed points, Take dispositions and access publication. ExecutionBinding builds
execution equations, calls the existing Execution solver and checks published
ceilings. Binding invokes these only after body/application completion and keeps
final Concurrency analysis at its existing module boundary.

## Demand-order constraints retained

- Owner-pattern leaves still request cleanup before their pattern-specific tests;
  Copy and child queries short-circuit in their original order.
- Pattern siblings all bind before the first diagnostic is selected.
- Fallthrough Take/MustDrop queries and deferred/cleanup exclusions complete before
  the separate availability-filter pass and diagnostic publication. Pattern-exit
  checks additionally exclude represented subjects; that difference is retained.
- Catch/attempt ownership comparisons retain per-edge short-circuit declaration
  queries. Closure allocation, outer-state restoration and capture retirement
  retain their original phase order.
- Declared cleanup applications use the live sequence; imported cleanup
  specialization takes its existing snapshot. Generated collection cleanups win
  at the same final publication step.
- Interface result rechecks use the caller's completed definition snapshot and
  preserve exact-arity guards before substitution demands.

## Executed evidence and limits

Focused extraction evidence is recorded in the ignored root progress log and
real harness TRX outputs. The latest completed runs cover 276 cleanup/resource/
scoped cases, 300 foundation/closure/conformance/scoped cases, and 447 ownership/
resource/foundation/syntax/closure cases, each with zero failures or skips.
Their Release builds completed with zero warnings/errors. Formatting and
repository-truth checks passed. These overlapping runs are not a summed test
coverage claim and do not substitute for whole-Batch-A qualification.

The source ownership audit also checked the actual compile graph, sole initializer
reentry, context synchronization, pattern and closure drivers, summary fixed
points and facade finalization calls. No HIR, MIR, projection, services, codegen
or LLVM qualification is implied. At this checkpoint, Batch A still required HIR integration, at
least three independent read-only reports, fixes and targeted rereview, then
exactly one terminal S3 and harness publication before Batch B integration.

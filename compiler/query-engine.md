# Query Engine

This document owns query keys, dependencies, execution, cutoff, cancellation,
cycles, telemetry, lifetimes, and publication.

`buk.ps1 measure -Mode session -Requests` measures fresh requests through one
retained compiler session, using the same operation sequence as `Service.queryBaseline`.
Each operation records elapsed time, current-thread allocation, fresh request work
and lifetime-counter deltas. Query and phase snapshots retain prior observations;
the release operation measures cleanup. This is semantic request latency, with no
object emission or execution, and is separate from native workflow speed ratios.

One executor serves clean/warm CLI, retained service, LSP, formatter, docs,
explain, maps, and tests. A clean build is a cold cache.

[PERF-DEV-001](../roadmap/history/development-throughput-plan.md) added opt-in nested
phase timing on the existing QueryExecutor (`Measure` / `PhaseRecords`) without
changing keys, fingerprints or cache admission. Disabled measurement remains a
no-op. Persistent caching of query results is still deferred until this path is
implemented and adversarially verified. The persistent store of whole compiled
dependency libraries (COMPILER-CACHE-001) is a separate, implemented tier; see
[incremental compilation](incremental-compilation.md).

WorkspaceSnapshot contains exact identities for source/overlays, manifests,
package graph, native resolution graph, features, target, profile, imported
.bki, runtime policy, SDK, LLVM, linker, and relevant tools. Queries cannot read
undeclared ambient input.

Snapshot-local typed IDs are valid only inside that snapshot. Any key/value
retained across snapshots uses stable package/module/definition/type-shape/
conformance/body-content keys or canonical content hashes for public contracts,
relations, generic/meta capsules, target overlays, tooling, and native closure.
Cache hits decode and verify the stable form, then rehydrate fresh local IDs;
foreign dense IDs are rejected. Persistent caching of query results is deferred
until this path is implemented and adversarially verified.

Each record contains kind/key, snapshot/target identity, observed dependencies,
result fingerprint, duration/counters, cancellation, cache disposition, and
backing generation. Equal result identity stops downstream invalidation.

The same records own cumulative work, instance counts, emitted bytes and
retained-generation accounting. Request budgets cover syntax depth/size,
imported/decompressed bytes, instantiation, admitted const/meta execution and
MIR/LLVM emission. Check before unbounded allocation or recursion and at
bounded cancellation intervals. Capacity, cancellation, source invalidity and
invariant failure are distinct typed outcomes at the existing service boundary;
none publishes a partial successful result. Budgets are reproducible request/
toolchain policy, not a new telemetry service or a second query graph.
A product reused across requests carries the ordered request-work trace captured
while it was computed (`CaptureWork`); reuse replays it (`ReplayWork`) so the
same limit, first crossing and totals result as from recomputation.
The executor now retains each successful query's own charge runs and ordered
child demands. A new request replays each current query product once, including
shared children, with the original charging query as the capacity owner. A
fingerprint cutoff resolves a child's current work recipe; recomputation replaces
the query's recipe even when its value fingerprint is unchanged. Query-depth,
evaluation and retention limits count actual `Evaluate` attempts of demand-class
queries only (decision QC1, rulings R76 and R79). Capacity depends on the program,
never on how finely the compiler partitions its work: the queries the compile
driver creates for its own phases, member files and (later) bodies and functions
pass `QueryAccounting.Internal` and count toward no query limit. They are bounded
by the source and package limits and the host's memory ceiling, and their nesting
is bounded by construction (a fixed phase chain per package, packages nested at
most `MaxLoadDepth` deep). An internal query therefore never nests by
data-dependent recursion: body and function chains are scheduled iteratively, and
re-entrant semantic or Meta demands stay demand-class. No build the base accepted
is refused at any limit; builds whose only base crossing was the deleted
demand-class root wrapper `SourceFreeCompilation` (`MaxRetainedQueries` or
`MaxEvaluations` exactly at the base usage, `MaxDepth` 1 on the executable-reuse
path) now build, as do semantic services refused only for retained-query count,
evaluation count or depth (ruling R82). A capacity crossing shows a
key that ends in `@` and a SHA-256 digest with the digest's first 16 hex digits
(decision DK1); the retained key keeps the full digest.
Explicit receipt captures observe a child once within that capture even if it
already ran before the capture began. Internal replay does not duplicate that
receipt observation or record child charges as parent self work.
An outer child failure has no stable result fingerprint. A caller that handles
one may return its result, but it and observing ancestors remain unretained.
Source diagnostics represented as successful inner results remain cacheable.

`CompilationDriver` is the one package driver (PERF-IDENTITY-001 T4.7 item 6).
Sessions, roots, leaf and dependent libraries and source-free consumers demand
the same phases from it: per-file `ParseFile`, `Imports`, `Bind`, `Program`,
`HirLower`, `VerifyHir`, the five admitted MIR transitions, `CodegenUnit` and
the consumer `Emit`. Each phase is a retained typed query on the caller's
executor keyed `<Phase>:<package>@<full SHA-256>` (decision DK1; capacity text
shows the first 16 hex digits): the hash binds
the package's content identity, the route, the verification policy, the
physical compile's root and authority scopes (`DriverInputs.Context`) and,
from `Imports` on, the imports' identity; never a path, request object or
dense ID. One envelope: a source rejection is a fingerprinted inner result;
cancellation, capacity and compiler failures are outer and never cached. The
base's route differences are explicit `DriverRoute` inputs (session-only
syntax capacity, FFI treaty authentication and localized failures; leaf
libraries bind without import selection). MIR reuse now belongs to the shared
query families rather than route-specific reuse facts.
The retained workspace executor now also serves the content-addressed `Body`
family described below. HIR lowering and verification remain package phases;
persistent query storage remains deferred.

## Retained workspace requests and body products (PERF-IDENTITY-001)

`LibraryCompilationMemo.workspaceQueries` checks out one executor per workspace
identity, complete `QueryLimits` record and measurement mode. The compile host
enables a four-workspace LRU in its injected memo; ordinary one-shot contexts
retain nothing. Equal limits are required for reuse (R74): a smaller-limit
request gets a different executor and the clean request's capacity outcome.
`BeginRequest` resets work, capacity, counters and phase records while keeping
successful Internal products. Session-only keys include the snapshot identity
and the complete import authority (`ImportScope`) and verification-policy inputs
through `DriverKey.hash` (H2-SCOPE1/R112). A second session, even over the same
snapshot with revoked authority or an invalid policy, cannot hit another's
diagnostics, object, interface, manifest or explanation.

Completion calls `RetainCurrent`, keeping reached Internal products only when
their complete dependency closure is also Internal, cached, clean and eligible.
One iterative postorder traversal memoizes accepted and refused nodes; cycles and
incomplete children refuse the whole dependent closure without a graph-depth cap.
Demand records,
dirty entries and stale backing are released. Cancellation, capacity, invariant
and infrastructure failures drop the workspace executor and every product/work
recipe, while terminal work, capacity, counters and phase statistics remain
observable by the completed request's caller (R29/R123). They do not survive into
the next workspace request. When the root physical
compilation was served whole from the executable cache, an explicit completion
signal preserves the last ordinary request's backing as well as current reaches
(R110). A cached root still demands Parse/Imports; their presence cannot tell the
executor that a semantic generation was computed. The outer `BeginRequest`
checkpoints that generation; cached requests never add their reaches to it, so
consecutive cached snapshots keep at most that generation plus the current
request's products. An ordinary compile replaces the generation. The four-body
`HostTests` regression runs 50 edit/revert cycles and measures compacted managed
heap after every cycle; the separate 50k plateau belongs to the sprint gate.

`Nested` runs a repair candidate on the same content-keyed cache with independent
work, capacity, statistics and counters (R97). On return it restores the parent's
accounting and retention checkpoint. Each scope owns its Demand retention set
(R113): unrelated parent or candidate records never consume its budget. Cached
work traces count every unique Demand child in original demand order, including
a transient child's identity when its work folds into a retained scope. These
reaches consume retention only; they introduce no new evaluation or depth
attempts. The ordinary outer scope keeps its records across `BeginRequest`,
as before. Internal products remain outside all query limits. Nested scopes
restore the enclosing budget even when the callback raises.
Cancellation still precedes a refused demand's capacity outcome; a canceled hit
from another scope cannot publish a new current-scope retention record.
Candidate-only products are swept at outer
completion, including when a physical-cache hit preserves prior backing. The
parent releases after its candidates. `CompilerSession.WithCandidate` scopes the
two authenticated canonical-fix probes, semantic repair and the whole edited
measurement sequence. Equal complete QueryLimits use Nested; unequal limits
evaluate through a fresh executor released after the callback. The parent HIR
is obtained before entering the semantic-repair candidate, and measurement
releases its independent fresh control rather than the shared parent.

An ordinary body is an Internal query keyed
`Body:<declaration stable key>@<input hash>` on this executor (R93/R121). The
complete package/module/type/conformance/default declaration key comes from
FunctionKeys at the completed header boundary, the same rule HIR and projection
read. Unrelated same-named declaration insertion/reorder preserves the prefix;
generated closures and defer thunks remain inside their parent's Body product.
Header identity reads use the existing discarded layer frame, so derived type-key
memo offers do not alter the declaration catalog or bypass body write capture.
The hash binds position-independent body lexemes and the declaration-layer
fingerprint: header syntax, constants, bare-`fails` bodies, member identity and
the driver's imports, authority and route inputs. This is stage 1 dependency
recording; fine-grained lookup answers and signature-edit fan-out were not
delivered by PERF-PARALLEL-001 and are a priced follow-up. A hit must also pass the current sharing-signature check and
constant budget. Unsupported shapes bind through the same binder, with counters
`bodies-demanded`, `bodies-bound` and `bodies-replayed`. The executor replays its
ordered work trace under the current identical limits; body replay separately
charges captured constant work. Bodies are demanded iteratively in declaration
order, including thousands-deep call chains.

Stage-work capacity belongs to the driver's phase query (DK1/R123), independently
of its finer Body/MIR families. The driver declares that ownership on the same
Evaluate envelope; compute and ordered query replay enter the recorded scopes,
including a transient scope whose work folds into its parent. Unowned query work
keeps its existing query key. Query evaluation/depth/retention capacities and all
work amounts, maxima and first crossings are unchanged.

`BodyReuse.encode` and `BodyReuse.decode` are the declaration relativization
owner (R94-a): positions are relative to the current body or to the declaration
layer with ordinary body interiors removed. A position inside another ordinary
body refuses reuse. `BinderNodes` captures the bound body, ordered keyed touches,
typed store mutations, diagnostics and sharing facts. Replay re-interns shared
entries, allocates owned identities at their recorded cursors and applies the
write log in commit order; it never reads a retained request's mutable binder
state. See [semantic context](semantic-context.md#cross-request-body-replay).

Required families include ParseFile, ModuleHeader, PackageGraph,
ResolveNativeDependencies, PackageNativeRequirements, NativeLinkClosure,
LinkPlan, VerifyLinkPlan, RuntimePackagePlan, VerifyRuntimePackagePlan,
CollectDeclarations, FunctionSignature, TypeDefinition,
ConformanceCandidates, ResolveConformanceMember, ResolveAttributeDefinition,
BindAttributeInstance, AttributesOf,
TypecheckBody, HirBody, VerifyHir, PublicContract, PackageInterface,
MirGeneric, InstantiateMir, SpecializeMir, CodegenReadyMir, AbiPlan,
CodegenUnit, ObjectFile, and Diagnostics.

Projection/import families independently address BkiManifestIndex,
BkiDeclarations, BkiConformances, RelationSummary, GenericCapsule,
TargetOverlay, NativeCompanion, ToolingCompanion, and later MetaCompanion.
Ordinary binding/LSP loads only the declaration index and referenced semantic
chunks; it does not decode generic bodies, target overlays, tooling, or meta
companions eagerly. HostileDecode, VerifyImportedSemantics, and AuthenticateArtifact
are distinct queries and trust states never flow backward from parsing bytes.

FFI families include HeaderInput, ClangImport, RawFfiModel, EmitRawBuk,
ResolveFfiTreaty, FfiSemanticViewFact, GenerateSafeFfiWrappers,
ValidateSafeFfiWrapper, CAbiSafe, CAbiPlan, ExportPlan, CHeader,
FfiExplain, and UnsafeMap. Keys distinguish header/include/options,
Clang/tool, target classifier, raw source/model, treaty/evidence, observed
declarations, generator/result, export/plan, logical native dependency and
resolved-native identity, trusted grant,
unsafe-reason policy, and instrumentation. Unobserved declarations cut off.

LinkPlan is a common build family, not an FFI-private resolver. It keys object
identities, the ordered native closure including repeated/group/whole-archive
items, artifact hashes or SDK member identities, target linker semantics,
product/export and `ProductNativeOutputIdentity`, linker/toolchain, and profile.
RuntimePackagePlan separately
keys verified loader/payload pairings, bytes, and normalized destinations.
VerifyLinkPlan and VerifyRuntimePackagePlan reject stale/missing identities,
unsupported kinds, nonarchive groups/whole-archive, target/product mismatch,
unverified dynamic pairing, destination escape/collision, raw flags, or ambient
inputs before adapters execute. Missing target resolutions fail closed.

Text/SIMD families include UnicodeInput/Table/DataIdentity, GlobalizationData,
FormatExpression/FormatterSelection, TextSpecialization, VectorizationFacts,
VectorizationPlan, VerifyVectorPlan, TargetCapabilities, IsaVariant,
VerifyIsaUse, and OptimizationExplain. Keys include exact generated data,
logical element/lanes/arithmetic mode, Specialized/Primitive generations,
consumed proofs, target/data layout/baseline/permitted features, optimizer
policy, and variant/fallback graph—never build-host CPU state.

Generic keys include normalized constructor holes/applications, associated
bindings, const arguments, selected specialization, callable/capture kind and
erased-environment cleanup plan, iterator/adapter/CollectError identity,
associated relation descriptor and fallible-Take disposition contract,
selected nominal satisfaction for omitted `using` arguments, and execution
join. The caller's selected lexical place and runtime capability/allocator
values remain caller HIR/MIR operands rather than callee-instance cache keys.
CapturedCapabilityRef plan shape may participate when statically known; runtime
provider/context addresses and Arena identities never do.
Raw FFI keys include exact declaring/calling module, resolved RawFfi grant,
extern allocation/cost knowledge and evidence, treaty, link, toolchain, and
target identity. Unsafe syntax alone never changes authorization.

Meta families and their request/receipt split are specified in
[meta-evaluation](meta-evaluation.md); exact view reads are nested dependencies.

The engine is in-memory and coarse-grained; its executor is single-threaded (see
parallel execution below), and it records
declared inputs and real edges, detects cycles, supports cancellation, publishes
atomically, computes deterministic fingerprints, performs cutoff, and explains
the exact rebuild cause.

Cycles return a typed key chain. Cancellation is not a source diagnostic.
Results publish atomically; cancelled, partial, poisoned, or mismatched work
cannot populate successful cache entries.

Values use snapshot, body-query, pass, and codegen-unit generations. Eviction
releases backing. Keys/fingerprints are independent of unordered iteration,
timestamps, incidental allocation, and machine paths.

Meta adds evaluation-query, expansion-closure, and content-addressed artifact
lifetimes as defined by [incremental compilation](incremental-compilation.md).

Observability reports why a result rebuilt, dependency changes, cutoff, time,
and cache miss from query records rather than a second analysis.

Temporal/concurrency query families include TimeZoneData/Identity,
TemporalSchema, CrossingFacts, ConcurrencySummary, LockOrderSummary,
VerifyConcurrency, AtomicPlan, ParallelizationFacts/Plan, and shared explain
records. Keys include observed TZDB/globalization identities, generative
monotonic declaration/call-site domain,
and runtime scheduler policy, threading platform/trampoline, target atomic
capabilities/data layout, public crossing contracts, solver/proof generations,
heterogeneous Scope failure identity plus each spawn's result/discharge plan,
abstract lock partitions, executor/capacity/storage, and reduction mode. They
never include current clock readings, ambient CPU count, private lock names, or
worker topology. Here executor/capacity/storage means static type and backing
contracts, declared policy, call-expression identity, and a const-specialized
capacity when present. Ordinary runtime executor, capacity, allocator, and
storage values remain HIR/MIR operands and never enter a compilation cache key.

## MIR products on the retained executor

MirLowered(function), Contracts(scc), Verified(function) and registered
endomorphic phase passes use the same QueryExecutor as Body. Keys contain the
package/target compile unit, stable FunctionKey or SCC digest and complete input
fingerprint. Dense IDs and absolute ranges remain in conservative hashes: a
shift recomputes through the ordinary owner for contracts and verification.
PERF-PARALLEL-001 added total identity translation for `MirLowered` only
(MIR-LOWERED-TRANSPORT1): complete input and declared output numbering recommit
through `MirIdentityRename` before work replay, and unmapped or unsupported
references refuse reuse. It is a checked translation, not an assumed renaming
invariance.

ContractRow and BodyRow reads have distinct kinds. A pass reads its own SCC's
input, including earlier visited members, and completed external SCC outputs;
an unfinished external read fails MIR089. Shared-catalog accesses make the
result and intervening parents transient until the declared catalog-lifetime
scope. Work folds and replays exactly once there (R95). Old lowering reuse facts,
borrow/flow certificates and occurrence counters are deleted. The MIR owner is
[mir.md](mir.md#mir-query-products-and-phase-chain-registry).

The combined host indication proves one body bind and one MIR lowering for the
50k private edit. It still recomputes 388 transient verifications; HIR remains
package-wide and bsum dense/range/environment shifts miss conservatively.
[The sprint record](../roadmap/assessments/perf-identity-001/README.md) separates
these exact reuse proofs from pending quiet-machine timing and 50k heap gates.

## Parallel execution (PERF-PARALLEL-001)

The `QueryExecutor` stays single-threaded: only the request's canonical caller
evaluates, publishes, captures or replays. Parallel work runs beside it under
three rules.

1. **One worker owner.** `Buk.Base.WorkerBudget` is the process-wide counting
   ceiling (`WorkerBudget.shared`, logical CPUs); `BuildRequest` carries it with
   the request's jobs width (JOBS1). `Map(jobs, cancellation, inputs, work)`
   is the only dispatch: it returns results in input order, rethrows the first
   failure in input order and stops on cancellation before returning. Same-thread
   scopes reuse a permit and a nested `Map` runs inline; joins and `Await` waits
   surrender the permit and restore it
   afterwards, so a waiter never holds the permit its producer needs. Physical
   memo waits (`SingleFlightLru`) wait through the request's budget (S5-R77).
2. **Capture outside, replay inside.** A worker charges into its own
   `QueryWorkRecorder` (extracted from Query.fs, S5-R7). The caller replays each
   task's charges with `ReplayWorkOrRaise` in canonical order, inside the owning
   evaluation, so totals, distinct-charge observations and the first capacity
   crossing equal the serial run. Workers never read or write executor state;
   MIR worker families refuse product, transience and count calls.
3. **Canonical merge.** Products, diagnostics (DS1) and counters merge in
   canonical order on the caller. Body binding merges in header order through the
   one replay/commit owner; MIR uses `MirWork.mapCanonical` and the hit-only
   `MirWorkSpeculation.map`, whose written speculations rerun serially. Work
   tasks are demand-free: no worker demands another query, so re-entrancy never
   reaches a worker.

Job count is configuration, never key or output. Executed jobs 1/2/8 parity,
capacity and cancellation evidence is in the
[sprint record](../roadmap/assessments/perf-parallel-001/README.md).

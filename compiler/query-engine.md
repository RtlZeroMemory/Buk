# Query Engine

This document owns query keys, dependencies, execution, cutoff, cancellation,
cycles, telemetry, lifetimes, and publication.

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

The initial engine may be serial, in-memory, and coarse-grained, but it records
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

# Buk Roadmap

This document owns vertical implementation order. The design state of every
capability is recorded separately in [project state](../status/project-state.json): a
later milestone means designed and reserved, not absent or rejected.

## Phase 0 — design freeze

Freeze callable and pattern grammar, Panic continuation, StorageReclaim,
captured capability representation, fallible-Take disposition, the finite
boundary relation algebra and associated relation descriptors, stable keys,
the logical `.bki` bundle and trust law, Select/DrainSet, `Discharge[T]`, body
execution ceilings, interface boundary forms, scratch spelling, native `[T; N]`
fixed-array syntax/identity plus the SmallList/OwnedArray/List contiguous-family
split, and delivery dependencies. This corpus is the Phase 0 artifact.

The post-Phase-5 normal-source amendment is additionally design-cemented in
[Normal-Source Ergonomics](../language/source-ergonomics.md). It preserves all
semantic power while replacing allocator-specific lexical `using` with a
StorageDestination parameter role, adding finite common relation presentations,
sealed exact Iterator conformance inference, principal local generic application
inference, and an explicit Normal-Buk/AI canonical source doctrine. The active
Phase-5 implementation is not interrupted; the amendment is implemented by the
mandatory Phase 5R gate below.

## Phase 1 — native spine

Compile a real minimal executable package from `buk.toml` and `src/main.buk`.
The source declares `module Main;` and
`export func Main(): i32 { return 42; }`. It travels through the one package,
source, lossless-syntax, binding, HIR, five-state MIR, ABI, LLVMSharp, object,
link, and run path on one host target. Unsupported manifest/source breadth
diagnoses; no file-to-LLVM shortcut exists. Queries and diagnostics are active.
Identity-like MIR transitions do no fake work.

## Phase 2 — semantic core

Deliver structs/enums/unions, patterns/control, ordinary generics, interfaces,
associated types, nominal conformance, Look/Change/Take, Copy, typed failure,
Panic/Trap, StorageReclaim, Allocator and `in:`/`into:`, MustDrop/use/defer, and
fallible-Take disposition.

Validated: ordinary functions/control, the closed algebraic core,
ordinary generics and named static interfaces, Look/Change/Take with structural
Copy and move retirement, typed failure as a distinct control edge with ordinary
Result data, Panic/Trap as separate fatal continuations, and allocation
destination routing through `using`, `in:`, and `into:` with source-order
evaluation, plus explicit process-root System injection through a compiler-owned
captured Allocator plan, real System heap allocation, and automatic final-owner
StorageReclaim transferred through `take Box[i32]`, plus validated concrete
MustDrop roots and transitivity, exact `@cleanup` roles, `use`, consuming
call-entry disarm, Unit/receivers, a unified static cleanup/defer stack, general
defer thunks, generic cleanup specialization, MustDrop return/product/sum
carrier disposition, authenticated fallible-Take failure edges with exact
Returned, Transferred, Discharged, or Committed outcomes, represented opaque
types, static opaque interface returns, scoped allocation-free erased dispatch,
and the dependency-ready public Buk source for Std.Kernel. Phase 2 is complete.

The allocator-specific lexical `using` surface described above is historical
validated evidence. Phase 5R replaces it atomically with the dedicated
StorageDestination role; future APIs use only the final spelling.

## Phase 3 — borrow core

Deliver NLL places/loans, two-phase Change, backing and invalidators, Arena
generations, boundary relation import/export, associated relation descriptors,
and lending Iterator basics. Add solver strata only when a vertical feature
needs them.

Validated: deterministic place-sensitive NLL and two-phase Change, typed backing
and generation invalidators, authenticated boundary and associated relation
application, exact lending relation normalization, source-linked diagnostics,
`u8`/`usize`, compiler-owned machine-address lowering, address-backed
`View`/`MutView` and `Span`/`MutableSpan`, checked access, stable shared and
exclusive lending iteration, owned consuming List iteration, and the
dependency-ready Std.Memory contracts. Safe source cannot fabricate views or
move through them, and raw HIR/MIR relation and source-map forgeries fail
closed. Phase 3 is complete.

Phase 3 deliberately shipped the correct one-solver foundation rather than
waiting for every precision feature. Its later precision closure is the
Phase-8 `BORROW-FINISH-001` gate described below; that gate extends the same
solver and does not invalidate Phase-3 evidence.

## Phase 4 — projection core

Deliver stable cache-boundary keys, declaration index, relation chunks,
generic capsules closed over private dependencies, target overlays, tooling
companions, hostile decoding, authenticated receipts, source-free dependency
compilation, API diff, and LSP over the compiler service. Projection must carry
native `[T; N]` as canonical element type plus normalized N, never as a nominal
`Array` compatibility declaration, so Phase 5 can consume fixed-array contracts
source-free.

Validated: deterministic independently identified projection sections, stable
semantic keys rehydrated to local IDs, declaration and relation indexes,
authenticated source-free dependency compilation, exact ordinary and Iterator
relation contracts, generic capsules closed over private semantic dependencies,
separate target and tooling companions with lazy loading, hostile decode and
trust/hash/cohort rejection, semantic API diff, deterministic query cutoff,
compiler-service declaration/contract lookup without dependency source, and
canonical native `[T; N]` structural identity, hostile const/layout rejection,
target-neutral symbolic projection, source-free rehydration, ABI planning, and
canonical tooling synthesis. Phase 4 is complete.

Phase 5R extends the validated projection protocol with the StorageDestination
parameter role and source-shorthand origins while preserving fully explicit
normalized semantic truth for source-free consumers. `BORROW-FINISH-001` later
adds normalized `Disjoint(place,place)` relation truth and public callable
AccessSummary without exposing local path/partition/provenance proof state.

## Phase 5 — Std core and Rift dogfood

Deliver native `[T; N]` fixed arrays with canonical `[]` type/literal syntax,
SmallList inline bounded storage, OwnedArray runtime fixed-length ownership,
List growable storage, String/StringView, Span/MutableSpan, remaining core
collections, builders, Path/OsString/CString, formatting/sinks,
files/process/environment/arguments, JSON, testing, Instant/Duration, and
**Rift**, Buk's first public-only flagship dogfood application.

The array/collection implementation follows the frozen taxonomy: `[T; N]` is
inline and allocator-free; SmallList never spills; OwnedArray has one fixed
runtime Count and captures explicit storage; List alone provides general
growth. Inline array/SmallList views participate in owner-relocation backing
checks, and resource elements follow the ordinary MustDrop/Discharge law without
hidden recursive destruction.

Rift is rebuilt from scratch in Buk as a deterministic file/directory comparison
CLI. Earlier Rift source is not ported or treated as compiler truth; prior
behavior contracts/corpora may be used only as product-level reference. Rift
must build and test through public Buk package, Std, projection, diagnostics,
and tooling surfaces with no private compiler API or application-specific
intrinsic. Its purpose is to pressure ordinary native language ergonomics,
filesystem/path/text/collection behavior, typed failure, explicit storage,
serialization/JSON, deterministic algorithms/output, and black-box executable
contracts.

The public Std package graph, source-free consumer route, native collection and
resource behavior, and Rift black-box corpus are complete. The useful-core-alpha
closure and its nonclaims are recorded in
[the Phase 5 closure report](useful-core-alpha-report.md). Phase 5 is complete.

Phase 5 closes against the source surface admitted when its goal began. The
post-Phase-5 ergonomics amendment remains owned by Phase 5R, including migration
of the completed Std and Rift source.

Bombaster remains later high-pressure systems dogfood after the relevant async,
C/FFI, concurrency, SIMD/performance, and platform capabilities exist. It is not
a Phase 5 or useful-core-alpha blocker.

## Phase 5R — Normal-source ergonomics reconciliation

This is a mandatory dependency gate, not optional polish. Its complete execution
plan and acceptance are owned by
[ergonomics-reconciliation.md](ergonomics-reconciliation.md).

After Phase 5 publishes:

1. review the exact finished compiler/Std/Rift implementation;
2. obtain/merge independent adversarial implementation findings;
3. implement the design-cemented Normal-Buk amendment vertically;
4. migrate all existing repository Buk source without compatibility paths;
5. reconcile every future-phase design owner/example to the final source model;
6. revalidate source-free `.bki`, native behavior, compiler performance, Std,
   Rift, and the useful-core alpha baseline.

Phase 5R includes:

- dedicated `StorageDestination`, spelled `in: Allocator storage`, with one
  authenticated forwarded destination and no allocator-specific lexical using;
- finite normal relation presentations over the unchanged exact atom algebra;
- sealed exact Iterator conformance inference from one body-bearing `Next`;
- principal local generic call inference with ambiguity falling back to explicit
  arguments;
- objective canonical source diagnostics/structured explain/fix schemas;
- Normal Buk and AI escalation doctrine;
- one collection construction road and the existing Iterator `.Collect(...)`
  materializer;
- migration/cleanup of Std and Rift based on real dogfood findings;
- future Phase-6+ doc/source-example reconciliation.

There is no `for change` syntax, no free Collect alternate, no generator/yield,
no general associated-item inference, no hidden allocator, and no loss of
advanced language power.

The `stdlib-core` receipt records the published Phase-5R checkpoint. It remains
historical evidence for that tracked content, not a validation receipt for the
current inference-first compiler/Std tree. Phase 6 was admitted after that
checkpoint; its current implementation status is recorded below.

## Pre-Async compiler hardening gate

Validated after Phase 5R: ordinary integer arithmetic now reaches the normal
Panic cleanup path; `.bki` semantic trust uses non-derivable asymmetric producer
authority plus structural verification; compiler-known types/protocols/trusted
primitives use canonical semantic identities; generic/custom
StorageDestination survives specialization and source-free import; query keys
are result-typed; and the existing physical assembly DAG has smaller logical
owners. Hostile cleanup, projection, MIR, ABI, zero-sized, native, Rift, and
source-free evidence is bound by the terminal `stdlib-core` receipt.

This gate itself implemented no RuntimeHost, Scope/Child, Operation,
cancellation, async frame, or await lowering. Those capabilities were delivered
separately by Phase 6 after the gate closed.

## Phase 6 — async core

The Phase-6 receipt records a previously published checkpoint. Current tracked
content has production Direct/Suspending/Selectable inference, stackless
Suspending state machines, and an explicit bounded single-worker RuntimeHost.
The remaining Std surface—Scope/Child, Operation/ExternalCompleter,
Select/DrainSet, BlockingExecutor, runtime synchronization, Supervisor, and
ServiceHandle—is not production-complete and is not promoted by the Slice-4
state-machine evidence. Language Async Core is implemented; Std Async Core
remains implementation-active and unvalidated until its canonical containment
surface is settled.

All Phase-6 APIs/examples use the final Normal-Buk source model. Ownership
materialization uses StorageDestination; genuine non-storage lexical
capabilities may still use `using`; suspending Iterator implementations receive
the same sealed Iterator inference; retained buffers/Operations use inferred or
finite-presented relation contracts. Phase 6 must not reintroduce allocator
candidate search, Future/Task coloring, generators, or alternate Iterator
families.

The compiler owns Direct/Suspending/Selectable inference, explicit await and
await-for admission, autonomous HIR execution facts, five-state MIR
specialization, exact cross-suspension liveness, and verified native frame
plans. Direct specialization removes await/frame/runtime machinery. The initial
Windows runtime is explicit, bounded, single-worker, and native; broader worker
topologies and the later concurrency surface remain future work.

## Phase 7 — C/FFI core

Deliver C ABI, native linking, C export/header generation, Clang Raw bindgen,
and the treaty schema/verifier. Smart wrapper automation waits for treaty proof.
Safe ownership-producing wrappers use the final StorageDestination role;
retained foreign borrowing uses the same normalized relation truth/presentation
rules. Source simplification never weakens exact C scalar identity, ABI layout,
unsafe authority, callback retention, or treaty verification.

This phase is validated by the Phase-7 C/FFI Core receipt. The admitted Windows
x64 core, source-free boundary, and native corpus are recorded in
`phase-7-c-ffi-core-report.md`.

## Phase 8+ — advanced power

Implement in dependency order:

1. HKT and constructor interfaces;
2. type lambdas only if dogfood still justifies them;
3. sealed specialization;
4. **`BORROW-FINISH-001` — advanced borrow precision gate**;
5. Shared/Weak;
6. broader channels, synchronization, native threads, atomics and lock-order
   analysis;
7. the frozen semantic-meta vertical from ordinary dual-use const evaluation
   through compiler-known derives/typed metadata, restricted
   `DeriveInput`/`TypeView`, typed quotation and `Declarations`, provider
   expressions, explicit `expand` with `PackageSet` indexed semantic queries,
   logical artifacts, exported/source-free compile-time executables, and Smart
   FFI generation;
8. open sums and generative domains;
9. TZDB/globalization;
10. portable/ISA SIMD and semantic vector planning;
11. parallel iteration;
12. measured LTO/PGO.

### BORROW-FINISH-001

This mandatory Phase-8 gate is frozen in
[Borrow Checker Finishing Story](borrow-checker-finishing.md). It keeps the
validated Phase-3 Polonius-family fixed-point solver and completes it with full
edge/path-sensitive conditional reborrowing; inferred/projected public
AccessSummary; bounded compiler-owned disjointness/partition proofs;
discriminant-sensitive payload places and strong updates; stable internal
backing without `Pin`; and static raw-pointer provenance continuity.

The public relation algebra gains only `Disjoint(place, place)`. AccessSummary
is a separate finite callable contract. No path predicate, partition ID,
provenance ID, solver graph, SMT theorem language, fractional permission syntax,
place-lifetime syntax, or runtime borrow state becomes normal source.

The gate occurs before Shared/Weak/concurrency so later ownership, retained
callbacks, partitioned parallelism, and semantic meta all reuse the one finished
borrow model rather than accumulating feature-specific alias checkers. Runtime
paranoid/sanitizer instrumentation is a separate later design question and is
not part of this zero-runtime-cost static gate.

HKT constructor abstraction, sealed nominal specialization, BORROW-FINISH-001,
and Shared/Weak are validated. The borrow gate has executable edge/path,
partition/range, discriminant, internal-backing, raw-provenance, native, and
source-free hostile evidence. Broader concurrency remains implementation-active
and blocked on production async/runtime execution, the canonical Thread
contract, and Channel's production capability-bound tuple-return implementation.
ADV-CONC-003 supersedes the blocked execution tail of ADV-CONC-002. Its Slice
0-4 repair seal is production-hardening work, not completion of advanced Std
async. Finite effects/Blocking, structural tuples, interface-typed lexical
capabilities, scoped Runtime domain truth, BORROW-FINISH provenance and bounded
affine proofs, stackless state-machine lowering, and the bounded single-worker
RuntimeHost now have executable evidence. The host consumes a verified
backend-independent physical/scheduler plan with authenticated async ABI
identity; `DriveExecution` is retired. Broader worker topology, the canonical
Thread and Channel surfaces, production Runtime containment, and source-free
library artifacts remain incomplete.
Channel is not on its frozen public surface and Beacon is absent. The Linux
Docker compiler build is green, but its test lane is 584/608;
the remaining 24 portability, ABI, and Windows-assumption failures are
nonterminal evidence and do not validate the Linux product lane.
The earlier checkpoint claims and their correction are recorded in
`phase-8-shared-weak-checkpoint-report.md`.

The meta architecture is frozen in
[Semantic Metaprogramming Architecture Freeze](meta-architecture-freeze.md).
There is no public `MetaValue[T]`, root `DeriveView`, broad `ProgramView`,
`DeclSet`, mirrored builder AST, general body/HIR/MIR reflection, or ambient
build-script authority. Ordinary const computation remains ordinary Buk;
provider `expr` is the bounded code-reification road; package expansion is
explicit/indexed/exact-read tracked; all generated declarations re-enter normal
semantic admission.

The post-Phase-5 source doctrine applies throughout: first-order generic calls
use principal local inference where unique; HKT/type-lambda ambiguity remains
explicit; generated Buk follows Normal Buk; compiler/user derives produce
ordinary nominal conformances; future compiler-known derive breadth includes the
design-cemented unambiguous unary-case `@derive(From)` target from real Rift
evidence. No advanced phase may resurrect old allocator `using` teaching or add
parallel failure/relation/Iterator syntax.

Native Spine begins on one host target. Other Tier targets then land as full
vertical lanes; portability and release gates retain the final target matrix.

Detailed owners are [compiler](compiler-milestones.md),
[Std](stdlib-milestones.md),
[tooling/optimization](tooling-optimization-milestones.md), and
[alpha](alpha-closure.md).

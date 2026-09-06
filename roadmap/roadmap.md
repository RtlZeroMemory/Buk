# Buk Roadmap

This document owns vertical implementation order. The design state of every
capability is recorded separately in [project state](../status/project-state.json): a
later milestone means designed and reserved, not absent or rejected.

## Delivery status — 2026-09-06

This delivery contains resource construction, canonical explain/repair and
request-accounting changes to the extent recorded in the three slice inventories
below; full acceptance is not established. The affected-suite run executed 303
tests, all passed with zero skipped
(`.buk/test-results/d7aff110d4f645dd991adfe61cfd69af`).

The author and maintainer explicitly waived the unavailable correctness review
and authorized commit/push on 2026-09-06. The same reviewer repeatedly stopped
with a platform content-policy notice; this waiver is not reviewer clearance.
Architecture and product findings were fixed and received targeted review.
The candidate was reconciled by fast-forward and a local rebase onto `origin/main` at `30e60a8`.
Publication uses this explicit maintainer exception to the normal review/receipt
route; no successful product S3 or S3 receipt is claimed. The repository harness
and its default requirements remain unchanged. Earlier hold statements in slice
chronologies describe the status before this exception.

Reconciled-candidate S1 failed: 945 tests executed, 942 passed, three failed,
zero skipped (`.buk/test-results/46e3fdcb31524fa1ad1ae6f507c3abcd`). Release build
had zero warnings/errors; doctor, truth, harness self-tests and format checks
passed. Later S1 architecture/diff steps did not execute after test failure.
The maintainer also explicitly authorized proceeding despite blocking checks;
these failures remain open and were not disabled or relabeled:

- `BackendTests.aggregate layouts reject admitted-range overflow`: expected
  ABI008, received ABI011.
- `MustDropUseTests.conditional and argument-order failure cannot strand Take`:
  one source case was admitted where the test expected rejection.
- `NativeTests.owned collections reclaim nested storage owners`: source 3 failed
  consumer verification with MIR046 (owned invoke result lacks an immediate
  disposition).

See [resource acceptance](core-resource-002.md), [explanation delivery](core-explain-001.md)
and [query accounting](core-query-001.md) for implementation, evidence and remaining
work. Query coverage is still partial across async preparation, recursive value
depth, imported authentication/decoding and LLVM; deferred work remains deferred.

## Current execution order — ratified 2026-09-05

The [product improvement plan](buk-long-term-design-improvements-plan.md) is
ratified. Its sprints are thematic work groups; this section owns priority and
dependencies. The historical phases below retain their evidence and accepted
scope. The [executor goal](autonomous-product-execution-goal.md) implements one
coherent slice, obtains independent adversarial reviews, validates, publishes,
then selects the next eligible slice. It is not one giant unpublished rewrite.

`CORE-EXPR-001` was published as `0f63ffa83f5d226d0d4b54598b33027e709a8111`
under `semantic-panic-trap`, with three clear independent reviews and 791 passing
Windows tests plus the profile's HIR/MIR/LLVM and native smoke lanes.
The existing Binding/HIR, MIR and LLVM owners preserve source-order operand
values, generic Copy snapshots and logical borrowing places. AddReserved overflow
enters controlled Panic and discharges its incoming resource before caller cleanup;
ordinary Add evaluates its payload before reservation. Focused Windows x64 native
values/traces, hostile HIR/MIR checks and source-free consumers pass. Fresh resource
prefixes without proven exit disposition are rejected; this is not partial-resource
construction closure.

`CORE-NEG-001` was published as `d9f57bebbcac98e3fdbbd9c791ba34ca83f47c03`
under `semantic-panic-trap`, with three clear independent reviews, 805 passing
Windows tests and the required HIR/MIR/LLVM/native smoke lanes.
The existing Binding/HIR and MIR owners preserve admitted `i32`/`i64` negation
width, observe Copy views and lower to typed checked subtraction. Direct signed
minimum literals require no arithmetic workaround; positive out-of-range and
below-minimum literals remain rejected. Focused native values, minimum-overflow
LIFO cleanup, unsigned rejection, hostile HIR/MIR and source-free parity pass.
This does not admit new numeric widths or peer inference for unary literals.

`CORE-BOOL-001` was published as `bb6c9a4d6b3f2ae65039df379bf2a2dbef0a8fed`
under `semantic-panic-trap`, with three clear independent reviews, 832 passing
Windows tests and the required HIR/MIR/LLVM/native smoke lanes.
Canonical not/and/or use the existing syntax, Binding/HIR and projection owners
and ordinary MIR branches. Focused Windows x64 evidence covers Boolean values,
skipped/executed effects, typed failure, Panic and resource transfer, nested `is`
dominance in values/If/While/match conditions, Copy views and source-free parity.
Hostile HIR and source checks reject conditional loss of incoming ownership;
parser budgets and conditional-await plan verification pass. This is not actual
suspension evidence. Unary `!` was removed and first-party sources migrated;
Linux source migration does not establish Linux execution.

`CORE-CMP-001` was published as `301d52054b9d79a13a299776bbfceb52e9dba7f5`
under `semantic-panic-trap`, with three clear independent reviews, 883 passing
Windows tests and the required HIR/MIR/LLVM/native smoke lanes. Authenticated nominal Eq/Ord
use existing interface calls, with Look ownership, one evaluation per operand,
typed-failure/Panic continuation and canonical Ordering tests. Std.Kernel supplies
ordinary Eq/Ord conformances for the admitted i32/i64/u8/u16/u32/usize/bool subset.
Nullary `.Case` expressions use an exact contextual sum type; no receiver or match
subject inference comes from an unrelated result. Native Boolean ordering places
false before true. The shared control owners repair reproduced If/Match/Catch
incoming-Take joins and omit synthetic exits after all-divergent match arms.

Focused Windows x64 evidence passes 135 comparison/Boolean/ownership tests and
49 projection/native-cleanup/dogfood tests. Source-free consumers use real producer
bundles after producer source deletion. Imported conformance keys survive
reprojection, and emission consumes the canonical projection symbol map; the
independent name/numeric-suffix symbol reconstruction was deleted. Exact authority,
contract, member-owner and symbol checks remain active. This is bounded comparison
parity, not completion of library artifact transport/trust or a fresh compiler
process qualification. Derivation, new numeric widths, payload-case inference,
resource-prefix closure, runtime obligations and the restricted-if human gate
remain separate.

`CORE-RESOURCE-001` implements the bounded SmallList/OwnedArray resource Set
replacement/rejection boundary; its publication profile is `semantic-panic-trap`.
Set returns an independent owner. Collection success disarms the incoming cleanup;
rejection retains it until the returned rejected value transfers that owner.
Binding rejects OwnedArray-valued control without the required provenance, matching
HIR. HIR checks exact two-field rejection metadata before inspecting either field.
Projection retains an exported provider's conformance to an imported interface and
its exact interface declaration; consumer selection uses the projected method binding.

The Windows native fixture `owned collections discharge residual resource payloads`
checks 36 Set combinations (two families, replacement/rejection, fresh/armed/nested
incoming values, normal/typed-failure/Panic exits), two armed Add neighbors, a local
generic policy, and six zero-sized resource cases. Twelve armed Set combinations
also compile, link and execute from real bundles after producer and Std source
deletion; invalid and ambiguous imported policies remain source diagnostics.
Five semantic cases check OwnedArray admission and malformed rejection layouts.
These are bounded same-process source-free results, not fresh-process artifact/trust
qualification or Linux evidence. Explicit Discharge policy remains required.
`CORE-RESOURCE-002` is an unpublished checkpoint: explicit MIR initialized-prefix
truth and enclosing Panic cleanup, directional operand ownership admission,
zero-capacity SmallList, and bounded logical layout. Its
[acceptance inventory](core-resource-002.md) records reachable semantic seams.
The selected profile remains `semantic-panic-trap`; publication requires fresh
independent reviews and a receipt for this candidate. The three-slice executor
then proceeds to `CORE-EXPLAIN-001` and `CORE-QUERY-001`, publishing each separately.
The execution owner has authorized implementation progress despite the resource
review hold. The active [CORE-EXPLAIN-001 checkpoint](core-explain-001.md) records
the new explanation/repair work, focused evidence and remaining acceptance.
The resource candidate remains preserved; this override does not manufacture a
review or publication receipt. [Query baseline measurement](core-query-001.md)
has started; explanation acceptance remains incomplete.
The separate evaluator and runtime obligations remain unfinished.

| Priority | Deliverable and meaningful boundary | Depends on / reason for this order | Existing plan work |
| --- | --- | --- | --- |
| 0 | Harness and truthful baseline: exact builds, executed tests, reviewed receipts, safe per-slice publication; preserve current checkpoint and reproduce audit seeds | Before relying on any new evidence. The ratification/harness handoff supplies this gate; verify its receipt, do not repeat completed work. | 0.1–0.4 and harness hardening |
| 1 | **CORE-EXPR-001:** source-order values and controlled exits, including AddReserved Panic | Existing source subset; correct shared lowering before building more semantics on it. Reproduce the sequencing hypothesis before rewriting. | 1.1–1.2; small zero-repeat/disposition neighbors |
| 2 | Ordinary operators in separate complete slices: signed-width negation; not/and/or with is dominance; nominal Eq/Ord | Priority 1 control/cleanup invariant. Syntax→binding→HIR/MIR→native→source-free per operator family. Named/computed extents await the one evaluator. | 1.3 |
| 3 | Resource/partial-construction closure and bounded layout/emission | Correct exits; preserve rejected owners, resource prefixes and zero-sized logical places before new containers/runtime reuse them. | 1.4–1.5 |
| 4 | Stable public contracts, source identities and root-cause diagnostics; safe single-file repairs and real test/tool adapters | Correct accepted semantics. Fix the shared facts and snapshot boundaries before optimizing reuse or adding client features. | 3.1–3.3, 3.5 |
| 5 | Request accounting/budgets, cancellation, retained generations and measured incremental improvements | Priority 4 identity/failure boundary. Baselines precede frozen budgets; budgets precede optimization. Hostile decode/emission limits remain obligations of each earlier touched boundary too. | 5.1–5.4 |
| 6 | Native path owner/view, short IO/direct output, Copy lazy materialization, then resource/lending materialization; simplify Rift/Weave | Priorities 2–5 as each task needs. Real sequential workloads expose compiler/Std defects without scheduler complexity. | 2.1–2.5 |
| 7 | Source-free library transport/trust/import and upgrade | Priorities 4–5 plus admitted native/projection dependencies. **May run before or interleave with 6 and 8**; no artificial dependency on unfinished runtime breadth. | 6.1–6.4 |
| 8 | Resume native Thread/synchronization obligations; storage/discharge/Look access, poison/Once; then complete runtime containment, Channel/waiters and Beacon | Priorities 1–5 and relevant IO from 6. Existing accepted Thread evidence is reused, not reimplemented. Finish pending obligations in the concurrency inventory. | 4.1–4.5 and advanced-concurrency completion plan |
| 9 | Restricted-if readability experiment, then source admission only if successful | Real value-selection sites from 6 and existing join semantics. Missing human evidence blocks this experiment, not unrelated work. | 3.4 |
| 10 | One ordinary const evaluator (including named/computed array extents), eligible From derive, typed serialization, remaining typed meta/Smart FFI | Existing Phase-8 meta order after concurrency, bounded work and source-free contracts. First evaluator slice is reusable by arrays; no parallel mini-evaluator. | 7.1–7.3 |
| 11 | Remaining accepted open/generative, temporal/globalization, SIMD, parallel and LTO/PGO breadth | Existing semantic dependencies and a named product workload; one complete useful slice at a time. | 7.4 and historical Phase-8 sequence |
| 12 | Independent product/human/AI qualification and release exercise | Begin corpus construction when required tools exist; compare only admitted surfaces. Missing participants/model access remains explicit; never fabricate evidence. | 8.1–8.5 |

Choose the earliest unfinished eligible slice. A confirmed blocker permits
another independent eligible slice, with the blocked obligation retained.
Priorities define default order, not permission to violate a listed dependency.
Native Linux repair is required before claiming that target or closing the
advanced-concurrency gate; historical partial results are not a support claim.

### Compiler rewrite boundaries

Rewrite only a shared path whose contract fails or whose measured cost breaks
its budget. Start with expression sequencing and cleanup in MirCore, then
operator binding/HIR facts, projection/inference identities, diagnostic/service
transactions, and query work/lifetimes. Backend consumes verified order, exits,
layout and runtime plans; it never rediscovers semantics from names or shapes.
Follow every caller and sibling producer/consumer before changing representation.
Replace the owner atomically and remove the displaced path and its tests/shims.
Keep the existing assemblies and phase-typed IR. File size alone does not justify
a parser/binder/MIR/backend restart, a file-splitting project or a second cache.

Acceptance combines independently specified values/event traces, hostile
verifiers, source-free contracts and focused target execution. Differential
parity alone can preserve the same bug twice. Each slice publishes its bounded
evidence; later work never waits for one final megaslice commit.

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
inference, and an explicit Normal-Buk/AI canonical source doctrine. Phase 5 and
the mandatory Phase 5R gate below are completed historical checkpoints; the
current execution order above governs new work.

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
Docker compiler build is green, but its test lane is 746/761;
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

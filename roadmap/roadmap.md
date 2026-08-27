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

## Phase 5 — Std core and Rift dogfood

Deliver native `[T; N]` fixed arrays with canonical `[]` type/literal syntax,
SmallList inline bounded storage, OwnedArray runtime fixed-length ownership,
List growable storage, String/StringView, Span/MutableSpan, remaining core
collections, builders, Path/OsString/CString, formatting/sinks,
files/process/environment/arguments, JSON, testing, Instant/Duration, and
**Rift**, Buk's first public-only flagship dogfood application.

The array/collection implementation follows the frozen taxonomy: `[T; N]` is
inline and allocator-free; SmallList never spills; OwnedArray has one fixed
runtime Count and captures explicit/lexical storage; List alone provides general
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

Bombaster remains later high-pressure systems dogfood after the relevant async,
C/FFI, concurrency, SIMD/performance, and platform capabilities exist. It is not
a Phase 5 or useful-core-alpha blocker.

## Phase 6 — async core

Deliver RuntimeHost, Scope/Child, Operation/ExternalCompleter,
cancellation/drain, IoBuffer, Deadline, BlockingExecutor, and Select/DrainSet
without colored function or wrapper families.

## Phase 7 — C/FFI core

Deliver C ABI, native linking, C export/header generation, Clang Raw bindgen,
and the treaty schema/verifier. Smart wrapper automation waits for treaty proof.

## Phase 8+ — advanced power

Implement, in dependency order: HKT and constructor interfaces; type lambdas
if dogfood still justifies them; specialization; Shared/Weak; broader channels,
synchronization, native threads, and lock-order analysis; the staged meta path
from const evaluation through compiler-known derives, typed metadata,
restricted user derive/TypeView, quote/expand/general meta, and finally
ProgramView/artifacts/cross-package meta; open sums;
generative domains; Smart FFI wrappers and retained complex callbacks; TZDB and
globalization; portable/ISA SIMD and semantic vector planning; parallel
iteration; and LTO/PGO. These remain accepted architecture, not Phase 1 scope.

Native Spine begins on one host target. Other Tier targets then land as full
vertical lanes; portability and release gates retain the final target matrix.

Detailed owners are [compiler](compiler-milestones.md),
[Std](stdlib-milestones.md),
[tooling/optimization](tooling-optimization-milestones.md), and
[alpha](alpha-closure.md).

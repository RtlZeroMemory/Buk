# LLVM Backend

This document owns the LLVMSharp firewall, translation, verification, emission,
and the permitted native mechanics boundary.

    MirBody[CodegenReady]
      + AbiPlan + LayoutPlan + RuntimePrimitivePlan
      -> Buk.Backend.Llvm
      -> LLVMSharp
      -> LLVM

LLVMSharp types never leave Buk.Backend.Llvm. Source, syntax, semantics, HIR,
services, and adapters cannot import LLVMSharp.

Native initialization establishes one fixed assembly resolver before Buk's first
LLVM call. It preserves the original `LLVMSharp.Interop.DisableResolveLibraryHook`
AppContext data, forces the pinned vendor initializer with its hook disabled,
then installs the resolver and initializes targets. An originally disabled hook
uses the original logical `libLLVM` runtime search; otherwise Windows tries
`LLVM-C.dll` before that same runtime search. Every LLVM P/Invoke receives the
same selected handle. Late vendor event handlers cannot change this cohort.

The backend exposes actual loaded paths and temporarily borrowed bases to the
compiler's file lease. Windows import closure follows resolved IAT addresses,
with borrowed `GetModuleHandleExW` handles, rather than guessing module names.
MSVC redistributables remain physical dependencies even in System32. Known
Windows system modules in the actual system directory bind their own images;
their internal dependency behavior belongs to the explicit Windows build and
architecture cohort. Initial observation completes validated delay imports with
`ResolveDelayLoadsFromDll` on their actual importing image, with flags zero and
success status zero. Every patched IAT address and delay-module handle must have
a readable, bounded actual provider mapping. Null, invalid and self module handles
refuse before module APIs can interpret null as the process executable.
Prior/custom/unobserved initialization and other platforms keep
fresh emission but cannot use or publish physical native cache products. Linux
mapped-backing qualification remains open. This is NATIVE-LLVM-IMAGE1's internal
toolchain contract. PERF-PARALLEL-001 qualified it on Windows with the original
startup, hostile-closure and all-consumer publication matrix (S5-R79); the genuine
non-success `ResolveDelayLoadsFromDll` status branch has not executed and stays a
refusal path without positive evidence.

One opaque `NativeImageObservation` carries immutable files, source/IAT-slot to
provider/target-RVA bindings, and source/delay-module-slot to module bindings.
Only the existing observation owner constructs it. The compiler verifies every
actual backing through its same held file lease and binds the typed rows into its
native fingerprint; addresses never enter content identity. Current observation
uses the same iterative PE/IAT census without resolving or repairing imports.
A changed mapping permanently refuses that live witness, even after restoration;
the witness also refuses after its callback closes. An empty optional bound table
is accepted only when every actual lookup-length slot and its terminator are
readable and zero, with zero timestamp. Populated, short, malformed, unload and
unsupported binding state refuse.

Shipped `libLLVM.dll` imports `SHGetKnownFolderPath` and `CoTaskMemFree` through
the Windows shell/COM delay contracts. Their actual export addresses and held
backings are checked, rather than inferred from names. The compiler action stays
inside the callback through link and root/leaf publication; a callback result,
exception or cancellation runs once and retains its original outcome. Only
initial observation refusal enters ordinary fresh execution.

Physical native authority is exactly the observed identity: a supported,
unchanged observation may serve and publish native cache products, and every
refusal falls back to fresh emission. The interim unconditional refusal (S5-R75)
was removed only after that complete qualification. Native query publication uses the existing
cacheability closure, suppressing dependent physical ancestors while preserving
independent semantic products and exact work. All native consumers use the same
sticky current scope. The outer physical `LibraryCompilation` query also checks
current and publication when a refused memo bypass supplies no native child query;
its semantic siblings retain independently. Existing fresh calls remain available; defaults and public
language rules are unchanged.

The labelled observation checks (S5-R80) run at each native publication site of
`LibraryCompilationMemo` (`memo-produce`, `memo-serve`, `memo-replay`, `memo-retain`,
`memo-retained`, `memo-publish-leaf`, `memo-publish-root`, `memo-publish-served` and
the `memo-store-*` sites). `memo-publish-leaf` runs only for a leaf object that is
actually written: a leaf that is already current in the store writes nothing and runs
no check. The `cold-publish-leaf` row of the native image matrix is the one that
executes that site.

The backend creates modules/functions/blocks/values/debug locations, translates
verified primitive MIR, applies explicit plans, emits proof-backed
attributes/metadata, invokes verification and profile-selected passes, and
emits object, assembly, or inspection LLVM.

It does not resolve names/types, choose failure behavior, elaborate cleanup,
lower async semantics, rediscover allocators, or infer aliasing from shapes.

It never sees HKT witnesses, iterator adapters, Collect semantics, callables,
derives, or meta execution: specialization and primitive lowering have already
proved and erased those semantic forms.

Noalias, nonnull, dereferenceable, inbounds, nsw/nuw, range, alignment,
read/write, and branch promises require fresh verifier-owned facts. LLVM
verification alone does not prove Buk semantics.

Buk MIR owns semantic vector plans, including transformations that depend on
facts not faithfully represented in ordinary LLVM IR and any promised
target/guard/fallback plan. LLVM may ordinary-vectorize truthful remaining
scalar IR and owns general inlining, SCCP, GVN, LICM, vector legalization/
splitting/scalarization, scheduling, register allocation, instruction
selection, and faithful machine combines. It cannot invent arithmetic,
fast-math, alias, alignment, range, tail-safety, or ISA facts, nor claim an LLVM
choice as a Buk semantic plan or canonical explanation.

A tiny Buk.Native.LlvmBridge is permitted only after an actual LLVMSharp gap is
demonstrated. Until then it does not exist. A bridge may expose mechanics but
cannot know Buk typed IDs, HIR/MIR semantics, failure, ownership, ABI/layout, or
optimization policy.

Object emission is normal. Text LLVM/assembly are inspection artifacts, never
fallbacks. Toolchain failures remain infrastructure results.

Buk.Backend.Llvm emits objects only. The terminal linker adapter mechanically
executes the verified LinkPlan and the packager executes RuntimePackagePlan;
neither searches for libraries, reorders/deduplicates inputs, interprets FFI
annotations, or creates another native-dependency model.

Extern calls, callbacks, exports, aggregates, and libraries consume explicit
AbiPlan/LayoutPlan pieces. Clang is an import tool and test oracle only. A
general C emitter, C-source backend, transpile-to-C production route, or
alternate native codegen path is forbidden.

Vector lowering consumes typed logical lane/mask/arithmetic modes, full/partial
extent, gather/scatter atomicity, shuffle/reduction order, alignment, target
requirements, and fallback plans. It may split across registers or scalarize.
ISA mapping uses per-function/region feature facts; no inlining/hoisting/merge
moves an instruction outside its verified baseline or runtime guard. LLVM
cannot introduce fast math or wrapping semantics absent from MIR.

Thread, lock, channel, Once, runtime-completion, and atomic lowering consumes
verified synchronization/ABI plans. Every Buk order maps to the exact compatible
LLVM/native order; CodegenReady rejects weaker/stronger accidental substitution,
unsupported representation/alignment, or stale target capability. LLVM cannot
invent happens-before, crossing, lock ownership, timeout clock choice, or
parallel disjointness. Temporal values retain their verified target layout but
their semantic identity never collapses to a generic timestamp.

## Current admission and native lifetime

`BackendApi.fs` accepts raw `CodegenUnit` values for rendering and object emission.
Raw routes call `Abi.admit` once before entering `LlvmModule`; rejected plans
return `LLVM001` without creating a native context or module. Successful ABI
planning constructs the same opaque `VerifiedCodegenUnit` directly. Compiler
sessions and physical package builds pass that sealed product to the backend,
so its layout and runtime plans are constructed once. Literal byte payloads are
frozen at binding or capsule decoding and expose read-only spans or copies; raw
inspection views share those immutable bytes. Replacing a raw plan or body requires
ordinary full raw admission. `LlvmModule` and
`LlvmLowering.emit` require the opaque `VerifiedCodegenUnit`. LLVM verification
then checks the translated module before rendering or object emission; it does
not replace Codegen admission.

`LlvmLowering` connects the declaration, type, storage, cleanup, runtime-program,
atomic, callable, concurrency, value, function and startup workers. `LlvmState`
separates module/type tables, per-function builders and locals, and generated
helper caches. These are native emission state, not an alternate semantic IR.
For example, callable descriptors and runtime exit carriers arrive as admitted
physical forms; their source elaboration remains upstream. The structured-scope
and child plan helpers perform exact map lookups, and cleanup membership reads
the Codegen dependency sets.

A callable descriptor is `{ target, environment, cleanup }`. Every discharge of a
callable environment goes through one route,
`LlvmCleanup.dischargeCallableEnvironment`: when the cleanup word is not null, it
calls the word with the environment pointer. `use` of a callable, a closure
plan's nested callable action and the storage reclaim of an unmarked `func take`
owner (`reclaimValueWith`'s callable case, reached for a root and for every
aggregate, union case, tuple, fixed array, `Box`, `List`, `OwnedArray` or
`SmallList` element that holds one, CALLABLE-ENV-DROP-001) all use it. The word
reclaims what the environment owns and never frees the environment's own
memory, which belongs to its placement (a stack slot, an async frame field, a
structured child slot or a `Thread.Spawn` heap block). A capture-free or
borrow-only environment's word is null, so after optimization the guarded call
folds away. `LayoutPlan`'s cleanup children skip a zero-length fixed array, as
the shared storage-owner reaching set does.

`LlvmModule` creates and disposes the context and module in nested scopes.
Object emission additionally scopes its target machine and an LLVM memory
buffer (`TargetMachineEmitToMemoryBuffer`); LLVM's target registry entry is
borrowed. The owner verifies the module once before any pass pipeline and again
only after a pipeline that ran, then copies the object bytes out of the buffer
while the module and machine are live (no temporary file). Ordinary object
production makes zero LLVM text renders. Explicit inspected emission returns raw
and post-emission text from that same emission: a build asks for it up front
(`BuildOptions.Inspect`, `Service.buildInspected`), and there is no later
re-emission for inspection. Ordinary rendering prints its requested final module
only once. Native handles never escape. Function/helper builders and
temporary target-data handles remain with their local emission owners.

Cleanup is attempted after each successful acquisition. An existing error or
exception remains the primary outcome if cleanup also fails; a cleanup exception
after success reaches the native failure classifier. The classifier distinguishes
invariant failures, unsupported native operations, native IO and native-library
failures, retaining exception details. Other body exceptions, including
cancellation and out-of-memory failures, propagate rather than becoming source
diagnostics. These lifetime mechanics do not assert that native cleanup or
filesystem deletion can never fail.

The host observes the current Windows working directory, PATH order and files
directly when selecting the linker, avoiding a child `where.exe` for each
request; Linux searches the request's PATH for an executable `clang` in process
(as `which` would, without spawning it) once per PATH value once it finds clang
(a failed lookup is retried on the next request).
`ToolchainFileLease` (decisions LK1 and LK1a) owns every toolchain and
link-input file identity: the linker, system and SDK import libraries, native
inputs and runtime payloads. It hashes a file once per process and records the
hash with the identity tuple read from the open handle (Windows
[FILE_ID_INFO](https://learn.microsoft.com/en-us/windows/win32/api/winbase/ns-winbase-file_id_info)
volume serial and 128-bit file ID, `FILE_BASIC_INFO` last-write and change
times, and the file's update sequence number from
[FSCTL_READ_FILE_USN_DATA](https://learn.microsoft.com/en-us/windows/win32/api/winioctl/ni-winioctl-fsctl_read_file_usn_data);
Linux `fstat` device, inode, size, modification and change times). The tuple
changes on every write an unprivileged writer can make: Windows user mode can
restore every timestamp but not the USN, and Linux ctime needs root to set. A
use whose tuple equals the record returns the recorded hash; any difference
rehashes, and so does a file whose timestamps fall within two seconds of its own
hashing, because a coarse clock could hide a same-size write. Named streams,
remote or unqualified volumes, and Windows volumes without an active change
journal (no USN, or USN 0) have no tuple and hash on every use. Concurrent
observations of one file are serialized, so it is hashed once. A native
build holds one link scope from link-plan creation through linking and payload
copies: every file the plan observes stays open with a read-share handle, so
Windows [sharing rules](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-createfilew)
deny writing, replacement and deletion until the link ends; no handle outlives
the scope. A link plan consumes the captured typed toolchain observation and
receives every identity from the lease; `LinkPlan` itself never reads file
bytes, and final link-plan verification still checks each identity before
launch.

The backend retains LLVM TargetData checks against admitted sizes, offsets and
alignments. C scalar widths, foreign integer lanes, Atomic Bool byte storage,
allocator call shapes, callback result types and structured runtime layouts are
Codegen facts translated by the workers. This describes the current subset;
it does not claim implementation of the broader vector, synchronization or
portability contracts in this document.

The 16 September 2026 source audit found no profile-selected LLVM IR pass
pipeline in the current `LlvmModule` path. Object emission used generic CPU,
empty features and default machine-codegen level after module verification;
ordinary locals largely use stack-slot lowering. Existing foreign attributes,
some inbounds layout operations and direct/private symbols remain real facts.
This is an implementation snapshot, not a benchmark or a claim that all native
values spill. The broader profile/pass and proof-backed attribute descriptions
above remain the target until their own evidence exists.

[OPT-GEN-001/002](../roadmap/generated-program-performance-plan.md) deliver that
gap through the same opaque admission/backend route: explicit target/profile
inputs, pre/post-pass verification, preserved baseline, optimized inspection
and independently justified physical facts. Backend code never invents an
attribute from Look/Change, pure/noalloc or a pointer-shaped type. Codegen
admission and LLVM structural verification remain separate obligations.

The explicit `development` profile uses no LLVM IR pass pipeline and machine
codegen level `none`. The existing `baseline` policy retains no IR passes and
machine codegen level `default`; it remains the default. Admission binds each
exact profile/pass/machine combination to the observed toolchain. Native cache
keys include this physical policy. Cross-profile timing is policy pricing and
may trade program speed or native size for build latency; it is not evidence of
a same-profile compiler speedup. Runtime and cleanup qualification use the same
optimization matrix, with per-policy fresh/reused parity required.

## Emission plan and native partitions

PERF-PARALLEL-001 replaced the single whole-root module (CS-NATIVE2,
CS-NATIVE2-PARTITION1). `EmissionPlan.create` (Buk.Codegen) seals one plan from
the `VerifiedCodegenUnit`: stable symbols from `NativeSymbols`, the concrete
emitted functions and an ordered partition list. The plan is the only producer
of physical membership; job count never enters it.

- **Policy.** `EmissionPlan.PolicyVersion` is `buk.native.partition.v2`. The
  bucket count is the smallest power of two not below the concrete function
  count divided by 64 (rounded up), clamped to 1..256. `bucketOf` reads the first
  eight raw bytes of `FunctionKeys.digest` as an unsigned big-endian integer
  modulo that count. Functions in a bucket follow ordinal `FunctionKeys.text`.
  Inserting a declaration below a count threshold changes at most two partition
  objects (support unchanged); crossing a threshold deliberately repartitions.
- **Support partition.** The `support` partition comes first and alone owns
  startup, ABI anchors and `llvm.used`, runtime programs, allocator providers,
  process globals and the trap. Content-named literals and duplicable helpers
  stay `linkonce_odr` COMDATs, so a helper used by several partitions links once.
- **Lowering.** `LlvmLowering` takes the plan and one partition. Callees in
  another partition are declared external under their stable symbol; definitions
  appear only in their own partition.
- **Identity.** Each partition's codegen identity is read-complete and sliced:
  the shared type/interface catalog with body-stripped declarations plus the
  partition's own full bodies; support also binds startup, anchors and the
  system-allocator fact. Policy, target, profile and the qualified toolchain
  image identity bind the cache key (`buk.native-leaf.v2`), so an unrelated edit
  keeps every other partition's key.
- **Parallel emission.** `LlvmModule.runPlan` emits the partitions through the
  request's `WorkerBudget.Map` at the request's jobs width; jobs 1 takes the same
  route. Each partition owns its LLVM context and module. Target machines come
  from one bounded process pool keyed by target/policy identity: a partition
  rents a machine on its emitting thread and returns it, at most
  `WorkerBudget.shared.Capacity` machines stay parked per key and the surplus is
  disposed, so retired threads strand no machine in a long-lived host; a failed
  creation is not pooled. `Backend.liveTargetMachines()` is test
  instrumentation, like `WorkerBudget` `Active`/`Peak`. Results land in slots
  indexed by plan order. The first failure in plan
  order is reported, cancellation stops the map before any merge, and the
  `nativeEmissionGate` lock is deleted: no process-wide backend lock remains.
- **Partition cache.** `NativePartitionCache` (Buk.Codegen seam, compiler store
  owner) loads one authenticated object by partition key and identity at
  `partition-load`; the backend validates its key, identity and image hash.
  Fresh objects are published only after `admitObjects` has checked the
  complete cached, fresh or mixed set (exact membership and the cleanup bound).
  The memo's `publishObjects` under `memo-retain` is the only store writer;
  `NativePartitionCache.Publish` is a no-op in production and exists as a test
  seam only.
- **Symbol visibility.** Partitioning makes local functions, async initializers
  and cancel functions object-external (`__buk_<pkg8>_<fn64>`) and shares
  generated helpers as `linkonce_odr` COMDATs. On COFF these names stay inside
  the linked image. An ELF build would export the `__buk_*` symbols at default
  visibility; hidden visibility is a follow-up, and no Linux native claim is made.
- **Link.** `NativeObjects` carries the immutable ordered object set
  (support, then numeric buckets). `LinkPlan` and the completed-link receipt
  consume that ordered list; library receipts record the ordered partition set,
  and interfaces come from explicit library records, never from object-name
  pairing.

Public ABI, `.bki` bytes, runtime and cleanup behavior and work/capacity are
unchanged. Object and executable bytes differ from the historical single object
under the decided partition transition only (S5-R4); same-policy bytes are equal
for fresh, incremental, cached, mixed and jobs 1/2/8 builds. A one-body edit
re-emits one partition. Executed evidence and timing are in the
[PARTS matrix](../roadmap/assessments/perf-parallel-001/members/parts.md) and the
[sprint record](../roadmap/assessments/perf-parallel-001/README.md).

## Native symbol names

`NativeSymbols` (Buk.Codegen) owns every generated native name (decision
CS-NATIVE2, symbol half; PERF-IDENTITY-001 rulings R5, R6, R41). No name derives
from a dense ID or a counter, so inserting or renumbering a function in one
module renames no function, generic instance, literal or helper in another,
with one residual: function keys still carry what the binder and projection key
by package-wide position (see the residual below).

- **Functions.** A function with a projection-owned symbol keeps it: every bound
  function of a library has `codeSymbol(key)` (`buk_<32 hex>`, `.bki`-visible) or
  its C export name. Every other local function (all executable functions,
  library generic instances, instances MIR interns) is
  `__buk_<pkg8>_<fn64>`, with external linkage so that a call between two
  partition objects of one package links (PERF-PARALLEL-001; async initializers
  and cancel functions likewise): `pkg8` is the first 8 hex of SHA-256
  of the package key (`IdentityPackage`), `fn64` the full SHA-256 of the
  function's `FunctionKey` (`MirFunction.StableKey`: declaration key, plus the
  argument type keys of an instance; `FunctionKeys` in Buk.Semantics owns it).
  Argument keys read the program's type keys (`FunctionKeys.programTypeKeys`):
  the binder's keys plus the keys projection publishes for types the binder
  synthesizes without one, closure environments and generative domains
  (`FunctionKeys.generativeDomainPaths`, the one owner of that rule).
  The whole table is built before declaration; two functions with one symbol
  fail deterministically (`CGN010`, the pair ordered by key text), never as an
  LLVM rename or a link error. Async initializer and cancel companions hash the
  function's symbol, so they follow it.
- **Literals.** Text constants are `__buk_lit_<64 hex>` over kind, LLVM type,
  alignment, bytes and the codegen policy identity, `linkonce_odr` constants in a
  COMDAT of their own name: `exactmatch` on COFF, `any` on ELF (the target
  owner chooses). Equal text in a library and its executable links once.
- **Helpers.** Generated functions are `__buk_helper_<64 hex>` over the
  package, an owner and a role. A per-site helper (callable and async-callable
  thunks, callable environment cleanup, thread and structured-child callbacks,
  RA1 repeat constants) is owned by the symbol of the function being emitted
  and counted per role in that function's emission order. A module-cached helper
  is named by its cache identity in stable keys: callable adapters by target
  function and callable type key, structured event discharge by event type key,
  erased-interface thunks by the interface key and the implementing type key
  (one inherent method auto-bound to several interfaces backs one thunk per
  interface), recursive
  reclaim routines by their members' sorted type keys, runtime host programs by
  the host function. Fixed one-per-module helpers (allocator routines and
  providers, the runtime enqueue/allocate/release programs,
  `buk_async_request_cancel`, `buk.trap`) keep their names. Every helper is
  added through one uniqueness check instead of LLVM's silent renaming.
- **Residual until ID1 and C4 (rulings R39, R71, R85).** Closures and defers are
  keyed `closure_at_<offset>`/`defer_at_<offset>` with a package-wide source
  offset, and generative domains by a package-wide application index. Inserting
  text in one module therefore still renames the closures, defers and
  generative-domain instances of every module whose source follows it in the
  package. A user function named like such a key collides with it (`CGN010`), so
  this key half lands only together with SYNTAX's ID1 nested `closure`/`defer`
  steps, which no user declaration can spell, and C4's origin-named generative
  domains.

LLVM named struct types (`%buk_type_<id>`, `%buk_exit_<id>` and friends) keep
dense names (R41): they are not symbols and never reach an object without
debug info.

## Storage reclaim emission

`LlvmCleanup` emits StorageReclaim from the layout plan's
`CleanupDependencyPlan`; it plans nothing of its own.
- **Owner reader.** The words of a Box, List or OwnedArray owner (backing,
  count, cursor, provider and context) are read through
  `unit.Layout.StorageOwners`, never through hard-coded indices.
- **The cut.** `reclaimValue`, `dischargeOwnedValue` and `reclaimOwnedValue`
  ask first whether a value or child is an owner of a recursive component, at
  the wrapper's root as well as at child owners. For an unblocked component the
  owner is stored to an entry-block slot and reclaimed by a call to the
  component's routine. For a blocked component emission fails closed with the
  backend limit `LLVM003 obligation-carrying recursive cleanup graph`, so an
  expansion never runs past the component's inline weight. Binder rules make
  this unreachable for admitted programs; a forged plan fails Codegen
  admission first (LLVM001). Asking for the routine of a blocked component
  fails closed the same way (`LLVM003 reclaim routine requested for an
  obligation-carrying recursive component`); the cut never asks.
- **Reclaim routines.** Each unblocked component has one routine per LLVM
  module, `(i32 owner, ptr value)`, named as a keyed helper
  (`__buk_helper_<64 hex>`, role `reclaim-recursive`) from the component members'
  stable type keys in ordinal-sorted order, never from the component ordinal.
  It is shared through `shareHelper`: `linkonce_odr` in a COMDAT of its own
  name, so every partition that needs it may emit it and the linker keeps one.
  It is created on first use with a fresh builder and function state and cached
  in the helper caches by component `Id` within one module.
  It visits the node an owner holds in pre-order over its inline
  representation (fields and the active union case in declaration order,
  elements in index order), expands the component's non-owner members inline,
  reclaims storage outside the component inline, and offers each owner of the
  component. An empty owner (a Box without payload, a collection with no
  remaining element) is reclaimed on the spot. Every occupied owner but the
  last is reclaimed by a bounded recursive call, and the last one becomes the
  next iteration of the routine's loop, so list-shaped data is reclaimed in
  constant native stack ([memory](../language/memory-allocation.md#recursive-storage-and-the-native-stack)).
  Another component's owner cuts to that component's routine. The routine
  asserts that every member it visits is obligation-free. A callable member
  has no environment reclaim yet (CALLABLE-ENV-DROP-001 owns it), so the
  routine treats it as a no-op.
- **Remaining elements.** `DischargeRemaining`, the implicit discharge of a
  SmallList or of a dropped SmallList iterator, `SmallList.Clear` and the
  `MirListAddReserved` overflow Panic edge reclaim each remaining element's
  storage, over `[cursor, cursor + count)`, through `reclaimOwnedValue` when the
  dispatch word is zero and the payload owns storage. A payload in
  `MustDropTypes` is disposed only through its captured policy; no element
  storage reclaim is emitted for it, and a zero policy word traps.
- **Emission work.** Entry-block slots keep reclaim inside loops and routines
  from growing the stack. Each partition records its `reclaimValueWith` charges per
  stable enclosing function or content-named helper in a cleanup receipt bound to
  its object. `EmissionPlan.checkCleanupWork` merges the receipts of the complete
  object set in plan order, counting an equal shared-helper receipt once, and
  checks the original 16,384-operation bound before any object, cache entry, root
  or link is published (CLEANUP-BUDGET-PARTITION1). Exceeding it is the backend
  limit `LLVM003 value cleanup emission exceeds the admitted backend work`,
  reported through `BackendLimitFailure` rather than as an invariant failure,
  for fresh, cached and mixed object sets alike.

## Planned source-debug emission

The accepted [debug-information contract](debug-information.md) owns the
source/scope/value-location and final executable/symbol identity requirements.
LLVM debug records consume admitted compiler/Codegen facts; the adapter never
reconstructs them from names. Implement and qualify actual target-native
symbols, debugger behavior and profile invalidation before claiming source
stepping or locals. Debug and optimization profiles use the same compiler route;
metadata cannot grant semantic relaxations or fabricate optimized-out values.
This design adds no debug-emission implementation evidence.

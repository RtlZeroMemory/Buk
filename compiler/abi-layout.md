# ABI and Layout Planning

This document owns target layout, calling convention, failure representation,
runtime primitive planning, and the typed codegen boundary.

Planning consumes verified CodegenReady MIR, target triple/data layout,
representation facts, build profile, runtime policy, calling convention, and
foreign policy. It never inspects syntax or recovers semantics.

Authenticated machine builtins use `ValueLayout.tryBuiltin` for both physical
layout planning and LLVM allocation sizing. A bootstrap StringView remains a
16-byte/alignment8 descriptor without a nominal Std declaration; it must not be
looked up as an absent nominal layout. Other types consume their admitted
LayoutPlan. Backend sizing does not add a second builtin width policy.

`ModeledTypeLayout(TypeDefinitionId, TargetIdentity)` is a separate early query
over a fully resolved add-only declaration shape. It rejects recursive unsized
(inline) shapes or layout depending on current expansion output. Specialization/meta may consume
it; final `LayoutPlan(CodegenReadyMirIdentity, TargetIdentity)` remains
post-lowering and cannot be a specialization input.

LLVM emission adds no `noalias`, `nonnull`, `dereferenceable`, or equivalent
stronger pointer promise without a fact owned by the verified plan. In-bounds
addressing is limited to verified aggregate fields and constant global byte
layout. Zero-sized values and aggregates remain valid and require no fabricated
pointer attribute.

LayoutPlan records size/alignment, field offsets/padding, aggregate/sum tag and
payload disposition, owner/view/pointer representation, address/storage
requirements, safe niche choices, and target identity. Internal layout is not
public; explicit stable/foreign representation is projected.

For ordinary sized `T`, compiler-cohort InternalAbi fixes `View[T]` and
`MutView[T]` to one typed machine address and fixes `Span[T]` and
`MutableSpan[T]` to a typed machine address plus `usize` count. The address is a
compiler-owned primitive produced only by authenticated place operations and
lowers to the target LLVM pointer representation; it is never recovered from a
safe integer. `usize` follows target address width and `u8` is exactly one byte.
Safe view values are semantically non-null. LayoutPlan may use a verified niche
for an enclosing Option, and may choose a canonical non-dereferenceable address
for empty/zero-sized spans, without exposing either choice to source.

These view/span forms are InternalAbi/LayoutPlan truth, not stable cross-compiler
or C ABI. A foreign boundary still requires explicit C-safe representation and
classification; it cannot pass Buk Span merely by matching its current shape.

Native `[T; N]` layout is likewise compiler-owned structural InternalAbi. N is a
normalized compile-time `usize`. The array has no header, pointer, length field,
allocator, or hidden Discharge payload: it is N inline logical T places. For an
ordinary non-zero-sized T the target layout uses T's element stride/alignment
and checked total-size arithmetic; overflow/unrepresentable extent rejects
before backend codegen. Physical representability is checked over the compact
dependency-ordered layouts before logical-place admission, so arithmetic overflow
retains its diagnostic even when the same type exceeds the logical budget.
Layout also bounds expanded logical work before emission:
at most 65,536 logical places per inline type and 1,048,576 across the layout
request (`ABI011` on excess). Products add field costs and arrays multiply the
element cost by N with checked/saturating budget arithmetic. Each nested field
contributes at least one place even when its physical representation is empty.
These are current implementation admission limits, not const-evaluation semantics.
N = 0 and admitted zero-sized T are valid. Even when
zero-sized element addresses alias, HIR/MIR/borrow identity remains the typed
`(array place, index)` projection rather than raw pointer equality.

A native array view addresses inline owner-relative backing, so LayoutPlan and
the borrow solver preserve relocation invalidation: a live View/Span into the
array blocks a move that would relocate the containing storage. Separately
allocated OwnedArray/List backing has its own owner/backing identity and need not
relocate when the small owner value moves. Optimizers may scalarize arrays or
elide storage only after preserving these place/backing facts.

Compiler-owned layouts include CapturedCapabilityRef provider/context plus
verified operation-table/static-plan fields, callable environment/function/
cleanup representation, runtime-erased interface data/table representation,
opaque-static hidden layout tokens, and StorageReclaim plans. None implies heap
allocation. A statically known provider may erase indirect dispatch, but a
runtime provider address or Arena identity never becomes a specialization key.

On admitted targets, callable values occupy three pointer words (24 bytes,
alignment 8). `ValueLayout.callable` supplies both concrete ABI planning and the
target-overlay fallback for callable contracts present only in generic capsules.
Consumer layout authentication still rejects a mismatched concrete overlay;
a C function pointer remains a separate one-word representation.

Those words describe the callable descriptor, not an arbitrary captured
environment's size, ownership or lifetime. The environment has its own verified
layout, backing/storage and cleanup plan. ABI/service explanations distinguish
descriptor bytes from environment placement and reclamation; moving or boxing
the descriptor cannot extend borrowed capture backing.

The layout plan's `CleanupDependencyPlan` (`LayoutPlanning.cleanupPlan`) carries
the exact cleanup targets, the transitive `StorageTypes` and `DischargeTypes`,
the `MustDropTypes` whose collection elements only a captured Discharge policy
disposes, and the recursive components of the cleanup graph
(`RecursiveCleanupPlan`). The components come from the shared iterative SCC
helper (`Buk.Base`) over `cleanupChildren`, whose edges agree with the binder's
type graph: every fixed-array element and SmallList payload is an edge whatever
its extent. A component whose cycles all pass through a Box, List or OwnedArray
payload is a recursive component with a deterministic `Id`, its members and its
owners. A cycle that survives without those payload edges is the internal
`LLVM003 inline recursive cleanup graph`; the binder's SEM044 makes it
unreachable for admitted programs. A component that reaches a cleanup
obligation root (a MustDrop root, a Shared or Weak claim, an erased interface
owner other than the builtin Allocator) is *blocked*: no reclaim routine is
planned for it, and emission that reaches its owners fails closed. Callable
members are not roots. Depth admission (at most 512) runs over the
condensation, weighing a recursive component by its longest inline path once its
owner-to-payload edges are removed. Construction asserts that components are
disjoint, that every listed owner belongs to its component and that every
unblocked component is obligation-free; Codegen admission replans and compares.

AbiPlan records parameter/return lowering, ownership transfer at call entry,
typed success/failure/Panic exits, per-edge Take disposition, aggregate passing, cleanup responsibility,
foreign unwind, calling convention, and verified attributes. Typed failure
remains semantic control until this plan selects a target representation; it is
not assumed to be Result data.

InternalAbi provides compiler-owned cross-frame Panic propagation and cleanup.
Its machine strategy may be a hidden internal control result or target-native
unwind machinery, but both implement identical Buk semantics and expose no
source exception model. A verified no_panic call has no Panic continuation.
A library function's Panic exit is part of its published contract. The projection
publishes it from the HIR exit facts; the library's own ABI keeps that exit even when
MIR proves the body cannot panic; and a library build whose projected exit and
emitted ABI disagree fails with BKI505 (decision EI-PUBLISHED-PANIC).
Panic never unwinds across C: every C call/export/callback plan either maps it
through an authenticated treaty/containment rule or terminates the declared
fatal domain. Trap remains fatal with no trapped-frame cleanup.

## Generated-program ABI optimization candidates

The [performance program](../roadmap/generated-program-performance-plan.md)
measures actual optimized call/carrier costs before selecting a new InternalAbi
strategy. These are accepted investigation requirements, not current ABI
implementation claims or new public source guarantees.

- Choose direct/scalarized/indirect parameters and result destinations from
  target/layout facts and actual workload evidence. There is no universal
  two-register cutoff. Look/Take changes preserve source argument snapshots,
  retained/returned backing, owner-relative places and observable address identity.
  Large-result destination construction preserves partial initialization,
  failure cleanup and overlap; it does not create a new source-level RVO promise.
- Compare compact/overlapped/niche carriers and caller-owned success/error
  destinations. A swifterror-style channel is an optional target-specific
  candidate, not arbitrary typed payload storage. Plan separate error storage,
  alignment, lifetime and per-edge ownership, including forwarding, conversions,
  reentrancy, nested catches and inactive payloads. Large success values still
  need valid placement. Erased calls use their exact planned signature ABI;
  they are not inherently restricted to the present carrier representation.
- Compare native Panic unwind against the optimized control-result baseline.
  Windows MSVC funclets/personality rules and Linux unwind tables have separate
  qualification. Preserve containment, foreign boundaries, double-fault policy,
  cleanup/discharge and mixed typed failure/Panic. Include failure latency,
  frame/code/table size and runtime dependency costs, not just the success path.
- Apply calling conventions and physical attributes consistently to definitions,
  call sites, callable/erased entries, imports and callback/export bridges. Source
  no_panic/Never facts do not alone classify machine unwind/normal-return behavior.
  Source-free cohort identity rejects mismatched layouts, carriers and conventions.

No optimization may introduce a second failure/cleanup semantic owner. Winning
replacements delete superseded mechanics after qualification; measured losing
candidates may be rejected. Strong attributes still require the verified plan,
including [the exact proof mapping](../optimization/analyses-proofs.md#llvm-fact-admission).

## Foreign and runtime planning

`Buk.Codegen.Abi` has two policy owners: compiler-cohort `InternalAbi` and a
target-aware `CAbiClassifier`. Supported classifiers are SysV x86-64, Windows
x64, and AArch64 for the declared Tier-1 triples. A shape/target remains
unsupported until its classifier and bidirectional Clang evidence exist.

Before planning, `CAbiSafe(TypeId, TargetAbiIdentity)` recursively rejects the
first non-C-safe field/path. C scalar identity remains semantic input: C.Long
is not collapsed before target classification. Each C AbiPlan records direct
or indirect passing, register classes/pieces, sret, byval, coercion, integer
extension, alignment, aggregate split, return classification, convention,
ownership transfer, and forbidden unwind. LayoutPlan records C/transparent/
packed/union/fixed-array decisions. LLVM never infers these policies from an IR
struct shape. `[T; N]` realizes a C fixed-array layout only in an explicitly
admitted C-safe context with exact target evidence; ordinary Buk array layout
and C parameter array-adjustment/decay are not inferred from one another.

Callback trampolines and exported entries receive ordinary typed plans.
Foreign-call/error capture remains ordered. Static/shared library and C-header
products use deterministic symbol/export/link plans; header emission consumes
`.bki` plus accepted plans and is not a backend.

LinkPlan consumes object identities plus the resolved ordered native closure.
Its typed items are object file, system library, static archive, import library,
dynamic library, Apple framework, archive group, and whole-archive. It preserves
repeated occurrences and package-graph position; unsupported target policies
diagnose. RuntimePackagePlan separately owns dynamic payload bytes and
destinations. Neither plan accepts ambient search paths or raw linker flags.
VerifyLinkPlan and VerifyRuntimePackagePlan authenticate every identity and
reject stale target/product inputs, nonarchive groups/whole-archive, unverified
dynamic loader/payload pairs, missing runtime bytes, and destination
escape/collision before the linker or packager may execute.

RuntimePrimitivePlan resolves allocation/StorageReclaim, Panic containment and
cross-frame propagation, fatal Trap, async frame, wake/cancel, and
target helper identities with explicit ownership/effects.

It includes `SharedControlBlockPlan`: layout, strong/weak counters, storage,
atomicity, overflow, payload cleanup, Create/Retain/ReleaseStrong,
Downgrade/Upgrade/ReleaseWeak, and synchronization helpers.

Verification rejects incomplete/recursive-unsized layout, contradictory facts,
unsupported foreign shapes, ownership mismatch, and target-incompatible
alignment/calling conventions.
It also rejects unresolved C scalar width/classifier, unclassified aggregates,
foreign unwind, aligned packed access, captured raw callback pointers,
non-C-safe exports, and unresolved adapter ownership/callback facts.

Plan identity includes concrete MIR, target/data layout, ABI/profile/runtime
policy, and relevant toolchain. Backend receives plans, not policy.

Type constructors, partial applications, type lambdas, iterator adapters, and
meta executables have no runtime layout. Native `[T; N]` is a concrete structural
value type and therefore does have ordinary modeled/final layout; a future type
lambda such as `type[T] => [T; N]` itself has no runtime layout. Authorized meta
layout views are target-bound query facts.

Native Spine starts on one admitted host target, and a useful core alpha may
advertise and validate one target. Portability/release closure later adds full
vertical lanes for `x86_64-pc-windows-msvc`, `x86_64-unknown-linux-gnu`, and
`aarch64-apple-darwin`; none is deleted from the intended matrix.

AtomicPlan records admitted AtomicValue representation, size/alignment,
operation support, always-lock-free truth, and verified runtime fallback for the
exact target/data layout. Native thread and synchronization ABI plans record OS
handle/trampoline/TLS/Panic-containment/fatal-Trap mechanics without exposing them as public
type identity. Instant/Duration use canonical seconds+nanos semantics even when
their concrete target layout differs.

NativeThreadAbi identity covers compiler/projection cohort, target and data
layout, exact C/WinApi entry convention, retained-callback trampoline and
control-record schemas, Panic containment, fatal Trap policy, public crossing
contract, and bounded scope-slot schema. It hashes no process-local IDs and
projects no HANDLE, pthread_t, or private context layout.

## Current Codegen owners and admission

The implemented plan path is `LayoutPlanning` and `NativeThreadPlan` through
`AbiPlanning`, followed by `RuntimePlan`. `RuntimePrograms` constructs executable
runtime programs; `RuntimeProgramVerify` checks their control flow, operands,
physical locations and exact semantic exit carriers. `RuntimePlanModel.fs` and
`CodegenModel.fs` hold the raw records these owners exchange. This separation
does not expand the supported language, runtime or target subset.

`Abi.plan` returns an inspectable `CodegenUnit`. `Abi.verify` replans from its
recorded target and admitted MIR and compares the entire result with the supplied
unit. `Abi.admit` creates `VerifiedCodegenUnit` only after that equality succeeds;
`Codegen.fsi` hides the constructor and exposes `Abi.value` for observation.
Changing a derived layout, runtime carrier or foreign call piece therefore
invalidates admission even when the MIR and target are unchanged.

The current physical facts include:

- `PlannedTypeRepresentation` selects aggregate, packed, union, array, address
  and owner forms. `PlannedByteAggregate` selects the existing one-byte Atomic
  Bool storage without LLVM recovering that decision from the semantic type.
  `CScalarLayouts` carries the target-dependent C long and wide-character sizes
  and alignments.
- `AbiPlan.ForeignTypes` pairs each semantic type and C classification with its
  admitted physical representation. The existing integer aggregate convention
  records exact lane widths, including the final partial lane; LLVM translates
  those pieces rather than choosing them from an LLVM struct shape.
- `SystemAllocatorPlan.CallShape` selects the existing process-heap or C allocator
  call shape alongside its symbols. `NativeThreadRuntimePlan.CallbackReturnsI32`
  independently records i32 versus pointer callback results. LLVM consumes each
  fact at its own call boundary.
- `LayoutPlan.Cleanup` contains cleanup targets and transitive storage/discharge
  membership. Runtime plans carry exact option/host/scope identities and
  structured storage fields, sizes and alignments, including zero-length typed
  arrays. These facts feed native mechanics without introducing another semantic
  owner in LLVM.

Link planning has a separate admission boundary. `CompilationHost` supplies
ordered `ResolvedLinkInputs`, preserving repeated SDK occurrences. The
`LinkPlan` record and module live together in `LinkPlan.fsi`/`LinkPlan.fs`;
`LinkPlanModel.fs` owns their input and runtime-package records. `LinkPlan.verify`
checks canonical target/arguments, object existence, native/SDK/system-library
hashes and runtime payload identities and destinations, then returns opaque
`VerifiedLinkPlan`. `NativeBuild` unwraps that value before launching the linker
and copying payloads. Those checks observe the filesystem at verification time;
the token does not lock files or create an immutable filesystem snapshot.

Current Codegen target admission is Windows x64 or Linux x64 with the exact
registered data-layout/linker combination. This describes the implemented
boundary, not completion of the intended portability matrix or broader runtime
and foreign-policy capabilities above.

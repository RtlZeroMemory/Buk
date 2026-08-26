# ABI and Layout Planning

This document owns target layout, calling convention, failure representation,
runtime primitive planning, and the typed codegen boundary.

Planning consumes verified CodegenReady MIR, target triple/data layout,
representation facts, build profile, runtime policy, calling convention, and
foreign policy. It never inspects syntax or recovers semantics.

`ModeledTypeLayout(TypeDefinitionId, TargetIdentity)` is a separate early query
over a fully resolved add-only declaration shape. It rejects recursive shapes
or layout depending on current expansion output. Specialization/meta may consume
it; final `LayoutPlan(CodegenReadyMirIdentity, TargetIdentity)` remains
post-lowering and cannot be a specialization input.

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

Compiler-owned layouts include CapturedCapabilityRef provider/context plus
verified operation-table/static-plan fields, callable environment/function/
cleanup representation, runtime-erased interface data/table representation,
opaque-static hidden layout tokens, and StorageReclaim plans. None implies heap
allocation. A statically known provider may erase indirect dispatch, but a
runtime provider address or Arena identity never becomes a specialization key.

AbiPlan records parameter/return lowering, ownership transfer at call entry,
typed success/failure/Panic exits, per-edge Take disposition, aggregate passing, cleanup responsibility,
foreign unwind, calling convention, and verified attributes. Typed failure
remains semantic control until this plan selects a target representation; it is
not assumed to be Result data.

InternalAbi provides compiler-owned cross-frame Panic propagation and cleanup.
Its machine strategy may be a hidden internal control result or target-native
unwind machinery, but both implement identical Buk semantics and expose no
source exception model. A verified no_panic call has no Panic continuation.
Panic never unwinds across C: every C call/export/callback plan either maps it
through an authenticated treaty/containment rule or terminates the declared
fatal domain. Trap remains fatal with no trapped-frame cleanup.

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
struct shape.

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
meta executables have no runtime layout. Authorized meta layout views are
target-bound query facts.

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

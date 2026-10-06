# Buk Unsafe and Foreign Interfaces

This document owns reasoned unsafe operations, unsafe caller obligations,
trusted authority, raw memory, initialization, statics, and unsafe review
artifacts. [C ABI](c-abi.md) owns representation and calling conventions;
[FFI treaties](ffi-treaties.md) own evidence-backed safe adaptation.

## Unsafe is a review obligation

Safe code is the default. An unsafe block states why otherwise-forbidden
operations are valid; the compiler records what occurred:

```buk
unsafe "buffer pointer and length originate from the same live MutableSpan[u8]"
{
    Raw.write(fd, buffer.AsPtr(), buffer.Count());
}
```

Unsafe never disables ownership, transfers, borrowing, MustDrop, cleanup,
backing/provenance, initialization, storage/allocation, typed failure, effects,
execution, crossing, Send/Share, affinity, ABI, or layout checks. Users do not
spell category lists. Compiler-owned categories include `ffi_call`,
`raw_pointer_deref`, `raw_pointer_arithmetic`, `pointer_reinterpret`,
`assume_nonnull`, `out_pointer_take`, `unchecked_index`, `repr_cast`,
`detach_handle`, `callback_registration`, `extern_callback`,
`trusted_intrinsic`, `uninit_assume`, and `packed_unaligned_access`.
SIMD adds `assume_alignment` and `unchecked_simd_index` to the same compiler-
owned category set.

Every unsafe block has a nonempty reason. A strict package policy rejects the
normalized reasons `unsafe`, `needed`, `ffi`, `fast`, `todo`, and `trust me`.
Reasons should name relevant bounds, ownership, initialization, lifetime,
nullability, alignment, thread context, or foreign guarantees. They are human
review context, not formal proofs.

## Unsafe functions and trusted declarations

An `unsafe func` places an unproved safety precondition on every caller. Its body
is not implicitly unsafe: each unsafe operation still needs a reasoned block.
The obligation is part of callable type identity and survives generic use,
function-pointer conversion, and `.bki` projection.

```buk
export unsafe func FromRaw(ptr: Ptr[Node]): NodeView
{
    unsafe "caller guarantees ptr references one live initialized Node"
    {
        return NodeView.FromRaw(ptr);
    }
}
```

`trusted` is separate and more privileged. It admits semantic facts normal
code cannot prove, but disables no ordinary checks and grants no implicit
unsafe block. A trusted declaration is admitted only when a signed
resolved-authority receipt binds its exact package identity, declaration key,
and primitive role. Canonical Std semantics use the same receipt path with an
exact semantic-role set; package names and filesystem locations grant nothing.
A package cannot self-grant. Truth and unsafe maps record every trusted
declaration and grant provenance.

The resolved graph scope binds every current requesting package and its full
dependency closure by source, and all packages by manifest, resolved location,
edges and native facts. Target, toolchain and compiler build remain bound.
Ordinary application source outside requesting closures may change without a
new grant. Current source declarations still recompute requests and existing
per-module checks still apply; the narrower source scope admits no new authority.

## Raw pointers and initialization

The complete raw family is:

```text
Ptr[T]              non-null raw read pointer
MutPtr[T]           non-null raw mutable pointer
NullablePtr[T]      nullable raw read pointer
NullableMutPtr[T]   nullable raw mutable pointer
Out[T]              typed out storage for one value
OutPtr[T]           typed out storage for one pointer result
Uninit[T]           lower-level initialization-state owner
```

There is no `NonNullPtr[T]` or `OpaquePtr[T]`. Incomplete pointees use an
`opaque` type; `void*` uses a pointer over `C.Void`. Non-nullness proves no
initialization, alignment, extent, provenance, ownership, cleanup, backing, or
thread safety. Unannotated imported C pointers are nullable unless Clang,
recognized annotations, or an asserted treaty proves otherwise.

Dereference, write, offset, reinterpretation, pointer-to-view construction,
nullable assumption, ownership adoption, and detach are unsafe. A constructed
view still carries normal extent, provenance, backing, and invalidators.

`pointer.Offset(count)` advances by `count` elements of `T`, not by raw bytes.
It preserves the pointer's Look or Change authority, provenance, backing and
remaining authenticated extent; it creates no ownership or checked-index
guarantee. Forming the address exactly one element past the authenticated extent
is distinct from dereferencing it: one-past formation is permitted, while Read,
Write, Take or safe-view reconstruction there is invalid. Zero-sized pointees
advance no observable address and still carry the same provenance and extent
obligations. Reinterpretation changes the element type only under its own unsafe
alignment and extent obligations.

OD2b's safe shared-holder downgrade does not make a raw `AsPointer` write safe.
If an unsafe escape exposes a writable raw pointer from a downgraded token,
the unsafe block must establish mutation authority and preserve live loans
(BORROW-OWNERS-003, D-6). Raw mutability never restores safe Change authority.

`View[T].FromRaw(Ptr[T])`, `MutView[T].FromRaw(MutPtr[T])`,
`Span[T].FromRaw(Ptr[T], count)`, and
`MutableSpan[T].FromRaw(MutPtr[T], count)` are the one compiler-known
raw-to-safe reconstruction family. They create no ownership or retention.
Admission requires provenance, live backing, sufficient initialized extent,
alignment for `T`, and matching Look/Change authority. An unsafe assertion may
state only a missing proof class at this operation; it cannot invent ownership,
retention, or resurrect dead backing. Integer or opaque unsupported round trips
lose provenance and cannot use numeric address equality to recover it.

Treaty `result-pointer-provenance` transports only an already-proven readable
pointer argument and a checked extent. It cannot authenticate an unrelated
foreign address or upgrade readable authority to mutable authority.

`Out[T]` and `OutPtr[T]` cannot be read before an initialization transition.
A foreign success treaty may prove the transition; otherwise taking the value
requires a reasoned `out_pointer_take`. `Uninit[T]` becomes initialized through
a tracked complete write; `AssumeInit` is `uninit_assume`. Abandoning Uninit
never pretends a T existed.

Volatile preserves a requested access but proves no synchronization, atomicity,
ordering, ownership, or lifetime. Atomics are separate typed operations with
operation-specific LoadOrder, StoreOrder, RmwOrder, and CompareFailureOrder as
defined by [concurrency](concurrency.md). Packed fields permit supported by-value or explicit
unaligned access, never an aligned borrow or falsely aligned pointer—even
inside unsafe.

## Raw foreign declarations

C is the one first-class foreign ABI. An ordinary `extern unsafe func`
intrinsically means C ABI, Ffi effect, and no foreign unwind. Its allocation and
cost are conservatively unknown: the foreign implementation may allocate
internal state, call a foreign allocator, or return foreign-owned memory.
`noalloc` is admitted only from audited declaration evidence, a treaty, or a
trusted platform contract, and that evidence enters projection/query identity.
Generated code does not repeat `@abi("c")`, `@no_unwind`, or `[uses(Ffi)]`.
A different implemented convention uses `@callconv`.

```buk
@link(sqlite)
module Bindings.Sqlite.Raw;

export opaque sqlite3;

export extern unsafe func sqlite3_close(
    db: Ptr[sqlite3],
): C.Int;
```

Raw FFI is a build-graph authority, not a power granted by `unsafe`. Declaring
an extern item, importing/calling a Raw extern callable, or performing a raw
callback registration requires `RawFfi` authority for the exact module.
Generated bindings receive it from their authenticated generation receipt;
Buk.Std.Sys/Platform and audited wrapper modules receive it from the resolved
workspace/lock grant. Ordinary application modules default to denied and an
unsafe block cannot bypass the denial. The manifest may request audited exact
modules, but a package cannot self-grant the authority.

`@link(sqlite)` resolves `sqlite` as one declared package-local logical native
dependency. It associates foreign declarations with that dependency; it is not
a filename, search name, linker flag, framework spelling, or physical
resolution. The manifest/lock graph selects exact target inputs, order, runtime
payloads, and toolchain identity. Matching Buk and
foreign symbol names need no alias. `@extern_name` names an exceptional
symbol. No C++ exception, Rust panic, or other foreign unwind crosses Buk. C++
uses an upstream C API or a small audited `extern "C"` shim that catches
exceptions and exposes explicit handles/status. Direct C++ and unstable Rust
ABIs are rejected.

A retained one-shot callback invoked by an arbitrary foreign thread uses an
authenticated target ABI plan. Its context is caller-selected stable Buk
storage, typed failure is written to the supplied completion target, Panic is
contained by InternalAbi, and Trap remains fatal. The trampoline is generic FFI
machinery; it owns no Thread scheduling or lifecycle policy.

Safe wrappers expose narrow scoped raw access only for implementation. Detach
is consuming unsafe transfer:

```buk
let raw = unsafe "ownership is transferred permanently to the foreign library"
{
    take handle.Detach()
};
```

After detach Buk owns no cleanup. Unsafe cannot manufacture ownership,
retention, or lifecycle facts.

## Review products

`buk unsafe-map` and `buk unsafe-map --json` report source/generated origin,
reason, compiler categories, enclosing declaration, trusted authority, and
expansion provenance. Diagnostics, LSP, explain, and review tooling consume the
same typed unsafe facts; none rescans source to rediscover operations.

StringView.FromTrustedUtf8 is `uninit_assume`-like invariant admission and
AssumeAligned[A] asserts a positive power-of-two byte alignment for the span's
base address: both operations require a reason and preserve bounds, backing,
provenance, initialization, alias, loans, and ownership. Unchecked SIMD
gather/scatter require in-bounds initialized storage for every participating
lane and likewise cannot weaken other safety obligations. A false assertion
violates the unsafe contract and has undefined behavior.

Raw pointers do not acquire Send, Share, AtomicValue, or safe reclamation by
shape. Foreign atomic interoperability requires an exact treaty covering
representation, alignment, target order model, lifetime, provenance, and
reclamation; otherwise it remains trusted/unsafe. Volatile preserves an
observable access but provides neither atomicity nor happens-before.

## Phase-7 admission under final Normal Buk

C/FFI implementation begins only after the post-Phase-5 Normal-Buk migration.
The source simplifications change no unsafe or foreign authority.

Final FFI source follows these rules:

- safe wrappers that create Buk-owned data use the dedicated StorageDestination
  role from [source-ergonomics](source-ergonomics.md); they do not use
  allocator-specific lexical `using`;
- foreign allocator/free pairs remain treaty semantics and never become a Buk
  StorageDestination merely because they allocate memory;
- retained foreign input/output views use body-inferred relation truth or the
  finite normal relation presentation at bodyless boundaries; exact treaty atoms
  remain the semantic source of authority;
- `.RetainedBy(owner)` is only a presentation of an already-authenticated
  RetainedUntil fact; it cannot invent backing, ownership, callback lifetime, or
  foreign evidence;
- principal local generic inference may remove redundant Buk generic arguments,
  but exact C scalar/pointer/calling-convention/repr identity is never inferred
  through lossy conversion or open-ended conformance search;
- safe-wrapper generation produces Normal Buk and projects the same complete
  ownership/retention/ABI truth even when source spelling is shorter;
- `unsafe`, RawFfi authority, reason strings, CAbiSafe, callback containment,
  no-unwind, ownership adoption/detach, and raw pointer construction remain
  explicit and unchanged;
- no FFI convenience may reintroduce hidden System allocation, implicit Clone/
  Shared, source lifetime glyphs, or an unsafe escape that bypasses the relation
  verifier.

Future C/FFI examples and Foundation/Std signatures are reconciled to these
source rules. Pre-migration allocator spelling in an old design example is
historical text, not permission to implement a second path.

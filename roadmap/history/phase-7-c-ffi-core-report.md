# Phase 7 C/FFI Core closure

Phase 7 is validated for `x86_64-pc-windows-msvc` on the Windows native host.
The publication profile is `c-ffi-core`; its ignored receipt is written to
`.buk/receipts/c-ffi-core/<tracked-content-digest>.json`.

## Delivered surface

The compiler owns the exact C scalar identities, raw pointer and initialization
families, reasoned unsafe categories, authenticated RawFfi authority, C and
transparent representations, packed layout, raw unions, recursive CAbiSafe
classification, C/WinApi convention identities, target ABI plans, logical
native dependency plans, C imports, C exports, and generated C headers.

Raw binding generation uses Clang AST JSON as the C semantic oracle. Generated
Buk is ordinary source and receives RawFfi authority only through a signed
generation receipt tied to the header, target, Clang identity, arguments, and
output. C parameter arrays use Clang's adjusted pointer type; enum bindings are
open integer wrappers with constants; unsupported bitfield shapes fail closed.

Versioned treaties carry nullability, ownership, transfer, initialization,
buffer/length, retention, backing, invalidation, cleanup, allocator pairing,
error, blocking, affinity, callback, unregister/quiescence, containment, and
evidence facts. The verifier compares those facts with the authenticated Raw
declaration, Clang input, target, package authority, and native dependency.
Adapter plans preserve immediate errno/GetLastError capture and reject missing
safety evidence rather than guessing it.

`Std.Platform` exposes distinct `CStr`, `CString`, and `NativePathArg` boundary
types. Foreign owners use ordinary MustDrop cleanup; the exact reasoned-unsafe
`take owner.Detach()` expression consumes the owner and disarms Buk cleanup.
Capture-free C callback pointers carry an exact convention/signature and may
refer only to eligible visible C exports.

Projection carries the complete raw boundary, convention, native dependency,
authority, unsafe obligation, ABI identity, treaty identity, and structural C
callback type. Authenticated source-free Raw -> safe wrapper -> application
compilation uses the same semantic, HIR, MIR, ABI, and LLVM path as source.

## Native and hostile evidence

The focused C corpus covers exact scalar identity, `long`/`size_t`, float and
double, nullable pointers, Out initialization, direct and indirect aggregate
passing/return, nested and packed structs, untagged unions, generated headers,
C-to-Buk exports, Buk-to-C calls, capture-free callbacks, foreign-owner cleanup,
and detach-without-cleanup. Bindgen evidence covers adjusted C array parameters,
open enum constants, packing, nullability, and deterministic signed receipts.

Hostile tests reject forged RawFfi grants, missing native companions, treaty
facts without authenticated evidence, guessed callback policy or containment,
unknown conventions, non-CAbiSafe nested values, uninitialized Out reads,
packed aligned borrows, mismatched callback targets, and malformed projected
FFI contracts.

## Adversarial findings fixed

- aggregate import/export lowering now follows one verified physical ABI plan;
- native companion authentication is required before projected RawFfi use;
- generated receipts bind exact inputs and cannot be replayed after evidence
  changes;
- structural callback declarations receive deterministic module-owned keys and
  round-trip through `.bki` without name collisions;
- cleanup expansion preserves the retirement marker for a detached single-field
  foreign owner;
- unsafe expressions and unsafe methods admit the frozen detach spelling while
  ordinary ownership and cleanup verification remain enabled;
- function-address lowering verifies the exact callable signature through HIR,
  MIR, ABI planning, and LLVM;
- unsupported ABI, treaty, bindgen, pointer, and authority shapes fail closed.

The settled first-party Buk source and public API were reviewed with the
Buk-source ergonomics checklist. No alternate pointer family, FFI borrow
checker, allocator-specific `using`, compatibility route, hidden allocation,
or forwarding failure ceremony remains.

## Nonclaims

Phase 7 supports the admitted Windows x64 C ABI and does not claim C++, Rust,
foreign unwind, `long double`, heuristic wrapper generation, retained smart
callbacks, automatic async queueing, or broader target validation. Full Smart
FFI automation, retained callback owners, and advanced language/Std breadth
remain Phase 8 work and are not started by this closure.

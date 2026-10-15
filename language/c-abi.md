# Buk C ABI

This document owns C representation, calling conventions, foreign scalars,
callbacks, direct exports, and durable ABI doctrine. Raw declarations remain
exact; ergonomics belongs to [FFI treaties](ffi-treaties.md).

## Exact raw types

```text
C.Void
C.Char       C.SChar       C.UChar
C.Short      C.UShort
C.Int        C.UInt
C.Long       C.ULong
C.LongLong   C.ULongLong
C.Size       C.SSize
C.Float      C.Double
C.WChar      C.Bool
```

A module-scope declaration (type, alias, interface, function, constant or module
path) named `C` is rejected, so a `C.*` path outside a lexical shadow denotes the
compiler-owned C ABI identity. Locals, generic parameters and members may still
be named `C` and shadow the qualifier lexically
([decision D11](../development/decision-log.md#language-decisions)).

`C.LongDouble` exists only for target/classifier combinations with implemented
lowering and cross-language evidence. Fixed-width typedefs may use Buk `i8`,
`i16`, `i32`, `i64`, `u8`, `u16`, `u32` and `u64` directly. C `long`,
`wchar_t`, booleans, enums, and platform typedefs are never rewritten using
host assumptions.

Each C scalar that has the same width and signedness as a Buk integer on every
admitted target has an exact `From` bridge in both directions: C.SChar, C.UChar,
C.Short, C.UShort, C.Int, C.UInt, C.LongLong, C.ULongLong, C.SSize (isize) and
C.Size (usize). C.Char, C.Long, C.ULong and C.WChar have none, because their
width or signedness varies by target. [Types](types.md) owns the conversion
rules. A C argument or return narrower than 32 bits follows the target ABI's
integer-extension rule; the C AbiPlan records it.

f32 and f64 have exact bidirectional From bridges with C.Float and C.Double.
These bridges preserve representation bits. Foreign calls retain the target's
floating-register classification; a bridge does not change calling convention.

```buk
export extern unsafe func SomeCApi(value: C.Long): C.Int;
```

The default convention for `extern unsafe func` is `.C`. `@callconv(.WinApi)` is
available where the selected target implements it. Further conventions remain
unsupported until both classifier and conformance evidence exist.

## Layout and C-safe signatures

Default Buk layout is compiler-owned. `@repr(C)` selects the target C layout
contract. `@repr(transparent)` requires exactly one representation-bearing
field and preserves it while retaining nominal identity.

```buk
@repr(C)
export struct CPoint { X: C.Int; Y: C.Int; }

@repr(transparent)
export opaque FileDescriptor: C.Int;
```

The recursive CAbiSafe predicate admits supported C scalars, raw pointers,
capture-free function pointers, C-safe fixed arrays, and explicitly represented
aggregates whose contents are also safe. It rejects default-layout aggregates,
resources, capabilities, Buk sums, Option, Result, String, collections,
closures, interfaces/erased values, iterators, allocators, arenas, and runtime
types. Rejection names the first unsafe type path.

A raw C untagged union is distinct from Buk's checked tagged union:

```buk
@repr(C)
export unsafe union CNumber
{
    Integer: C.LongLong;
    Real: C.Double;
}
```

It has no hidden tag and active-member access is unsafe. The Buk native array
spelling `[T; N]` may realize a supported fixed C array only when T is C-safe,
N is the exact modeled C extent, and the containing/signature context is one for
which the target classifier has evidence. Ordinary Buk default-array layout is
not made C ABI merely by matching the current machine shape. Flexible members,
unsupported bitfields, vector shapes, and variadics fail closed. Bindgen may
produce masked bitfield accessors over Clang-modeled raw storage; Buk promises no
general C bitfield syntax.

Buk never performs C array-to-pointer decay in ordinary source. A C function
parameter written as an array in a header is modeled according to Clang's
adjusted parameter type, normally a raw pointer plus any separate extent treaty;
it is not imported as a by-value `[T; N]` parameter. This keeps the native Buk
array value model separate from C declarator rewriting.

`@repr(C, packed: N)` is limited to supported target pack values. Packed fields
allow by-value and explicit unaligned operations, never an aligned borrow. C
enums default to transparent open integer wrappers plus constants; closed Buk
enums require evidence that unknown values cannot occur. Flags may use a
represented flags enum. Foreign booleans remain exact raw types.

## Callbacks and export

Raw callbacks are capture-free `extern("c") unsafe func(...): ...` pointers
with an explicit context pointer. They carry no closure state, typed failure,
allocation, suspension, or unwind. Safe closure adapters use treaty-proved
ordinary generated Buk trampolines.

Direct C export requires an already C-safe signature:

```buk
@export(.C)
export func Hash(data: Ptr[u8], length: C.Size): u64
{
    unsafe "data names length initialized bytes for this call"
    {
        return HashBytes(Span.FromRaw(data, length));
    }
}
```

High-level APIs never acquire hidden representations:

```buk
export func Parse(input: Span[u8]): Document fails ParseError;
$(try CApi.Export(Parse));
```

This is the accepted future Meta adapter form: `CApi.Export` is a fallible
ordinary generator returning declaration-category Code; its explicit splice
passes ordinary admission. SMART-FFI-001 compiles this surface with a complete
fixture and checks rejection of an unsupported treaty/signature.

The visible adapter supplies pointer/length, status, initialized out values,
ownership, error retrieval, and cleanup treaties. Typed failure never exports
its internal representation or Result layout. `buk emit c-header` consumes
`.bki` plus accepted ABI/Layout plans, not source text.

Buk emits object, static-library, and shared-library products through LLVM.
Internal Buk ABI is stable only inside one exactly compatible build cohort. A
long-lived plugin/component ABI is an explicit versioned C treaty using opaque
handles, sizes/versions, feature negotiation, status/out values, function
tables, and create/destroy. There is no stable general Buk native ABI and no
C-source backend:

```text
CodegenReady MIR -> AbiPlan / LayoutPlan -> Buk.Backend.Llvm -> LLVM
```

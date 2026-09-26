# FFI Import, Treaties, and Wrapper Generation

This document owns Clang import, typed FFI models, treaty evidence, generated
Raw source, typed meta views, wrapper receipts, export adapters, and explain.

Delivery is vertical: manual exact C declarations/calls; CAbiSafe plus the host
C classifier; C-header export; Clang Raw bindgen; versioned declarative treaty
schema/parser and verifier; generated safe wrappers; then advanced retained
callbacks and domain wrappers. The later sections reserve Smart FFI ownership
and identities; they do not claim wrapper automation is required for first
useful C interop or already implemented. Unsupported treaty protocols leave Raw
available and block Smart generation rather than guessing.

```text
C header
  -> Clang semantic import
  -> typed FFI model
  -> generated Bindings.Library.Raw Buk source
  -> ordinary Buk parser and semantics
```

Unsupported C diagnoses. There are no guessed signatures, regex header parser,
arbitrary build scripts, plugins, or side frontend. Generated Raw is formatted,
inspectable, source-mapped, and compiled normally. Clang owns semantic C import
and is a conformance oracle, never a Buk runtime/compiler/backend owner.

Bindgen consumes one declared logical native dependency. Declared inputs under
that identity include header contents/include graph, defines/options, language
mode, target, Clang/tool identity, treaties, its target-resolved native identity,
and the resolved exact-module RawFfi grant. Bindgen never infers how a library
is found, ordered, grouped, or packaged. The
typed model records declaration/foreign-symbol identity, exact C types,
convention, annotations/nullability evidence, source locations, layout/ABI
requirements, and unsupported shapes.

FfiTreaty facts are normalized typed inputs. Each value carries evidence kind,
source anchor, assertion authority, applicability, and projection visibility.
Unknown/stale selectors and contradictions diagnose. Suggestions are excluded
from semantic truth.

Before automated wrappers, the versioned non-scriptable treaty schema covers
symbol identity and target predicate; parameter/result nullability; ownership
and Take disposition on success and every failure outcome; out initialization;
buffer/length relations; borrowed-return backing and invalidators; retention
owner; cleanup/free pairing; error-source capture; blocking/affinity; callback
cardinality, concurrency, reentrancy, unregister/quiescence; Panic containment
mapping; evidence anchors; and package/author authority.

Stable public meta schemas include `FfiModuleView`, `ExternView`,
`ExternParamView`, `FfiTypeView`, `FfiTreatyView`, `FfiFactSetView`,
`FfiMissingFactView`, `FfiFactView`, and `FfiEvidenceView`. They
expose immutable semantic facts, never Clang AST pointers, parser objects,
compiler table indices, IR, or mutable state. Exact view reads become query
dependencies.

```rust
export func GenerateSafeWrappers(api: FfiModuleView, treaty: FfiTreatyView): Code
    fails WrapperError
{
    return quote
    {
        const for external in $(api.Externs())
        {
            $(try GenerateWrapper(external, $(treaty).For(external)));
        }
    };
}
```

`GenerateWrapper` is an ordinary library generator that fails on missing or
contradictory treaty evidence. The example's lifted handles retain their target
authority and origin; every generated wrapper still proves ordinary admission.
The source [insertion rules](../language/metaprogramming.md#insertion) own its
stages. This is the Era 4 [Smart FFI](../roadmap/slices/SMART-FFI-001.md) consumer,
not an implementation claim about current bindgen.

Wrapper naming, error conversion, domain methods/owners, callback/completion
adapters, and conveniences are user-imitable. Compiler privilege is limited to
Clang import, raw extern identity, ABI classification, link/tool integration,
and safety-admission primitives. Built-ins receive no hidden privilege.

An FfiWrapperReceipt binds request, observed FFI/treaty facts, generator
executable, generated declarations, safety admission, exact Raw and wrapper
module authority, origins, and diagnostics. It may authenticate generated Raw
and audited wrapper modules named by the resolved graph; it never grants an
application module ambient Raw access.
Generated code re-enters ordinary semantics, HIR, MIR, borrow, projection,
formatting, testing, API diff, ABI planning, and LLVM.

Every consuming wrapper outcome proves Returned, Transferred, Discharged, or
Committed ownership for its input. Borrow/invalidator facts normalize through
the finite public relation algebra. A callback or export can never unwind Panic
through C: authenticated treaty/containment maps it after safe-frame cleanup or
the declared fatal domain terminates. Trap remains fatal without cleanup.

Generated Raw declarations use `export extern unsafe func`, type-first
parameters, colon returns, and square type application. The C convention is
implicit for raw declarations; a supported nondefault convention uses
`@callconv(...)`. When a C parameter is unnamed, is not a valid Buk identifier,
or collides after normalization, bindgen assigns the first available hygienic
name `arg0`, `arg1`, and so on. Original Clang names and locations remain
separate evidence, and synthesized parameter spelling never enters symbol or
ABI identity.

Required identities include logical native dependency, target resolution,
header/input, Clang/tool, target ABI, raw
model/source, treaty, wrapper request/result, generator executable, export,
AbiPlan, link, and instrumentation policy. Fine-grained view dependencies allow
unobserved header declarations to cut off downstream invalidation.

Direct export validation rejects non-C-safe signatures before ABI planning.
High-level `CApi.Export` generates visible adapters with explicit status/out,
error mapping, ownership, and cleanup. Header emission consumes `.bki` plus
accepted LayoutPlan/AbiPlan. Native libraries still flow only through LLVM.

`buk bindgen`, `buk explain ffi`, `buk explain link`, `buk emit c-header`, expansion inspection,
and unsafe maps are clients of these compiler facts, not alternate owners.
FFI explain reports the foreign symbol, logical dependency, and exact selected
target link input separately. Wrapper/treaty evidence remains independent of
link mechanics while sharing the same native resolution identity.

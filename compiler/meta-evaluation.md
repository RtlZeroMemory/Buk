# Compile-time evaluation and generation

This document owns the accepted compiler architecture for
[Meta](../language/metaprogramming.md). The [delivery plan](../roadmap/meta-architecture-freeze.md)
and capability ledgers distinguish this target from today's scalar evaluator.
One MIR evaluator, one query graph and one ordinary generated-input admission
owner serve constants, reflection, generation and inspection. Public APIs expose
stable language facts and category-checked Code, never MIR/CFG/solver IDs.

## Evaluator and compiler integration

1. **One evaluator, over MIR.** A new project, `Buk.Meta`, sits after
   `Buk.Mir`.
   - **A new reverse edge.** Semantics asks for compile-time results through a
     request interface that the compilation driver supplies. Existing callbacks
     inside binding are not an implementation of this cross-project service;
     dependency ownership, reentrancy and cancellation must be proved in M1.
   - **Why MIR.** MIR makes checked arithmetic, failure and panic edges,
     cleanup and moves explicit, so compile time and runtime share one
     lowering. The interpreter consumes the same verified operation meanings.
   - **Type arguments are values.** Generator operations can manipulate
     concrete or rigid Type handles. Executing an operation on an unknown T's
     value or representation is not supported symbolic execution: defer the
     staged request ([the staged generics contract](../language/metaprogramming.md#staged-generics)). Keep the existing finite term normalizer for
     unevaluated const arguments.
   - **Logical memory.** Use allocation IDs, initialization, provenance, modes
     and places. Raw-storage operations also need the compilation target's
     layout/alignment/endian facts; "before Primitive" cannot make those facts
     disappear. Reuse the layout owner, never the host's layout by accident.
   - This architecture must pass the M1 feasibility gate. Current MIR is not
     assumed to carry handles, staged operations or every required primitive.
     Preserve one ordinary lowering and one admission route. The reverse
     request interface belongs in a dependency-neutral contract owned by the
     compiler driver, not a project reference cycle.
2. **Logical memory.** Std's collections are Buk over raw
   storage primitives (ALLOC-PROTOCOL-001, RAWSTORAGE-001).
   - The evaluator implements those primitives over abstract blocks with bounds
     and initialization checks, so `List` and `String` run unchanged at compile
     time.
   - Bounds, initialization, use-after-free and provenance errors must
     diagnose. This is a finite admitted-operation model, not a claim that
     the interpreter implements every possible unsafe operation. Unsupported raw
     operations diagnose instead of falling back to host pointers.
   - FFI, process, suspension and runtime-host primitives reject.
   - Primitive authority is checked as in native builds.
3. **Per-function pipeline on demand.** A compile-time request needs bind,
   verify, MIR and specialize for one function while the rest of the package
   is still binding. QUERY-DRIVER-001 provides the query owner, but verified
   early MIR, dependency-closed callees and reentrant const requests are
   additional Meta integration requirements. A constant that needs itself
   diagnoses with the complete request chain. No successful body or cached
   conformance is published before its required checks finish.
4. **Symbolic constants stay symbolic.** `Meta.fs`'s term normalizer remains
   the owner of constants inside types (`[T; N * 2]`,
   `Quantity[S, A.Over(B)]`), extended with calls and structural values. Its
   concrete folding is deleted once the evaluator matches it, so one evaluator
   remains.
5. **Code is syntax with resolved references.** A `Code` value is a lossless
   syntax tree whose names are either definition-site identities (a new
   `ResolvedReference` node) or fresh hygienic binders. It also carries origins
   and control-target bindings and, once inspected, the bound facts.
   - Insertion runs the ordinary binder, so there is no second admission route.
   - M3 migrates DERIVE-001's conformances to ordinary Code admission and
     deletes the compiler-specific generators.
6. **Static control in the binder.** Body binding evaluates the control and
   binds the selected or unrolled bodies.
   - A staged generic keeps its staged extents as code. Each
     `SemanticFunctionApplication` of it gets its own bound body, with those
     extents rebound under the substitution.
   - Flow and ownership are verified per instance in MIR, as today.
   - Unstaged generics are unchanged: bound once, instantiated in MIR.
7. **Declaration generation** enters `DeclarationIndex` and
   `DeclarationCompletion` under [the generation order contract](../language/metaprogramming.md#generation-order) rules. It is demand-driven, reports
   cycle chains and records generated origins.
8. **Typed attributes.**
   - The parser keeps attribute arguments as expressions and accepts
     attributes on fields, cases, parameters and conformances.
   - Structural attributes stay a closed set.
   - Metadata types (`@attribute`) are evaluated by the evaluator.
   - `@derive` and `@transform` entries resolve to interfaces and generator
     functions.
9. **Per-site types for quoted closures.** `ClosureBinding` keeps the
   environment type for `quote` closures instead of retyping it to the interned
   `CallableType`, and adds the compiler-known `Quoted[Sig]` conformance.
   Ordinary closures are unchanged. Giving every closure its own type would also
   let `Iterator.Map` inline its callback, but that is a separate performance
   decision.
10. **One Meta module, an acyclic bootstrap.** Put foundational handles,
    reflection operations and the compiler-sealed Quoted contract in the
    lowest existing package that owns their dependencies, expected to be
    Std.Kernel. Root interfaces may reference generators only after their
    headers and the generator execution dependencies exist. Meta's public
    module must not introduce a Kernel -> collections/text -> Kernel cycle.
    Freeze mappings and helper implementations live with or above the types
    they consume, using the existing module/package model; API spelling is not
    permission to violate that graph. M1 proves the actual bootstrap before
    freezing its file layout. Compiler storage is separately budgeted ([the stages and values contract](../language/metaprogramming.md#stages-and-values)).
11. **Projection** gains the `compiletime/` section:
    - companions for exported functions, in the same verified-body
      serialization as capsules and with their private callees;
    - staged extents as code;
    - metadata values.

    Generated declarations project as ordinary declarations with producer
    origins.
12. **Codegen** emits runtime constants of aggregates, arrays and text as LLVM
    static data, extending the existing backend data owners. The admitted
    module-const evaluator currently produces scalar values; that does not mean
    the backend has no other data-emission machinery.
13. **Tooling** adds `bukc expand` and `bukc explain meta`.

## Project responsibilities

| Project | Adds | Removes |
| --- | --- | --- |
| `Buk.SourceSyntax` | `quote` keyword; `$( )` and `$F(…)`; `const` control and evaluation in every list position; quote bodies of every category; quote patterns; splices in declared names and labels; expression attribute arguments and new attribute slots; `ResolvedReference` nodes | – |
| `Buk.Semantics` (binding) | evaluator request interface; `Type` values in type slots; structural const parameters; static control and staged extents; splices in members, types, patterns and lists; control-target hygiene; declaration generation under [the generation order contract](../language/metaprogramming.md#generation-order); typed metadata; derive and transform application; quoted-closure types; reflection operations with access checks, read recording and compile-time-only inference | `Meta.fs` concrete folding, after parity |
| `Buk.Semantics` (projection) | `compiletime/` section: companions with private callees, staged extents, metadata | – |
| `Buk.Mir` | per-function lowering on demand (through QUERY-DRIVER-001); compile-time-only types rejected before `Primitive` | – |
| `Buk.Meta` (new) | MIR interpreter with type arguments as values, logical memory, budgets, cancellation, host operations (reflection, code building, quote-pattern matching, `Scratch`, `Freeze`, input reads), code rendering | – |
| `Buk.Codegen`, backend | static data for aggregate, array and text constants | – |
| `Buk.Compiler` | compile-time request queries, cycle diagnostics, read sets, `bukc expand`, `bukc explain meta` | – |
| `lib/` | the `Meta` core in `Std.Kernel`; the Eq, Hash, Ord, From and Debug generators; `Derive.Conformance`; a JSON derive | – |
| `status/`, `tests/` | capability rows (CTFE, reflection, static control, quote and splice, user derive, transform, quoted closure, build); a `meta` primitive family; corpus `meta/` cases | – |


## Requests, receipts and atomic results

Each request binds executable identity, invocation/site identity, explicit value
inputs, semantic scope and delegated access, package/target/input authority,
evaluator and view schema versions, and deterministic budget/policy. Capabilities
and input roles express authority; there are no four public evaluator profiles.

A receipt records exact semantic/index reads (including absence), declared
input/target identities, materialized values or generated Code, structured
diagnostics, origin DAG, semantic/public/artifact fingerprints and work, memory,
depth and output counters. Build actions separately own artifact publication.
Cancellation, partial output, schema/cohort mismatch, invalid authority, budget
failure or host resource failure never publishes success. Dependencies and
results publish atomically; waiters cannot observe partial declaration universes.

The driver supplies dependency-neutral requests rather than a Semantics-to-MIR
project cycle. Reentrant requests, cancellation and dependency-closed verified
callees are explicit M1 work beyond QUERY-DRIVER-001's basic per-function keys.
No interpreter body receives native `CodegenReady` status by being evaluable.
The [MIR phase owner](mir.md) retains independent native admission.

## Companions and trust

Exported functions use lazy content-addressed compile-time companions in the
same versioned verified-body format as generic capsules. Keep a deduplicated
closed private execution graph. Ordinary imports, hover and public API queries
load no executable body. Invocation loads only demanded bodies. An exported
runtime-only operation may be present but diagnoses if executed under const
authority; there is no source/native fallback when a companion is missing.

Before use, check bounded decoding, schemas/cohort, exact public signature/body
binding, content addresses, transitive dependencies, origins, scope, target
overlay and delegated authority. Execute permission does not grant body
inspection or new RawFfi/platform authority. Staged Code, binders and unresolved
obligations are validated under the consumer's context. Forged Quoted witnesses,
handles, cached contracts and scratch-backed graphs reject. Source-present,
source-deleted, cold and warm results agree, including failures and origins.

## Queries and completion

Use the existing [query engine](query-engine.md), with distinct typed keys for
signature, verified executable, companion, constant admission, semantic index,
exact property read, invocation, evaluation, generated output/admission/public
contract, declaration-fact completion, transform body, quoted-provider output,
artifact content, origins and explanation. Constants and generators execute in
one evaluator. IDs from a previous compiler snapshot are never live handles.

Record dynamic reads as ordinary edges from the first slice, before persistent
caching. Scope is an explicit module/package handle; dependency indexes expose
only authorized projected facts. Enumerations have deterministic order and both
positive and negative membership dependencies. Completion follows the language's
fact DAG: source headers seed it; shapes, declarations, conformance proofs and
final body facts complete separately. Each invocation produces one immutable
output. Explicit generated invocations add bounded graph nodes, not rescan rounds.
Cycles report the complete request chain. Cancelled/failed work cannot publish
provisional conformance truth or successful cache entries. An unapplied derive
interface is indexed as a finite target/family producer; exact application
queries demand it once and then use its checked emitted heads. Preserve that
index and authenticated metadata identity graph in source-free projection;
neither a family reservation nor a serialized handle is a witness.

Revalidation checks current access, target/profile/features, executed bodies,
logical caller sites, files and membership. Warm reuse also checks stored work
and output counters against the current budgets and replays relevant diagnostics;
a cache hit cannot evade a stricter policy. Output syntax text is not an identity.

## Cutoff layers

Do not treat meta output as one blob.

1. Executable/input changed but generated semantic output equal: stop before
   generated admission.
2. Generated implementation changed but public generated contract equal: stop
   public-dependent semantic invalidation.
3. Origin/source-map/tooling companion changed but generated semantics equal:
   tooling-only invalidation.
4. Artifact destination changed but logical artifact content equal: no evaluator
   rerun.
5. Canonical rendered generated source changed while semantic representation is
   equal: rendering/tooling invalidation only.


## Build integration and FFI

The [build action contract](../language/metaprogramming.md#build-actions) declares
a finite DAG of exact tools/inputs/outputs and later compilation roots. Artifacts
have logical output name, media/schema identity, deterministic bytes and origin;
destination mapping is separate. Real host confinement is required for hermetic
and shared-cache claims. Explicit nonhermetic actions are identified as such.
Outputs publish atomically only after their producing action succeeds.

Smart FFI reads exact Raw symbols, target ABI, treaty facts/evidence and logical
native dependencies. Missing or contradictory facts fail generation. Its Code
enters the ordinary binder/verifiers and cannot create ownership, relations or
unsafe grants. No primitive or alternative frontend is added merely to bypass
a missing public generation operation; [FFI bindgen](ffi-bindgen.md) owns the
actual semantic schemas and safety proof.

## Performance and deletion gates

The M1 feasibility workload covers runtime/const helper parity, target-width
failure, scratch promotion, source-deleted companions and a reentrant cycle.
Freeze host/configuration/input hashes and explicit time, memory and companion
size budgets before broad implementation; retain cold/warm samples and exact
invalidation counts. No-Meta packages execute no evaluator/generator work beyond
bounded request discovery. Selective edits must avoid unrelated body loading and
evaluation. Measure before considering JIT compilation; no second evaluator is
authorized by this plan.

After semantic parity, delete concrete scalar folding, retaining only the finite
symbolic term normalizer. M3 deletes the compiler derive generators; M2 replaces
special test discovery. Keep the existing owners until their replacement's full
contract is evidenced, then remove them in the same slice.

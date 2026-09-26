# Buk Language and API Evolution

This document owns source evolution, public contract stability, open and
closed sums, .bki change classification, and design closure.

Public API includes visibility, type identity, fields/defaults, conformances, public
typed metadata, `using` requirements, the StorageDestination parameter role,
logical native requirements, failure,
effects, allocation, StorageReclaim, boundary relations, execution ceilings,
crossing, fallible Take dispositions, ownership, representation,
safety, and sum openness. .bki is the materialized comparison authority.

Exported compile-time signatures, delegated authority/ceilings, required view/evaluator
schemas, derive attachments, provider-domain public contracts, package-query
requirements, logical artifact contracts, and generated public facts are API
surface. Generator-body changes invalidate executions, but equal generated
public semantics cut off dependent API change. Target-dependent generated public
output is compared per modeled target.

Ordinary exported function bodies are not public API merely because a lazy
`CompileTimeExecutable` companion exists for source-free const evaluation. A
body/executable change invalidates downstream const/meta executions that actually
consume that companion, but does not become a semantic API break when the
function's published contract and any generated public semantics remain equal.
Executable content identity, public semantic contract identity, runtime body
implementation identity, and codegen identity remain distinct.

Conformance evolution includes the producer-resolved slot target and fulfillment
kind (explicit, inherent or interface default). API diff shows old/new selection
even when callable signatures and effects are equal. This is a meaningful
dispatch-selection change, not proof of algorithmic inequivalence or an automatic
source break. Same-target body edits remain implementation changes. Adding an
interface default cannot replace an already selected compatible inherent member;
adding a compatible inherent member can replace a previous default and must be
reported. Explicit conformance bodies preserve deliberate selection and must not
be rewritten to autobinding solely because current contracts match.

Body-inferred public contracts are public API. Equal normalized public facts
preserve PublicContractHash; changed inferred guarantees appear in API diff
with their originating operation. Deliberate ceilings may pin guarantees but
are not mandatory annotation stacks. Principal local inference cannot change
because unrelated declarations or conformances were added. Member calls are
the exception. Adding a conformance whose member name matches another
conformance member of the type makes method-syntax calls of that name
ambiguous where the type has no inherent member of that name: a source break
at those calls, which then select one member with the interface-qualified
form. Adding an inherent member with a conformance member's name changes which
member those calls reach, because the inherent member shadows it: a
behavioral change to record as breaking for a published type. Exported failure
types retain their existing explicit-boundary rule; this does not introduce
implementation-inferred public failure identity.

Enums and unions are closed by default. External matches may be exhaustive;
adding, removing, or changing a case is breaking.

    export open union Event
    {
        Connected,
        Data(Bytes),
    }

An external match on an open sum requires an unguarded fallback. Adding a case
is nonbreaking and recorded; removing/changing one remains breaking. Changing
open/closed status is breaking.

Open sums are pressure-tested and accepted for deliberately extensible public
protocol data. Closed-only sums would make every additive protocol case a
source break; implicit openness would weaken exhaustiveness everywhere. Buk
therefore requires explicit `open` on a public enum/union, requires an external
fallback, and diagnoses `open` on non-public sums. Addition is source/API
nonbreaking under dependent recompilation, but does not preserve binary layout with an
already-built consumer. Open sums cannot claim stable `@repr(C)` or exported
binary layout; foreign/open integer domains use the distinct C wrapper model.
There is no hidden unknown-payload object or runtime reflection path.
Open sums remain designed but implementation is deferred until core API,
layout, projection, and evolution machinery is mature. Every case/layout/codec
change alters public contract and target-overlay identity; stale Buk-native
objects never mix across incompatible compiler cohorts.

Removing/restricting a declaration, losing Copy, adding MoveOnly/MustDrop,
changing a failure type, converting Result data to failure control, broadening
effects/allocation/suspension/crossing, shortening backing, changing cleanup,
or altering stable representation is breaking.

Default layout is not a stability promise. Exported explicit
representation, symbol, calling convention, and no-unwind facts are.

The language has one canonical grammar at a time. Every added syntax or semantic
concept must own a distinct capability that cannot be expressed with equal
safety, clarity, and composition through existing concepts. Admission records:

- the unique capability programs gain;
- why existing composition is insufficient;
- the parser/semantic/HIR/MIR/query/runtime cost;
- what breaks if the concept is deleted; and
- the one existing subsystem that owns it.

If deletion only makes spelling slightly longer, rejection/deletion is the
default unless measured ergonomics justify sugar. A new spelling does not
coexist indefinitely as an alias, and syntax is never retained or renamed for
cosmetic differentiation. Language breadth reuses the one parser, semantic
context, typed evaluator, relation solver, HIR, MIR, query engine, projection
model, and LLVM backend.

## Semantic complexity budget

Every proposal also pays a semantic-complexity budget. The budget is not a
numeric score; it is an admission test against the total reasoning burden of the
language. A proposal is accepted only when at least one of these is true:

1. it exposes a capability that existing Buk cannot express with equal safety,
   clarity and composition; or
2. measured real-source evidence shows that it removes enough recurring
   ceremony or ambiguity to reduce total human/agent reasoning burden.

The proposal must then prove all of the following:

- **No parallel universe.** Reuse the existing ownership, failure, Iterator,
  execution, relation, evaluator, query, projection and backend owners rather
  than creating a second protocol or analysis for a nearby problem.
- **Normal-source containment.** Power-road machinery does not become required
  ceremony for ordinary code. If a capability is rare, its syntax and explicit
  contracts remain at the boundary where that capability is selected.
- **Canonicality.** The new road replaces an inferior road or has a distinct
  semantic job. Two interchangeable spellings do not remain as permanent style
  choices.
- **Explainability.** The compiler service can report the selected semantics,
  introducing cause and minimum repair without requiring users or coding agents
  to reconstruct compiler-internal proof state.
- **Projection continuity.** Source-free consumers receive the same normalized
  public truth; shorthand spelling never becomes a weaker `.bki` contract.
- **Composition evidence.** An advanced feature is not complete after an
  isolated happy path. Its acceptance pressure-tests every already-admitted
  ownership, failure, storage, borrowing, execution, resource, projection and
  source-free interaction that the feature can materially trigger.
- **Deletion accounting.** State what parser/semantic/tooling surface disappears
  if the proposal replaces an older road. A proposal that only adds permanent
  surface carries a higher burden of proof.

This budget is deliberately hostile to feature accumulation. Buk already has
sufficient general semantic power; future evolution should normally simplify,
compose, or expose existing power before inventing another mechanism.

The restricted Boolean `if` expression remains governed by its existing human
readability experiment. Agent preference, implementation convenience, or
subagent votes do not satisfy that evidence gate. If admitted, it is the one
Boolean value-selection form and does not introduce general block-tail values,
ternary syntax, `if let`, or another control family.

Metaprogramming follows the same law: ordinary functions, `const`, `$` and
`quote` form one source surface. Reflection exposes stable language facts and
authorized Code, not compiler AST/HIR/MIR/solver/backend structure. Derives and
body transforms are explicit library attachments with ordinary admission.
The [Meta contract](metaprogramming.md) fixes category, binding, inspection,
ordering, visibility and failure rules. There is no unrestricted compiler pass
pipeline or ambient build script. Retired spellings do not remain alternative
syntax paths.

Bounded scratch spelling is frozen as `scratch CAP as storage { ... }`, with CAP a
compile-time expression and semantics fixed by
[memory-allocation.md](memory-allocation.md). There are no intentionally
unresolved source spellings.

The scoped generative-domain binder and explicit open sums have completed the
pressure tests recorded in their owning sections above and in
[generics-interfaces.md](generics-interfaces.md); neither remains an open design
question.

Any other design change updates the canonical topic owner, grammar, .bki,
stability classification, diagnostics, formatter, examples, and validation
expectations together.

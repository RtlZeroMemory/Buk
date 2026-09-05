# Buk Language and API Evolution

This document owns source evolution, public contract stability, open and
closed sums, .bki change classification, and design closure.

Public API includes visibility, type identity, fields/defaults, conformances, public
typed metadata, `using` requirements, the StorageDestination parameter role,
logical native requirements, failure,
effects, allocation, StorageReclaim, boundary relations, execution ceilings,
crossing, fallible Take dispositions, ownership, representation,
safety, and sum openness. .bki is the materialized comparison authority.

Exported meta signatures, authority profiles/ceilings, required view/evaluator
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

Body-inferred public contracts are public API. Equal normalized public facts
preserve PublicContractHash; changed inferred guarantees appear in API diff
with their originating operation. Deliberate ceilings may pin guarantees but
are not mandatory annotation stacks. Principal local inference cannot change
because unrelated declarations or conformances were added. Exported failure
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

Metaprogramming follows the same law: public reflection exposes stable language
semantics, not compiler AST/HIR/MIR/solver/backend structure. `const`, `@derive`,
`meta func`, `quote`, provider `expr`, and explicit `expand` are the frozen
syntax-level roads; supporting semantic views/queries are library-shaped values.
There is no broad whole-world `ProgramView`, public `MetaValue[T]`, or user
rewrite-pass phase whose ordering becomes language semantics.

Bounded scratch spelling is frozen as `scratch CAP { ... }`, with CAP a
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

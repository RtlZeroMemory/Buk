# Buk Normal-Source Ergonomics

**Status:** canonical source doctrine after the validated Phase-5R
[reconciliation](../roadmap/history/ergonomics-reconciliation.md). Designed examples
are not executable support claims; capability ledgers and receipts own that
distinction. The ratified [product plan](../roadmap/buk-long-term-design-improvements-plan.md)
and [roadmap](../roadmap/roadmap.md) schedule remaining completion work.

The accepted 2026-09-08 [composition amendments](../roadmap/abstraction-composition-plan.md)
make From consuming, prefer exact inherent fulfillment over defaults, preserve
explicit dispatch choices, and complete expected callable/erasure boundaries.
Their canonical topic owners define semantics. Per-operation pipeline Error
selection remains an evidence-gated experiment; no admitted source shorthand or
implemented capability is inferred from its example.

This document owns the cross-cutting normal-source target: storage-destination
parameter role, canonical control-flow division, rare relation presentation,
sealed Iterator conformance inference, principal local generic application
inference, and the Normal-Buk/power-road boundary. Topic owners retain semantic
truth. This document may remove source ceremony but cannot weaken ownership,
borrowing, allocation, failure, execution, projection, ABI, or advanced language
power.

The governing objective is:

> **Minimum total reasoning burden for the capability a program requires.**

Ordinary Buk source should state domain intent, authority, meaningful cost, and
ownership. The compiler and `.bki` carry proof machinery and uniquely derivable
conclusions.

[Expression-local inference](inference.md) completes all-argument expected flow,
ready callback results and already-selected constructors; delayed integer
defaulting is a separate accepted semantic change. The [delivery plan](../roadmap/history/expression-local-inference-plan.md)
stages these within the existing five groups. No later statement may solve an
earlier named local, and inference never chooses ownership, storage or error policy.

Retain principal local inference and optional deliberate local assertions/public ceilings.
Equal inferred public facts preserve PublicContractHash; changed guarantees
must be explained by API diff. Body/codegen dependencies invalidate separately.
Ratified changes ([decisions D3, D4 and D7](../development/decision-log.md#language-decisions))
cover [value `if` and value blocks](control-patterns.md#conditional-expressions-and-value-blocks),
the compiler-known derive stage and fallible `Main`. Production style changes
when the language capability ledger records each as implemented.

## Non-negotiable power preservation

This reconciliation does not remove or weaken:

- Look / Change / Take or visible call-site `change` / `take`;
- relation-based NLL, field-sensitive places, backing, invalidation, generations,
  retention, NoSuspend, or crossing;
- the finite exact public relation algebra or associated relation abstraction;
- StorageReclaim, MustDrop, Discharge, fallible-Take disposition, or explicit
  meaningful finalization;
- arbitrary custom allocators, System, Arena, scratch, fixed storage, Pool/Handle,
  allocator specialization, runtime allocator values, or captured policy;
- typed failure, Option, Result data, domain unions, Panic, Trap, cancellation,
  or their separate control/data domains;
- nominal static interfaces, associated items, opaque static abstraction, or
  explicit erased runtime polymorphism;
- HKT, partial constructors, type lambdas, specialization, or typed meta;
- the one Iterator across direct/suspending, owning/lending, mutable, fallible,
  generic, and resource-bearing cases;
- colorless Direct/Selectable/Suspending execution or explicit `await`;
- structured concurrency, Operation/ExternalCompleter, Select/DrainSet, or
  future native concurrency breadth;
- explicit unsafe, C ABI, FFI treaties, retained callbacks, or foreign ownership;
- authenticated `.bki`, source-free compilation, generic capsules, target
  overlays, API diff, or tooling truth;
- native arrays, SmallList, OwnedArray, List, Span/MutableSpan, or future SIMD.

Every shorthand below must resolve before verified HIR/MIR to the same explicit
semantic truth as a fully spelled program. No new runtime representation,
reflection, allocation, boxing, GC, interpreter, exception mechanism, Future
wrapper, or alternate Iterator protocol is introduced.

## 1. Storage destination is a dedicated parameter role

The current semantic doctrine remains:

```text
choose once -> propagate -> capture
```

The final normal source no longer expresses allocator propagation through the
general lexical `using` mechanism. A caller-selected ownership destination has
its own parameter role:

```buk
func Parse(
    text: StringView,
    in storage: Allocator,
): Document fails ParseError
{
    let tokens = Tokenize(text);
    return BuildDocument(tokens);
}

let document = Parse(text, in: arena);
```

The teaching model is exactly:

> This operation creates ownership. Choose where with `in:` once. Nested
> ownership creation follows that destination. Created owners remember it.

### 1.1 Parameter roles

After migration, a parameter has exactly one role:

```text
Ordinary
UsingCapability
StorageDestination
```

`in storage: Allocator` declares `StorageDestination`. `using capability: C`
remains the lexical-capability mechanism for genuine non-storage capabilities.
Allocator is excluded from `UsingCapability` after migration.

A normal function has zero or one forwarded StorageDestination. Additional
allocator values are ordinary parameters and are never omission candidates.
This keeps multiple real policies visible:

```buk
func Compile(
    source: Source,
    scratch: Allocator,
    in output: Allocator,
): Artifact fails CompileError
{
    let tokens = Tokenize(source, in: scratch);
    let tree = Parse(tokens, in: scratch);
    return Emit(tree); // forwards output
}
```

A concrete allocator type retains full static power:

```buk
func BuildWith[A](
    source: Source,
    in storage: A,
): Ast fails BuildError
requires A: Allocator;
```

### 1.2 Resolution law

For a call whose callee declares a StorageDestination:

1. an explicit `in: value` selects that compatible allocator value;
2. otherwise the call may omit `in:` only when the caller itself declares one
   StorageDestination that can be forwarded;
3. ordinary allocator parameters, locals, imports, globals, factories, and
   similarly named values are never implicit candidates;
4. no System allocator is synthesized;
5. a function cannot declare two forwarded StorageDestination parameters;
6. auxiliary storage domains are passed explicitly with `in:` at each operation
   that selects them;
7. binding inserts an ordinary argument before HIR publication;
8. HIR/tooling retain the forwarding witness and capture boundary; MIR/backend
   need no destination-forwarding operation;
9. `.bki` projects the parameter role so source-free callers resolve the same
   rule;
10. explicit `in:` always remains available and suppresses forwarding.

Owners capture the selected policy exactly as before. Later List/String/builder
mutation does not request another allocator unless the operation creates a new
independent owner.

### 1.3 Canonical ownership boundaries

Final forms include:

```buk
func Clone(self, in storage: Allocator): Self fails AllocError;
func ToOwned(self, in storage: Allocator): Self.Owned fails AllocError;

let copy = value.Clone(in: arena);
let detached = view.ToOwned(in: arena);
let items = List[Node].Create(capacity: 64, in: arena);
let materialized: List[Node] = pipeline.Collect(in: arena);
```

Nested calls may omit `in:` only through the authenticated destination role.
There is no free `Collect(source, ...)` alternate: `Collect` remains the one
Iterator terminal/materialization method.

### 1.4 Migration law

The post-Phase-5 migration deletes allocator-specific
`using Allocator storage`; it does not retain a compatibility alias, fallback,
shim, or second candidate path. The old spelling remains executable only until
the reconciliation goal replaces it atomically across compiler/Std/Rift.

## 2. Canonical control-flow division

Buk keeps its current small control vocabulary. Ergonomics comes from giving
each construct one normal job, not from adding expression sugar.

| Intent | Canonical form |
| --- | --- |
| arbitrary/open Boolean control or early exit | `if` / `else` |
| closed algebraic branching | `match` |
| select a value by Boolean policy | value `if` with `else` |
| construct/select an algebraic value | `match` |
| test exactly one refutable pattern | `is` inside `if`/`while` |
| Iterator traversal | `for` / `await for` |
| precondition loop | `while` |
| indefinite/state-machine loop | `loop` |
| explicit loop/function exit | `break` / `continue` / `return` |
| tiny one-expression function | `= expression;` |

`if` provides Boolean statement control and value selection with `else`.
`match` provides exhaustive algebraic branching and value selection. `is` remains the one-case refinement tool. Multi-statement
functions keep explicit `return`. Unit functions succeed by reaching the end;
a terminal empty `return;` is noncanonical unless an earlier explicit exit is
needed.

Buk does not currently admit general block-tail values, `if let`, `while let`,
`let else`, standalone guard, or generator/yield control.
The admitted `is not` extension only lets a standalone `if` export positive
pattern bindings after an all-exiting body; its `while`, match-guard, compound,
`else`, and value-position forms remain rejected.
Generator/yield now has an accepted future [contract](generators.md), separately
gated from current admission; the other exclusions are unchanged.
Value `if`, value-position blocks in `if`/`match` branches, `_ = expression;`
and fallible `Main` are admitted source under their canonical owners and
bounded implementation evidence. General block-tail values stay
rejected.

### 2.1 Objective canonical rewrites

The compiler/tooling may offer a canonical rewrite only when semantic
equivalence is proven. Strong candidates are:

- Boolean-complete Unit `match` -> `if`;
- both `if` branches only initialize the same previously-uninitialized local ->
  immutable `let` bound from `match`;
- repeated `is` ladder over one closed subject -> one `match`;
- an arm condition exactly representable by an existing range/OR pattern -> the
  pattern;
- a same-domain forwarding `catch` -> no `catch`;
- a lexical-final `return;` in a Unit function -> ordinary fallthrough;
- explicit relation facts exactly equal to a body-inferred summary -> omit them;
- redundant explicit generic arguments with one principal solution -> omit them.

A compiler must not force a readability rewrite merely because two CFGs are
equivalent. In particular, Boolean early-return `if` code may remain canonical
when it directly expresses control:

```buk
if equal
{
    return 0;
}
return 1;
```

No subjective "be more functional" diagnostic belongs in the compiler.

### 2.2 Algebraic data before correlated state

First-party code models a genuinely closed/correlated state as enum/union data
and normally matches it. Independent Boolean facts remain ordinary Booleans.
The compiler does not globally ban Boolean fields; this is a domain-modeling
standard unless an exact rewrite is mechanically provable.

## 3. Rare relation boundaries use finite presentations

Local and body-bearing borrowing remains inferred. Ordinary body-bearing code
must not restate a relation the solver already proves.

For bodyless/interface/foreign or deliberately pinned public boundaries, the
normal source may use one compiler-known relation presentation:

```buk
func View(self): StringView
    [relation result = .SharedFrom(self)];
```

The initial normal presentation set is deliberately small:

```text
.SharedFrom(source)
.ExclusiveFrom(source)
.SharedUntilChange(source)
.ExclusiveUntilChange(source)
.RetainedBy(owner)
```

They normalize respectively to:

- shared borrow + backing;
- exclusive borrow + backing;
- shared borrow + backing + next-conflicting-Change invalidation;
- exclusive borrow + backing + next-conflicting-Change invalidation;
- RetainedUntil for an already-authenticated borrowed place.

These are presentation presets, not a second semantic algebra. They are not
user-extensible and cannot be added/subtracted/composed with operators.

A boundary may combine one presentation with exact additional finite atoms when
needed, for example generation binding:

```buk
func ViewGeneration(self): Span[u8]
    [
        relation result = .SharedFrom(self),
        generation_bound(result, self),
    ];
```

If no presentation fits, write the existing exact finite atom set. Associated
`relation Name = ...;` remains the generic lending abstraction and is not
replaced by these concrete boundary presentations.

`.bki` semantic equality, hashing, trust, and API diff operate on normalized
atoms, never source presentation. Tooling may retain the canonical presentation
for display only.

`buk explain borrow` must be able to report:

```text
inferred presentation:
  result = .SharedUntilChange(self)

normalized truth:
  SharedBorrow(...)
  BackedBy(...)
  InvalidatedBy(...)

source requirement:
  none                    # body-bearing
```

or emit the minimum source-ready boundary contract when an explicit declaration
is required.

## 4. Exact Iterator conformances infer protocol conclusions

The one Iterator protocol remains unchanged. A concrete author should normally
write state, one exact body-bearing `Next(change self)`, and nominal intent:

```buk
struct Range
{
    Current: i32;
    End: i32;

    func Next(change self): Option[i32]
    {
        if self.Current >= self.End
        {
            return .None;
        }

        let value = self.Current;
        self.Current = self.Current + 1;
        return .Some(value);
    }
}

conform Range to Iterator;
```

For this exact protocol only, an empty explicit conformance may derive:

- `Item = T` from `Next(...): Option[T]`;
- `Error = E` from `fails E`, otherwise `Never`;
- `ItemRelation` from the normalized `result.Some` relation to iterator/source
  backing when it maps uniquely to a legal Iterator descriptor;
- the exact selected Next execution contract;
- existing residual ownership/resource facts from the concrete state/body.

Inference is admitted only when:

1. the conformance target is exactly Iterator;
2. one exact inherent body-bearing Next satisfies the protocol;
3. the signature is fully typed;
4. each inferred item has one principal solution;
5. the relation proof is authenticated and projectable;
6. the resulting complete conformance can be serialized source-free.

When one conclusion is not unique, the diagnostic asks only for that associated
item while retaining every uniquely inferred conclusion.

This is sealed protocol inference, not general associated-item inference.
General associated types/consts/relations remain explicit unless defaulted.

`.Forwarded` never becomes opaque public safety truth. A concrete inferred
forwarding relation must normalize to exact finite truth. A generic adapter whose
relation depends symbolically on an upstream associated relation projects that
symbolic application/dependency, not merely a bare `.Forwarded` tag.

The sealed-inference change introduces no generator implementation. The
separate [CORE-GENERATOR-001 amendment](generators.md) accepts future generator
source for the existing Iterator; AsyncIterator, LendingIterator and a second
iterator universe remain excluded. Mutable collection iteration keeps its form:

```buk
for value in values.Mut()
{
    Normalize(change value);
}
```

There is no new `for change` binding syntax in this reconciliation.

## 5. Principal local generic application inference

Generic declarations, public constraints, nominal conformance, HKT, and
constructor abstraction remain unchanged. Call sites may omit uniquely known
generic arguments.

A selected declaration may infer type/const arguments from:

1. resolved receiver type;
2. ordinary argument types and target-typed literals;
3. explicit generic labels/const arguments already supplied;
4. expected result type;
5. already-resolved associated projections.

Constraints validate the candidate; they do not search globally to invent one.
There is no overload ranking, chained conversion search, implementation-body
inference, or arbitrary conformance-driven guessing. HKT constructor holes are
not guessed through open-ended solver search. Ambiguity requires explicit
`[T]`/labeled arguments.

```buk
let value = Identity(count);            // T = i32 from count
let codec = BuildCodec(schema);         // T from Schema[T]
let output: Target = Convert(input);    // result expectation may solve Target
```

Source-free callers solve the same local equations from `.bki`; HIR/MIR record
the fully explicit selected instantiation. Tooling may offer a machine-proven
fix that removes redundant explicit arguments.

## 6. Construction and materialization have one paved road

Distinct ownership families remain distinct. Canonical first-party construction
uses one named `Create` family per owner type; aliases such as New/Make/Alloc/
WithCapacity do not coexist without a genuinely different semantic operation.

```text
compile-time exact N      -> [T; N]
bounded runtime Count     -> SmallList[T,N]
exact runtime Count       -> OwnedArray[T]
growable contiguous owner -> List[T]
borrowed contiguous access-> Span[T] / MutableSpan[T]
lazy sequence             -> Iterator
iterator -> owned target  -> iterator.Collect(in: ...)
```

`Collect` remains the existing Iterator terminal. Expected target type should
remove redundant generic target spelling when uniquely known:

```buk
let users: List[User] = source.Collect(in: arena);
```

`OwnedArray` never exposes an uninitialized generic owner merely to shorten
construction; its existing initialization/partial-obligation law remains.
`SmallList` never spills. List alone has general growth.

`AddReserved` is a power-road hot-path primitive; normal code uses `Add`, with
`Reserve` when batching allocation is semantically/performance meaningful.

Storage-only builders are ordinary owners with StorageReclaim, not automatically
MustDrop resources. Their consuming ownership transfer remains `Build` when it
materializes the owned result; `Finish` is reserved for meaningful domain
finalization such as commit/stop/close semantics.

Direct sinks remain distinct from materialization:

```buk
Json.Write(value, change sink, limits: limits); // no owned intermediate
let text = Json.Serialize(value, limits: limits, in: arena);
```

## 7. From-conformance boilerplate is a derive-stage target

Real Rift dogfood demonstrated repeated direct case-wrapper From conformances.
The desired future compiler-known derive is:

```buk
@derive(From)
union RiftError
{
    File(FileError),
    Console(ConsoleError),
    Allocation(AllocError),
}
```

This is design-cemented for the existing compiler-known-derive stage, not a
bespoke pre-derive syntax and not a blocker for the post-Phase-5 source migration.
It generates one direct pure/noalloc/infallible `From[S]` conformance for each
eligible unary payload case whose source type is unique. Duplicate eligible
source types diagnose rather than guess. Under the consuming protocol it moves
the complete payload and preserves backing/resource obligations; ordinary
construction proves Direct/no_panic/no_trap eligibility as well. It never creates
conversion chains or changes the one-direct-From failure-propagation law. User typed meta must be able
to express the same result when the derive facet is implemented.

The compiler-known derive stage (`From`, `Eq`, `Hash`, `Ord`; later `Clone` and
`Format`) does not depend on general Meta. When user meta exists, it
re-expresses these derives and the compiler-owned generator is deleted.

## 8. Normal Buk

Normal Buk is the default source subset for applications, Std, Runtime,
dogfood, generated Buk, and coding agents:

```text
let                      immutable local by default
var                      real evolving state only
struct / enum / union    nominal domain data
if                       Boolean control / early exit
match                    algebraic branching / value construction
is                       one refutable case
for / await for          the one Iterator
while / loop             direct imperative algorithms/state machines
change / take            visible unusual authority
fails / fail / catch     typed failure; catch only for policy/domain change
attempt / try            deliberate failure-control <-> Result-data boundary
await                    possible suspension
use                      semantic MustDrop obligation
in:                      ownership destination
into:                    caller-owned destination
ordinary generics        static abstraction
views                    explicit long-lived borrowed representation
```

Use an enum/union for genuinely closed correlated state. Use Iterator adapters
for lazy transformations and an explicit loop when the loop itself is the
algorithm. Do not pursue combinator golf; named Span/collection algorithms are
preferred when they express domain meaning more directly.

Normal Buk omits explicit relation atoms, explicit Iterator associated items,
redundant generic arguments, erased dispatch, HKT/type lambdas, advanced Code
inspection/build authoring, unsafe,
FFI treaties, selectable Operation machinery, and advanced concurrency unless a
unique capability requires them.

### 8.1 Escalation levels

```text
Level 0 — Normal Buk
  ordinary data/control/generics/views/ownership/failure/storage/iteration

Level 1 — Boundary Buk
  one explicit relation presentation, explicit generic argument,
  explicit Iterator associated value, opaque static return, multiple storage domains

Level 2 — Power-road Buk
  exact relation atoms/associated relation application, erased dispatch,
  selectable operations, retained backing, specialized execution/concurrency

Level 3 — Treaty/generative Buk
  unsafe, C/FFI treaties, ABI/layout authority, HKT/type lambdas,
  Code inspection/transforms, build authoring, generative domains
```

An agent does not escalate because Level 0 feels verbose. It escalates because
an API contract, compiler diagnostic, public/bodyless boundary, or genuinely
unique domain capability requires it.

## 9. Compiler and AI interaction

Canonicality must be machine-grounded, not subjective style judgment. The
compiler/service architecture should expose versioned structured forms for:

```text
buk check --json
buk explain <diagnostic> --json
buk explain allocation <location> --json
buk explain borrow <location> --json
buk explain iterator <type-or-conformance> --json
buk explain ownership <location> --json
buk fix --diagnostic <id> --write
buk test --json
```

Exact CLI spelling may evolve with the service owner, but one semantic schema
must serve CLI/LSP/agents. Machine-applicable fixes are source-fingerprint-bound
and emitted only when equivalence is proven.

Allocation explanation shows the callee StorageDestination, selected explicit or
forwarded source, forwarding chain, capture owner, and absence of runtime lookup.
Borrow explanation shows inferred presentation plus normalized atoms. Iterator
explanation shows Item/Error/ItemRelation/execution and why each was inferred or
why one explicit item is required. Ownership explanation names authority,
conflicting loans, and fallible-Take disposition.

Examples of objective canonical diagnostics include:

```text
redundant forwarding catch
redundant final Unit return
Bool-complete Unit match when if is exactly equivalent
fake mutable merge local when one immutable match value is exact
repeated is ladder over one closed subject
explicit relation identical to inferred body truth
exact atom set with one canonical relation presentation
explicit Iterator item/error/relation uniquely protocol-inferable
explicit generic argument uniquely locally inferable
allocator-specific using after migration
missing/ambiguous StorageDestination forwarding
noncanonical duplicate first-party constructor alias
```

Do not emit subjective warnings such as "too imperative", "prefer functional",
or "use a union" without an exact semantics-preserving proof.

## 10. Rejected source expansion

This reconciliation explicitly rejects:

- merely renaming allocator `using` while retaining general candidate search;
- allocator context blocks or dynamic-scope-looking `in arena { ... }`;
- hidden System/default allocation;
- allocator type pollution on ordinary owner types;
- general lifetime glyphs or runtime borrow counters;
- implicit Clone, Shared, erased dispatch, or unsafe ownership bypass;
- universal `?` across semantically distinct failure/data domains;
- exceptions or universal Result-returning functions;
- Task/Future return coloring;
- generator/yield implementation before its separate CORE-GENERATOR-001
  opaque/ownership/import and equivalent-consumer acceptance gate;
- multiple Iterator protocol universes;
- structural interface satisfaction or general associated-item inference;
- arbitrary relation theorem/preset-composition syntax;
- active/extractor/property/regex pattern ecosystems;
- `if let`/`while let`/`let else`/standalone guard proliferation;
- universal tail-valued statement blocks;
- universal collection abstraction or constructor alias proliferation;
- subjective functional-style compiler warnings;
- removing/depowering HKT, meta, FFI, unsafe, colorless async, or projection.

Value `if` and value blocks in `if`/`match` branches are implemented; the
rejection of universal tail-valued statement blocks above is unchanged.

## 11. Implementation boundary

This document is final design authority for the post-Phase-5 migration. The
admitted `is not` pattern form is specified in
[`language/control-patterns.md`](control-patterns.md); machine truth for
remaining future syntax and inference remains owned by
`status/project-state.json` and executable evidence.

While Phase 5 is active:

- do not partially implement these rules;
- do not teach current Rift source to depend on new syntax;
- do not add compatibility shims;
- use Rift as empirical evidence and finish the declared Phase-5 goal.

After Phase 5 closes, the mandatory reconciliation implements the complete
vertical slices, migrates existing source, updates every canonical owner, and
revalidates the useful core. Phase 6 admission requires that migration to be
complete and the old allocator source path deleted.

## Name-first value declarations

CORE-DECLARATIONS-001 supersedes type-first named slots as the final source
target. S12 changes parameters/fields to `name: Type`, storage declarations to
`in storage: Allocator`, and lexical capability declarations to
`using capability: C`. Passing-mode prefixes, principal inference, callable
shorthand and implicit receivers remain. StorageDestination and UsingCapability
are still distinct roles; call labels including `in: arena` do not change.

CORE-DECLARATIONS-001 is admitted. Named slots are `name: Type`, storage
declarations are `in storage: Allocator`, and lexical capabilities are
`using capability: C`. Passing-mode prefixes, principal inference, callable
shorthand and implicit receivers remain. StorageDestination and UsingCapability
are still distinct roles; call labels including `in: arena` do not change.
Old type-first named slots are rejected. See the
[grammar](grammar.md#name-first-declaration-target).

## Finite values and precise borrowing

The [N1–N12 amendment](../roadmap/history/claude-follow-up-reassessment-2026-09-14.md)
keeps low ceremony tied to proof: tag-only enum Eq/Hash needs no derive after
its gate, sealed aggregates need no forwarding getters, named static opaque
storage needs no box, and partitioned mutable access needs no duplicate owner.
External backing still survives Clone when views are copied. Guidance never
auto-inserts Clone/ToOwned/Retain or treats a method name as ownership authority.
Each surface follows the live roadmap and capability evidence; none is added
to unfinished S11 or the S12 declaration-only migration.

## Everyday metaprogramming

Library use (`@derive`, `$Assert`) and straightforward `const`/Meta field traversal
belong to ordinary Buk. Code generation adds only `quote` and insertion; deep
inspection, transforms and build authoring are optional power tools. Follow the
[learning order](metaprogramming.md#learning-order), preserve visible `try`,
`take`, `change` and allocator arguments, and use the smallest mechanism that
expresses the operation. Reflection alone should not require writing a macro.

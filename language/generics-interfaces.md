# Buk Generics and Interfaces

This document owns generic parameters, full type-constructor abstraction,
interfaces, associated items, coherence, specialization, and the final
post-Phase-5 local generic-application inference law.

Square brackets are the sole parameter and nominal type/constructor application
syntax. `List[User]`, `Result[_,IoError]`, `F[_]`, and `F[_,_]` use the same
generic grammar; Buk has no alternate application form. Native fixed arrays are
the dedicated structural type `[T; N]` owned by [arrays](arrays.md), not a
nominal generic `Array[T,N]` application.

One ordered parameter list admits types, typed const values, and constructor
holes:

```buk
export struct Buffer[T, const N: usize, F[_]] { ... }

func Transform[F[_], A, B](value: F[A], map: func(A): B): F[B]
requires F: Functor
{
    return F.Map(value, map);
}
```

`T` is a concrete type, `F[_]` a unary constructor, and `F[_,_]` a binary
constructor. Hole count determines arity. Partial constructors such as
`Option[_]`, `Result[_,IoError]`, and `HashMap[String,_]` are first-class
compile-time identities; application fills holes left-to-right. Arity mismatch
diagnostics state expected/provided hole counts in ordinary language.

Every generic is monomorphized, so instantiation must terminate. A generic
use site that re-enters itself through its own instantiations with strictly
larger arguments (polymorphic recursion, directly, mutually, through an
interface bound or through a conformance member; a constant argument counts
its magnitude) is rejected at that use site; re-entering with the same
arguments reuses the instantiation. A generic type whose members instantiate
the type itself with growing arguments has no finite instantiation and is
rejected the same way (SEM080), whether the growth runs through inline fields or
through storage owners such as `Box` and `List`, directly or through a mutually
recursive template (`A[T]` holding `B[Holder[T]]`, which holds `A[T]`). The
check covers type applications as well as function instances, and it applies
to templates that are declared but never instantiated. There is no numeric depth limit. The rule is structural and
deliberately conservative: a chain that would end only because a more
specific conformance is selected at a larger type, or a constant argument that
grows before it cycles, is rejected too.

The Meta structural-constant domain extends this guard to typed content keys,
not storage identity: recursively compare nominal structure and canonical
sequence/record/case contents. The implementation must conservatively reject
unbounded specialization families with a finite instantiation graph and a
deterministic request budget; it does not solve arbitrary function equivalence.
This extends the current scalar/type structural guard, not its claim of a
numeric monomorphization depth limit. Structural const identity is owned by
[stages and values](metaprogramming.md#stages-and-values). Ordinary value
parameters do not become elaboration-static just because a call executes in
CTFE. Use type/const parameters or explicit static positions where the function
definition needs static information.

A bound constrains a type parameter by nominal interfaces and, with `Copy`, by
the structural Copy predicate (`requires T: Ord + Copy`). The predicate is a
compiler builtin identity supplied by the prelude in bound position (decision
GC4): it has no members, nothing conforms to it and nothing derives it, an
interface cannot require it, and it applies to a generic parameter of the
declaration that states it. Functions, generic structs and unions, and
conformances may state it. Every bound is checked from the signature: at each
call (SEM095 at the call, also for a generic caller that forwards an unbound
parameter), at each literal of a generic type that declares bounds, and at
each conformance selection, where a conformance whose bound its argument does
not satisfy does not match. Ordinary definition-checked generic bodies do not acquire new typing errors
after monomorphization. BA12 supersedes historical BA9(14): an unbounded template
must satisfy borrowing and authority rules before any instance exists. A call's
Copy/MustDrop signature-bound check is a different obligation and legitimately
reports SEM095 at that application.
Explicit [staged extents](metaprogramming.md#staged-generics)
are the bounded exception: substitution completes only the dependent construct,
and errors are reported at its application. Public contracts stay fixed at the
definition; a universal conformance requires symbolic proof under its declared
bounds, not successful concrete instances. Look
operands of an unproven type parameter are borrowed (see
[ownership](ownership.md)); a body copies them out only under the Copy bound.

`MustDrop` is the second structural predicate (decision BF-G3), with the same
builtin identity rules, projection and bundle checks as `Copy`, but it is a
permission rather than a proof: every argument satisfies
`requires T: MustDrop`. A function or method type parameter WITHOUT it admits
only arguments with no cleanup obligation, checked from the signature at each
call (SEM095 at the call; a caller's own `MustDrop`-bounded parameter carries an
obligation, an unbounded one none). Bounds are per parameter. Inside the body a
bounded `T` is a MustDrop root with unknown cleanup (see
[ownership](ownership.md)). Generic structs and unions are not
restricted: a type literal disposes of nothing, and an instance carries its
arguments' obligations structurally, so the functions that dispose of it are
the ones checked. One exception: a concrete application of a
storage-recursive template whose cycle carries a cleanup obligation is
rejected at the syntax that requests it (SEM150). No admitted reclaim plan
exists for it, just as GR1's SEM080 rejects an application without a finite
instantiation ([recursive types](types.md#recursive-types)). `Shared[X]` and
`Weak[X]` are MustDrop ownership claims, so an unbounded parameter rejects them
too, and so is a `must_drop` callable
([callables](callables.md#the-obligation-permission-must_drop)). Inside a
template, a closure that took a MustDrop-permitted `T` is obligation-carrying,
so converting it to an unmarked callable type is SEM418 at the template, and an
unbounded `T` capture carries no obligation. A closure literal at a
type-parameter target has no expected callable type (SEM299); an explicit type
argument (`Hold[Job](...)`) gives it one. No binding surface types closure
literals by a type parameter today (CALLABLE-ENV-DROP-001, amendment K44).

Recursive storage is obligation-free, so a function or conformance template
with a MustDrop-permitted parameter `T` may not leave a storage-recursive
application over `T` (`Tree[T]`, or a type that holds one) to an implicit
reclaim. SEM150 is reported at each such position:
- type syntax that names a `List`, `OwnedArray` or `SmallList` whose payload
  reaches the application, directly (`List[Tree[T]]`) or through further
  containment (`List[Wrapper[T]]`, `List[Box[Tree[T]]]`): in a template these
  containers are not MustDrop owners, so their reclaim is implicit;
- each `Box.Create`, `List.Create`, `OwnedArray.Create` or `SmallList.Create`
  whose payload reaches the application, because its failure path discharges
  the payload;
- each suspension point (an `await`, and every step of an `await for`) at
  which an owned binding, an argument of the awaited call or the `await for`
  iterator holds such an application: a cancellation would reclaim it with the
  frame. One report per suspension names every held value; a value consumed
  before the suspension is admitted.

Every other position is admitted: a local or parameter of type `Tree[T]` is a
MustDrop root that the ordinary rules make the body dispose of explicitly, a
`Box[Tree[T]]` may be received and dismantled with `IntoInner`, and derived
conformances, which only observe, are unaffected. A Panic edge needs no
position of its own: an unregistered MustDrop owner cannot cross one, and `use`
needs an exact `@cleanup`, which a storage-recursive application over `T` never
has. Templates over unbounded parameters are always admitted, because their
arguments carry no obligation, and generic type declarations are checked at
their concrete applications.

Two scope rules complete the bound (coordinator rulings within BF-G3,
2026-10-03):
- **Interface default bodies.** In a default body, `Self`, the interface's own
  type parameters and its associated slots (`Self.Item`) are implicitly
  bounded: the conformance supplies them, so the call check does not apply to
  them (nor to the same parameters of an interface slot call such as
  `I.Next(change it)`), and the default template is checked strictly with them
  as MustDrop roots (SEM166, SEM167, SEM170, MP1). The default header carries no
  constraint row for this; the scope is a fact of the interface. A `List` whose
  payload is such a parameter (or any bounded parameter) is no MustDrop owner
  in the template: every `List` carries a discharge policy (a generic payload
  is never default-noop), so its reclaim discharges each remaining item at
  instantiation. `Box[T]` and `Shared[T]` of a bounded `T` stay rejected.
- **Associated types.** The associated types of an unbounded parameter that
  its constraints name (`I.Item`, `I.Error` of `I: Iterator`) are checked at the
  call like the parameter itself: an `I` whose `Item` carries a cleanup
  obligation is SEM095 at the call even when `I` carries none. The associated
  types of a bounded parameter are MustDrop roots in the template, like the
  parameter. A bound on an associated type alone (`requires I.Item: MustDrop`)
  is not expressible; bound the parameter instead.
- **Conformances.** A generic conformance is checked like a template at the
  user's call that selects it. Its methods were checked with every parameter
  that lacks `MustDrop` free of obligations. So when a call's constraint row is
  satisfied by a generic conformance, that conformance's bindings and the
  associated types its constraints name are checked like arguments. The
  conformances its own prerequisites select are checked in turn. A direct call
  of a conformance method checks the conformance's parameters as the method's
  own. Either way the SEM095 is at the call in the user's code where the types
  are chosen, never inside the conformance's methods (BA12). Std's
  `MapIterator` and `FilterIterator` discard source items, so a `Map` or
  `Filter` over items with a cleanup obligation is rejected at the user's
  `it.Next()`, `it.Collect(...)` or `Count(change it)` call. The `.Map(...)`
  call itself only builds the adapter.

Lexical generic parameters take precedence over same-named module types and
aliases in type resolution, including alias bodies and constant initializers.
Static interface calls on those parameters retain their constrained dispatch,
including explicit generic method arguments.

At explicit application, positional arguments bind parameters left-to-right and
must precede labeled arguments. A label names an exact remaining generic
parameter; labeled arguments may reorder those remaining parameters. Unknown or
duplicate labels, positional arguments after a label, binding one parameter
twice, missing required parameters, and argument/parameter kind mismatch
diagnose. `_` is an argument value and never means omission.

A rare `@generative(C)` function parameter is compiler-created rather than
caller-selected. Its fresh nominal C is scoped to one callback invocation and
cannot occur in the result, failure, durable storage, escaping callable, or
invocation-created projected value. `.bki` does project the public generative
binder and its scope/nonescape contract so dependent compilation can check the
call. It never projects a particular invocation's C identity. This is the
typed-domain counterpart of a scoped lifetime, not runtime type creation or
mutable global state.

This design is pressure-tested and accepted, not an open invention. A runtime
DomainId would detect mixed clocks only after execution; a caller-selected type
could accidentally unify unrelated runtimes; separate nominal runtime types
would multiply public APIs. The scoped generative binder gives compile-time
separation with no runtime type creation. It remains deliberately narrow:
callback-only introduction, no inference from ordinary calls, no escape in
result/failure/storage/projection, and no user implementation hook. Those
restrictions are part of the public stability contract and any widening reopens doctrine.

Aliases may name partial constructors. The rare transparent type lambda is
exactly `type[T] => Pair[T,T]` and handles constructor reshaping that partial
application cannot express. Fixed-N array constructor abstraction, when it is
actually needed after type-lambda implementation, uses the same mechanism:
`type[T] => [T; N]`. There is no hidden `Array[_]` constructor family or array
constructor-hole syntax. Const arguments use the one typed evaluator and must
freeze to the stage-stable const domain.

## Constructor interfaces

Interfaces may be implemented by constructors:

```buk
export interface Functor
{
    func Map[A,B](value: Self[A], map: func(A): B): Self[B];
}

conform[E] Result[_,E] to Functor
{
    func Map[A,B](value: Result[A,E], map: func(A): B): Result[B,E]
    {
        ...
    }
}
```

`Self[A]` applies the constructor-level conformance target. A parameter `F[_]` may use
`requires F: Functor`; higher-arity constraints follow the same rule. No witness,
kind wrapper, or `App[F,T]` encoding exists. Advanced Monad/Traversable-style
interfaces compose `Self[T]` and `G[_]` through this same model.

## Associated items

Interfaces may declare `type Item;`, `type Error = Never;`,
`type Family[_];`, and `const Capacity: usize;`. A conformance supplies every item
without a default and may override a default. Selection is `Self.Item`,
`Self.Family[T]`, and `Self.Capacity`; normalization occurs after deterministic
conformance selection and before callable/iterator checking. Recursive normalization,
arity mismatch, or ambiguous selection diagnoses with the projection chain.

Current constant admission normalizes interface scalar defaults and supplied
conformance values through ordinary checked expression typing and the single Meta
evaluator. Module/inherent named dependencies are available; supplied annotations
must match the substituted required-slot type. Defaults are checked even when
overridden. Normalized values survive projection and source-deleted import.
S01 also admits exact associated-value selection and fixed-scalar dependent
defaults after substitution through that same evaluator. This is bounded const
admission, not unrestricted Meta evaluation. See the
[S01 acceptance inventory](../roadmap/history/s01-const-index-acceptance.md).

Interfaces contain no state. Bodyless members publish failure, effects,
allocation, boundary relations, execution, and crossing ceilings. A bodyless
member's result relations follow the one default reading for bodyless
boundaries (decision EL1, owned by
[borrowing](borrowing.md#boundary-relation-algebra)): `func Tail(self): Span[u8]`
borrows `self` without an annotation, a read-only result is shared from every
source, and only a writable result with two or more exclusive-capable sources
(or a result nothing could back) needs stated facts (SEM355, with the fixes as
hints). The slot stores its reading, so the implied and the annotated spelling
are one contract, and a conformance member must refine it, allocation backing
included (SEM356, decision CONFREF1; see
[borrowing](borrowing.md#refinement-and-joins)). A member
with a default body reads its slot the same way and its default body refines the
completed slot (except a result type built over `Self`, which keeps its stated
facts; see [borrowing](borrowing.md#boundary-relation-algebra)). Ordinary
static abstraction is always a named generic:

```buk
func Write[W](change writer: W)
requires W: Writer;

func Open(): opaque Reader;
func Adapt(reader: erased Reader);
```

`opaque Reader` introduces one declaration-scoped hidden static implementer
chosen by the body. Callers know its projected associated items/contracts and
required layout token but neither learn nor reselect its concrete type. A bare
ordinary interface parameter or return is rejected; the dedicated lexical
`using name: Interface` capability form remains legal because it explicitly
requests deterministic lexical capability selection. The post-Phase-5 storage
migration does not delete generic `using`; it removes Allocator from this
capability role because caller-selected ownership destination is a distinct
StorageDestination concept.

`erased Writer` instead requests verified runtime interface dispatch while
hiding the concrete static identity. Erasure itself allocates no storage;
`Box[erased Writer]` is the independent explicit owned-storage form. An interface
abstraction stored in a field needs a named concrete/generic type or explicit
`erased` interface type; an anonymous opaque return is not a source type name.
The future [named opaque composition](#named-opaque-static-representations)
provides the corresponding nominal static name without erasure.

Final runtime-dispatch eligibility is checked for the particular erased
boundary, not inferred from a matching method name. Slot parameter/result
layouts must be known or use an already admitted representation; slot-relevant
associated types and errors must be fixed. Arbitrary method-generic/HKT calls
remain static unless a separately approved runtime strategy represents them.
Nonreceiver concrete Self positions require a represented same-type relationship;
two independently erased values do not automatically have the same implementer.
Finite backing, invalidation, retention, crossing and cleanup contracts survive
erasure, so borrowing is not categorically forbidden. Execution resolves to an
admitted Direct or Suspending contract; unresolved Selectable rejects. No hidden
boxing or Direct-to-Suspending lifting repairs a mismatch.

Explain the specific offending slot and missing representation/contract, with
named-generic, static opaque or fixed-operation guidance as applicable. These
final rules do not promote the current bounded erased implementation. Completion
and consumer gates are in [the composition plan](../roadmap/abstraction-composition-plan.md).

Interface conformance is nominal and ordinarily explicit; compiler-known
intrinsic enum Eq/Hash is the finite exception under
[CORE-ENUM-001](types.md#finite-scalar-enums). A matching method set
without a visible coherence-valid `conform Type to Interface` does not conform.
The concise declaration `conform File to Writer;` asks the ordinary conformance
binder to fulfill each omitted function under the selection law below. A
conformance body may state only associated items or adapted functions and omit
the rest.

Fulfillment selects an explicit conformance implementation first. An incompatible
explicit implementation diagnoses; it never falls back. For an omitted function,
the binder inspects the accessible target-owned same-named inherent declarations
at the producer conformance site after substituting Self, conformance generics,
constructor holes, and explicit/defaulted associated items. Exactly one fully
compatible inherent member wins. Multiple compatible members diagnose without
ranking. A nonempty candidate set with no compatible member diagnoses its
mismatches rather than silently selecting a default. Only an empty accessible
candidate set permits the interface default; without one the slot is missing.
Unrelated functions/extensions and inaccessible foreign members do not suppress
a default. This accepted 2026-09-08 rule supersedes default-first design;
bounded default bodies and fulfillment are implemented with [S04 evidence](../roadmap/history/s04-conformance-conversion-acceptance.md).

An interface method may declare its own generic parameters and bounds, for
example `func Display[W](self, change writer: W) fails W.Error requires W: TextWriter`.
A conformance member binds them by position: equal arity and kinds, any names,
and no bound the slot does not grant. A call infers omitted method arguments by
the local application inference below, whether the receiver is a concrete type
or a bound generic parameter, and written arguments remain valid. A call
through a bound uses the slot's contract: its method arguments must satisfy the
slot's own bounds, and a bound never selects between candidates. A call on a
concrete receiver is a static call to the selected conformance member and uses
that member's own contract, which lies within the slot's ceilings.

A member call on a concrete owner (`value.M(...)` or `Type.M(...)`) looks up
its target in two tiers and never looks at argument types. An accessible
inherent member of that name is the target; it shadows conformance members of
the same name. Only when the owner has no accessible inherent member of that
name are the members of its accessible conformances the candidates, whether or
not the calling module can name their interfaces; a conformance slot bound to
an inherent member is that member. One candidate is the target; several are an
ambiguity error among conformance members, listing each interface. An
interface-qualified call `I.M(receiver, args...)` always selects the member of
the receiver type's conformance to `I`, shadowed or not, with the receiver
written as the first argument and its ownership marker
(`Scaler.Scale(change c, 2)`); `I` must be nameable in the module, and a
receiver type without a conformance to `I` is an error. A receiverless member
is called on its type (`PointFmt.Make(7)`); `I.Make()` names no conformance
and is an error. The same rules hold for an application of a generic type
(`Crate[i32]`): its template's accessible inherent members are tier 1, and its
conformances, whether their head is the application or generic
(`conform[T] Crate[T] to I`), provide tier 2. Among the conformances to one
interface at one interface argument list, the sealed specialization hierarchy
selects the most specific before candidates are counted, so a child
`conform Crate[i32] to I` replaces its parent for `Crate[i32]` and the parent
still serves `Crate[bool]`. In a generic body (`c: Crate[U]`), a member of a
specialized parent is reached through the interface, so the instantiation
dispatches to the child; that candidate is the parent conformance's slot, not
the inherent member the slot may be bound to, so it never merges with another
conformance bound to the same member (decision MR8). The same rules hold for another package's types, from
source and source-free: a conformance is a global fact, so any conformance in
the dependency closure whose head the consumer reaches is a candidate, whether
or not the consumer imports its interface, including a dependency's
conformance of a third package's type (decision MR5).
Inside an interface default body, a whole `Self` projection written in the
body and the same whole projection in a sibling member's contract are one
type, so a sibling's `fails Self.Error` propagates into the default by
identity and a whole `Self.Item` argument or result flows unchanged.

The normalized receiver mode, generic arity/kinds and constraints, parameter
labels/dispositions/types, result, typed failure, safety, execution, effects,
capability, allocation/storage, backing, and crossing contract must satisfy the
ordinary interface callable ceiling. There is no renaming, conversion,
argument adaptation, wrapper generation, overload ranking, extension search,
or unrelated-package/extension discovery. Candidate lookup may consume
accessible inherent declarations already projected with the target type's
imported `.bki`; it never scans dependency source or rebinds in a consumer.
Private foreign members remain inaccessible. Missing, inaccessible, or multiple
matches diagnose the exact mismatch or candidates.

Associated types, constructors, and constants remain explicit unless the
interface supplies a default; they are never generally inferred from methods or
use. The one admitted post-Phase-5 exception is the sealed exact Iterator rule
owned by [iteration](iteration.md): an explicit body-bearing
`conform X to Iterator;` may infer the protocol conclusions uniquely determined
by one exact Next. This does not create a reusable general associated-item
inference mechanism.

Auto-binding records the existing inherent declaration identity as the conformance
slot target and creates no source, HIR, MIR, thunk, or runtime wrapper.

Conditional conformances require a concrete generic/constructor head. Blanket overlap,
inheritance, structural satisfaction, variance annotations, implicit boxing,
and open-ended solver search are absent. Derive-generated conformances use the same
ordinary constraints.

Specialization is sealed: only the defining module may publish a child conformance.
The compiler identifies its unique immediate less-specific parent and proves
strict specificity plus an identical public contract; ambiguity is an error.
Selection is deterministic and part of query and `.bki` identity.
Specialization selects nominal conformance identities before omitted members are
fulfilled. Public projection records the conformance, associated items, exact bound
member identities, fulfillment kinds, and parent relation without manufacturing
forwarding bodies. Consumers use this producer-resolved slot map without fresh
discovery. A changed target/kind is reported as dispatch-selection evolution,
separately from edits to the same target's body. Explicit conformance bodies may
pin behavior; matching callable contracts do not justify removing that choice.

`From[Source]` consumes its source under [failure](failure.md). It is the sole
implicit typed-failure conversion edge: one visible selected safe Direct,
pure/noalloc/infallible/no_panic/no_trap edge. Ordinary assignments, arguments
and constructor applications gain no implicit conversion. Iterator adapters and
Collect compose errors as failure sets ([iteration](iteration.md)); there is no
common-error search.
Adding a public From conformance is a semantic API addition that can make
previously invalid source valid; removal or weakened eligibility is breaking.
An exported nongeneric body need not project an internally selected From edge,
but a generic capsule closes over every private selected edge needed downstream.
Changing only a conversion body under the same contract changes implementation
identity, and `catch` observes the native failure before ambient conversion.
The design-cemented `@derive(From)` owned by [derivation](derivation.md) merely
generates ordinary direct nominal conformances for unambiguous unary union
cases; it does not widen this conversion law.

## Design-cemented principal local application inference

After the mandatory Phase-5R migration, ordinary generic **call sites** may omit
arguments that have one principal local solution. Declaration parameters,
constraints, conformance identities, associated abstractions, and explicit
power-road applications remain unchanged.

For a declaration already selected by ordinary name/receiver resolution, the
solver may use only:

1. the resolved receiver type;
2. independently available types from all mapped arguments, regardless of source
   position, and the staged literal rules in [local inference](inference.md);
3. explicit generic arguments/labels/const arguments already supplied;
4. the expected result type when one exists;
5. already-resolved associated projections;
6. results of fresh contextual callbacks whose inputs are already uniquely known.

The same local equations complete omitted arguments of an already-selected
nominal product, sum-case owner or inherent factory. The [inference owner](inference.md)
defines expression boundaries, callback readiness, anchored match results and
delayed integer defaulting. It does not add general associated-item inference.

Constraints validate a candidate; they do not create one through global
conformance search. The solver does not inspect called declaration bodies (a ready fresh callback
body is local expression evidence), rank
overloads, search conversion chains, guess HKT constructor holes through
open-ended constraints, or invent numeric defaults beyond the explicit local literal
rules. Type discovery never reorders runtime arguments or ownership events. A parameter with no unique solution remains explicit.

Examples:

```buk
let value = Identity(count);          // T from count
let codec = BuildCodec(schema);       // T from Schema[T]
let result: Target = Convert(input);  // expected result can solve Target
```

Explicit square-bracket application remains available whenever the caller wants
to state or disambiguate type/const/constructor identity. Partially explicit
application may solve the remaining parameters only through the same local
rules.

A source-free caller has enough information in `.bki` to solve the identical
local equations. Binding records the complete selected substitution before HIR;
HIR/MIR/projection/specialization never depend on the omission spelling.
Tooling may offer removal of an explicit generic argument only when it proves
the selected declaration and full instantiation remain identical, and must
identify the explicit constraint being removed. Present equality does not make
erasing a deliberate pin an automatic equivalent repair.

Higher-kinded constructor parameters, partial constructors, associated
constructor families and sealed specialization are implemented (ledger rows
`lang.hkt`, `lang.specialization`); type lambdas remain designed.
Implementation follows ordinary/const generics, interfaces, associated
types/constants, relation polymorphism, generic capsules, and the principal
first-order application inference above. Before implementing type lambdas,
dogfood must show a constructor reshaping that named generic aliases plus partial
constructors cannot express equally; this staging does not remove any accepted
syntax above.

## Package ownership and coherence

A conformance may be declared only by the package defining the interface or the
outermost nominal head constructor. A local argument inside a foreign head is
not ownership of that head; a type alias does not change ownership. A local
opaque wrapper is a new owned nominal head. Structural heads have no local
nominal constructor, so only the interface owner or the existing compiler-known
intrinsic owner may supply their conformances. A builtin head (a scalar, a
builtin template application such as `Box[T]` or `List[T]`, a tuple, callable
or fixed array) has no package owner either; besides the interface owner, the
package that owns the outermost nominal head of an interface argument may
declare it for that instantiation (`conform u64 to From[Meters]` in the package
of `Meters`, not `From[List[Meters]]`), as proposed in
[BH1](../development/decision-log.md#2026-10-07-builtin-head-conformance-ownership-through-an-interface-argument-bh1).
Any other declaration is rejected (SEM414), and projection publishes by the same
rule. Blanket bare-parameter heads
remain absent. Derives follow the same rules as handwritten declarations.

Legal ownership is necessary but does not prove uniqueness. Reject duplicate
or intersecting normalized heads except the existing module-owned sealed
specialization hierarchy with one proved parent and deterministic selection.

For a generic interface, a conformance's identity is (type, interface,
interface arguments), as for `From[S]`: one type may conform to one generic
interface at several distinct arguments (`conform Sink to Accept[i32]` and
`conform Sink to Accept[bool]`). Selection uses the exact normalized interface
argument; when neither the bound nor the expected types determine it, the use
is ambiguous and diagnosed. Two conformances whose heads and interface
arguments unify overlap and are rejected, apart from the sealed
specialization hierarchy between heads at identical interface arguments. For
example, `conform[T] X to I[T]` next to `conform X to I[i32]` overlaps through
the interface argument and is rejected: overlap across interface arguments is
never resolved by specialization, and the sealed specialization hierarchy
above does not apply to it.

The package DAG cannot replace overlap checks, including generic declarations
within one package. No negative/open-ended constraint search proves separation.
A conformance is published only in its declaring package's interface artifact;
a package that imports it reaches it through that dependency and never
republishes it, including conformances whose head is a builtin type.
Instantiating an imported generic never requires the consumer to import types,
interfaces or conformances that appear only in the generic's private closure.
Every interface dispatch in the generic's body resolves to a conformance that
the generic's executable closure carries or references through its owner
package; the consumer's import scope plays no part. Visibility governs source
names, not instantiation: a closure-only type stays unnameable in the
consumer's source. A program loads its whole dependency closure, and the
declarations a closure reaches are semantic identities, instantiated,
dispatched and verified by identity; apart from the prelude's authenticated
identities, they never enter source name resolution and never conflict with a
source name. An exported generic may be bounded by a non-exported
(private or `internal`) interface; such a bound is called a sealed bound.
Consumers cannot name the interface, yet they instantiate the generic with any
type that conforms to it, because those conformances travel with the generic's
executable closure. A generic body is published once, by the
package that declares it; dependents reference it through that package and
never copy it.
Source-free imports authenticate package/head/interface identities, closed
dependencies and specialization records, and reject conflicting artifacts
without rediscovering implementations. This consolidates existing law; broader
package/overlap execution still requires its actual acceptance evidence.

## Named opaque static representations

CORE-NAMED-OPAQUE-001 accepts future `opaque Name: opaque Interface[...]` as a
named nominal owner over one hidden static representation. This follows ordinary
static opaque-result completion and the [opaque aggregate amendment](modules-packages.md#restricted-construction-aggregates),
before its first stored-adapter consumer. It is not admitted by this prose.

The producer resolves one normalized concrete representation per application
of Name's declared generic parameters from finite, body-available defining
construction constraints. All construction sites must match it independently
of source order. A single factory is the normal road; extra factories can
delegate to it or produce exactly that same type. Distinct closure declaration
identities do not become equal merely because their text or signatures match.
No consumer chooses a representation, no undeclared existential escapes, and
cycles or multiple possible representations diagnose rather than trigger
whole-program search or default to erasure.

Outside the module, Name exposes only declared inherent members and explicit
conformances. Associated contracts of the hidden representation constrain the
producer; they do not automatically conform Name. Values may be stored in fields,
returned by several factories or passed as nominal generic arguments while
preserving every external backing, invalidator, cleanup and crossing fact.

Project the stable hidden identity/layout and all executable generic dependencies
through existing opaque/capsule owners. A layout token alone is insufficient.
Source-free tests must construct, move, store and invoke the value after producer
source deletion, reject incompatible representations and short-lived backing,
and exercise changed private representation identity. No typeof syntax, hidden
allocation, runtime heterogeneity or automatic forwarding is added.

## Nominal arithmetic contracts

CORE-ARITHMETIC-CONFORMANCE-001 accepts a consumer-led future extension for
Add/Sub/Mul/Div/Rem/Neg with fixed existing symbols and associated Output.
Select one coherent nominal conformance from exact solved operand types;
expected output may validate its result, but never search for operand types,
convert operands, rank overloads or discover extensions. Scalar conformances
preserve intrinsic checked behavior.

The callable contract is Direct, pure, noalloc and free of typed failure.
Ordinary checked Panic is still observable. Look operands do not acquire hidden
Copy or Clone. Compound assignment requires Output compatible with Self and
evaluates the logical place and RHS once, preserving existing Change reservation,
snapshots and ownership on every exit; textual repeated-place desugaring is
forbidden. No AddAssign family or custom symbols/precedence are added.

Land with a real Duration/Instant or scalar-domain consumer. Nominal bit-operator
interfaces wait for an actual bitset consumer and do not overload Boolean not.
General same-name call overload selection is not introduced as a documentation
fix; the existing exact conformance-fulfillment rule is a separate boundary.

## Future generator opaque results

[CORE-GENERATOR-001](generators.md) produces an ordinary declaration-scoped
static opaque Iterator with projected Item, Error, normalized ItemRelation,
execution, backing, cleanup and producer-owned body capsules. Complete the
general generic/associated/default-method/resource opaque-result contracts
first; generator-specific SEM182/SEM188/SEM189 bypasses are forbidden. Each
factory call has fresh state while representation identity is stable per
declaration/application. No boxing, erased dispatch or consumer source search
is implied. Named static opaque syntax is required only by an actual stored-
name consumer, not by all generator declarations. This is accepted future
design, not additional implemented opaque capability.

# GENERIC-COPY-BOUND-001: borrowed generic values and the `requires T: Copy` bound

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (language semantics, projection) |
| Depends on | M10, landed as MODULES-NAMESPACE-001 (prelude resolution and shadowing) |
| Unblocks | sound generics over `@move_only` types; an honest contract for generics that copy their inputs |
| Decisions | GC4 (decided under the owner's delegation, 2026-09-25, amended the same day); P1, DG1, OG1, SB7 |
| Profile | stdlib-core |
| Status | landed (2026-09-26) |

## Goal

Inside a generic body, a value of an unproven type parameter `T` that sits in
borrowed storage is borrowed exactly like a concrete non-Copy value. A generic
that needs to copy such a value states it in its signature with the structural
bound `requires T: Copy`, which every instantiation checks from the signature.
No instantiation of a well-typed generic fails or duplicates a unique value
after binding.

## Why now

Found by GENERIC-CATCH-ARGUMENT-001 (member GENERIC-MOVE-CHECK-001 and its
review). The binder exempts parameters whose type contains a generic parameter
from the Look-parameter borrow check (`borrowedLookParameters` in
`BodyBinding.fs`, from CORE-ARCH-001 Batch A), so a generic body may copy or
move borrowed generic values out. That is sound only for Copy instantiations.

**Wrong code (a soundness defect).** A generic read of a Look parameter's field
silently duplicates a `@move_only` value. This program builds and runs with two
live copies of one unique value:

```buk
module Main;

struct Pair[T] { A: T; }

func Peek[T](value: Pair[T]): T { return value.A; }

@move_only struct Token { V: i32; }

func Spend(take token: Token): i32 { return token.V; }

export func Main(): i32
{
    let pair = Pair { A: Token { V: 21 } };
    let other = Peek(pair);
    return Spend(take other) + pair.A.V;
}
```

**Internal errors.** Moving a borrowed generic value fails in MIR at a
`@move_only` instantiation:

```buk
// library
export struct Crate[T] { B: i32; V: T; }
export func Wrap[T](value: T, b: i32): Crate[T] { return Crate { B: b, V: value }; }

// consumer
import Move.{Crate, Wrap};
@move_only struct Token { V: i32; }
export func Main(): i32 { let token = Wrap(Token { V: 2 }, 0); return 42; }
```

`bukc build` reports `internal compiler error: MIR032 borrowed non-Copy
parameter cannot transfer ownership`. `take` of a generic Look parameter,
`return left;` in `Larger[T](left: T, right: T): T`, `func Get(self): T { return
self.Value; }` in a generic conformance, and `func Dup[T](change value: T): T {
return value; }` (MIR032 "borrowed non-Copy parameter requires restoration
before return") fail the same way.

## Decision (GC4, amended)

The design is decided; it is not a gate for the implementer.

1. **Borrowed generic values.** In a generic body, a value of unproven type
   `T` in borrowed storage is borrowed exactly like a concrete non-Copy value.
   Borrowed storage is a Look parameter, a field reached through Look `self`
   or another Look place (including a Look parameter of a type that contains
   `T`, such as `Pair[T]`), and a Change place. Copying or moving such a value
   out is SEM207 (or the matching borrowed-move diagnostic) at the use.
   Returning a Change place's value needs the Copy bound, `take` or a
   Replace-style exchange. The exemption in `borrowedLookParameters` is
   deleted (greenfield).
2. **The Copy bound.** `requires T: Copy` makes `T` proven-Copy in the body;
   several bounds combine with `+` (`requires T: Ord + Copy`). The grammar is
   unchanged (`constraint = type ":" type { "+" type }`).
   - **Representation.** `Copy` is a compiler builtin identity,
     `buk.builtin/predicate/Copy`, supplied by the prelude in bound position
     and authenticated like the other builtin identities. It is not a Kernel
     declaration and not an interface: there is no new declaration syntax,
     nothing conforms to it and nothing derives it, so `language/types.md`
     ("never an interface or derive") stays true. A module's own `Copy`
     declaration shadows the prelude name under M10's resolution order.
   - **Checking.** Satisfaction is structural and checked from the signature
     at every instantiation, with a located diagnostic at the call when the
     argument is not structurally Copy (a `@move_only` type, or a type with a
     MoveOnly, MustDrop, capability or unique-identity field). A generic
     caller that forwards an unbound parameter `U` to a Copy-bound callee is
     rejected at that call inside the generic body. The bound is allowed on
     generic structs, unions and conformances as well as functions; a
     conformance whose Copy bound its argument does not satisfy does not
     match.
   - **Projection.** The bound is projected as an ordinary constraint row
     whose interface key is the builtin identity. Bundle verification rejects
     a conformance, derive or capsule claim that targets the identity, and a
     forged row that attaches the bound to a non-Copy argument. A source-free
     consumer checks the bound from the signature without the body, and a
     capsule body is re-verified against it.
   - There are no errors after monomorphization.
3. **Idioms.** A generic that returns one of its inputs takes it with `take`
   (proven-Copy arguments keep unmarked call ergonomics and stay live, per
   `language/types.md` and `language/ownership.md`) or declares
   `requires T: Copy`. A getter on a generic conformance either declares the
   bound or returns a view with a relation fact.
4. **Migration (SB7).** About 33 F# and corpus tests and Std move to `take` or
   `requires T: Copy`, whichever states the real contract. Known Std site:
   `Std.Sync.ResetOnceError` returns its Look `error: E` (the fix is
   `take error: E` with `take error` at its caller); audit the rest. The
   corpus case `tests/corpus/fail/generics/move-parameter-into-literal-then-use.buk`
   pins SEM117 at the later use today and becomes SEM207 at the store.

Rejected alternative: inferring a Copy requirement from the body. It makes the
body part of the public contract, so a body edit could silently break callers.
It needs errors after monomorphization and hidden projected facts, and it
contradicts "Look operands do not acquire hidden Copy or Clone"
(`language/generics-interfaces.md`) and the "unproven generic" rule of
`language/ownership.md`.

## Scope

- Delete the generic exemption in `borrowedLookParameters`. The Take-argument
  check (`ArgumentBinding`) and the storage-transfer check
  (`bindOrdinaryTransfer`) already reject Look parameters through
  `LookParameters`; field reads through Look places and moves out of Change
  places must do the same.
- Add the builtin predicate identity and its constraint handling: binding
  (proven-Copy for `T` in the body), the instantiation check (a located
  diagnostic at the call, including a forwarding generic caller), HIR/MIR
  verification (a bound `T` is Copy; a copy of an unbound `T` out of borrowed
  storage is rejected), projection (the constraint row), bundle verification
  (no conformance, derive or capsule claim on the identity; no forged row),
  source-free admission and capsule re-verification.
- Migrate `lib/`, `dogfood/` and `tests/`.

## Acceptance

Each cell is a corpus case or an F# test; "both paths" means the source path
and the published source-free host, with native execution where the program
builds.

- **Wrong code closed.** The `Peek` program above reports a located SEM207 at
  `value.A`; with `requires T: Copy` it is rejected at the call `Peek(pair)`
  (Token is not Copy); with `i32` elements it builds and runs (both paths).
- **Moves.** The `Wrap` program reports SEM207 at `value` in `Wrap` (both
  paths, never an internal error). With `take value: T` it builds and runs for
  `bool`, `i32` and `Token` (both paths).
- **Bound.** `Larger[T](left: T, right: T): T requires T: Ord + Copy` builds
  and runs for `i32`; calling it with a `@move_only` type reports a located
  diagnostic at the call (both paths).
- **Negative cells, each at the use:** copying out of a Look generic
  parameter; a field of Look `self` in a generic conformance member; a field
  of a Look `Pair[T]` parameter; `take` of a Look generic parameter; a move
  out of a Change generic parameter and `return value` from `Dup[T](change
  value: T)`; a capture of a Look generic parameter into an escaping closure;
  a generic caller forwarding an unbound `U` to a Copy-bound callee.
- **Boundary cells:** a Copy-bound parameter reused after it is stored in a
  literal; a struct whose fields are all Copy satisfies the bound; one
  `@move_only`, MustDrop or capability field fails it; a zero-length fixed
  array of a non-Copy element satisfies it (`language/types.md`); the bound on
  a generic struct and on a generic conformance (an unsatisfied bound makes the
  conformance not match).
- **Shadowing.** A module that declares its own `Copy` (interface or type)
  shadows the prelude name, and its declaration does not satisfy or replace
  the builtin bound.
- **Forged bundles**, refused on load: a conformance, derive or capsule claim
  that targets `buk.builtin/predicate/Copy`; a projected row that attaches the
  bound to a non-Copy argument; a generic whose projected bound was removed
  while its capsule body copies `T`.
- **Migration.** The migrated tests and Std pass; `lang.generics-static-interfaces`
  loses its GENERIC-COPY-BOUND-001 blocker only with these tests passing in S3.

## Documents and ledgers to update

`language/types.md` (the structural Copy predicate as a bound),
`language/modules-packages.md` and decision M10 (the prelude now also supplies
`Copy` in bound position), the builtin key parser (`Builtins.stableKey` and
`tryParseStableKey` admit the namespaced key `buk.builtin/predicate/Copy`),
`language/generics-interfaces.md` (bounds, borrowed generic values),
`language/ownership.md` (remove the "not yet applied to generic Look
parameters" note), `compiler/projection-interface.md` (the projected bound and
its verification), the decision log (GC4 implemented),
`status/language-capabilities.json`.

## Flagship use

bsum's generic writers keep building; any generic helper that copies an input
states `take` or the bound.

## Landed

Landed on 2026-09-26 (tier C, three reviewers).

- **Borrowed generic values.** The CORE-ARCH-001 Batch A exemption is deleted,
  in `borrowedLookParameters` and in its twin `borrowedBound`: a Look parameter
  (or a local bound to one) of a type that is not proven Copy is borrowed
  whether or not it mentions a type parameter, so copying or moving a borrowed
  generic value out is SEM207 at the use (the `Peek` and `Wrap` repros). A
  Change parameter moved out and not restored before an exit is SEM207 at that
  exit, in the binder, for concrete types as well (formerly an infrastructure
  HIR027 or MIR032): a return, a failure edge, the closing brace of a function
  or block-bodied closure, and the Panic edge of an operation that may panic.
  The end of an expression-bodied closure is not yet checked (W4 split, GC8;
  [CLOSURE-EXPR-CHANGE-EXIT-001](CLOSURE-EXPR-CHANGE-EXIT-001.md)).
- **The predicate.** `BuiltinPredicateIdentity.Copy` (`Builtins.fs`) reserves
  interface ID 1 beside the Allocator protocol's 0 in one table
  (`BuiltinBoundIdentity`), with the key `buk.builtin/predicate/Copy`.
  `InterfaceBinding.prepareReference` resolves `Copy` in bound position when the
  module binds no declaration of that name (`ModuleScope.bindsName`, M10).
  `GenericBounds` (`SemanticModel.fs`) reads Copy rows;
  `DeclarationCompletion.isStructurallyCopy` is the one structural check the
  bound checker (`hasNominalConformanceWith`) calls, and the same check proves
  a conformance's Copy prerequisite during associated-type selection
  (`TypeNormalization.registerCopyProof`).
- **Where bounds are checked.** At each call (SEM095 now at the call for every
  bound kind), at each product or case literal of a generic type that declares
  bounds (GC5; members rely on the owner's bounds), and at conformance
  selection, where an unsatisfied Copy prerequisite makes the conformance not
  match (SEM105); an inherent member whose owner bound fails is SEM095 at the
  call. Conformances to the predicate are SEM180; interfaces cannot require it
  and a Copy row names a generic parameter (SEM181, GC6).
- **HIR and MIR.** Bounded parameters are the program-wide set of Copy-row
  subjects (`HirFacts.copyBoundTypes`, `MirVerification`); HIR's borrowed and
  Change parameter sets and MIR lowering, retirement and flow checks consult
  it. HIR rejects a non-retiring transfer or a return that copies a place rooted
  at a Look or Change parameter whose type is a type parameter no Copy bound
  covers, so a capsule body that copies an unbound parameter is refused when a
  consumer admits it; moves out of owned roots are unaffected.
- **Projection.** Copy rows are ordinary constraint rows with the predicate key;
  both importers map the key through one resolver
  (`RehydratedInterfaces.tryConstraintInterface`). Verification admits a
  predicate row only on a generic parameter with no arguments (functions,
  interface methods and, newly, type declarations), refuses one among an
  interface's own constraints, refuses a capsule application that instantiates
  a Copy bound with a non-Copy argument (BKI250), and a conformance to the
  predicate has no interface declaration (BKI201). A derive projects as a
  conformance, so it is covered by the same refusal.
- **Migration (SB7).** `Std.Sync.ResetOnceError` takes its error; about 90 F#
  test sources and seven corpus cases state `take` or the bound, and two corpus
  pins moved (SEM095 to the call; SEM207 at the store). bsum's width maximum
  states `requires T: Ord + Copy` (PAIN-POINTS #23 records the missing generic
  Std `Max`, now [STD-MINMAX-001](STD-MINMAX-001.md)). The generic alias cell
  of `BorrowRelationNativeTests` returned an unbound T through a `let` alias of
  a Look parameter, which GC4 rejects (SEM207, the `copy-bound-look-through-let`
  shape); it states `requires T: Copy` and still checks that the borrow
  relation flows through a generic local alias.
- **Rebase onto MEMBER-RESOLUTION-002.** Member selection instantiates a
  selected member of an application with the call's range, so a type bound the
  owner fails stays SEM095 at the member name. Across packages, a member whose
  only provider is a conformance with an unmet Copy prerequisite reports MR7's
  SEM363 at the member name. Naming the unmet prerequisite there is
  [IMPORTED-MEMBER-PREREQ-DIAG-001](IMPORTED-MEMBER-PREREQ-DIAG-001.md).
- **Capability cell.** A capability (Allocator) is not an admitted generic
  argument (SEM148) and cannot be a field, and a storage owner (Box) is not
  admitted in a user value (SEM150), so a "capability field" never reaches the
  bound; `GenericCopyBoundTests` pins both rejections.

Tests: 38 corpus cases (`tests/corpus/{run,fail}/generics/copy-bound-*`),
`GenericCopyBoundTests` (both-path cells, including `Ord + Copy` and `take` for
bool, i32 and a move-only type; forged bundles: removed bounds, a concrete
non-Copy application argument, rows on concrete types or with arguments, an
interface or type row, conformance and declaration claims, and a stripped
conformance body), and the migrated suites. Decisions: GC5, GC6, GC7, GC8 (the W4 split). Deferred: the end of an expression-bodied closure, two member-bound test cells and a one-owner cleanup (CLOSURE-EXPR-CHANGE-EXIT-001); well-formedness of written type
applications (GC5 records why it is not checked), and a supertrait-style Copy
requirement on interfaces (GC6, relaxable).

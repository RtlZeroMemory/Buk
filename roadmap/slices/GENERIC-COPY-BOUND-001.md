# GENERIC-COPY-BOUND-001: borrowed generic values and the `requires T: Copy` bound

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (language semantics, projection) |
| Depends on | M10, landed as MODULES-NAMESPACE-001 (prelude resolution and shadowing) |
| Unblocks | sound generics over `@move_only` types; an honest contract for generics that copy their inputs |
| Decisions | GC4 (decided under the owner's delegation, 2026-09-25, amended the same day); P1, DG1, OG1, SB7 |
| Profile | stdlib-core |
| Status | queued (correctness first, P1: it fixes wrong code) |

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

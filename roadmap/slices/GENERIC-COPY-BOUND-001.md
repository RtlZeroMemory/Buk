# GENERIC-COPY-BOUND-001: borrowed generic values and the `requires T: Copy` bound

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (language semantics, projection) |
| Depends on | none |
| Unblocks | instantiating generics with `@move_only` types without internal errors; an honest contract for generics that copy their inputs |
| Decisions | GC4 (decided under the owner's delegation, 2026-09-25); P1, DG1, OG1, SB7 |
| Profile | stdlib-core |
| Status | queued (correctness first, P1) |

## Goal

Inside a generic body, a value of an unproven type parameter `T` that sits in
borrowed storage is borrowed exactly like a concrete non-Copy value. A generic
that needs to copy such a value states it in its signature with the structural
bound `requires T: Copy`, which every instantiation checks from the signature.
No instantiation of a well-typed generic fails after binding.

## Why now

Found by GENERIC-CATCH-ARGUMENT-001 (member GENERIC-MOVE-CHECK-001). The binder
exempts Look parameters of generic type from the Look-parameter borrow check
(`borrowedLookParameters` in `BodyBinding.fs`, from CORE-ARCH-001 Batch A), so
a generic body may copy or move them out. That is sound only for Copy
instantiations. With a `@move_only` argument the instantiation fails with an
internal compiler error:

```buk
// library
export struct Crate[T] { B: i32; V: T; }
export func Wrap[T](value: T, b: i32): Crate[T] { return Crate { B: b, V: value }; }

// consumer
@move_only struct Token { V: i32; }
export func Main(): i32 { let token = Wrap(Token { V: 2 }, 0); return 42; }
```

`bukc build` reports `internal compiler error: MIR032 borrowed non-Copy
parameter cannot transfer ownership`. The same happens for `take` of a generic
Look parameter, for `return left;` in `Larger[T](left: T, right: T): T`, and
for `func Get(self): T { return self.Value; }` in a generic conformance.

## Decision (GC4)

The design is decided; it is not a gate for the implementer.

1. **Borrowed generic values.** In a generic body, a value of unproven type
   `T` in borrowed storage (a Look parameter, or a field reached through Look
   `self` or another Look place) is borrowed exactly like a concrete non-Copy
   value. Copying or moving it out is SEM207 (or the matching borrowed-move
   diagnostic) at the use. The exemption in `borrowedLookParameters` is deleted
   (greenfield).
2. **The Copy bound.** `requires T: Copy` makes `T` proven-Copy in the body.
   `Copy` is a compiler-known structural predicate supplied by the prelude. It
   is not an interface: nothing conforms to it or derives it, so
   `language/types.md` ("never an interface or derive") stays true. A module's
   own `Copy` declaration shadows it under the ordinary resolution order (M10).
   - Satisfaction is checked from the signature at every instantiation: a
     located diagnostic at the call when the argument is not structurally Copy,
     including `@move_only` types and types with MoveOnly, MustDrop,
     capability or unique-identity fields.
   - The bound is projected in the `.bki`, so a source-free consumer checks it
     without the body, and a capsule body is re-verified against it.
   - There are no errors after monomorphization.
3. **Idioms.** A generic that returns one of its inputs takes it with `take`
   (proven-Copy arguments keep unmarked call ergonomics and stay live, per
   `language/types.md` and `language/ownership.md`) or declares
   `requires T: Copy`. A getter on a generic conformance either declares the
   bound or returns a view with a relation fact.
4. **Migration (SB7).** About 33 F# and corpus tests and Std
   (`Std.Sync.ResetOnceError` returns its Look `error: E`; audit the rest) move
   to `take` or `requires T: Copy`, whichever states the real contract.

Rejected alternative: inferring a Copy requirement from the body. It makes the
body part of the public contract, so a body edit could silently break callers.
It needs errors after monomorphization and hidden projected facts, and it
contradicts "Look operands do not acquire hidden Copy or Clone"
(`language/generics-interfaces.md`) and the "unproven generic" rule of
`language/ownership.md`.

## Scope

- Delete the generic exemption in `borrowedLookParameters`; the Take-argument
  check (`ArgumentBinding`) and the storage-transfer check
  (`bindOrdinaryTransfer`) already reject Look parameters through
  `LookParameters`, and field reads through Look `self` must do the same.
- Add the prelude predicate `Copy` and its constraint handling: binding
  (proven-Copy for `T` in the body), the instantiation check (a located
  diagnostic at the call), HIR/MIR verification (the verifier treats a bound
  `T` as Copy and rejects a copy of an unbound `T` in borrowed storage),
  projection (the bound in the `.bki`), source-free admission and capsule
  re-verification.
- Migrate `lib/`, `dogfood/` and `tests/`.

## Acceptance

- The program above reports a located SEM207 at `value` in `Wrap` on the
  source path and the source-free path, never an internal error. With
  `take value: T` it builds and runs natively on both paths for `bool`, `i32`
  and `Token`.
- `Larger[T](left: T, right: T): T requires T: Ord, Copy` builds and runs for
  `i32`. Calling it with a `@move_only` type reports a located diagnostic at
  the call on both paths.
- Negative cases: copying out of a Look generic parameter, a field of Look
  `self` in a generic conformance member, a `take` of a Look generic
  parameter, and a capture of a Look generic parameter into an escaping
  closure, each at the use.
- Boundary cases: a `Copy`-bound parameter reused after it is stored in a
  literal; a struct whose fields are all Copy satisfies the bound; one
  `@move_only`, MustDrop or capability field fails it; a zero-length fixed
  array of a non-Copy element satisfies it (per `language/types.md`).
- A module that declares its own `Copy` interface or type shadows the prelude
  predicate and does not satisfy the bound by conformance.
- Forged bound: a `.bki` whose generic declares `requires T: Copy` while its
  capsule body copies an unbound parameter, or one whose projected bound was
  removed while the body copies `T`, is refused when it is loaded.
- `lang.generics-static-interfaces` loses its GENERIC-COPY-BOUND-001 blocker
  only with these tests passing in S3.

## Documents and ledgers to update

`language/types.md` (the structural Copy predicate as a bound),
`language/generics-interfaces.md` (bounds, borrowed generic values),
`language/ownership.md` (the unproven-generic rule for Look places),
`compiler/projection-interface.md` (the projected bound), grammar only if the
bound needs a change (`requires T: Name` exists), the decision log (GC4
implemented), `status/language-capabilities.json`.

## Flagship use

bsum's generic writers keep building; any generic helper that copies an input
states `take` or the bound.

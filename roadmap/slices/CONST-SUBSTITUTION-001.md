# CONST-SUBSTITUTION-001: simultaneous constant parameter substitution

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (language semantics: constant generics) |
| Depends on | ERA1-INTEGRATION-001 |
| Unblocks | one located GR1 diagnostic for growing constant arguments; generic self-calls that permute constant parameters |
| Decisions | GR1; the ERA1 coordinator ruling K47 (oracle update with this follow-up, REPAIR verdict) |
| Profile | stdlib-core |
| Status | queued |
| Deferral verdict | REPAIR, not bounded (a simultaneous substitution design), deferred by ruling D6 (ERA1 final review, 9 October 2026); also owns the pre-existing HIR026; an exception to orchestration §5, listed for the owner |

## Goal

Instantiating a generic declaration's constant parameters with terms of the
caller's constant parameters substitutes once and simultaneously, also when the
caller is the same declaration. A growing constant argument then reports one
located GR1 diagnostic (SEM385), and a self-call that permutes constant
parameters type-checks.

## Why

`Meta.normalizeConstantTerm` substitutes recursively: it normalizes each
replacement again under the same substitution and reports SEM325 "cyclic constant
parameter substitution" when a replacement mentions its own parameter. Inside a
generic body that instantiates its own declaration, the replacement's parameters
belong to the caller's scope, which has the same parameter identities, so:

- `Count[N + 1]` from `Count[N]` (corpus `fail/generics/recursion-growing-const-argument`)
  and `Climb(Arr[N + 1] {…})` from the `Arr[N]` conformance through a library
  generic (CapsuleDispatchTests "growing instantiation through a library generic")
  report SEM325 next to the GR1 SEM385. The ERA1 integration (A28) pinned both
  oracles with the SEM325 companion; on PR66 the library path reported SEM385 alone.
- A self-call that swaps constant parameters is an infrastructure error, on main
  1a694005 too (verdict REPAIR):

  ```buk
  module Main;
  struct A[const N: usize, const M: usize] { V: i32; }
  func Flip[const N: usize, const M: usize](a: A[N, M], depth: i32): i32
  {
      if depth == 0 { return a.V; }
      return Flip[M, N](A[M, N] { V: a.V }, depth - 1);
  }
  export func Main(): i32 { return Flip[1, 2](A[1, 2] { V: 42 }, 3); }
  ```

  gives `HIR026 invalid call passing mode … expected=Look/124` (the substituted
  parameter type is `A[N, M]` again, not `A[M, N]`).

The transitive substitution that CheckedArithmeticSemanticTests pins (a recipe
identity substituted through a chain of identities, "transitive constant
substitution", and SEM325 for a self-referential map) is a separate contract:
decide which callers compose substitutions across scopes and which apply one
scope's map simultaneously, and keep SEM325 only for a genuine cycle of constant
declarations.

## Scope

1. Separate scope-crossing instantiation (simultaneous) from transitive recipe
   resolution in `Meta` and its callers (`SemanticTypeCatalog.requestConstantArgumentAt`,
   `TypeNormalization`, `ConstantBinding`).
2. GR1 growth through a constant argument reports exactly one located SEM385 on the
   source and source-free paths.
3. The swap program above runs (42) on both paths.

## Acceptance

- fail/generics/recursion-growing-const-argument expects SEM385 only.
- CapsuleDispatchTests' growing constant case asserts SEM385 at the consumer call
  and no SEM325.
- The swap program is a run fixture (42); a growing swap (`Flip[M + 1, N]`) is SEM385.
- CheckedArithmeticSemanticTests' transitive substitution cases keep their results.

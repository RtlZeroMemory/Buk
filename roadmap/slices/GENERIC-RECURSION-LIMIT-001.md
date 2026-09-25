# GENERIC-RECURSION-LIMIT-001: unbounded generic instantiation is a located diagnostic

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C |
| Depends on | none |
| Unblocks | predictable compile times for generic code; DG1 for polymorphic recursion |
| Decisions | GR1; P1 (correctness bugs first), DG1 |
| Profile | stdlib-core |
| Status | landed (bundled with GENERIC-CATCH-ARGUMENT-001) |

## Goal

A generic function or conformance member whose body instantiates itself with
an ever-larger type argument (polymorphic recursion) is rejected with a
located user diagnostic. Today the compiler runs without end.

## Why now

Found by the GENERIC-CATCH-ARGUMENT-001 reviewers (surface 2): the shapes
below run for more than a minute with no output on that slice's base and
candidate. Binding requests function applications in a growing queue, and
nothing bounds it.

## Problem and regression

```buk
module Main;

struct Holder[T] { V: T; }

func Deep[T](value: T, n: i32): i32
{
    if n == 0 { return 0; }
    return Deep(Holder { V: value }, n - 1);
}

export func Main(): i32 { return Deep(1, 3) + 42; }
```

The same happens through an inherited interface default of a generic
conformance that calls itself on `Crate[Crate[T]]`.

## Decision (GR1)

The design gate was decided by the wave-3 orchestrator as static rejection,
with no numeric depth limit: when one generic use site (a syntactic generic
application of a function, a conformance member or an interface slot on a
subject, identified by its enclosing definition and target) re-enters itself
on the instantiation chain with arguments strictly larger than at its earlier
occurrence (distinct type identities, a constant argument also weighing its
magnitude), the program is rejected with SEM385. The rule is complete (an
infinite chain repeats some site with unbounded arguments) and, without
specialization, sound (a larger repetition of a fixed argument expression is
a non-trivial context that diverges). It is deliberately conservative: a
chain that would end only because a more specific conformance is selected at
a larger type is rejected too. A repetition with equal arguments is memoized.
Generic types whose fields instantiate themselves with growing arguments were
already rejected (SEM080, expanding value layout).

## Acceptance

- The program above reports one located diagnostic at the recursive call that
  names the growing argument, and exits 1, on the source and source-free
  paths.
- Finite recursion (the same generic called with the same arguments, or a
  cycle whose arguments do not grow) still builds and runs.

## Flagship use

Compiler-only.

## Landed

- **One owner.** `InstantiationGrowth` records, for every application a demand
  creates, the application that demanded it, the use site and the number of
  distinct type identities in its arguments, and finds the earlier
  instantiation of the same site on that chain with strictly smaller
  arguments. The binder's application closure (`DeclarationCompletion`: calls,
  closed thunks and interface calls, from applied templates and from concrete
  bodies) and the source-free capsule closure (`ImportedGenericHir`) both
  consult it, so the source and source-free routes apply the same rule. One
  diagnostic is reported per growing cycle.
- **Diagnostic.** SEM385 at the growing use site, naming the generic and the
  two consecutive argument lists. When the cycle runs through a dependency's
  capsule, it is anchored at the consumer's call that started the chain and
  names the re-entered definition; `ImportedGenericHir.complete` now returns
  located diagnostics for this user-caused rule instead of an infrastructure
  error.
- **Corpus.** `tests/corpus/fail/generics/recursion-growing-argument` (the
  program above), `recursion-mutual-growing-argument`,
  `recursion-growing-through-bound`, `recursion-growing-conformance-member`,
  `recursion-growing-until-specialization` (the conservative case) (SEM385
  each), `recursion-growing-const-argument` (SEM385, with the package-level
  SEM325 cascade of the cyclic constant substitution),
  `recursion-growing-type-field` (SEM080 and SEM044);
  `run/generics/recursion-bounded-argument` (a fixed argument and a
  non-growing cycle build and run).
- **Source-free.** `CapsuleDispatchTests.growing instantiation through a
  library generic is a located diagnostic on both paths`: a consumer
  conformance member calls a library generic that dispatches back on a larger
  type; SEM385 on the bundle-based build and through the published
  source-free host (it was an infrastructure BND001 budget error), anchored at
  the consumer's call and naming the growing arguments, and the non-growing
  variant runs natively on both paths. `memoized capsule instantiations are
  not growth on both paths` pins that a memoized implementation on the capsule
  route never enters the ledger.

# GENERIC-PANIC-EDGE-001: MustDrop Panic edges in generic bodies

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (generics, ownership, public semantics) |
| Depends on | MEMORY-SAFETY-001 |
| Unblocks | the last internal route to MP1's rule (MIR055 at instantiation) |
| Decisions | MP1, GC4, MS-VW1; [BB3](../../development/decision-log.md#2026-10-13-sprint-1-ownership-proposals-borrow-baseline-001), ratified by ruling BP-R94 (owner delegation of 2026-10-15) |
| Profile | stdlib-core |
| Status | implemented on the BORROW-PRECISION-001 OWNERSHIP member branch (Sprint 4); lands with the sprint (the verdicts already held on `ffe430cce`; pinned) |

> **Final Borrow Checker plan (accepted 13 October 2026):** member OWNERSHIP of [BORROW-PRECISION-001](BORROW-PRECISION-001.md) (Sprint 4). Its owner decision is prepared as a `proposed` row by [BORROW-BASELINE-001](BORROW-BASELINE-001.md) T1.10. If that row is still unratified when Sprint 4 integrates, this member is ejected (OR5); its census rows stay programme-owned and open, and it re-enters as plan §8 states.

## Goal

A generic body that holds a `take` value of a type parameter across a Panic
edge, instantiated with a MustDrop type, reaches MP1's located user diagnostic,
never the internal `MIR055 MustDrop owner escapes panic` at instantiation.

## Why now

Found while writing the NEVER-COERCE-001 tests in the MATCH-LITERAL-JOIN-001
bundle; it reproduces with a plain `panic`:

```buk
func Pass[T](flag: bool, take value: T): T { if flag { panic; } return value; }
// Pass(false, Cell { Value: 10 }) with @must_drop Cell → MIR055 at instantiation
```

The binder cannot see that an unbounded `T` is MustDrop, so MP1's check does not
fire in the generic body.

## Design gate

The owner explicitly ratifies the design gate before dependent implementation.
[BB3](../../development/decision-log.md#2026-10-13-sprint-1-ownership-proposals-borrow-baseline-001)
recommends option (b) using the already settled BF-G3 `requires T: MustDrop`
permission, without a new bound spelling or body inference. It is proposed,
never auto-ratifies, and changes no current verdict. The historical acceptance
below that admits panic-free unbounded MustDrop arguments conflicts with the
canonical permission rule; owner ratification must reconcile it. That historical
text is retained to keep the unresolved choice visible.

- (a) Check generic bodies with an unbounded `T` treated as possibly MustDrop on
  Panic edges: every generic that holds a `take T` across a may-panic operation is
  rejected at its definition.
- (b) An explicit structural bound, in the same family as GC4's `Copy`, that a
  generic declares to admit obligation-bearing arguments; an unbounded `T` rejects
  a MustDrop argument at the call site.
- (c) Rejection at instantiation, with a located user diagnostic at the
  instantiating call.

Interactions: GC4's rationale rejects body-inferred requirements, which rules out
inferring such a bound from the body; whichever option is chosen, MP1's user
diagnostic must be reached on every route (source, capsule, source-free), never
MIR055.

## Deferred from MEMORY-SAFETY-001 (MS-VW1)

The same question decides generic writes that discard an old value. Today a
`MutView[T].Set(value)`, a `span[index] = value` on `MutableSpan[T]`, and an
assignment over a place of an unproven type parameter are rejected with a
located diagnostic that names `Replace(take value)`, because the old value's
cleanup cannot be proven for `T`. The option chosen here also settles whether an
unbounded `T` may carry cleanup and which bound (if any) admits those writes;
their acceptance (source, capsule and source-free, with native execution and an
obligation-bearing negative instance) moves with it.

## Acceptance

- The repro above is a located user diagnostic under the chosen option, in a
  source build and through a source-free capsule; a panic-free generic body stays
  admitted for MustDrop arguments.
- Under the chosen option, a generic `Set`, span element write and place
  assignment of `T` either run with exactly one retirement of the old value, or
  keep the located diagnostic for every instantiation; the choice is recorded.

## After the borrow story (BORROW-CLOSEOUT-001)

Still open on `3ebacc43` and on `f6db3b2d` (after story 2): the `Pass[T]` repro and `func Drop[T](take x: T) { }` with a MustDrop argument are MIR055 (probes gp01, gp02; backlog IE-12). The related `Box` obligation loss (backlog WC-04) is fixed by OWNERSHIP-ICE-001 (R5): `Box[T]` is MustDrop when `T` is. Its generic form, a `Box[T]` or `Shared[T]` with a MustDrop `T` that loses the obligation, is wrong code on main (WC-09, fix round G3), and a generic `let x = v` of a MustDrop `T` is MIR055 (IE-36). See the [borrow backlog](../assessments/borrow-backlog-2026-09.md).

# GENERIC-PANIC-EDGE-001: MustDrop Panic edges in generic bodies

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (generics, ownership, public semantics) |
| Depends on | MEMORY-SAFETY-001 |
| Unblocks | the last internal route to MP1's rule (MIR055 at instantiation) |
| Decisions | MP1, GC4 |
| Profile | stdlib-core |
| Status | queued (design gate) |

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

The orchestrator chooses at scheduling; the recommendation is left open.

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

## Acceptance

- The repro above is a located user diagnostic under the chosen option, in a
  source build and through a source-free capsule; a panic-free generic body stays
  admitted for MustDrop arguments.

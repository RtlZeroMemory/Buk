# CLOSURE-TAKE-CAPTURE-PANIC-001: an implicit Take capture live across a Panic edge is a user diagnostic

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (closures, ownership, panic edges) |
| Depends on | none |
| Unblocks | the last internal HIR046 path for decision MP1 |
| Decisions | MP1, DG1 |
| Profile | stdlib-core |
| Status | landed |

## Goal

A scoped closure body that implicitly captures a MustDrop owner by `take` and
reaches an operation that may panic before consuming it is a located SEM170 at
that operation, like an explicit `[take owner]` capture (MUSTDROP-PANIC-EDGE-001).

## Why now

MUSTDROP-PANIC-EDGE-001 made the binder report explicit Take captures, which are
Take parameters of the closure body. An implicit capture is known only after
capture inference, so
`use resource = …; let action: scoped func take(): i32 = || ConsumeAfter(PanicBefore(), take resource);`
still stops with the internal `HIR046 MustDrop owner escapes a Panic edge`
(`ClosureContextTests`, `Take capture cannot substitute caller cleanup for body
ownership`, the case without an explicit capture list).

## Scope

- Run the one panic-edge check (`panicEdgeDiagnostics`) for owners that capture
  inference assigns to the body by Take, at the operations recorded while the
  body was bound, or infer Take captures before the body's panic-edge check.
- HIR046 stays as the tripwire.

## Acceptance

- The `ClosureContextTests` case above reports SEM170 at `PanicBefore()` naming
  `resource`, and a corpus `fail` case pins it.

## Landed

Landed inside the [MATCH-LITERAL-JOIN-001](MATCH-LITERAL-JOIN-001.md) bundle by
the owner's directive (MJ5, MP1). While a scoped closure body binds, each
operation that may panic records the outer MustDrop owners still available
there; when capture inference proves an owner a Take capture, the same
`panicEdgeDiagnostic` is reported (deferred for calls). Corpus:
`fail/panic-edge/implicit-take-capture-across-call.buk` and
`run/panic-edge/implicit-take-capture-consumed-first.buk`; the
`ClosureContextTests` case now expects SEM170.

# CLOSURE-EXPR-CHANGE-EXIT-001: an expression-bodied closure that leaves a Change capture moved out is SEM207

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | B |
| Depends on | GENERIC-COPY-BOUND-001 |
| Unblocks | the GC7 exit list for every closure body; round-2 review residue of GENERIC-COPY-BOUND-001 (W4 split) |
| Decisions | GC4, GC7, DG1, OG1 |
| Profile | stdlib-core |
| Status | queued |

## Goal

A closure with an expression body that moves out a Change capture is reported
as SEM207 at the closure's end, as a block-bodied closure already is. Today
that program stops with an infrastructure HIR027 at consumer verification.

## Why now

GENERIC-COPY-BOUND-001 moved Change restoration into the binder (GC7): a
return, a failure edge, a Panic edge and the closing brace of a function or
block-bodied closure each report SEM207. Its final review (surface A, finding
F1) found that the `ClosureExpressionBody` branch of closure binding in
`src/Buk.Semantics/Binding/BodyBinding.fs` never runs
`validateChangeRestoredAtEnd`. An expression body cannot assign, so any
expression-bodied closure that moves a Change capture is always an error. It
should be located (DG1). Example:

```buk
module Main; @move_only struct Token { V: i32; } func Drop[T](take value: T) { return; }
func Run(take value: Token): i32 { var held = value; var action: scoped func change() = [change held] || Drop(take held); action(); return 0; }
export func Main(): i32 { return Run(Token { V: 1 }); }
```

## Scope

- Closure binding runs the same end-of-body restoration check after an
  expression body as after a block body. It is anchored at the end of the
  closure. There is one owner and no second check.
- The test gaps from the same review:
  - Surface A F2: a fail corpus case for an open-owner receiver call
    (`c.Get()` on `c: Cell[U]` where `Cell[T] requires T: Copy`, through the
    `dropped` branch of `resolveOwnedFunction`), and a both-path
    `GenericCopyBoundTests` cell for an imported inherent member whose owner
    bound fails (`c.Read()` or `Cell.New(Token …)`). Each is SEM095 at the
    member name.
  - Surface B F1: one borrowed-root helper in `HirOwnershipVerification.fs`,
    shared by the `HirTransfer` and `HirReturn` checks, and one contract-level
    Copy-row test next to `BuiltinPredicateIdentity`, used by
    `ProjectionGenericVerify` and `ProjectionIndexVerify` instead of
    `isPredicateKey`. A second predicate must not widen them silently.

## Acceptance

- Fail corpus cases, concrete and generic: an expression-bodied closure that
  moves a Change capture is SEM207 at the closure's end. The same closure that
  does not move it runs.
- The two SEM095 cells above, located at the member name.
- No behavior change from the helper consolidation. The existing
  `GenericCopyBoundTests` and copy-bound corpus cases pass unchanged.

## Documents and ledgers to update

GC7 in `development/decision-log.md`: drop the "block-bodied" restriction.
`language/ownership.md` if its exit list changes.

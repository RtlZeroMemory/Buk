# TAKE-VIEW-RETURN-LOAN-001: a view taken into a callee that returns it keeps its loan

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow and relation semantics) |
| Depends on | MEMORY-SAFETY-002 (landed) |
| Unblocks | nothing; P1 wrong code |
| Decisions | P1, OD2b, RE1, BM1 (P1 fixes do not wait for the borrow program) |
| Profile | stdlib-core |
| Status | landed (BORROW-STORY-001 slice M4) |

## Goal

A borrow must not be lost when a view is passed by `take` into a function that
returns it. Today the loan disappears when the view is created by a
compiler-known method (`AsMutableSpan()`) inline in the argument. The same
shape with a view returned by a user function is rejected. One rule must give
both forms the same, sound verdict.

## Reproduction

```buk
func Pass(take a: MutableSpan[u8]): MutableSpan[u8] { return a; }

// holder owns Bytes: OwnedArray[u8]; Two takes an exclusive span and a view of holder.
let p = Pass(take holder.Bytes.AsMutableSpan());
Two(p, View(holder));
```

This builds and runs with the exclusive span `p` aliasing the view of
`holder`: the program exits 42 while writing through one alias and reading
through the other. With a user-call source, `Pass(take Tail(change holder))`,
the same shape is SEM351. The inline form and the statement form (binding the
span to a local first, then `Pass(take span)`) both need cases.

## Likely owner

The argument and loan-transfer path in `MirBorrow` (how a `take` argument's
loans move into the call's result when the callee has no stated relation, in
`collectLoans`/`forwardLoans`), and its consistency with the path that
produces SEM351 for user-call sources. Trace why a compiler-known view creation
in argument position is not treated as a borrowing-call result there.
MEMORY-SAFETY-002 made borrowing-call results in one call's arguments SEM125;
this is the same family on the `take` route. Fix it in the owning mechanism,
not per method, and add the case to BORROW-AUDIT-001's hole list.

## Acceptance

| Case | Expected |
| --- | --- |
| The reproduction, inline form | rejected (SEM202 at the conflicting use, or the same diagnostic the user-call form gets); never builds |
| The statement form (`let span = holder.Bytes.AsMutableSpan(); let p = Pass(take span); Two(p, View(holder));`) | rejected the same way |
| The user-call source form | the same verdict as the inline form |
| `Pass(take holder.Bytes.AsMutableSpan())` used alone, with no conflicting use while `p` lives | builds and exits 42 |
| The same shapes with `GetMutChecked`, `SplitAtMut` halves and a `MutView` token | the same verdicts |
| The callee in a library consumed source-free | the same verdicts |

- None of the cases produces `internal compiler error` or `infrastructure:`
  text (DG1).

## Added by BORROW-AUDIT-001

The [audit](../assessments/borrow-audit-2026-09.md) (holes H-04, H-14, H-26) ran these on `076f5c1b`:
- the statement form, a generic `PassG[T](take x: T): T`, a struct wrapper
  `Wrap(take s)`, and the callee in a library all exit 7; the generated matrix
  adds 14 cells (every access kind, alias, closure, `Option`): SEM202 each;
- `func Make(): MutableSpan[u8] { var local: [u8; 4] = [42; 4]; return PassG(take local.AsMutableSpan()); }`
  builds (a dangling view): SEM351;
- the shared form `Pass(take a.AsSpan())`, and a local's view returned through
  `Pass` or `Wrap`, stop with MIR062 (declared `Owned`, inferred a borrow of
  parameter 0); the generic `IdG(take a.AsSpan())` stops with MIR027 even on a
  valid program: the valid ones build and run, the conflicting ones are SEM202
  or SEM351;
- `IdX(take ExclOf(change b))` used before any conflict is SEM351 today: it
  builds.

The rule these need is proposed decision BA1 (a `take` parameter is a
transfer source, [decision log](../../development/decision-log.md)); it fixes
public semantics, so this slice starts after the owner ratifies it.

## Revised after the cross-check

From the [audit](../assessments/borrow-audit-2026-09.md), section 12.
- The rule is the revised BA1 (decision log): dependency composition through
  the supplied value, Copy argument passing preserving dependencies in both
  copies, surviving backing required, EL1's annotation requirement kept for
  several exclusive sources, symbolic generic dependencies, and one central
  interpretation in `BoundaryRelations` that every consumer calls.
- Tests the cross-check asks for: surviving Copy aliases, nested wrappers,
  two possible sources, consumed callable environments, failure payloads and
  local-backing escape.
- Runs as [BORROW-STORY-001](BORROW-STORY-001.md) slice M4.

## Closed by

BORROW-STORY-001 slice M4 (`f7486de0`, holes H-04, H-14, H-26) under BA1. Held back: a consumed `func take` environment as a transfer source (still SEM357, sound; needs capture-aware recovery), in the [borrow backlog](../assessments/borrow-backlog-2026-09.md).

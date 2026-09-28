# TAKE-CALLABLE-RESULT-001: invoking a borrowed `take` callable that returns a type parameter

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (callables, ownership) |
| Depends on | MEMORY-SAFETY-001 (its CALLABLE-BORROW-CONTRACT-001 item may change the repro) |
| Unblocks | generic higher-order helpers over consuming callables |
| Decisions | DG1 |
| Profile | stdlib-core |
| Status | fixed on main (BORROW-CLOSEOUT-001 re-check); the pinning corpus case is pending |

## Goal

`func Apply[T](f: scoped func take(): T): T { return f(); }` builds, or is a
located user diagnostic; never the internal
`ConsumerVerification "HIR027 borrowed non-Copy parameter cannot transfer ownership"`.

## Why now

Found by the MATCH-LITERAL-JOIN-001 review. It is outside that bundle's scope and
predates it.

## Scope

- Decide whether invoking a Look parameter of a `take` callable consumes it (then
  it needs Take authority, a binder diagnostic) or not (then HIR027 must admit the
  call), at the binder's callable-invocation owner.
- Re-check the repro after MEMORY-SAFETY-001 lands, because its
  CALLABLE-BORROW-CONTRACT-001 item changes callable borrow contracts.

## Acceptance

- The repro is a run case or one located fail case, and no HIR027 internal
  error is reachable from source for it.

## Closed by

Re-checked on `9d2d934c` and `3ebacc43`: `func Apply[T](f: scoped func take(): T): T { return f(); }`
with `Apply(|| 42)` is one located SEM207 "Look parameter ownership cannot be
transferred" at the invocation (3:53 in probe `tc01-take-callable-result`), not
HIR027. That answers the scope question as "invoking a Look `take` callable
consumes it, so it needs Take authority". Fixed during BORROW-STORY-001, most
likely by slice B1's single transfer-authority rule (`7cadb8f8`; not bisected).
The corpus pin is backlog TG-15 in the [borrow backlog](../assessments/borrow-backlog-2026-09.md).

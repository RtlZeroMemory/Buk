# BORROW-FIX-G3B2 plan (base 38582dcc)

Order: wrong code first, then internal errors.

1. u02 (`MkU() is .Nothing`): base LLVM calls Close on the unmatched `.Has` path (residual cleanup); NOT wrong code. Pin it with observable cases u02/u03 (Close counted once).
2. md08, md11, u04, md13: binder rule at `is` and `match` subjects. A MustDrop temporary subject is admitted only where MIR's residual-pattern cleanup or a cleanup-safe complete decomposition discharges it on every path: `is` on a sum type without an exact cleanup (the residual cleanup; for-loop desugaring, `Make(v) is not .Have(r)`), or an irrefutable pattern that consumes the complete owner cleanup-safely; a match whose every arm consumes the complete owner cleanup-safely. Otherwise SEM166 at the subject (bind with `use` first).
3. Closure Unit fallthrough (`|take h| { }`): share the function fallthrough parameter check with closure completion -> SEM170.
4. s06, v05, st01-st07: statement-scoped reclaim of observed temporaries (ownership.md lines 54-55: a computed non-Copy argument may lend within its call statement). MirLowering: statement scope for hidden locals; the view cannot leave the statement (SEM354 unchanged for let/assignment).
5. IE-35 / FR-27 with-update multi-field retirement: binder + HIR + MIR; split to a follow-up if 1-4 consume the budget.

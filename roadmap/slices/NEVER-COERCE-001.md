# NEVER-COERCE-001: a `Never` value converts to any type outside a join

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | C (type semantics, HIR/MIR typing, projection) |
| Depends on | NEVER-STATEMENT-001, DIVERGING-CATCH-001 |
| Unblocks | `let x: T = Diverge();`, `return Diverge();` and `Diverge()` as an argument |
| Decisions | MJ4 |
| Profile | stdlib-core |
| Status | queued; lands with NEVER-VALUE-001 |

## Goal

A value of type `Never` (a call that does not return) is accepted wherever a
value of any type is expected, not only as a `match` or `catch` arm.

## Why now

Split from NEVER-VALUE-001 during the MATCH-LITERAL-JOIN-001 bundle: the arm
positions and the other value positions need the same explicit conversion form
(decision MJ4, proposed). Both specs were implemented in that bundle and dropped
before it landed (see NEVER-VALUE-001, "Carried from the MATCH-LITERAL-JOIN-001
bundle"), so they land together.

## Problem and regression

With `import Std.Kernel.{Never};` and `func Stop(): Never { panic; }`:

- `let x: i32 = Stop();` is SEM022 (initializer has the wrong type);
- `if flag { return Stop(); }` in an `i32` function is SEM019.

Both must build, and taking the path must panic (exit 101).

## Scope

- One conversion owner in the binder and one HIR form: a match with no arms over
  the Never value, typed as the target. Zero arms are exhaustive exactly when the
  subject is uninhabited, which the coverage owner proves again in HIR
  verification (HIR086); MIR lowering evaluates the subject and reaches an
  unreachable edge; projection already encodes matches.
- Every position with an expected type: `let` with a type, `return`, call
  arguments (Look and `take`), construction fields, array elements, assignments,
  and match and catch arms.
- Generic and nominal inference take no evidence from a Never argument; a
  missing type argument is reported at the call, not at the callee.
- `match value {}` in source follows the same rule, and a case whose payload is
  uninhabited needs no arm.
- A `let` of type Never ends its block in MIR, as a Never statement does after
  [NEVER-STATEMENT-001](NEVER-STATEMENT-001.md), which comes first.

## Acceptance

- The regressions above as corpus `run` cases, plus a source-free capsule that
  returns a Never call, run natively.
- The bundle's review findings: a MustDrop catch arm, a capsule zero-arm match
  over a library-local opaque type, and a forged zero-arm HIR match over an
  inhabited subject refused by the verifier. The inhabitedness check must
  memoize negative answers too (the bundle's version was exponential for
  nested uninhabited unions), and the binder and HIR definition views must
  agree.

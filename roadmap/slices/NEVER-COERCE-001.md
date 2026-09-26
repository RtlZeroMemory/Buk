# NEVER-COERCE-001: a `Never` value converts to any type outside a join

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | C (type semantics, HIR/MIR typing, projection) |
| Depends on | NEVER-STATEMENT-001, DIVERGING-CATCH-001 |
| Unblocks | `let x: T = Diverge();`, `return Diverge();` and `Diverge()` as an argument |
| Decisions | MJ4 |
| Profile | stdlib-core |
| Status | landed |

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

## Landed

Landed in the [DIVERGING-CATCH-001](DIVERGING-CATCH-001.md) bundle, with
[NEVER-VALUE-001](NEVER-VALUE-001.md) (decisions MJ4, OA1).

- **Positions.** `let` with a type, `return`, Look and `take` arguments, fields,
  array elements, assignments, and match and catch arms; each has a corpus pair
  that builds and runs (42) and diverges when taken (101):
  `tests/corpus/run/never/never-*-diverges.buk`,
  `never-value-positions.buk`, `never-into-must-drop*.buk`.
- **Inference.** A `Never` argument is evidence for no type argument
  (`never-argument-is-no-evidence.buk`); a type argument left unsolved is
  SEM083 at the call, not at the callee's declaration
  (`fail/never/never-only-evidence-reported-at-call.buk`; the same location fix
  applies to every generic call with no evidence).
- **Coverage.** `match value {}` is exhaustive exactly over an uninhabited
  subject (`run/never/empty-match-over-uninhabited.buk`,
  `fail/match-coverage/empty-match-over-inhabited.buk`,
  `run/match-coverage/uninhabited-case-needs-no-arm.buk`,
  `fail/match-coverage/arms-over-uninhabited-subject.buk`). HIR086 re-proves a
  zero-arm match through `PatternCoverage.space`, the one space policy; a
  forged zero-arm match over `u8`, `bool` or an inhabited union is refused
  (`PatternCoverageTests`). Inhabitedness is a least fixed point decided once
  per type, negative answers included (a forty-level chain stays linear).
- **Opaque types across packages (OA1).** Every match records, in the body's
  opaque access row, a Look of the representation fields of the same-module
  opaque types its subject reaches (members count in their owner type's module,
  and tuples are walked); the capsule verifier recomputes the row and
  the consumer's HIR086 view looks through an opaque representation exactly
  when the body owns it or the row admits a Look of every representation
  field. `ProjectionHostileTests` pins the honest row, refuses a capsule whose
  row was dropped and a row over another package's opaque type; the native
  source-deleted test runs a library generic `match v {}` over a library-local
  opaque-over-Never type, directly, through a struct field and through an
  `Option` payload, and a second one runs members of a generic type and a tuple
  subject declared in another module of the library.
- **Ownership.** A zero-arm match observes its subject and consumes nothing, in
  the binder and in HIR ownership verification alike
  (`run/never/empty-match-over-look-non-copy.buk`).
- **MIR.** A zero-arm match evaluates its subject and reaches an unreachable
  edge with no subject or result local; a `let` of type `Never` ends its block.

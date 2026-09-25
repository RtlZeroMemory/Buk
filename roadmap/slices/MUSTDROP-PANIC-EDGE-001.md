# MUSTDROP-PANIC-EDGE-001: a MustDrop owner live across a may-panic operation is a user diagnostic

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (ownership, panic edges) |
| Depends on | none |
| Unblocks | clear diagnostics for linear Take parameters |
| Decisions | MP1, DG1 |
| Profile | stdlib-core |
| Status | landed |

## Goal

A MustDrop owner that no `use`/`defer` registration covers must not be live
across a Panic edge (decision MP1). A violation is a located user diagnostic at
the operation that may panic, naming the owner and where it became live, and
suggesting `use retained = take <owner>;` or consuming the owner first. It was an
internal `HIR046 MustDrop owner escapes a Panic edge` failure (exit 2).

## Why now

Found in the MATCH-LITERAL-JOIN-001 review:
`func Param(take cell: Cell): i32 { let extra = Boomy(false); return extra + Eat(take cell); }`
where `Boomy` may panic.

## Scope

- The binder's panic-edge check (`panicEdgeDiagnostics`, beside
  `validateMustDropExit`) covers pending Take parameters as well as pattern
  owners at every operation that may panic: direct and interface calls (deferred
  until the callee's effect summary is known, through
  `FunctionSummaries.validatePatternCalls`), callable invocations not proven
  `NoPanic`, and checked operators. An explicit `panic` keeps its existing SEM170.
- A `let`-bound MustDrop local is already refused (SEM166: MustDrop values must
  be bound with `use` or transferred), so it needs no Panic-edge case.
- There is no implicit cleanup on Panic for unregistered owners
  ([ownership](../../language/ownership.md)).
- HIR046 stays as the tripwire.
- An explicit `[take owner]` capture is a Take parameter of the closure body and
  is covered here; an implicit Take capture is known only after capture
  inference and is covered by
  [CLOSURE-TAKE-CAPTURE-PANIC-001](CLOSURE-TAKE-CAPTURE-PANIC-001.md), landed in
  the same bundle.

## Acceptance

- `tests/corpus/fail/panic-edge/`: a Take parameter across a direct call, a
  callable invocation and an interface call. A generic caller is diagnosed at its
  definition, so a source-free consumer never receives such a capsule.
- `tests/corpus/run/panic-edge/registered-parameter-across-call.buk`: registered
  with `use`, consumed first, and a panic-free callee are admitted.

## Landed

Landed inside the [MATCH-LITERAL-JOIN-001](MATCH-LITERAL-JOIN-001.md) bundle by
the owner's directive (decisions MP1, MJ5). The binder's "may this operation
panic" facts are the bound-body effect summaries (`FunctionSummaries.bodyExitSafe`),
the binder-side twin of the HIR verifier's `HirCallContracts.bodyExitSafeWithFacts`.
Both predate this slice and read different IRs, so they remain two
implementations of one rule, with HIR046 as the check that they agree;
[VERIFY-CONSOLIDATE-001](VERIFY-CONSOLIDATE-001.md) owns sharing one
classification.

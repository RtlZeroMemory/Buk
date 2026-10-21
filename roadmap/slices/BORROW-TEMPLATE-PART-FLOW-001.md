# BORROW-TEMPLATE-PART-FLOW-001: Per-part parameter flow of a template result

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow semantics) |
| Depends on | [BORROW-QUALIFY-001](BORROW-QUALIFY-001.md) landed |
| Decisions | BP-R167 (design), BP-R221, BP-R222 (S2 is NEW) |
| Status | queued (follow-up stub; survivor S2 of [BORROW-PRECISION-SURVIVORS-001](BORROW-PRECISION-SURVIVORS-001.md)) |

## Goal

A template whose result type mentions its type parameters has no result facts, so each
application completes its contract by the EL1 reading of the substituted signature, which backs
every result path by every borrowing input. A tuple result whose parts come from different
parameters is then rejected when one input dies while the part it does not back is still used.

## Rule

1. A conservative value-flow pass over the template's SemanticGeneric body computes, per local,
   the parameters whose value can reach it (copies, moves, passes, projections and bindings carry
   their operand's flow; every call, callable invocation, Change argument or unknown operation
   unions all argument flows; a store through a view or token draws from every parameter; loops
   to a fixed point).
2. When every return is a product literal of the result type, part `f`'s flow is the union over
   the returns; otherwise the result stays whole. A sum such as `Option[T]` is never split.
3. The application drops each EL1 atom under part `f` whose source root is outside `flow(f)`; the
   narrowed reading is the application's one contract (passing, caller loans and P7 read it).
4. An instance that infers a whole-result relation the split does not admit is MIR062, so the
   split applies only to a product literal returned directly.

## Verdict

NEW mechanism (BP-R222, correcting BP-R221 for S2): a per-part value-flow pass over template
bodies is new, and EL1's coarse reading of a template result that mentions its type parameters is
today's contract, under which these SEM202 rejections are by contract. Carried to
BORROW-CLOSEOUT-002 C3; the census rows are in the `residual` partition.

## Rows

- `precision/tests/corpus/fail/relation-completion/parametric-tuple-swap-part-coarse.buk`
- `precision/tests/corpus/fail/relation-completion/parametric-tuple-swap-fresh-part-coarse.buk`
- `precision/tests/corpus/fail/relation-completion/parametric-method-part-coarse.buk`

## Pinned unsafe twins (must stay rejected, SEM202)

Every `parametric-*-outlived` cell; new: reading the dying part (`ks = t.1`), a template
forwarding to a callable `f(take a, take b)`, and a template that stores `a` into `b` through a
Change helper before returning `(b, a)`.

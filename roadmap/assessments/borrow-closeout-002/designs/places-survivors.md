# PLACES closeout design: survivors 2 and 3 (BP-R167)

Owner spec: [BORROW-PRECISION-SURVIVORS-001](../../../slices/BORROW-PRECISION-SURVIVORS-001.md), S2 and S3.
Out of scope: the BP-R129 MIR061 row (CLOSEOUT-B; BorrowExports is not touched).

## Rows
- S2: census rows `precision/tests/corpus/fail/relation-completion/parametric-{tuple-swap-part,tuple-swap-fresh-part,method-part}-coarse.buk`.
- S3: census row `precision/tests/corpus/fail/borrow-precision/call-result-span-of-indexed-element-field.buk`, and the s2 c6w method form (new cell).

## S2 mechanism: per-part parameter flow of a template result (P3c)
Today a template whose result type mentions its type parameters has no result facts, so each
application completes its contract by the EL1 reading of the substituted signature
(`MirSummaryScheduler.applicationRelations`). That reading backs every result path by every
borrowing input. The repair narrows the reading per top-level part of a product result. The
narrowing comes from the template's own body, never from type mention alone.
1. `templateResultFlow` runs a conservative value-flow pass over the template's SemanticGeneric
   body. For each local and value it computes the set of parameter indices whose value can reach
   it. Copies, moves, `take`/Look passes, transfers, field and payload projections and pattern
   bindings carry the flow of their operand. A product or tuple carries the flow of each field.
   Every call, interface method, callable invocation or unknown operation gives its result, and
   every Change or MutView argument, the union of all its arguments' flows; this models
   retention and conversion. A store through a view, or a write through a token, makes the
   written root draw from every parameter. A loop iterates to a fixed point; the parameter sets
   are finite.
2. If every returned value is a product (a tuple or struct literal) of the template's result
   type, part `f`'s flow is the union over the returns. Otherwise the result stays whole.
3. `applicationRelations` keeps the EL1 reading and drops each atom whose result path lies
   under part `f` and whose source root is a parameter outside `flow(f)`. Whole-result atoms and
   atoms of unsplit results are kept. The narrowed reading is the application's one contract,
   so passing, caller loans and P7 read the same value.
4. P7 stays sound because the instance body is the same code: any relation its inference finds
   for part `f` comes through a value whose flow the pass over-approximates. If an instance
   infers a whole-result relation the split does not admit (the FR1 Bag.Take shape), that is
   MIR062. The pass must then not split that template: only a product literal returned directly
   is split; a sum such as `Option[T]` is never split.
5. A template with two parameters instantiated to one type is still precise: the flow comes
   from the body, not from parametricity. This is a deviation from the spec table, where
   `Give2[Holder, Holder]` stays SEM202; it is sound and is recorded as one.

S2 twins: every `parametric-*-outlived` cell stays SEM202; new: `ks = t.1` (the dying part),
a template forwarding to a callable `f(take a, take b)`, and one that stores `a` into `b`
through a Change helper before returning `(b, a)` (all SEM202); `b4_loop` unchanged and ends.

## S3 mechanism: lend the indexed element place for a Look argument
`Items(arr[i].L)` lowers to `MirField(MirInvokeSuccess(checked index), L)`. That value is not
addressable, so `MirLowering.lowerOperands` spills it into an immutable copy local and lends the
copy. The callee's `result <- i` then names the statement temporary (SEM351). The repair is in
the spill branch:
a Look pass by address that reads a field chain of a checked index of an addressable array is
lowered through the element view the in-place form uses (`MirViewRead` of the retained checked
address, stored in a local as the Change pass does); `addressable` accepts that view read, and
`placeLoan` maps it onto `arr` as for `arr[i].L.A.AsSpan()`. Relation- or export-only
acceptance stays forbidden (FR25).

S3 twins: a write to `arr[i]` while the span is live (SEM202); the span of a local array's
element returned (SEM351); the method form `arr[i].L.Items()` runs 42; non-indexed unchanged.

## Evidence and kill plan
Valid cells run 42 natively and in an oracle build (BP-R139); twins rejected; P7 checked in
Paranoid; focused selections in both modes; full matrix snapshot against `ffe430cce`
(BP-R157); census rows closed by `places-census.py`. Two failed approaches, or a MIR062 the
product-literal rule cannot remove, stop that survivor with data; wrong code under the oracle
is BLOCKED at once.

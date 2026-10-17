# Element backing (BP-R185): design note

Status: design; implementation starts on the FINAL-INT MERGE-BASE that carries EXITS's BP-R179
element-storage change. Owner: RELATIONS (FN2 and the Replace result reading).

## Problem

A Replace result (T2.12c `replacedBacking`) and an FN2 prior payload of an allocation-backed type
are read as backed by the referent container's backing: the container's own allocation plus
everything it carries. For a `List[Box[i32]]` in `temp` whose Box lives in `storage`
(`pv/r01`..`r21`, `a02`, `a03`), the exchanged-out Box is valid outside `temp` but rejected
(SEM329/351/358/356/359/152). FN2 cannot cover allocation-backed payloads at all (BP-R178, probe
a1) because the caller payload recovery reads the container's element selection as nothing more
precise than the container.

## The fact

The element backing EB(C) of a container place C is the join of the backing of every value that
can reach an element of C:
1. the elements of its construction (array literal, repeat, `[take b]`);
2. every retention into C or into a view derived from C (`AddReserved(change xs, take b)`,
   `Insert`, `Set`, `Replace(take e)` through a token over C's element, a field or element store);
3. at a boundary, the caller's element backing of the argument it was given (a Change container
   parameter's EB is its parameter root: "what the caller put there").

EB is tracked apart from the container's own allocation backing (where its buffer lives) and is
flow-insensitive within a body (a join over all writes, earlier and later), so it is an upper
bound of every element's backing at any point.

## Reads

- A Replace result, a `Set`'s retired value and an FN2 prior payload of an allocation-backed type
  are backed by EB(referent container), not by the container's backing.
- A view of an element keeps both the container's loan (it borrows the buffer) and EB.
- The caller of a callee stating `prior_backed_by(result, slot)` reads the result as EB of the
  slot argument's referent container, so FN2 again covers allocation-backed payloads (BP-R178 is
  lifted only after a1 and the reviewer's q/w unsafe probes are rejected through EB).

## Fail closed

EB(C) is the container's backing (today's upper bound) when any of these holds:
- C, or a view or token derived from C, is passed Change (or a write token by Look) to a call
  whose contract states no retention for it, or reaches an untracked alias (stored into an
  aggregate, captured, returned through an unknown path);
- a store into C cannot be recovered (`storesReaching` unknown or incoming);
- the work budget is exhausted (MIR061, as today).

## Boundary

No new `.bki` atom: `prior_backed_by(result, slot)` already means "carries what the slot's payload
carried", which is EB of the slot's referent at the call. Callee summaries keep stating retention
facts (`backed_by(xs, b)`), which callers join into EB. If the integration needs an explicit
element-backing relation for container parameters (a callee returning an element of a Change
container argument), it is `ElementBackedBy(result, input)`, projected with forged-input refusal
and joining FINAL-INT's one format step; I add it only if a pv twin needs it.

## Owners and coordination

- The fact lives in BorrowRecovery's allocation-backing recovery (`elementStorage`,
  `recoverPayloadRead`, `priorPayloadArguments`, `replacedBacking`'s caller reading). CLOSEOUT-B
  is designing call-boundary backing in BorrowRecovery (task 4): I will send a QUESTION with the
  exact functions before editing outside FN2's and Replace's own functions.
- One owner: EB replaces the container-backing reading for exchanged payloads; no parallel route.

## Evidence plan

pv twins 42 natively and in oracle builds; a1, a1-change, the q/w unsafe probes and the TV-20
scratch twins rejected with located diagnostics; source-free variants of r01/r10; focused both
modes; full matrix snapshot compare; census rows by `relations-census.py`.

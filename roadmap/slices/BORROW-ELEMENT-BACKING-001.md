# BORROW-ELEMENT-BACKING-001: Element backing as its own body fact

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow semantics) |
| Depends on | [BORROW-PRECISION-001](BORROW-PRECISION-001.md) landed (BP-R211 derived-write join) |
| Decisions | BP-R185 (design), BP-R211, BP-R230 (deferral: NEW mechanism) |
| Status | queued (follow-up stub; design in [element-backing-design.md](../assessments/borrow-precision-001/members/element-backing-design.md)) |

## Goal

Track the element backing EB(C) of a container place C apart from the container's own
allocation backing, so an exchanged-out element (a Replace result, a retired `Set` value, an FN2
prior payload) is backed by what was written into C's elements, not by everything the container
carries. T2.12c today reads the container backing, an upper bound that rejects sound programs.

## The fact

EB(C) joins the backing of every value that can reach an element of C: its construction's
elements, every retention into C or into a view derived from C, every write through a token or
span derived from C (the BP-R211 join, kept as EB's producer), and at a boundary the caller's
EB of the argument. It is flow-insensitive within a body.

## Fail closed

EB(C) is the container backing when C or a view derived from it reaches an untracked alias
(stored in an aggregate, captured, returned, passed to a call with no stated retention), when a
store into C cannot be recovered, or when the work budget is exhausted (MIR061).

## Acceptance

- pv `r01`..`r21`, `a02`, `a03`, `a04`, `c02` and nv `n05`/`n06` storage twins run 42 natively and
  in oracle builds (their census rows, open with verdict NEW under BP-R230, close here).
- The BP-R211/BP-R217 unsafe pins (`fail/borrow-core/bp-r211-*`), the q/w unsafe probes and n05
  stay rejected, located.
- FN2 covers allocation-backed payloads only after a1 and the q/w probes reject through EB.
- No new `.bki` atom unless a twin needs `ElementBackedBy(result, input)`; it would join the one
  format step with forged-input refusal.
- Focused selections in both modes, the full matrix snapshot compare, census rows by script.

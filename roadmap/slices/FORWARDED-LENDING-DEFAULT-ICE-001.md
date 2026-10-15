# FORWARDED-LENDING-DEFAULT-ICE-001: MIR062 for a forwarded lending slot with a default body

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (relation inference, conformance relations) |
| Depends on | PERF-VERIFY-001 (landed) |
| Unblocks | lending interface slots whose conformance forwards the associated relation |
| Decisions | none yet |
| Profile | foundation |
| Status | queued (bug stub) |

> **Final Borrow Checker plan (accepted 13 October 2026):** member TOTAL of [BORROW-CORE-001](BORROW-CORE-001.md) (Sprint 2, task T2.13). Its internal-error census row (claim C34) closes with an executed regression; the acceptance below is unchanged.

## Goal

A program whose interface has a lending slot with an associated relation, a default body that
calls it, and a conformance that sets the relation to `.Forwarded` compiles to an ordinary
outcome (accepted, or rejected with a user diagnostic), never an internal compiler error.

## Problem

Found by FINAL-CONFREF r2 of PERF-VERIFY-001 (probes q1 and q1d). The compiler stops with
`MIR062 invalid inferred relation summary … inference failed`, an internal compiler error. The
compiler at the base `efbff990` reports the same error, so the defect predates PERF-VERIFY-001
and CONFREF1. It fails closed: no program is accepted wrongly.

Shape of the input (probe q1):

```buk
module Main;
interface Src
{
    relation R = .Independent;
    func Get(change self): Span[i32] [applies(Self.R, result, self)];
    func Again(change self): Span[i32] { return self.Get(); }
}
struct H { A: [i32; 3]; }
conform H to Src
{
    relation R = .Forwarded;
    func Get(change self): Span[i32] { return self.A.AsSpan(); }
}
export func Main(): i32
{
    var h = H { A: [1, 2, 3] };
    let s = h.Again();
    h.A[0] = 40;
    return 42;
}
```

Probe q1d is the same program with `Main` calling `h.Get()` directly and returning 39.

## Scope

- Trace the failing inference: which summary `MirRelationInference` cannot produce for the
  default body `Again` (or the member) once `Self.R` is `.Forwarded`, and why it fails as an
  invariant instead of reporting a user diagnostic or inferring the forwarded relation.
- Repair the owner (relation inference over associated relations of an applied slot), not the
  MIR062 report.
- Corpus cases: q1 and q1d (neither uses `s` after the write to `h.A`) with the outcome the
  slice establishes, plus a variant that reads `s` after the write, which must be rejected as a
  borrow conflict.

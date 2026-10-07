# DIAG-INLINE-ORIGIN-001: source origins of inline calls and panic-free operations

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | B (MIR lowering source points, diagnostics) |
| Depends on | BORROW-PRECISION-CLOSEOUT-001 (BA13 constant-index effect precision) |
| Unblocks | precise borrow diagnostics for inline calls; LSP ranges |
| Decisions | BA13; the PR69 coordinator ruling of 7 October 2026 (column-only oracle relabels) |
| Profile | stdlib-core |
| Status | queued |

## Goal

A borrow or access diagnostic points at the sub-expression that performs the
access, whether that access lowers to a terminator or to an inline MIR value.

## Why

BA13 makes a constant in-bounds fixed-array index panic-free. In
BORROW-PRECISION-CLOSEOUT-001 such an index, and a call whose callee became
panic-free because of it, no longer lowers to a checked or invoke terminator.
A terminator carried its own source point with the sub-expression's origin
(`MirLowering.lowerExpression` registers new terminators at the expression's
origin). An inline value has no source point. Its diagnostic is reported at the
statement instruction that contains it, which is the statement's origin.

So the line and the diagnostic are still right, but the column moved from the
access to the start of the statement. Examples:
- `let n = First(a)` moved from 13:13 to 13:5.
- `Bump(change self.Bytes[0])` moved from 12:70 to 12:58.

PR69 accepted these as column-only oracle relabels under the coordinator ruling.
This slice restores the precision.

## Scope

1. Per-value source origins. Lowering records an origin for an inline call
   (`MirCall`, `MirCallableCall`, `MirInterfaceCall`) and for an operation that
   BA13 proves panic-free (checked fixed-array index, checked binary operations
   without a panic edge).
   - Recording must not change MIR shape. Do not materialize temporaries: the
     borrow facts of a sequenced temporary differ from an inline value's.
   - Candidates: a side table keyed by value identity in the source points, or
     an optional origin on the access facts that `BorrowAccesses` derives.
2. Diagnostics. Source diagnostics (`MirSourceDiagnostics`) choose the
   innermost recorded origin of the access that conflicts. They fall back to the
   instruction's origin.
3. No change to borrow or effect semantics.

## Affected fixtures

The column-only relabels recorded in
`roadmap/assessments/borrow-precision-closeout-001/completion-matrix.md`
(disposition `obsolete-oracle`, reason "BA13 removed the terminator point").
Each such row names its original expected column. This slice restores them.

## Acceptance

- Every relabelled fixture in the matrix reports its original column again.
- No other corpus expectation changes.
- No new MIR locals, instructions or terminators, compared with the lowering
  before this slice on the same corpus.

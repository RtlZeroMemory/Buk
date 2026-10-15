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
| Deferral verdict | REPAIR, deferred by ruling D6 (ERA1 final review, 9 October 2026) because it needs the DIAG-003 deduplication policy; an exception to orchestration §5, listed for the owner |

> **Final Borrow Checker plan (accepted 13 October 2026):** member DIAG of [BORROW-WITNESS-001](BORROW-WITNESS-001.md) (Sprint 3). It renders on the witnesses of that sprint's T3.1; the acceptance below is unchanged.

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
4. Function-start fallbacks (ERA1 integration A14, coordinator ruling: gated here).
   A conflict whose MIR point has no source point at or before it in its block is
   located at the enclosing function's header. Three lowering producers leave such
   points:
   - the branch and case-test terminators that `MirLowering.lowerCondition` creates
     (only `lowerExpression` registers the terminators it creates);
   - the declaration and store of a pattern binding (`bindPattern`), which read the
     subject; the binding's HIR origin is available (`HirBinding`);
   - the declarations of a statement's temporaries at the start of its block, before
     the statement's first source point.
   Reproducer (nested BA10 aliases; five SEM202, three of them at `func Touch`):

   ```buk
   module Main;
   import Std.Kernel.{Rejected};
   struct H { L: Option[List[i32]]; }
   func Touch(change h: H)
   {
       if h.L is .Some(x)
       {
           if h.L is .Some(y)
           {
               x.Add(1) catch { _ => {}, };
               y.Add(2) catch { _ => {}, };
           }
       }
   }
   export func Main(in storage: Allocator): i32
   {
       var h = H { L: .Some(List[i32].Create(1) catch { _ => panic, }) };
       Touch(change h);
       return 42;
   }
   ```

   Measured on the ERA1 integration branch (8 October 2026): registering the first
   two producers' points moves 16 fail-corpus oracles and 2 BorrowDiagnosticTests
   cases (for example affine-index-loop-carried, exclusive-subslice-overlap 13 to 15,
   g4b2b5-ba10-alias-nested-same-holder 4 to 3). Distinct locations of one conflict no
   longer collapse, so the dedup rule (DIAG-003) has to be settled together with the
   points. The third producer was not tried.

## Affected fixtures

The column-only relabels recorded in
`roadmap/assessments/borrow-precision-closeout-001/completion-matrix.md`
(disposition `obsolete-oracle`, reason "BA13 removed the terminator point").
Each such row names its original expected column. This slice restores them.

## Acceptance

- Every relabelled fixture in the matrix reports its original column again.
- No borrow diagnostic of the A14 reproducer, or of any corpus fixture, is located at a
  function header when a source sub-expression or binding performs the access; the
  reproducer becomes a fail fixture.
- No other corpus expectation changes, apart from the function-start fallback
  fixtures that scope item 4 relocates (each recorded with its old and new position).
- No new MIR locals, instructions or terminators, compared with the lowering
  before this slice on the same corpus.

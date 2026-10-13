# EXPLAIN-BORROW-QUERY-001: explain from current Verified query witnesses

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow witnesses, diagnostic identity and query replay) |
| Depends on | PERF-IDENTITY-001; BORROW-WITNESS-001 T3.1 (its witnesses, on the same integration branch) |
| Unblocks | build-then-explain without duplicate compilation; stable explanation labels |
| Decisions | PERF-IDENTITY-001 R17/R93/R104; second carry from PERF-REDUNDANT-001 T1.14(b) |
| Profile | stdlib-core |
| Status | queued (member of BORROW-WITNESS-001; FN1 replaces the earlier owner-priority second carry with the plan order) |

> **Final Borrow Checker plan (accepted 13 October 2026):** member EXPLAIN of [BORROW-WITNESS-001](BORROW-WITNESS-001.md) (Sprint 3, task T3.6). It reads the witnesses that T3.1 stabilises on the same integration branch (claim C24), and it takes VERIFY-CONSOLIDATE-001 item 5 (FN6). Its golden-first rule is unchanged.

## Goal

Serve borrow explanation through the same retained workspace executor and
Verified(function) products as the build, with one explanation/rendering owner.
Explaining after a build recomputes no unchanged Verified product. Source
dependencies remain connected; no second compiler or explanation route.

## Current owner and domain mismatch

SemanticOperations.explainBorrowRequest calls CompilerSession.BorrowDiagnostics,
then Pipeline.borrowConflictsWithWork. It traverses all materialized
applications. A build's SemanticGeneric verification selects reachable
applications. These application sets are not interchangeable: reusing only
build-reachable witnesses can silently omit today's explanation output.
Capture a golden of today's complete explain document first, including source
dependencies, unused materialized applications, generated functions and stable
labels. Research the set contract at these owners before changing selection.
A material public output choice follows the decision log's owner-ratification
rule; a missing set proof cannot become a successful partial explanation.

## Priced scope and verdict

- **REPAIR:** duplicate semantic request/traversal and dense-number presentation
  (AUDIT F4/F5, MIRQ X.1/X.2, FRONT2 Q3). Extend the existing Verified product with
  the witnesses its explanation consumes; one current workspace lifecycle and
  rendering owner. Do not restore borrow certificates or create a side memo.
- Price the separate boundary traversal before implementation. No isolated
  explain timing or complete-output golden was executed in Sprint 4. The final
  combined 50k edit's front-end upper bound is bind 1,364 ms + HIR lower 332 ms +
  HIR verify 637 ms (candidate-only ordinary host, N=5, indicative). This is not
  an explain speedup or the cost of this fix.
- Preserve fresh authority/import/policy checks, work and first capacity
  crossing. Explain role can be omitted from a key only for a proven
  role-independent product; demand all additional required applications through
  the existing query families.

## Acceptance and evidence

1. Capture current output before editing, then compare the full document and
   renderings fresh versus build-then-explain for every pinned program.
2. Cover reachable versus unreachable materialized generic applications,
   imported/source-dependent bodies, closure/defer witnesses, rejection,
   cancellation, authority revocation, changed callee, revert and small limits.
3. Prove identical outputs/work/capacity and zero unchanged Verified computes
   after build; include a domain-mismatch fixture that fails an incomplete reuse.
4. Price fresh/build-then-explain in a like-route interleaved N>=5 window,
   recording counters and allocation. No wrong-code acceptance may be deferred.
5. Delete the replaced duplicate traversal and its obsolete tests/docs only
   after the shared witness route meets the full-domain golden.

## Owners and references

MIR query/witness owner plus SemanticOperations/CompilerSession lifecycle and
explanation renderer. [MIRQ matrix](../assessments/perf-identity-001/members/mirq.md#priced-carried-work),
[Sprint 4 record](../assessments/perf-identity-001/README.md),
[query engine](../../compiler/query-engine.md) and
[MIR families](../../compiler/mir.md#mir-query-products-and-phase-chain-registry)
preserve the implementation boundary. PERF-PARALLEL-001 is helpful, not a prerequisite.

# VERIFY-CONSOLIDATE-001: verify once, check certificates, move borrowck out of the verifier

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C |
| Depends on | DIAG-002 (landed; classification of user versus internal MIR failures) |
| Unblocks | cheaper feature slices, faster compiles, HIR-COLLAPSE-001, QUERY-DRIVER-001 |
| Decisions | P2 |
| Profile | stdlib-core |
| Status | retired from the lane order by decision FN6 (13 October 2026): item 5 goes to EXPLAIN-BORROW-QUERY-001, the MIR half of item 4 to BORROW-QUALIFY-001 T5.4, and items 1 and 2's remainder are dropped. Earlier: closed by [PERF-VERIFY-001](PERF-VERIFY-001.md) (superseded 9 October 2026 by the compiler performance plan, because measured data showed item 3's verify-once unsound until the defer, reclaim and await facts move to SemanticGeneric; PERF-VERIFY-001 moved them and delivers item 3; its [sprint record](../assessments/perf-verify-001/README.md) holds the outcome) |

## Goal

Keep the strong verification posture at trust boundaries while removing
duplicated internal re-derivation. Today about 40K lines (24% of the compiler)
re-verify other code, and each package got eight full MIR verifications (five
since WARM-BUILD-001). Each includes a full borrow solve per function.

## Scope

1. Borrow checking becomes a MIR analysis pass that produces user diagnostics
   and a **loan certificate**: loan set, live ranges and conflicts resolved.
   The MIR verifier *checks* the certificate (cheap) instead of re-solving.
   `verifyBoundaryLoans` in `src/Buk.Mir/MirFlowVerification.fs` calls the
   solver today.
2. Each sealed phase is verified exactly once, at admission. Landed in
   [WARM-BUILD-001](WARM-BUILD-001.md) (decision WB3): the entry verifications
   of the sealed Instantiated, Specialized and Primitive inputs are gone, and
   five full MIR verifications remain per pipeline. This slice keeps the rule
   when it moves the borrow pass.
3. Add a "paranoid" mode (`BUK_VERIFY=paranoid`, used by CI/nightly and S3):
   re-derive and compare, as today. Normal builds use certificate checking.
   `.bki` import always runs full hostile verification: that is the real trust
   boundary.
4. Call contracts are solved once, in `FunctionSummaries`. HIR and MIR consume
   and check them (`HirCallContracts` 5K lines and `MirCallContracts` 1.5K lines
   today re-solve).
   This includes one Panic-edge classification shared by binder facts and
   HIR046: "may this operation panic" is decided once
   (`FunctionSummaries.bodyExitSafe` for the binder's MustDrop Panic-edge check,
   decision MP1, and `HirCallContracts.bodyExitSafeWithFacts` for HIR046 are two
   implementations today). HIR046 stays the agreement check until then. Since
   MP1 the binder rejects a MustDrop Take parameter across a Panic edge in
   source, so only forged HIR reaches HIR046 for that owner, and no forged-HIR
   test pins it (the pattern-payload, defer and short-circuit owners have one):
   add that case with this item.
   *HIR part done by PERF-VERIFY-001 T3.9:* HIR checks the published claims
   (`HirCallSummaries`); HIR046 reads the callee's checked `NoPanic`; the forged
   MustDrop Take Panic-edge test is in `HirCallSummaryTests`.
   *MIR part, disposition (FN6, BORROW-QUALIFY-001 T5.4, ruling BP-R118, 16 October
   2026):* `MirCallContracts`' re-solve is accepted as the MIR verifier's
   independent reconstruction, with the [trusted-base inventory](../../compiler/trusted-base.md)
   as its record; its re-open trigger is a measured verify-cost share.
5. Keep DIAG-002's rule classification (`MirRejection`, `MirSourceRule`) with the
   moved borrow pass, and give `explain borrow` the pass's own witnesses. Today
   `MirAdmission.borrowConflictsWithWork` re-solves for explanations with its own
   materialization and passes `CanonicalDisjointFunctionId` to every function,
   while the verifier passes it only to the canonical disjoint functions, so
   `explain borrow` and `build` can report different SEM202 sets.

## Acceptance

- Every existing test passes.
- Hostile/forgery tests still reject: forged certificates must be caught by the
  certificate checker, so add forged-certificate tests.
- Compile-time reduction is measured on Rift/Weave and the S18 corpus.
- Paranoid mode runs in S3 and nightly.

## Documents and ledgers to update

`compiler/mir.md`, `compiler/borrow-solver.md`, `compiler/architecture.md`,
`status/compiler-architecture.json`.

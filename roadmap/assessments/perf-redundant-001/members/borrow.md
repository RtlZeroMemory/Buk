# PERF-REDUNDANT-001 member BORROW: completion matrix

Member BORROW of [PERF-REDUNDANT-001](../../../slices/PERF-REDUNDANT-001.md)
(task T1.8, plan [§10.2](../../../compiler-performance-plan.md#102-sprint-1-perf-redundant-001);
coordinator rulings R13, R15, R16 and R18 added T1.8c-hostile and the
T1.10-BORROW rows). Branch `slice/perf-redundant-001-borrow`, base `5ee3fece`.
Tier C; review surface: borrow analyses (memo exactness, charge replay,
diagnostic and witness identity).

Dispositions: `open`, `implemented-unverified`, `done`, `killed`,
`skipped-ruling`, `dependency(<member>)`, `out-of-scope(<reason>, <spec>)`.

mirWork is `pwsh ./tools/buk.ps1 numeric-policy -Strict -Output .buk/perf/np-<label>.json`
after `build` and `grants` at the named commit (the strict policy needs a fresh
grant after every compiler change). Baseline 9,655,514 at `5ee3fece`.

## Tasks

| Item | Disposition | Evidence | Notes |
| --- | --- | --- | --- |
| T1.8(a) `Relations.orderedLoans` becomes an array | implemented-unverified | `3989b79d`; mirWork 9,655,514 (= base); BorrowRelationTests, MirBorrowTests, NativeCollectionTests, BorrowStructureTests 268/268 (TRX `.buk/test-results/`, run of 2026-10-10) | same sorted order (`Set.toArray` of unique LoanIds), same `charge` calls; `Array.exists`/`Array.iter` replace the list walks |
| T1.8(b) `LiveLoans`/`ReservedChanges`/`ActiveChanges` become a lazy result the tests force | implemented-unverified | `3989b79d`; same runs | `RelationSolution.LoanStates: Lazy<RelationLoanStates>`; the lazy captures the solve's dictionaries, which nothing writes after the reservation loop; the two whole-solution equality assertions compare the forced solution |
| T1.8(c) Provenance runs only for bodies with `MirViewFromRaw`, `MirMutViewFromRaw`, `MirSpanFromRaw`, `MirMutableSpanFromRaw` | implemented-unverified | `4b80ef07`; mirWork 9,655,514; uncommitted shadow (full fixpoint beside every skipped body, `failwith` on a mismatch) over all Std qualifications (numeric policy, mirWork 9,655,514) and FfiTests, BorrowStructureTests, MirVerifierTests, corpus `borrow-fix-g5b`: 432/432, 0 mismatches; FactProducerGateTests + BorrowStructureTests 43/43 | `Provenance.verify` takes the body's `MirFacts` source observations; a body without blocks still runs the fixpoint; the structure test goes through `verify` and gains an instruction-level (`MirEvaluate`) form |
| T1.8c-hostile: forged case payload arity | out-of-scope(verifier ordering, PERF-VERIFY-001) | rulings R13, R16; local hostile probe (not committed, R16) | Forged input: `union Choice { Some(i32), None }`, a stored `Choice.Some(41)` rewritten to payload `[x; x]` at SemanticGeneric admission. Base `5ee3fece`: `ArgumentException` "The lists had different lengths" from `Provenance.collect` (Provenance.fs:436). After (c): without a raw reconstruction, from `BorrowIssue.heldTokenComponents` (BorrowIssue.fs:1472) via `MirBorrow.deriveBoundaryLoans` (MirFlowVerification.fs:1047, before `verifyValue` at :1420, whose MIR021 check would reject it); with one, still `Provenance.collect` (:436). Unchecked `List.zip` sites at `4b80ef07`: BorrowAccesses.fs:1115, BorrowArguments.fs:512, BorrowCalls.fs:84, BorrowCalls.fs:623, BorrowExports.fs:511, BorrowIssue.fs:1472, BorrowIssue.fs:2288, BorrowRecovery.fs:738, BorrowRecovery.fs:1181, BorrowRecovery.fs:1666, BorrowRecovery.fs:2508, MirBorrow.fs:149, MirBorrow.fs:165, MirBorrow.fs:205, Provenance.fs:436, MirFlowVerification.fs:1120. Owner fix: structural shape checks before every fact producer |
| T1.8(d) per-function memos: `tokenRetentions`, `viewedSteps`, `viewedAliases` by (repoints, place); `recursionCut` by place; the two unmemoized reaching variants | open | | |
| T1.8(e) `loanUses`: reachability before per-point places; issue-independent places once per function | open | | |
| T1.8(f) borrow-check reuse at Instantiated/Specialized | skipped-ruling | ruling §10.2, journal R6 | Sprint 3 deletes those certificates |
| T1.10a-BORROW: stack depth of affine evaluation independent of chain length (R15) | implemented-unverified | `17a07fbe`, `5b85c82c`; `BorrowRelationTests.affine evaluation resolves long initializer chains without recursion per local` 1/1 on a `Program.CommandStackBytes` thread (100,000-local chain, cycle and caller-cut values); BorrowRelationTests, MirBorrowTests, FactProducerGateTests 207/207. Failing before: the same 100,000-local walk through base `BorrowPlaces.affineValueFor` on a `CommandStackBytes` thread (detached worktree at `5ee3fece`, uncommitted probe) ends the test host: "Test host process crashed : Stack overflow", frames `BorrowPlaces.affineValueFor` / `affineValueFor@37` | `AffineScope.Resolution` (per body; `MirRelationInference` builds one per index closure); explicit-stack resolution, kept only for locals resolved without meeting a load in progress, so no caller can change the value; cycles keep the recursive walk. A base CLI build of the 4,000-statement chain dies earlier, in `HirOwnershipVerification.verifyCleanupStatementsWithFacts` (FRONT T1.10a) |
| T1.10c-BORROW: per-local affine work amortized; other superlinear borrow phases (R15) | open | | pricing at 250/500/900 statements against the base image |

## Integration-only work (R18)

The integration writer adds these corpus cases after FRONT, BORROW and MIRA
merge (they cannot pass on one member):

- `tests/corpus/run/pathology/chain-4000.buk` and `tests/corpus/run/pathology/chain-8000.buk`
  (expect exit 42), generated as:

  ```text
  // corpus: run
  // expect-exit: 42
  module Main;

  func Chain(): i32 {
      let v0: i32 = 0;
      let v1: i32 = v0 + 1;
      ... one line `let v{i}: i32 = v{i-1} + 1;` for i = 1 .. N-1 ...
      return v{N-1} - {N-1-42};
  }

  export func Main(): i32 { return Chain(); }
  ```

  For N = 4000 the return line is `return v3999 - 3957;`; for N = 8000,
  `return v7999 - 7957;`.

## Invariants

| Item | Disposition | Evidence | Notes |
| --- | --- | --- | --- |
| mirWork bit-exact (`numeric-policy -Strict` at parent and each task commit) | implemented-unverified | 9,655,514 at `5ee3fece`, `3989b79d`, `4b80ef07` | |
| Work counters deciding MIR061/BND001 replay identical charges | open | | (a) keeps every `charge`; (b) and (c) touch no counter |
| Identical diagnostics and witnesses (Relations error sort by text kept) | open | | |
| Identical outputs | open | | |

## Tests

| Item | Disposition | Evidence | Notes |
| --- | --- | --- | --- |
| `BorrowRelationTests` (reads switched to the lazy result) | open | | |
| `MirBorrowTests` | open | | |
| Borrow-matrix sample (`Category=BorrowMatrixSample`) | open | | |
| Corpus `fail/memory-safety`, `run/memory-safety` | open | | |
| Corpus `fail/borrow-*`, `run/borrow-*` | open | | |
| `FactProducerGateTests` (Borrow* size limits, Provenance ratchet) | open | | |

## Acceptance

| Item | Disposition | Evidence | Notes |
| --- | --- | --- | --- |
| 50k edit MIR chain (`sf-mir-codegen-ready` inclusive) falls >= 15% (A/B, N >= 5, indicative, shared machine) | open | | `scale` scripts from MEAS `5c8bc4cf`, uncommitted (R5') |
| KILL: no diagnostic, witness or work-limit outcome change | open | | |

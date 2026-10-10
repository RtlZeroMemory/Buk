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
| T1.8(a) `Relations.orderedLoans` becomes an array | done | `3989b79d`; mirWork 9,655,514 (= base); BorrowRelationTests, MirBorrowTests, NativeCollectionTests, BorrowStructureTests 268/268 (TRX `.buk/test-results/`, run of 2026-10-10) | same sorted order (`Set.toArray` of unique LoanIds), same `charge` calls; `Array.exists`/`Array.iter` replace the list walks |
| T1.8(b) `LiveLoans`/`ReservedChanges`/`ActiveChanges` become a lazy result the tests force | done | `3989b79d`; same runs | `RelationSolution.LoanStates: Lazy<RelationLoanStates>`; the lazy captures the solve's dictionaries, which nothing writes after the reservation loop; the two whole-solution equality assertions compare the forced solution |
| T1.8(c) Provenance runs only for bodies with `MirViewFromRaw`, `MirMutViewFromRaw`, `MirSpanFromRaw`, `MirMutableSpanFromRaw` | done | `4b80ef07`; mirWork 9,655,514; uncommitted shadow (full fixpoint beside every skipped body, `failwith` on a mismatch) over all Std qualifications (numeric policy, mirWork 9,655,514) and FfiTests, BorrowStructureTests, MirVerifierTests, corpus `borrow-fix-g5b`: 432/432, 0 mismatches; FactProducerGateTests + BorrowStructureTests 43/43 | `Provenance.verify` takes the body's `MirFacts` source observations; a body without blocks still runs the fixpoint; the structure test goes through `verify` and gains an instruction-level (`MirEvaluate`) form |
| T1.8c-hostile: forged case payload arity | out-of-scope(verifier ordering, PERF-VERIFY-001) | rulings R13, R16; local hostile probe (not committed, R16) | Forged input: `union Choice { Some(i32), None }`, a stored `Choice.Some(41)` rewritten to payload `[x; x]` at SemanticGeneric admission. Base `5ee3fece`: `ArgumentException` "The lists had different lengths" from `Provenance.collect` (Provenance.fs:436). After (c): without a raw reconstruction, from `BorrowIssue.heldTokenComponents` (BorrowIssue.fs:1472) via `MirBorrow.deriveBoundaryLoans` (MirFlowVerification.fs:1047, before `verifyValue` at :1420, whose MIR021 check would reject it); with one, still `Provenance.collect` (:436). Unchecked `List.zip` sites at `4b80ef07`: BorrowAccesses.fs:1115, BorrowArguments.fs:512, BorrowCalls.fs:84, BorrowCalls.fs:623, BorrowExports.fs:511, BorrowIssue.fs:1472, BorrowIssue.fs:2288, BorrowRecovery.fs:738, BorrowRecovery.fs:1181, BorrowRecovery.fs:1666, BorrowRecovery.fs:2508, MirBorrow.fs:149, MirBorrow.fs:165, MirBorrow.fs:205, Provenance.fs:436, MirFlowVerification.fs:1120. Owner fix: structural shape checks before every fact producer |
| T1.8(d) per-function memos: `tokenRetentions`, `viewedSteps`, `viewedAliases` by (repoints, place); `recursionCut` by place; the two unmemoized reaching variants | done | `2e6ee0e5`; mirWork 9,655,514; Borrow*/MirBorrow/FactProducerGate/BorrowStructure 222/222; corpus and matrix sample at `825fe83f` (Tests) | memos live in `BorrowViewDefinitions.Memo` (one per body's origin facts; `BorrowViewDefinitions.empty` became a function), `ForwardingContext.RecursionCuts`, and one `ReachingStores` memo keyed by (function, point, local, selection, follows moves, supplemental points); every memoized walk is pure in its key and charges no work |
| T1.8(e) `loanUses`: reachability before per-point places; issue-independent places once per function | done | `825fe83f`; mirWork 9,655,514; same test runs | the yielded (loan, point) pairs, their order and the `carrierReaches` calls are unchanged; each entry's value places are one lazy per entry |
| T1.8(f) borrow-check reuse at Instantiated/Specialized | skipped-ruling | ruling §10.2, journal R6 | Sprint 3 deletes those certificates |
| T1.10a-BORROW: stack depth of affine evaluation independent of chain length (R15) | done | `17a07fbe`, `5b85c82c`; `BorrowRelationTests.affine evaluation resolves long initializer chains without recursion per local` 1/1 on a `Program.CommandStackBytes` thread (100,000-local chain, cycle and caller-cut values); BorrowRelationTests, MirBorrowTests, FactProducerGateTests 207/207. Failing before: the same 100,000-local walk through base `BorrowPlaces.affineValueFor` on a `CommandStackBytes` thread (detached worktree at `5ee3fece`, uncommitted probe) ends the test host: "Test host process crashed : Stack overflow", frames `BorrowPlaces.affineValueFor` / `affineValueFor@37` | `AffineScope.Resolution` (per body; `MirRelationInference` builds one per index closure); explicit-stack resolution; since review r1 (R28 F1, F2) the per-body resolution assigns the load graph's strongly connected components and keeps a local's value only for loads that enter its component, so chains into cycles and long cycles are stack-safe too (rows below). A base CLI build of the 4,000-statement chain dies earlier, in `HirOwnershipVerification.verifyCleanupStatementsWithFacts` (FRONT T1.10a) |
| T1.10c-BORROW: per-local affine work amortized; other superlinear borrow phases (R15) | done (BORROW share); remainder out-of-scope(MirFlowVerification and MirLowering, FRONT T1.10a/c and PERF-VERIFY-001) | chain A/B, base image `5ee3fece` vs `825fe83f`, cold builds, 2 interleaved rounds, medians (ms), shared machine, both compilers rebuilt with `CommandStackBytes` raised to 256 MiB uncommitted (reverted before any commit and check; at 1.5 MiB both die in `MirLowering.lowerStatementSequence` from 900 statements): N=500 instantiate 1,132 → 950, codegen-ready inclusive 2,004 → 1,853; N=1000 3,893 → 2,316, 6,830 → 5,478; N=2000 15,149 → 7,878, 29,438 → 21,439; N=4000 66,197 → 26,187, 122,195 → 80,488 (wall 170.2 → 127.8 s). Growth exponent (1000 to 4000) of sf-mir-instantiate 2.04 → 1.75, of sf-mir-codegen-ready 2.08 → 1.94; sf-mir-lower (≈2.1) unchanged. A sampled trace of the 2,000 chain at `825fe83f` (`dotnet-trace`, thread time) puts the remaining work in `MirFlowVerification.verifyControlledExit@2519` (4.45% of all samples, ≈26% of busy samples), `unresolvedLocalOwner@1337`, `hasUnreclaimedStorage@2542` (F# Set remove/diff/add per point) and `MirLowering`; borrow-owned frames left: `BorrowRecovery.valueCompletions` 1.24%, `BorrowAffine.reachableAfter` 0.27% | the affine memo is T1.10a-BORROW's change; no further borrow-owned superlinear owner remains in the trace |

## Review r1 fixes (ruling R28)

Review `borrow-r1.md` of `059aad68` (F1 P2, F2–F5 P3). Commits `c73a892d` (F1, F2),
`76cea8f8` (F3, F5), `12b7306b` (F4). Evidence at `12b7306b`, run of 2026-10-10:
BorrowRelationTests, MirBorrowTests, BorrowStructureTests, FactProducerGateTests
225/225 (TRX `.buk/test-results/6bcc245d34054e77ae1dc6d47eb9361e/`);
`Category=BorrowMatrixSample` 4/4 (`bb0a80d7d5d441c0843a7d1ff587d08d`);
`Category=Corpus&(DisplayName~memory-safety|DisplayName~/borrow-)` 3,117/3,117
(`e9d3b851b4214a3d8c9e05f7b568cbde`); `numeric-policy -Strict` mirWork 9,655,514,
report `.buk/perf/np-g2-r1.json` equal to `np-base-5ee3fece.json` in every field but
timings and paths.

| Item | Disposition | Evidence | Notes |
| --- | --- | --- | --- |
| F1: affine memo keyed by local only, general `visiting` API | done | `c73a892d`; `shared affine resolutions match the base walk on random load graphs` (36,000 queries over 3,000 random 7-local graphs, values and own initializers interleaved on shared resolutions, against a copy of the base walk) and the cyclic assertions of `affine evaluation resolves long initializer chains without recursion per local`; mutation check (uncommitted, reverted): using a kept value inside its component fails both tests | API narrowed (R28 option a): `affineValueWith resolution value` (no load in progress) and `affineInitializerValue resolution local` (the settle walk's own initializer); `BorrowAffine.affineValueFor` and every caller lose `visiting`. Cycle argument in the `AffineResolution` comment: the loads in progress are a path of the load graph, and a load that enters a local's component from outside reaches no path local, so its value is path-independent; loads inside a component are re-evaluated per path, as in base. The vacuous caller-cut assertion is gone |
| F2: chain into a cycle recursed per local | done | `c73a892d`; on a `Program.CommandStackBytes` thread: 100,000-local chain into a self-cycle gives `AffineLocalPlusConstant(v0, 100000)` (and `None` for v0's own initializer), a 100,000-local ring gives the base cut values. Failing before: reviewer probe `chain-cycle.fsx` at `059aad68`, N=100,000, "Stack overflow" in `resolveDirect`/`evaluateWith` | Tarjan component assignment and evaluation both run on explicit stacks; a chain into a cycle resolves once per body; work inside a component stays path-dependent (exponential worst case as in base, only for forged MIR) |
| F3: view memo attached to `Views`, comments | done | `76cea8f8`; `view alias memo separates repoints and follows its origin facts` (an origin facts copy with other affine facts gets its own memo); mutation check: keying the memo by `Views` fails it | memo in a `ConditionalWeakTable` keyed by the `BorrowOriginFacts` value (BorrowIssue); `BorrowViewDefinitions.empty` is a value again; `RecursionCuts` comment names local types and boundary type facts |
| F4: maintainer headers | done | `12b7306b` | BorrowPlaces (affine evaluation, per-body resolution), Provenance (`verify`'s entry rule and why it is exact) |
| F5: key-separation tests | done | `76cea8f8`; `reaching store memo separates followed moves and supplemental points` (four keys at two points, both orders, repeated hits) and the view alias test (repoints true/false, both orders); mutation checks: dropping `followMoves`, `supplemental` or `repoints` from the key fails the matching test | |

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
| mirWork bit-exact (`numeric-policy -Strict` at parent and each task commit) | done | 9,655,514 at `5ee3fece` (base), `3989b79d`, `4b80ef07`, `2e6ee0e5` (includes `17a07fbe`, `5b85c82c`), `825fe83f`; every qualification's pass and diagnostics equal to base (reports `.buk/perf/np-*.json`) | |
| Work counters deciding MIR061/BND001 replay identical charges | done | code: (a) keeps every `charge`; (b)–(e) and T1.10a-BORROW memoize only walks that charge nothing (`Relations.solve` budget, `AccessPass.ReservationWork`, `OwnerPaths.Work` untouched; `reachableIn` calls unchanged); executed: corpus and matrix sample below, mirWork equal | |
| Identical diagnostics and witnesses (Relations error sort by text kept) | done | full corpus 4,734/4,734 (fail cases compare IDs and positions); BorrowRelationTests exact error/witness assertions; numeric-policy diagnostics equal | `finalErrors` sort and `nearestUse` untouched |
| Identical outputs | done | full corpus run cases (exit/stdout) 4,734/4,734; no lowering, MIR or codegen owner changed | verification-only changes |

## Tests

| Item | Disposition | Evidence | Notes |
| --- | --- | --- | --- |
| `BorrowRelationTests` (reads switched to the lazy result) | done | with MirBorrowTests, FactProducerGateTests, BorrowStructureTests: 222/222 at `825fe83f` | |
| `MirBorrowTests` | done | same run | |
| Borrow-matrix sample (`Category=BorrowMatrixSample`) | done | 4/4 at `825fe83f`, TRX `.buk/test-results/faa2140321284c6785631832d5d944d8/` | |
| Corpus `fail/memory-safety`, `run/memory-safety` | done | `Category=Corpus&(DisplayName~memory-safety\|DisplayName~/borrow-)` 3,117/3,117 at `825fe83f`, TRX `.buk/test-results/5a92d06f1b344d77b39d9e7e61236e7d/` | |
| Corpus `fail/borrow-*`, `run/borrow-*` | done | same run; full corpus `Category=Corpus` 4,734/4,734 at `825fe83f`, TRX `.buk/test-results/766b552d0e664f8bab845bb416e64b59/` | |
| `FactProducerGateTests` (Borrow* size limits, Provenance ratchet) | done | 222/222 run above | |

## Acceptance

| Item | Disposition | Evidence | Notes |
| --- | --- | --- | --- |
| 50k edit MIR chain (`sf-mir-codegen-ready` inclusive) falls >= 15% (A/B, N >= 5, indicative, shared machine) | not met (ruling R26: keep (a)–(e)) | `pwsh ./tools/buk.ps1 scale -Workloads scale -Sizes 50000 -Repeat 5 -SkipRust -SkipBsum -BaselineCompiler <base 5ee3fece bukc>` with MEAS `5c8bc4cf` scale scripts uncommitted (R5'), candidate `825fe83f`, `.buk/scale/t18-ab-50k/results.json`: edit wall 85.4 [78.4–92.2] vs 85.4 [76.3–96.2] s; `sf-mir-codegen-ready` inclusive 40.9 [38.8–43.9] vs 40.5 [35.6–45.1] s (−1%, within noise); primitive 37.9 vs 37.7, specialize 32.0 vs 31.1, instantiate 22.9 vs 22.9; cold the same. Output parity: objects and executables identical, `.bki` section contents identical across compilers and rounds | the machine was shared (base edit 85 s here against 67 s in the baseline assessment) |
| Carried finding → PERF-VERIFY-001 | out-of-scope(verify once, PERF-VERIFY-001) | baseline 50k edit trace (`F:/Buk/.buk/analysis/compiler-performance-2026-10-09/traces/50k/50k-edit.analysis.json`, inclusive samples): `MirFlowVerification.verifyFunction` 26.7%, of which `MirBorrow.deriveBoundaryLoans` 14.2% (`BorrowRecovery` 6.3%, `BorrowSolve.solveAccesses` 3.2%, `BorrowIssue.collectLoans` 2.7%), `MirFlowVerification.checkTerminator@2642` 5.2%, `verifyFunction$cont@3561` 2.9%; `MirFacts.createGraph` 5.7%; `MirSummaryScheduler.inferContract` / `MirRelationInference.inferRetentions` 6.8% (`partialRetentionFlows` 3.5%) | T1.8's cuts touch small slices of these owners. The measured lever for the MIR chain is verify once (VC1): it removes four of the five flow and borrow verifications per compile |
| KILL: no diagnostic, witness or work-limit outcome change | done (not triggered) | invariants and tests above | |

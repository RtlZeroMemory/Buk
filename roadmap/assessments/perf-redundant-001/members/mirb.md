# PERF-REDUNDANT-001 member MIRB: completion matrix

Member MIRB of [PERF-REDUNDANT-001](../../../slices/PERF-REDUNDANT-001.md):
T1.4 (linear reclaim insertion and defer expansion) and T1.6 (price a
residual-only second interface resolution), under the binding rulings of the
[plan §10.2](../../../compiler-performance-plan.md#102-sprint-1-perf-redundant-001).
Branch `slice/perf-redundant-001-mirb`, base `5ee3fece`. Percentages are of the
baseline mirWork 9,655,514.

Dispositions: `open`, `implemented-unverified`, `done`, `killed`,
`skipped-ruling`, `dependency(<member>)`, `out-of-scope(<reason>, <owner>)`.

## T1.4 Linear reclaim insertion and defer expansion

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| 4.1 | `addReclaims`: read set per instruction and terminator computed once (cached), liveness fixpoint over cached sets | implemented-unverified | `MirTransforms.scopeEndLiveness`: per block, instruction read sets and terminator reads built once (one unit per value node), gen/kill block transfer (live-in = gen ∪ (live-out − kill), equal to the backward fold by distributivity of `(L − d) ∪ r`); worklist fixpoint seeded in reverse block order, a block re-queued only when a successor's live-in changed (one unit per visit); least fixpoint from empty, so identical to the round-robin result | committed with the corpus/parity evidence of 4.4-4.8 |
| 4.2 | `reclaimedAtScopeEnd` answered from one backward sweep per block after convergence (no per-`StorageDead` re-fold) | implemented-unverified | the sweep records live-after for every `MirInstruction.storageEnd` position; both former call sites (forward availability and rewrite) read the table | |
| 4.3 | `expandDefers` priced separately (cleanup-stack worklist ~2857); changed only if a redundancy is shown | open | Pricing (uncommitted probe, worktree `perf-s1-mirb-exp` at `5ee3fece`, `numeric-policy -Strict`, distinct executed work, mirWork unchanged 9,655,514): Primitive 188,983 = addReclaims 126,800 + expandDefers 52,334 (of which `containsAwait` 15,705, 30%) + other 9,849. Every block is dequeued once by the worklist; the only repeated walk is `containsAwait` re-walking each rewritten value. Ceiling: 30% of the 4.6% gate share, about 1.4% | decision pending the T1.4 addReclaims delta |
| 4.4 | Invariant: identical Primitive MIR (StructuralFingerprint) on every corpus `run/` case (local experiment) | done | local capture Fact (uncommitted) over all 2180 `run/` cases, fingerprint of `CompilerSession.PrimitiveMir()`: parent (`5ee3fece`) vs T1.4 working tree: 2180 equal, 0 different, 0 errors (also shows the fingerprint is deterministic across processes) | |
| 4.5 | `PrimitiveParityTests.fs` (Slice=mir, Category) pins 50 representative `run/` cases against `tests/fixtures/perf-parity/t1-4.json` captured at the parent | done | `PrimitiveParityTests` (Slice=mir, Category=PerfParity), 50 rows: loops, break/continue, defer, async/await, scope ends, reclaim, recursive storage, callables, closures, box, failure, panic edges, packages (3 directory cases); 50/50 passed in run `1d4191da` (TRX `.buk/test-results/1d4191da737047a09654e6622af4e8f8/`) | affinity rule `^tests/Buk\.Tests/PrimitiveParityTests\.fs$` → Slice=mir |
| 4.6 | Suites: `MirVerifierTests`, `BorrowRelationTests`, `MirBorrowTests`, StorageReclaim/defer suites, `MirAsyncTests`, specialization suites | done | `test -Filter "Slice=mir|FullyQualifiedName~BorrowRelationTests|FullyQualifiedName~SummaryProductionTests|FullyQualifiedName~FactProducerGate|FullyQualifiedName~SpecializationTests|FullyQualifiedName~ResourceConstructionTests|FullyQualifiedName~SemanticFoundationOwnershipTests|FullyQualifiedName~OwnershipAgreementTests"`: 682 executed, 682 passed (MirVerifier 209, BorrowRelation 125, ResourceConstruction 68, MirBorrow 53, PrimitiveParity 50, SemanticFoundationOwnership 33, SummaryProduction 28, MirAsync 28, FactProducerGate 28, OwnershipAgreement 23, BorrowStructure 14, HirVerifier 12, Specialization 11) | the reclaim/defer suites live in MirVerifier, ResourceConstruction and SemanticFoundationOwnership |
| 4.7 | Corpus `run/` and `fail/memory-safety` | open | | |
| 4.8 | Byte parity: bsum, Rift, Weave, every Std `.bki` | done (dogfood); Std beyond the 9 linked packages open | `measure -Mode native -BuildOut` with the parent compiler (pristine detached `5ee3fece`) and the T1.4 compiler: bsum, Rift, Weave 20/20 files equal each (executable, root object, 9 Std objects, 9 Std `.bki`); `.bki` compared with the per-process signing envelope masked (R17: manifest `authority` row, `signature` row, and the manifest section hash) | raw `.ll` text also identical |
| 4.9 | Acceptance: mirWork falls >= 5% (parent vs task commit, numeric-policy -Strict) | done | parent `5ee3fece` 9,655,514 (`.buk/perf/np-parent.json`); T1.4 9,022,816 (`.buk/perf/np-t14b.json`), compliant: −632,698 = −6.55% | first variant (cached reads, round-robin fixpoint kept) gave 9,204,805 (−4.67%); the worklist fixpoint removes the confirming round |
| 4.10 | Acceptance (indicative, R4): Primitive exclusive time at 50k (`sf-mir-primitive`) falls >= 20%, A/B N>=5 | open | | shared machine |
| 4.11 | Capacity: tests pinning exact work counts updated with measured counts; no corpus outcome change | done (suites) | no pinned work count changed in the 682-row run; corpus outcome: see 4.7 | |
| 4.12 | Greenfield: no old route, counter or flag kept | done | the re-walking `reads`/`readBefore`/round-robin loop and the per-scope-end re-fold are deleted; FactProducerGate allowlist entry moved from `primitiveWithWork/addReclaims/reads` to `scopeEndLiveness/reads` (same delegating catch-all) | |

## T1.6 Price a residual-only second interface resolution

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| 6.1 | Pricing (uncommitted, detached worktree `perf-s1-mirb-exp`): on 100% of the local corpus, the second run's extra outputs are a subset of the residual selections | done | Probe at `5ee3fece` (uncommitted): `prepareSpecializationWithWork` ran a residual candidate beside the full second run and compared (functions, selections, constant failures). `pwsh ./tools/buk.ps1 test -Filter "Category=Corpus"` (4734 executed, 4734 passed): 2264 second runs, 2264 MATCH, 0 mismatch; 0 runs with selections new relative to the instantiated body; 121 runs with residual sites, 118 with changed functions, 66 with a changed terminator. Std (`numeric-policy -Strict`): 40 runs, 40 MATCH, 0 sites | the residual candidate rewrites only functions that hold a site, without type erasure, pack stripping or failure collapse, and runs the panic fixpoint and prune only after a terminator change |
| 6.2 | Idempotence: the second full run changes nothing beyond residual selections on every corpus input | done (pricing) | same run: in all 2264 + 40 runs every function without a site is returned unchanged by the full run, and in site functions the full run equals the site-only rewrite | the committed test still to come (6.5) |
| 6.3 | Ceiling: residual-only pass mirWork saving clears >= 5% | done | Std (numeric-policy, 40 executed second runs, distinct work): full second run 105,897 = setup 2,728 + walk 69,140 + panic fixpoint 7,460 + prune 26,569; no executed run has a residual site (0 site functions), every run MATCH (residual candidate = full run), 0 new selections, 0 changed functions. A one-unit-per-node read-only scan costs 32,337 (15,707 value nodes + 9,392 instructions + 6,315 blocks + 923 functions): ceiling 69.5% of the 9.3% share, about 6.5% of the gate. Corpus (distinct): full 1,493,049 vs residual candidate scan 361,162 + site rewrites 7,592 + panic/prune after terminator changes 32,774 + setup only in 121 site runs | ruling R12: one unit per value node, instruction, terminator, block and function scanned |
| 6.4 | Residual-only pass implemented (no reuse of the first run's selections) | open | | sceptic A |
| 6.5 | Committed test: 50 pinned cases, residual-only pass equals the second full run; idempotence test | open | | |
| 6.6 | Suites: `MirAsyncTests`, specialization suites; corpus `run/`; no fingerprint difference | open | | |
| 6.7 | Acceptance: mirWork falls >= 5% | open | | |

## Failed hypotheses and counterexamples

None yet.

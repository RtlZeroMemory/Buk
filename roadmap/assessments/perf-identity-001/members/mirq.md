# PERF-IDENTITY-001 member MIRQ: completion matrix

Member MIRQ (phase 2) of [PERF-IDENTITY-001](../../../slices/PERF-IDENTITY-001.md): T4.8 MIR
query families (with the CARRIED explain-borrow query), T4.11(b) stable-key certificates,
T4.11(e) shape pre-pass ordering. Branch `slice/perf-identity-001-mirq`, base `737476b3`
(PHASE1 MERGED; rebased onto the PHASE1 BASELINE commit at GO, R90). Tier C; review surface:
MIR query families, cutoffs and work replay. Binding: packet `mirq.md`, rulings R10, R11, R17,
R20, R30, R34, R52-R54, R57, R65, R73, R74, R76/R79 (QC1), R84; plan §4.3, §10.1.

Dispositions: `open`, `implemented-unverified`, `done`, `measured-short`, `killed`,
`skipped-ruling`, `dependency(<member>)`, `integration-only(<what>)`, `out-of-scope(<reason>, <spec>)`.

## Design note (Phase A, read only, at `737476b3`)

**Today.** MIR runs as five whole-program driver phases (`MirGeneric`, `InstantiateMir`, `SpecializeMir`, `PrimitiveMir`, `CodegenReadyMir`), keyed by the snapshot's `DriverKey`, so nothing crosses a request. The only MIR reuse is the session's candidate channel `DriverRoute.MirReuse` → `MirReuseFacts` (`LoweredBodies`, `BorrowCertificates`, `FlowCertificates`), validated by whole-environment equality over dense IDs (`LoweringEnvironment`, `BorrowEnvironment`, `FlowEnvironment`): any dense-ID shift anywhere misses everything (T4.11(b), AUDIT B6/B7), and a certificate hit skips `deriveBoundaryLoans` charges (R84).

**Families** (Internal driver queries on the executor the caller supplies, QC1; retained by FRONT2's per-workspace context, R30; key `<Family>:<package>/<FunctionKey digest>`, never a dense ID; all inner results fingerprinted by the DRIVER envelope):
1. `MirLowered(function)`: one HIR body → `MirFunction` + source points + its lowering segment. Input fingerprint = the body's HIR (dense, so it binds the snapshot's IDs) + the lowering environment slice. Replaces `LoweredBodies`.
2. `Contracts(scc)`: key = sorted member `FunctionKey`s. Inputs = members' `MirLowered` fingerprints, slots and conformances. Dependencies = SCC's `ContractReads`, lifted to (`FunctionKey` × product kind) → fingerprint. The kind comes from `functionLookup` (SCC review F6): `Contract` covers relations, access summary and signature; `Body` covers the whole row (Recovery 743/2548, closure callees). Product = members' relations and states + the component's charge segment. Its fingerprint is the ID-free contract digest (R20). So equal contracts give equal reads in callers: the cutoff.
3. `Verified(function)`: Production SemanticGeneric verification of one function (VC1). Inputs = the function's post-contract MIR, its contract states, the verification environment slice. Dependencies = the callee rows it read (certificate `Reads` today), by key × kind. Product = outcome (Ok, or the rejection by `FunctionKey` with function-local blocks/locals), borrow conflicts and relation explanations (for explain), and **the whole function segment's charges, `deriveBoundaryLoans` included**, replayed through `ReplayWorkOrRaise` (R84). It replaces both certificate kinds: `compatibleCertificates`, `compatibleFlow`, `MirReuseFacts`, `DriverRoute.MirReuse`, `lowerWithReuse*` and the `borrow-*`/`flow-*`/`lowering-*` reuse counters are deleted.
4. `Instances(package)`: the materialization worklist ordered by stable application keys, in the canonical request order (R16/R34, comparator case). It is package-granular because instantiation allocates dense IDs. Per-instance reuse is priced, not assumed.
5. `PhaseChain(function instance)`: specialize → primitive → codegen-ready as an ordered registry of `MirTransform { Name; Phase; PerFunction; Program; ParanoidVerify }` (R73a). A new pass is one registry entry; the driver's four `mirPhase` calls fold over the registry. Program-wide parts (`MirAsync.primitive`, residual interface selection, planned uses, storage owners) are `Program` products. Dependencies are generic (key × kind), so a later pass may read another function's body or optimized MIR (R73b).

**Exactness argument.** Keys are stable. Validity holds only when the input fingerprint and every recorded read fingerprint are equal, so a reused product is what recomputation in this snapshot returns. Dense IDs inside a product are valid because the fingerprint binds them. A dense-ID shift (R67 inserts) therefore misses: exact, less reuse. T4.11(b) asks for more: certificates must survive a shift, for example the bsum `TypeId` drift. Hence Q1. Families never nest by data-dependent recursion (R79): an iterative wave driver demands callee SCCs before callers, so every nested family demand is a leaf hit. Test: a chain of thousands of functions.

**Work.** Every family product carries its `MirWorkSegment` (owner `FunctionWork` switches from `FunctionId` to `FunctionKey`: the R52 INT swap, done here) and replays it on reuse (R11). Program-wide lazies forced inside a function segment (`BoundaryLoans`, `PlannedUses`, `StorageOwnerTypes`; MIRID F3) become `Program` products with their own segments. A function that forced one records it as a dependency. On replay, a lazy not yet charged in this request is charged before the function's own segment, so the total, `Key` and `Observed` equal fresh. Kernel composition: library segments read through the driver must sum to the library total (MIRID T4.5-W-sum). R74 clamp: dependency(FRONT2), one owner in `Query.fs`.

**T4.11(e).** Once `Verified(function)` splits per-function verification from the program checks, the shape pre-pass (`MirValueVerification.verifyShapes`) runs per function before `verifyRefinement`. Materialized applications are shape-checked where they are produced. Only forged-input precedence changes, with hostile cases for each order.

**Explain borrow (R17).** `bukc explain borrow` demands `Verified(function)` for every function of the last build's snapshot on the same retained executor (the host after a build: zero recompute) and renders through one owner (`BorrowDiagnostics` explanation + `SemanticOperations` text). `CompilerSession.BorrowDiagnostics`'s second `boundaryConflicts` run is deleted. Labels use function keys or source names, never dense numbers (AUDIT F4/F5, DIAG R68 follow-up). Precondition: build and explain share one executor and family keys (Q3).

**Counters (R10).** `functions-lowered`, `contracts-inferred` (components), `functions-verified` (the acceptance counter), `instances-materialized`. They are deterministic request statistics, not charges.

**Tests** (new `MirQueryFamilyTests.fs`, `Slice=mir`, affinity rule):
- a contract-changing private edit re-verifies the callers; an equal-contract body edit verifies one function;
- a shifted-ID edit gives an exact miss or hit (Q1);
- R84: edited-fresh = edited-reused mir-work (`use` cleanup; a generic with defer/cleanup). It fails at the base;
- lazies charged once fresh and reused;
- a capacity crossing near `MaxMirWork`, fresh = reused;
- the R79 deep chain;
- `Instances` order (R34);
- registry: one test pass registered with its Paranoid hook;
- T4.11(e) hostile precedence;
- explain after build: zero recomputes, labels with no dense numbers.

Comparator scripts (AUDIT API) with reuse on: body edit, contract edit, generic body edit, revert, and the bsum aggregate-work case (B6a, R65: a build-entry test seam setting the existing `BoundAggregateWork` flag).

**Pricing.** At GO, before code, using uncommitted instrumentation:
- the hit rate of dense-bound fingerprints on the bsum private edit and the comparator scripts (does T4.11(b)'s drift still occur after T4.10/R67?);
- the per-phase MIR share of the 50k edit;
- the transform share that is per-function.

**KILL.** Two failed approaches to exact replay of a family → module-granular MIR reuse (one product per module for that family), reported with data. A KILL in one family never stops the others.

## Rows

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| P.1 | Price: MIR share of the 50k private edit by phase; per-function share of transforms | done | `737476b3` + uncommitted Stopwatch marks (`.buk/mirq-price/pricing-instrumentation.patch`, reverted). `bukc-host measure native` one-shot, private cache, three distinct leaf edits of `m0100` (exclusive spans, medians of 3): sum 32.7 s; llvm-emit 10.85 s (33.2%), `sf-mir-instantiate` 8.61 s (26.3%), `sf-bind` 4.52 s, `sf-mir-lower` 3.19 s (9.8%), `sf-mir-primitive` 1.12 s, `sf-hir-verify` 1.02 s, `sf-mir-specialize` 0.55 s, `sf-mir-codegen-ready` 0.38 s. Inside `sf-mir-instantiate`: SemanticGeneric verification 7.96/8.49/8.46 s, the instantiate transform 1.15/1.01/1.12 s. MIR total ≈ 13.9 s (42%), of which verification ≈ 8.4 s | indicative (R13), loaded shared machine. Lever order: `Verified(function)` ≫ `MirLowered`+`Contracts` (3.2 s) > transforms (≈ 3.2 s together) |
| P.2 | Price: fingerprint hit rate across bsum private edit and comparator scripts (T4.11(b) drift after T4.10/R67) | done | Same instrumentation: per function, dense structural fingerprints of the lowering input (HIR body, lowering environment), the lowered `MirFunction`, the SemanticGeneric verification input (function, `FlowEnvironment`, borrow environment), per-field hashes. **50k leaf edit** (`35`→`36`): lowering inputs 5,046/5,047 equal, environment 5,047/5,047; verification inputs 5,398/5,399 equal, flow and borrow environments equal: dense-bound keys hit everything but the edited function. **bsum private edit** (scale's `BytesHeading` `"bytes"`→`"octets"`): lowering HIR 63/82 equal (the 19 misses are the `Output` bodies after the edit: absolute ranges shift), lowered MIR 80/82; verification functions 87/125 equal: 36 imported Std instances and members verified in the root changed `FunctionId`, `BodyId`, parameter/result/failure `TypeId`s and blocks (a dense-ID shift: the longer text constant interns an earlier entry, R67), 2 are the real edits; the root `FlowEnvironment` differs in `FunctionApplications`/`RawFunctionApplications` (IDs and `InstantiationOrigin` ranges), so whole-environment keys hit 0/125. Comparator scripts not run: AUDIT's `InsertBeforeFirstDeclaration` shifts ranges and dense IDs by construction | Q1 outcome (R92): ID and range shifts break hits on bsum, so the translation design applies: dense-ID → stable-key maps, a total MIR identity rewriter, per-function environment slices, ranges relative to the declaration |
| F.1 | `MirLowered(function)` family; `LoweredBodies` candidate channel deleted | open | | |
| F.2 | `Contracts(scc)` from `ContractReads` with product kind (SCC F6) and equal-contract cutoff | open | | R20 |
| F.3 | `Verified(function)` replacing borrow and flow certificates; R84 full-segment replay | done | `27b7f286` (rebased on PHASE1 BASELINE `11252dda`): key `Verified:<package>/<FunctionKey digest>@<input hash>#<occurrence>` (R93 package segment; `body.IdentityPackage`). TRX `.buk/test-results/9ded3855520b49588d22e792811d4d0d`: 7,718/7,718 (Corpus, BorrowMatrixSample, MirVerifierTests, Hostile, Native, PerfParity, `Slice=architecture`, FactProducerGate, MirFamily, QueryTests, FfiTests, MirWorkTests, AwaitFactTests, IncrementalParity, BorrowRelationTests, CompilerCliTests, ContractSchedule, SummaryProduction). Deleted as before (certificates, FlowReuse, counters) | dense-bound keys (R94 a): a shift misses |
| F.4 | `Instances(package)` worklist over stable application keys, R16/R34 order | open | | |
| F.5 | `PhaseChain` as registered transforms with Paranoid hooks (R73a); generic deps (R73b) | open | | |
| F.6 | Families iterative, no data-dependent nesting (R79); deep-chain test | open | | |
| F.7 | `FunctionWork` owner by `FunctionKey` (R52 INT swap) | done | `27b7f286` (rebased on PHASE1 BASELINE `11252dda`); TRX `.buk/test-results/9ded3855520b49588d22e792811d4d0d`: 7,718/7,718 (Corpus, BorrowMatrixSample, MirVerifierTests, Hostile, Native, PerfParity, `Slice=architecture`, FactProducerGate, MirFamily, QueryTests, FfiTests, MirWorkTests, AwaitFactTests, IncrementalParity, BorrowRelationTests, CompilerCliTests, ContractSchedule, SummaryProduction) | |
| W.1 | R11: reused products replay their traces; fresh mirWork unchanged (5,344,379) | done | numeric-policy -Strict at `27b7f286` (rebased on PHASE1 BASELINE `11252dda`): mirWork 5,344,379 (= base), distinct 1,019,595 (`.buk/perf/np-mirq-s1.json`). First run failed `numeric-policy mir-work attribution replayed other than its retained shares` (Kernel replay 143,497 vs shares 143,207): a product demanded twice in one request (one library, two targets) charged once by the executor's per-request trace dedup but was recorded twice in the library receipt. Fix: `QueryExecutor.Occurrence`, products keyed per request occurrence (each demand charges as a fresh compute) | numeric-policy |
| W.2 | R84 regression: edited-fresh = edited-reused mir-work (`use` cleanup, generic defer/cleanup) | done | MirFamily `an edited program reused charges exactly what its clean compile charges` (use-cleanup, generic-defer) and `a function that touches the shared substitution catalog is transient and charges once`: reused work map = clean work map; 9/9 MirFamily in the TRX above | fails at base |
| W.3 | MIRID F3: program-wide lazies as `Program` segments, charged once fresh and reused | done | numeric-policy unchanged (5,344,379) with the fixed point at `27b7f286` (rebased on PHASE1 BASELINE `11252dda`) | numeric-policy must stay 5,344,379 (a package that never forced them would move) |
| W.4 | B6a/R65: comparator case in aggregate-work mode (mir-work, verify-work parity per step) | done | `WorkMeasure` (Unmeasured | Measured | Aggregate) replaces the measure flag of `NativeBuild.buildWithSessionMeasured`; Aggregate sets `BoundAggregateWork` (R92 Q4). `IncrementalParity.runAggregate` (observeWith/runWithMeasure, AUDIT file, minimal). Case `an aggregate-mode edit script charges every step's mir-work exactly as a clean build` (argument edit, body edit, revert; mir-work > 0 each step): pass. On this branch the retained context still builds on a fresh executor per request (FRONT2's retained executor arrives at INT), so the case gains its reuse bite at integration | |
| W.5 | Std.Kernel composition: library segments sum to the library total | open | | MIRID T4.5-W-sum |
| W.6 | R74 replay clamp | dependency(FRONT2) | R93: identical limits only (FRONT2's `WorkspaceKey`) | |
| Q.1 | R95 transient results: `QueryTransience` (Refuse, Propagate, Scope), `MarkTransient`, `EvaluateOrRaise` in `Query.fs`; the driver's `InstantiateMir` declares `Scope`; any shared-catalog touch, rejection or uncovered read makes a Verified compute transient | done | QueryTests transient pair + MirFamily transient test (diagnosed: `genericDefer` makes no substitution request at SemanticGeneric, only interface calls on type parameters do; source replaced by `useCleanup`, assertion kept); TRX `.buk/test-results/9ded3855520b49588d22e792811d4d0d`: 7,718/7,718 (Corpus, BorrowMatrixSample, MirVerifierTests, Hostile, Native, PerfParity, `Slice=architecture`, FactProducerGate, MirFamily, QueryTests, FfiTests, MirWorkTests, AwaitFactTests, IncrementalParity, BorrowRelationTests, CompilerCliTests, ContractSchedule, SummaryProduction) | carried end state: substitution interning as a content-keyed family (R95 e), priced in stage 2 |
| Q.2 | R97 candidates demand through the parent's workspace executor | integration-only(INT wires (b) on the combined tree; restores the candidate-hit assertions) | interim (a): candidates verify fresh; QueryTests and CompilerCliTests keep identical-output and identical-work assertions, the `instantiated-generic-borrow/flow-hits` assertions are removed | R97 |
| B.1 | T4.11(b): certificate keys by stable identities; old keys deleted (greenfield) | open | | AUDIT B6, B7 |
| B.2 | I2 `BorrowIssue` `ConditionalWeakTable` confirmed request-scoped (R30) | open | | |
| E.1 | T4.11(e): shape pre-pass ahead of P6 refinement; hostile precedence tests | open | | |
| X.1 | CARRIED explain-borrow as a query over `Verified(function)`; one rendering owner; no recompile after build | open | | R17 |
| X.2 | Explain labels by function key or name, no dense numbers (AUDIT F4/F5) | open | | |
| C.1 | Counters `functions-verified` (and family siblings), deterministic, exposed to tests | open | | R10 |
| A.1 | Acceptance: 50k private edit through the host re-verifies only the edited module's functions and changed-contract callers | open | | R13 `-ViaHost` |
| A.2 | Contract-changing edit propagates; equal-contract private body edit does not | open | | |
| A.3 | Contracts identical (comparator, SCC contract digest t4-11a) | open | | |
| I.1 | Diagnostics, `.bki`, objects, exit codes unchanged; full-diagnostics comparison vs parent | open | | |
| T.1 | Indicative host A/B (R13) | open | | |
| K.1 | KILL: two failed approaches → module-granular MIR reuse | open | | |
| R.1 | READY evidence: comparator with reuse, counters, corpus, BorrowMatrixSample, MIR verifier, hostile, native, PerfParity, `Slice=architecture`, FactProducerGate, numeric-policy, explain tests, `check` | open | | |

# PERF-REDUNDANT-001 integration record

Integration branch `slice/perf-redundant-001` (worktree
`perf-redundant-001`), base `origin/main` `5ee3fece`, for Sprint 1 of the
[compiler performance plan](../../compiler-performance-plan.md)
([spec](../../slices/PERF-REDUNDANT-001.md)). Members are merged `--no-ff` in the
order the coordinator orders, each at its CLEARED head, per
[orchestration](../../../development/orchestration.md) §2 phase 3. This record
holds every merge, conflict decision and post-merge selection; member evidence
lives in the [member matrices](members/).

## Merges

| # | Member | Member head (CLEARED tree) | Merge commit | Conflicts | Post-merge selections |
| --- | --- | --- | --- | --- | --- |
| 1 | FRONT (T1.7, T1.9, T1.10(a)(c)) | `af7db346` (tree `46a463f0`) | `4cf46a02` | none (first merge onto the base; merge tree equals the cleared tree `46a463f0`) | see [FRONT merge](#1-front) |
| 2 | BORROW (T1.8(a)-(e), T1.10a-BORROW, T1.10c-BORROW, R28 fixes) | `1cd7f8d9` (tree `23d07d52`) | `f15488b8` | none (no file shared with FRONT) | see [BORROW merge](#2-borrow) |
| 3 | MIRA (T1.2, T1.3, T1.5, T1.10c-MIRA-flow, T1.10c-MIRA-instantiate, r1 fixes) | `c0cde872` (tree `6562d3a4`) | `91759cfb` | none textual; one semantic (FRONT T1.7 x base FB4 test pin; fixed in `e3e42934`, R30) | see [MIRA merge](#3-mira) |
| 4 | NATIVE (T1.10(b) RA1, T1.11, T1.12 LK1/LK1a, T1.13, r1 fixes) | `d7df5442` (tree `7ca87068`) | `7492cb57` | none textual; golden composition (RA1 x FB4-OBJ) and one payload hash, `5e25ca70`; LK1a wording `de135d86` | see [NATIVE merge](#4-native) |
| 5 | MEAS (T1.1, T1.14(a)(c), T1.15, HS5, R31 fixes) | `e4d32dbe` (tree `4c137b65`) | `504642d7` | none textual | see [MEAS merge](#5-meas) |
| 6 | MIRB (T1.4, T1.6, r1 fixes) | `b9622ad4` (tree `d15f7fe5`) | `bcb44014` | `test-affinity.json`, `Buk.Tests.fsproj` (additive, all rows kept) | see [MIRB merge](#6-mirb) |

## 1. FRONT

- Merge `4cf46a02` = `5ee3fece` + `af7db346`; textual conflicts: none. The
  merge tree is byte-identical to the reviewed tree (`git rev-parse HEAD^{tree}`
  = `46a463f06e1a51db4b4ef53842e1f5f3f601697b`), so no semantic reconciliation
  was needed at this point.
- Shared files FRONT touched that later members may also touch:
  `tests/Buk.Tests/Buk.Tests.fsproj` (`InterfaceRequestTests.fs` after
  `CapsuleDispatchTests.fs`), `development/test-affinity.json`
  (`InterfaceRequestTests` -> `Slice=projection`), `development/decision-log.md`
  (row FB4-OBJ), `src/Buk.Mir/MirLowering.fs` (FRONT owns it per R15).
- Carried to later merges:
  - NATIVE: `tests/fixtures/perf-parity/t1-11.json` entries for
    `Buk.Std.Memory.obj` take FRONT's FB4-OBJ delta (R27'); compose with the
    RA1 delta `t1-10b.json`; verify by test, never re-capture.
  - NATIVE: keep one `payloadHash` helper (`InterfaceRequestParity` in
    `InterfaceRequestTests.fs` duplicates `NativeOutputParity`).
- Build on the merge: `pwsh ./tools/buk.ps1 build` full Release rebuild,
  exit 0 (132 s). `grants`: PASS (strict numeric policy over lib, 39 sources,
  0 violations, compliant after 1 grant pass).
- Focused selections (FRONT's test entry points; no other member merged yet):
  - `FullyQualifiedName~HirVerifierTests|FullyQualifiedName~InterfaceRequestTests|Slice=semantics|Slice=syntax`:
    1760/1760 passed, 0 skipped (TRX
    `.buk/test-results/80b2833bf7554af391b698fecf7c3b08`; HirVerifierTests 17
    rows, InterfaceRequestTests 4 rows, all of each file's facts).
  - `Category=Corpus&(DisplayName~straight-line|DisplayName~method-generic-slot)`:
    2/2 passed (TRX `.buk/test-results/24cd5d621c654f4183ad818154a17770`:
    `run/statements/straight-line-8000.buk`,
    `run/interfaces/method-generic-slot-post-pass-selection.buk`).

## 2. BORROW

- Merge `f15488b8` = `ad298fd9` + `1cd7f8d9`; textual conflicts: none.
  FRONT and BORROW change disjoint files (FRONT: binder, HIR verifiers,
  `MirLowering`, lexer; BORROW: `Borrow*`, `Provenance`, `Relations`, one call
  site each in `MirFlowVerification`, `MirRelationInference`,
  `MirSummaryScheduler`). No fsproj, architecture ledger, affinity or
  FactProducerGate allowlist edits by BORROW.
- Mechanism interaction: FRONT makes HIR verification and MIR lowering
  constant-stack; BORROW makes affine evaluation (`BorrowPlaces`) constant-stack.
  Both are needed for chained long functions (R18), checked below.
- Build: changed projects (`Buk.Tests.fsproj` and references), exit 0.
  `grants`: PASS (numeric policy compliant, 0 violations).
- Focused selections:
  - `FullyQualifiedName~BorrowRelationTests|FullyQualifiedName~MirBorrowTests|FullyQualifiedName~BorrowStructureTests|FullyQualifiedName~FactProducerGateTests|FullyQualifiedName~HirVerifierTests`:
    242/242 (TRX `.buk/test-results/0cef2425c8a14e7c90dd53c78931cad8`).
  - `Category=BorrowMatrixSample`: 4/4 shards (TRX
    `.buk/test-results/be58e48ed757462587582d953e6a5930`, 7 min 36 s).
  - `Category=Corpus&(DisplayName~/borrow-|DisplayName~/memory-safety|DisplayName~straight-line)`:
    3118/3118 (TRX `.buk/test-results/c4d0c6febc42469597102c07a9ebe737`; the
    3,117 borrow/memory-safety rows of BORROW's member run plus
    `straight-line-8000`).
- Chained long functions on the FRONT+BORROW tree (R18; MIRA's flow fix not yet
  merged; times informative, shared machine, `DOTNET_PROCESSOR_COUNT=2`). Sources
  generated exactly as BORROW's matrix specifies (chain) and FRONT's pricing
  input (independent), built in a scratch directory with this tree's
  `bukc build <buk.toml> --out <dir> --report <json>` (default CLI, 1.5 MB
  command stack), then executed:

  | Case | Build | Exit | Wall | Managed alloc | Top exclusive phases (ms) |
  | --- | --- | ---: | ---: | ---: | --- |
  | chain 4,000 | ok | 42 | 85.0 s | 56.6 GB | instantiate 29,065; codegen-ready 22,493; primitive 22,464; specialize 6,952; mir-lower 1,453 |
  | independent 4,000 | ok | 42 | 3.7 s | 1.5 GB | instantiate 1,027; mir-lower 448; bind 306; primitive 237 |
  | chain 8,000 | ok | 42 | 354.7 s | 231.7 GB | instantiate 110,427; primitive 106,717; codegen-ready 101,608; specialize 29,668; mir-lower 2,564 |

  No stack overflow in either shape (base: chained 4,000 overflows in
  HirOwnershipVerification / MirLowering / BorrowPlaces). The chained shape is
  still quadratic in the MIR verification phases (4,000 -> 8,000: ~4x), which
  MIRA's flow fix addresses; the cases are not committed until MIRA is merged.

## 3. MIRA

- Merge `91759cfb` = `77bfadc6` + `c0cde872`; textual conflicts: none.
- Shared files reconciled at their owners (all merged without textual
  conflict; checked by reading both sides):
  - `MirSummaryScheduler.fs`: BORROW's `callOrigins` affine record (new
    `Resolution` field) and MIRA's T1.2 classification / T1.3 callback edit
    disjoint hunks; MIRA's `closureCaptureParameters ignore (fun _ _ -> ())`
    signature reaches every call site, including the two in BORROW's
    `BorrowRelationTests` (lines BORROW only moved).
  - `MirFlowVerification.fs`: BORROW's one call site (`Provenance.verify` with
    `SourceObservations` from `StructureFor`) and MIRA's candidate sets and
    T1.10c-MIRA-flow index; `MirFacts.SourceObservations` is unchanged by MIRA.
  - `development/test-affinity.json`: FRONT's `InterfaceRequestTests` ->
    `Slice=projection` and MIRA's `MaterializationParityTests` -> `Slice=mir`
    both kept.
  - `tests/Buk.Tests/Buk.Tests.fsproj`: both new test files kept in place.
  - `FactProducerGateAllowlist.fs`: MIRA's removal of `declaredLater` only;
    BORROW and FRONT did not edit it.
- Build: full Release rebuild, exit 0 (90 s). `grants`: PASS.
- Focused selections:
  - `FullyQualifiedName~MirVerifierTests|FullyQualifiedName~SummaryProductionTests|FullyQualifiedName~MaterializationParityTests|FullyQualifiedName~MirBorrowTests|FullyQualifiedName~BorrowRelationTests|FullyQualifiedName~FactProducerGateTests`:
    454/455 (TRX `.buk/test-results/2fbca26a68c24cee9b146cc00d767755`). The
    failure is a FRONT x base interaction, see below.
  - `Category=Corpus&(DisplayName~/borrow-|DisplayName~/memory-safety|DisplayName~straight-line)`:
    3118/3118.
- Semantic interaction found: `MirVerifierTests` "reachable materialization is
  the needed subset of every application" (base commit `d3d2403e`, FB4)
  asserts `every.Length > reachable.Length` because the binder's eager
  candidate requests for `A.Put`/`B.Put` at `Use`'s own `W` are not targeted.
  FRONT T1.7 removes exactly those requests (FRONT's own requested-set test
  shows them gone), so `every` = `reachable` for this program; the subset,
  order and block-count equalities still pass. Neither member caught it: FRONT
  ran `Slice=mir` only before T1.7. Resolution (ruling R30): a bounded search
  for programs where `ReachableApplications` still excludes an application
  after T1.7, by an uncommitted probe that ran the test's materialization
  comparison over every single-module `tests/corpus/run` case containing `[`.
  14 cases still give a strict subset, all of one class: interface default
  members (or generic-head defaults) in a generic-head conformance
  `conform[T] X[T] to I`, whose application at the conformance's own parameter
  no body targets (for example `members-generic-head-default-method.buk`
  every=2 reachable=1; `generics/default-generic-conformance-specialization.buk`
  every=10 reachable=6; five `borrow-fix-g2b1` generic-next cases). The test now
  uses the smallest of them (`members-generic-head-default-method`, inlined),
  keeps the subset, order and block-count properties and the strict
  `every.Length > reachable.Length`, and adds that every excluded function is a
  non-concrete application. The selection therefore still filters; no
  PERF-VERIFY-001 item is needed (R30 (2) not triggered). Fix commit `e3e42934`;
  rerun of the same selection: 455/455 (TRX
  `.buk/test-results/0a03cd5ad8ab48e6972ec4cf9a77c26a`).
- mirWork (`numeric-policy -Strict -Output .buk/perf/np-int-front-borrow-mira.json`):
  **8,184,969**. Member deltas from 9,655,514: FRONT −64,512 (T1.7), BORROW 0,
  MIRA −1,406,411; additive expectation 8,184,591. The combined cut is 378
  units smaller than the sum: MIRA's per-application cuts (T1.2, T1.3, T1.5)
  also applied to the eager applications that FRONT T1.7 removes, so that
  share cannot be counted twice. The base reports carry no per-package table,
  so the split is attributed after MEAS's table (T1.1) merges.
- Chained long functions on the FRONT+BORROW+MIRA tree (same sources and
  command; MIRB's T1.4 not merged; times informative):

  | Case | Build | Exit | Wall | Managed alloc | Top exclusive phases (ms) |
  | --- | --- | ---: | ---: | ---: | --- |
  | chain 4,000 | ok | 42 | 23.0 s | 8.2 GB | instantiate 16,040; primitive 1,302; mir-lower 1,247; llvm-emit 916 |
  | independent 4,000 | ok | 42 | 4.5 s | 1.5 GB | instantiate 1,234; bind 462; mir-lower 444 |
  | chain 8,000 | ok | 42 | 66.1 s | 24.2 GB | instantiate 54,216; primitive 2,612; mir-lower 2,449; bind 1,495 |

  For the plain chained shape, MIRA's flow fix removes the
  codegen-ready/primitive/specialize quadratics (chain 8,000: 354.7 s -> 66.1 s);
  a chained generic function with `use`, defers and panic-edged interface calls
  still grows about 5x per doubling in instantiate, primitive and specialize
  (final review ADV-1 F1; carried to PERF-VERIFY-001 T3.12). `sf-mir-instantiate` stays superlinear in
  the chained shape (16.0 s -> 54.2 s per doubling, exponent ~1.76); it is the
  remaining obstacle to the 3 s pathology gate.

## Chained-8000 `sf-mir-instantiate` attribution (FRONT+BORROW+MIRA tree)

One bounded trace (coordinator order after R32): this tree's `bukc build` of the
chain-8000 package, cold private cache, `dotnet-trace collect --profile
dotnet-sampled-thread-time --clrevents gc+jit+loader`, analysed with the
baseline's `traceanalyze` (local analysis tool of
`.buk/analysis/compiler-performance-2026-10-09/tools/`). Build 69.3 s under the
tracer, 33,113 busy samples, 24.4 GB allocated, 379 GCs (3.76 s pause).

| Inclusive share of busy samples | Owner |
| ---: | --- |
| 85.3% | `MirAdmission.instantiateWithWork` -> `MirVerification.verifyUncheckedWithStructures` -> `MirFlowVerification.verifyFunction` (the post-instantiation verification, not the transform) |
| 80.8% | `MirBorrow.deriveBoundaryLoans` (inside flow verification) |
| 66.6% | `BorrowRecovery.valueCompletions` closure (`@533`, per `PointId`); 15.3% exclusive in the closure itself, the rest in its F# `Map.tryFind`, generic comparison and type-cast helpers (15.4% `MapTree.tryGetValue`, 18.8% `CastHelpers`, 15.6% generic compare, exclusive leaves) |
| 23.1% | `BorrowIssue.collectLoans` -> `callRetentions` -> `issueCallbackStoredViews` -> `BorrowForwarding.forwardLoans` / `propagateCarriers` / `invokedCaptureStores` |
| 11.7% | `BorrowAffine.affineScope` (`settle`, `stale`, `reachableAfter`; `reachableAfter` 2.9% exclusive) |
| 4.1% | `primitiveWithWork` (`MirTransforms.addReclaims` 2.8%; MIRB T1.4 owns it) |
| 2.5% | `inferContract` / `inferRetentions` |

Reading: after MIRA's flow fix, the chained shape's remaining superlinear work
is the borrow recovery's per-point value completions (`valueCompletions`,
which BORROW's T1.10c-BORROW pricing saw at 1.24% at N=2,000) and, second, the
affine scope's reachability. Both are BORROW-owned mechanisms (R15); ruling
R33 carries them to PERF-VERIFY-001 as task T3.12 (dense state and indexed
lookups), with the full-tree numbers of section 6 as the starting point.

## Long-function corpus cases (integration item 3, ruling R32)

- Committed: `tests/corpus/run/statements/chain-1000.buk` (1,000 chained
  `let v{i}: i32 = v{i-1} + 1;`, returns `v999 - 957`, exit 42) beside FRONT's
  independent `straight-line-8000.buk`. Failing before: the base compiler
  overflows the 1.5 MB CLI command stack in `MirLowering` for chained 500 and
  1,000 (FRONT matrix row 10a.1). On this tree:
  `Category=Corpus&(DisplayName~statements/chain-1000|DisplayName~straight-line)`
  2/2 (TRX `.buk/test-results/4079421ab71547cbac9cee7b02fb767b`, 6.3 s and
  6.4 s in-process).
- A chained 4,000 case is added only if it compiles in at most 5 s on the
  final tree (after MIRB); at FRONT+BORROW+MIRA it takes 23.0 s. Longer chains
  stay covered by BORROW's 100,000-local chain/ring unit regressions and
  FRONT's HIR/MIR command-stack tests, and by the gate's pathology workload.

## 4. NATIVE

- Merge `7492cb57` = `b671647d` + `d7df5442`; textual conflicts: none
  (`decision-log.md` LK1/LK1a/RA1 rows beside FB4-OBJ; affinity and fsproj
  rows of all members kept).
- Build: full Release rebuild, exit 0 (101 s); `grants`: PASS.
- Golden composition (the two decided object deltas meet here). Before
  composition, 3 of 28 parity rows failed, exactly where they had to:
  - NATIVE's chain (`t1-11`, `t1-10b`) on the two corpus cases that load
    `Buk.Std.Memory`: `Buk.Std.Memory.obj` became T1.7's accepted hash
    `7ab5b103` (its `#parent` `745f5bc3` = the chain's value), and the two
    executables linking it changed;
  - FRONT's `t1-7` all-Std test: `Buk.Std.Kernel.obj`, `Buk.Std.Sys.Console.obj`
    and `Buk.Std.Sys.Files.obj` became exactly the RA1 hashes `t1-10b` gives
    the same objects with the same `t1-11` parent hash.
  No other key moved (comparison of a scratch `BUK_PARITY_CAPTURE` run against
  the composed expectation: 0 mismatches).
- Resolution `5e25ca70`:
  - `tests/fixtures/perf-parity/int-t1-7-over-t1-11.json` (FB4-OBJ over the
    T1.11 chain) and `int-t1-10b-over-t1-7.json` (RA1 over T1.7's Std golden),
    each with a `#decided-delta` note. The object values are derived from the
    member goldens; the two executable values are the combined tree's (an
    executable links the case's objects, every one of which equals the composed
    expectation, so its only changed input is `Buk.Std.Memory.obj`).
  - New test `NativeOutputParityTests` "integration deltas are exactly the
    decided RA1 and FB4-OBJ deltas": recomputes both deltas from `t1-11`,
    `t1-10b` and `t1-7` and requires them equal (exact and complete); an
    executable may change only in a case whose linked object changed.
  - Chains: native `[t1-11; t1-10b; int-t1-7-over-t1-11]`, T1.7
    `[t1-7; int-t1-10b-over-t1-7]`; `goldenChain` skips `#` note keys.
  - One payload hash: `InterfaceRequestTests` now uses
    `NativeOutputParity.payloadHash` and `goldenChain` (its compile entry moves
    after `NativeOutputParityTests.fs`); FRONT's duplicate helper is deleted.
- LK1a decision row reworded per NATIVE review N1 (`de135d86`).
- Focused selection (after the resolution):
  `FullyQualifiedName~NativeOutputParityTests|ToolchainFileLeaseTests|BackendTests|LibraryArtifactCacheTests|ImportAdmissionTests|InterfaceRequestTests|CheckedArithmeticNativeTests`
  262/262 (TRX `.buk/test-results/114f5cfae74d4b379ffa7917814c26ce`, includes
  the composition test and all 4 InterfaceRequestTests);
  `Category=Corpus&(DisplayName~repeat-arrays/|DisplayName~fixed-array)` 40/40
  (TRX `.buk/test-results/337c7ad781f5445198a2717983ed6bc0`).

## 5. MEAS

- Merge `504642d7` = `dc59e191` + `e4d32dbe`; textual conflicts: none. Shared files
  with NATIVE were edited in separate regions: `NativeBuild.fs` (MEAS: the
  measured-sample region and `buk.measure.v2` counters; NATIVE: emission,
  `Inspect`, lease), `SemanticOperations.fs`, `ServiceModel.fs`
  (`MeasureSampleV1`/numeric-policy report types vs `BuildArtifact`/inspection),
  `CompilationHost.fs` (MEAS work attribution vs NATIVE lease and memoized
  linker), `LibraryArtifactCacheTests.fs`, `LibraryCompilationMemoTests.fs`;
  `decision-log.md` adds HS5 beside LK1/LK1a/RA1/FB4-OBJ (no ID collision; the
  duplicate `CP1` rows predate the sprint).
- HS5 (`Directory.Build.props`) changes the compiler identity: full rebuild
  (85 s) and a new `grants` pass: PASS.
- Selection (R34): `FullyQualifiedName~NumericPolicyTests|CompilerCliTests|FactProducerGateTests`
  298/298 (TRX `.buk/test-results/2b366464e5404427815441415887f491`);
  `harness-test`: PASS (harness-state, architecture, architecture-self-test 46
  rejection cases, harness-self-test).

## 6. MIRB

- Merge `bcb44014` = `504642d7` + `b9622ad4`. Conflicts in
  `development/test-affinity.json` and `tests/Buk.Tests/Buk.Tests.fsproj`, both
  additive: MIRB's `PrimitiveParityTests` and `SpecializationResidualTests`
  rows kept beside FRONT's and NATIVE's; the two test files compile after
  `ToolchainFileLeaseTests.fs` (still after `CorpusTests.fs`, as on MIRB's
  branch). `MirTransforms.fs`: MIRB's reclaim/residual regions and MIRA's T1.5
  call site in `instantiateWithWork` are separate hunks.
  `FactProducerGateAllowlist.fs`: MIRB renames the `resolveInterfaceCalls/*`
  rows to `interfaceRewriter/*`; MIRA's removal of `declaredLater` is kept.
- Build: full Release rebuild, exit 0 (82 s); `grants`: PASS.
- Selection (R34, plus the allowlist's owner):
  `FullyQualifiedName~SpecializationResidualTests|PrimitiveParityTests|MirVerifierTests|FactProducerGateTests`
  344/344 (TRX `.buk/test-results/8c8cbe4e150143109193cef36ac37b40`).
- **mirWork on the full combined tree** (`numeric-policy -Strict -Output
  .buk/perf/np-int-all.json`, schema `buk.numeric-policy.v3`): **6,983,797**
  (baseline 9,655,514: −2,671,717, −27.7%; gate ≤7,600,000). Per-package
  table: 40 rows (20 packages x 2 targets); own work sums to
  `distinctMirWork` 1,217,271 and own + replayed to the total. Kernel (each
  target): own 193,335, replayed 2,706,690, 15 charges. Member deltas: MIRA
  −1,406,411, MIRB −1,201,910, FRONT −64,512, BORROW 0, MEAS 0; additive
  6,982,681. The combined cut is 1,116 units smaller than the sum: 378 of them
  are the FRONT x MIRA overlap measured at the MIRA merge; the other 738 are
  attributed, by the same mechanism, to MIRB's T1.4/T1.6 cuts on work that
  FRONT T1.7 removes (cuts that touch the same work count once). The 738 are
  attributed, not measured.
- Long functions on the full tree (default CLI, cache miss, informative):

  | Case | Exit | Wall | Managed alloc | `sf-mir-instantiate` |
  | --- | ---: | ---: | ---: | ---: |
  | chain 4,000 | 42 | 14.5 s | 8.1 GB | 10,487 ms |
  | independent 4,000 | 42 | 3.0 s | 1.5 GB | 878 ms |
  | chain 8,000 | 42 | 46.3 s | 24.1 GB | 38,781 ms |

  R32: chained 4,000 takes more than 5 s, so no chained 4,000 corpus case is
  added. The remaining chained cost is carried to PERF-VERIFY-001 T3.12 (R33).

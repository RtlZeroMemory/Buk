# PERF-IDENTITY-001 T4.1(a): identity leak audit

Member AUDIT, base `68061041`. A *leak* is a dense, allocation-ordered or package-space
value that reaches an output which must be stable under an unrelated edit (plan §4.3,
§4.5): a symbol, a product/query/store key or fingerprint, `.bki` bytes, diagnostic text,
diagnostic selection or output order. Line numbers are those of `68061041`. Owners follow
the sprint partition (journal "Shape", R3) and the coordinator's routing (R60, R62, R66, R68,
R71). The site/status columns below are the historical audit at that base;
`open` there is not a current implementation claim. The final disposition table
below and each member's completion matrix own the combined result. Rows
the audit judged non-leaks are in "Ruled out".

## Final combined disposition

The [integration record section17](integration-record.md#17-final-integration-only-dispositions)
maps the audit obligations to actual combined tests/TRXs; original sites and
failed hypotheses below remain provenance.

| Audit surface | Final result and evidence |
| --- | --- |
| A symbols; C projection identities; B1/B2 syntax; G moved pins | Stable FunctionKeys/ID1, native symbol insertion/collision oracles, file-relative parse/rebase and the once-only FP1 folded golden set pass the combined selections. No member overlay is a second current golden owner. |
| B3, F4/F5 explain fingerprints/labels | Second carry in [EXPLAIN-BORROW-QUERY-001](../../slices/EXPLAIN-BORROW-QUERY-001.md). Build-reachable versus all-materialized explain applications must be reconciled before Verified witness reuse; current explain output is not claimed rewritten. |
| B4 own-session products | H2-SCOPE1 binds snapshot, full ImportScope and verification policy; authority-revocation/invalid-policy neighbors pass. Body dependency granularity remains conservative and priced in PERF-PARALLEL-001 T5.8. |
| B5 complete dense program fingerprints | FP1 decided delta is complete. MIR/instance dense IDs and absolute ranges still cause exact misses, never assumed total translation; the NEW stable rewriter is priced in T5.8. |
| B6/B7 old borrow/flow certificate keys | The named owners are deleted. Verified(function) uses the shared executor, stable function identity and a complete conservative input hash; substitution/crossing products are transient and exact-work tests pass. Dense-shift/substitution improvements remain priced carries, not retained certificate APIs. |
| B8/B9/B10 transitive artifact/receipt identities | Stable-key native/projection changes are folded once; unchanged phase-2 native/parity and retained-vs-clean comparator tests pass. Keyed cross-target work-receipt dedup is separately NEW work under R101; current target qualification remains exact. |
| B11 capacity spelling | DK1 and QC1 driver-key/limit tests pass; R113 adds exact independent nested Demand retention and cached-child first crossings. |
| D/E diagnostics and ordering | Final complete comparison has exactly the45corpus/48matrix phase1 DS1 changes and zero new phase2/package changes. Invariant-only text retains the existing R60/R62 exception; syntactically undecidable reflective rendering remains NR1-TYPE-AWARE-001, not silently cleared here. |
| I context lifetime | Driver returns the request executor on failed builds; retained workspace checkout, failure release, cached-generation bound, small-limit separation and candidate parent lifetime pass the owning tests. |

## Where the unstable values come from

- `FunctionId`, `BodyId`, `LocalId`, `CleanupId`, `TypeId` (from 56), `FieldId`, `CaseId`,
  `InterfaceId`, `ConformanceId`, `ModuleId`: package-wide `Next*` counters,
  `src/Buk.Semantics/SemanticContext.fs:162-171`, allocators ~272-320, wrappers
  `src/Buk.Base/Primitives.fs:147-157`. Closure and application `FunctionId`s are allocated
  during body binding (`BodyBinding.fs:723-740` `bodyAllocateFunctionBody`). An unrelated
  edit can renumber every later ID.
- `LoanId`, `PointId`, `BlockId`: counters within one function (stable under edits of other
  bodies; renumbered by MIRID T4.5).
- `SourceFileId`: member index + 1 (`PackageSource.fs:119`).
- Package-space offsets: `SourceMember.Base` (`PackageSource.fs:61-71` `assemble`/`place`),
  applied by `Syntax.fs:4606` `rebase` / 4610 `parseMember`.
- Evidence that churn is real today: `tests/fixtures/perf-parity/t1-7.json:2` accepts a
  `.Lbuk_fn_325`/`.Lbuk_fn_13` renumbering as an object delta (also
  `InterfaceRequestTests.fs:17`).

## A. Native symbol names and LLVM type names

| # | Site | Leak | Output | Owner | Status |
| --- | --- | --- | --- | --- | --- |
| A1 | `Backend.Llvm/LlvmDeclarations.fs:277` (281-282 private) `declareFunctions` | `buk_fn_{FunctionId}` | private symbol (`.Lbuk_fn_N`) | SYMBOLS T4.6 | open |
| A2 | `LlvmDeclarations.fs:425, 444-447`; helper 74-81 `asyncCompanionSymbol` | SHA-256 of `buk_fn_N` | `__buk_async_init_<hash>_…`, `_cancel` | SYMBOLS T4.6 | open |
| A3 | `LlvmValues.fs:47` `stringLiteral` | `buk_text_{stringLiterals.Count}` (first-use order) | private global | SYMBOLS T4.6 (R6 content names) | open |
| A4 | `LlvmCallables.fs:205/211` `emitClosureCleanup` | counter `NativeThreadThunkIndex` (`LlvmState.fs:92`, init `LlvmLowering.fs:394`) | `buk_callable_cleanup_N` | SYMBOLS T4.6 | open |
| A5 | `LlvmCallables.fs:567/575` | same counter | `buk_async_callable_N` | SYMBOLS T4.6 | open |
| A6 | `LlvmCallables.fs:671/685` | same counter | `buk_callable_N` | SYMBOLS T4.6 | open |
| A7 | `LlvmCallables.fs:376` | `FunctionId`, `TypeId` | `buk_async_callable_adapter_{f}_{t}` | SYMBOLS T4.6 | open |
| A8 | `LlvmCallables.fs:452` | `FunctionId`, `TypeId` | `buk_callable_adapter_{f}_{t}` | SYMBOLS T4.6 | open |
| A9 | `LlvmCallables.fs:994` `emitErasedThunks` | `InterfaceId`, `TypeId` | `buk_erased_{i}_{t}` | SYMBOLS T4.6 | open |
| A10 | `LlvmConcurrency.fs:886/899` | same counter | `buk_thread_N` | SYMBOLS T4.6 | open |
| A11 | `LlvmConcurrency.fs:1279/1292` | same counter | `buk_structured_child_N` | SYMBOLS T4.6 | open |
| A12 | `LlvmConcurrency.fs:680` (`eventDischargeWord`) | `TypeId` | `buk_structured_event_discharge_{t}` | SYMBOLS T4.6 | open |
| A13 | `LlvmRuntimePrograms.fs:608` `emitPrograms` | `FunctionId` | `buk_runtime_program_host_{f}` | SYMBOLS T4.6 | open |
| A14 | `LlvmCleanup.fs:483`; id from `Codegen/LayoutPlan.fs:863-869`, order 756 | ordinal of components ordered by `TypeId` | `buk_reclaim_recursive_{n}` | SYMBOLS T4.6 | open |
| A15 | `LlvmTypes.fs:133` `sharedControlType` | `TypeId` | named LLVM type (IR text, raw/optimized `.ll` goldens) | SYMBOLS T4.6 | open |
| A16 | `LlvmTypes.fs:164` `create` | `TypeId` | named LLVM type `buk_type_{t}` (IR text) | SYMBOLS T4.6 | open |
| A17 | `LlvmTypes.fs:433` `declareExitTypes` | `FunctionId` | `buk_exit_{f}` (IR text) | SYMBOLS T4.6 | open |
| A18 | `LlvmTypes.fs:452` | `TypeId` | `buk_callable_exit_{t}` (IR text) | SYMBOLS T4.6 | open |
| A19 | `LlvmAsyncTypes.fs:104` `declareFrames` | `FunctionId` | `buk_async_frame_{f}` (IR text) | SYMBOLS T4.6 | open |
| A20 | `Projection/ProjectionSourceIndex.fs:1113-1120` (`emittedSymbols`) + `ProjectionIdentity.fs:337-339` `codeSymbol` | package offset through the closure/defer key (C1, C2) | closure/defer thunk native symbol and `.bki` CodeSymbol (`ProjectionDeclarations.fs:1037-1044`) | SYNTAX T4.3 (key); SYMBOLS reads it | open |
| A21 | `Codegen/RuntimePlan.fs:1022-1024` `stableSemanticTypeIdentity` (used 1366, 1554) | `TypeId` through a closure environment's name `Closure{TypeId}` (C3) | `AsyncAbiDigest` → `__buk_async_abi_<digest>` | SYNTAX T4.3 (C3 removes it) | open, suspected (only when a closure environment type appears in an async ABI) |

## B. Product, query and reuse keys

| # | Site | Leak | Output | Owner | Status |
| --- | --- | --- | --- | --- | --- |
| B1 | `Compiler/CompilerSession.fs:255` `Parse` | `SourceMember.Base` | query key `ParseFile:{path}:{Base}:{hash}` | SYNTAX T4.2 | open |
| B2 | `CompilerSession.fs:257, 264, 267` with `Syntax.fs:4606-4627` `Parse`, `ModuleHeader` | rebased package-space ranges | query fingerprint (`Parser.dump >> ContentHash.ofString`) | SYNTAX T4.2 | open |
| B3 | `CompilerSession.fs:229-232` `BorrowDiagnostics` | MIR fingerprint (dense IDs) and `Diagnostics.render` offsets | query key and fingerprint | MIRQ T4.8 (per-function keys) | open; session-local today |
| B4 | `CompilerSession.fs:318-323, 333-338, 360-363`; `CompilationDriver.fs:51-56` | `SourceFileId` and offsets in `Diagnostics.render` (`Diagnostics.fs:67`) | query fingerprints of `TypecheckModule`, `Typecheck`, `Diagnostics` | FRONT2 T4.7(c) (body-unit fingerprints) | open; session-local today |
| B5 | `CompilerSession.fs:317, 332, 385, 400, 432-435` (`StructuralFingerprint.ofValue program`, `Hir.fingerprint`, `Pipeline.verifiedFingerprint`) | every dense ID of the program/HIR/MIR | query fingerprints | FRONT2 (front end), MIRQ (MIR); FP1 re-capture by INT (R8) | open; session-local today (systemic) |
| B6 | `Mir/MirBorrow.fs:15-32, 105-118` `compatibleCertificates` | `TypeId`/`FunctionId`/`LocalId` map keys in `BorrowEnvironment` | SemanticGeneric borrow-certificate reuse key | MIRQ T4.11(b) (Sprint 3 R44) | open |
| B7 | `Mir/MirFlowVerification.fs:148-153, 251-264` `compatibleFlow` | dense IDs in `FlowEnvironment` (`Map<FunctionId,…>`, `Constants: Map<TypeId,TypeId>`) | flow-certificate reuse key | MIRQ T4.11(b) (same mechanism as B6) | open (new row) |
| B8 | `Compiler/LibraryCompilationMemo.fs:195-203` + `ProjectionBundle.fs:617-625` `key` | transitive: hashes every `.bki` section (C1-C5) | persistent library memo key | removed by C1-C5's owners | open (transitive) |
| B9 | `LibraryCompilationMemo.fs:537` `obtainExecutable` | transitive: object bytes (A1) | executable query fingerprint | removed by A-rows' owner (SYMBOLS) | open (transitive) |
| B10 | `Compiler/NativeBuild.fs` `linkReceiptKey` | transitive: hashes object bytes (A-rows) | completed-link receipt key | removed by A-rows' owner (SYMBOLS) | open (transitive; review r1 note) |
| B11 | `QueryCapacity.Key` text | can embed the `ParseFile:{path}:{Base}` key (B1) | user CLI capacity output | R66 (DK1) | open |

## C. `.bki` bytes

| # | Site | Leak | Output | Owner | Status |
| --- | --- | --- | --- | --- | --- |
| C1 | `Binding/ClosureBinding.fs:1015, 1064` `thunk` → `ProjectionSourceIndex.fs:785-787, 1004-1021` `functionPath`/`addFunctionKey` | `closure_at_{closureRange.Start}` | `.bki` declaration key (`ProjectionDeclarations.fs:929`), code symbol (A20) | SYNTAX T4.3 | open |
| C2 | `ClosureBinding.fs:1398, 1437` `deferThunk` | `defer_at_{range.Start}` | `.bki` key and code symbol; resolved on import (`ProjectionRehydration.fs:1137`) | SYNTAX T4.3 | open |
| C3 | `ClosureBinding.fs:100` `environmentDefinition` → `DeclarationCompletion.fs:6092-6108` → `Binding.fs:2033` → `ProjectionSourceIndex.fs:598-624` | `Closure{TypeId}` | `.bki` type key `…/type/Closure<TypeId>` and its `…/field/capture{i}` keys; type display (D6) | SYNTAX T4.3 (name the environment from its closure key) | open (new row, verified) |
| C4 | `ProjectionSourceIndex.fs:692-698` `prepare` | `List.indexed` over distinct generative domains in `FunctionApplications` order | `.bki` type key `…/generative/{index}` | SYNTAX (R60; lands in `FunctionKeys.generativeDomainPaths`, R71) | open (new row, verified; order depends on application allocation) |
| C5 | `Projection/ProjectionGenericBody.fs:248-254, 263-268` `unsafeEvidence`, `unsafeCallEvidence` | `range.Start`/`site.Origin.Start` (package space) | generic capsule numbers in `.bki` (read back `ProjectionRehydration.fs:104-108, 142`) | SYNTAX T4.2 (file-relative ranges) | open (new row, verified) |

## D. Diagnostic text

User-facing:

| # | Site | Leak | Output | Owner | Status |
| --- | --- | --- | --- | --- | --- |
| D1 | `Semantics/Diagnostics.fs:64-72` `render` | `file{SourceFileId}:{Start}+{Length}` | fallback failure text (`CompilationHost.fs:765-772` `compilerFailureText`, `NumericPolicyService.fs:31-37`, `SemanticOperations.fs:970`) | DIAG T4.4 | open (fallback form only) |
| D2 | `Diagnostics.fs:152` `renderWithSource` | `(offset {Start}+{Length})` | related-note fallback text | DIAG T4.4 | open (fallback only) |
| D3 | `Diagnostics.fs:203` `localize` | `package offset {Start}+…` | Notes fallback | DIAG T4.4 | open (fallback only) |
| D4 | `Binding/StorageBinding.fs:783-784` | `<for:{range.Start}>` synthetic local name | any message quoting the local | DIAG (check) | suspected |
| D5 | `Binding/BodyState.fs:360` `addCatchLocal` | `$catch{LocalId}` (package-wide counter) | any message quoting the local | DIAG (check); MIRID/FRONT renumbering moves it | suspected |
| D6 | `ClosureBinding.fs:100` (C3) | `Closure{TypeId}` | type display in messages | SYNTAX T4.3 with C3 | suspected |

Internal invariant text (`internal compiler error: …`; not a diagnostic of a valid program;
pinned by tests in G2):

| # | Site | IDs | Owner | Status |
| --- | --- | --- | --- | --- |
| D7 | `Mir/MirContracts.fs:3769` MIR056 | `function#`, offset | R60/R62 (invariant text only; not a stable output) | open |
| D8 | `Mir/MirFlowVerification.fs:2650-2662` | `FunctionId`, `BlockId`, `LocalId`, `TypeId` | MIRID | open |
| D9 | `Mir/BorrowSolve.fs:92` MIR052 | `LocalId` | MIRID | open |
| D10 | `Mir/MirAsync.fs:1273, 1279, 1956` MIR087 | `BlockId`, `FunctionId` | MIRID | open |
| D11 | `Mir/BorrowExports.fs:399, 449, 471, 834, 840`; `BorrowForwarding.fs:870, 881, 1820` MIR061 | `FunctionId`, `PointId` | MIRID | open |
| D12 | `Mir/MirSummaryScheduler.fs:1737, 1769` `accessProblem` | `FunctionId` | MIRID | open |
| D13 | `Mir/MirTransforms.fs:170, 199`; `MirValueVerification.fs:556, 2322` MIR028 | `TypeId`, `InterfaceId` | MIRID | open |
| D14 | `Hir/HirVerification.fs:536, 557, 585, 659` HIR022 | `FunctionId`, offset | FRONT | open |
| D15 | `Hir/HirCallContracts.fs:1700, 1723, 1870-1885, 1967-2025`; `HirCallSummaries.fs:911` | `ConformanceId`, `FunctionId`, `InterfaceId`, `TypeId` (`App(#…)`) | FRONT | open |
| D16 | `Hir/HirTypes.fs:3326, 3335` | `FunctionId`, offset, `TypeId`, `ConformanceId` | FRONT | suspected |
| D17 | `Projection/Projection.fs:57-58, 88`; `ProjectionSourceIndex.fs:313`; `Imports/ImportedDeclarations.fs:821` BKI211/BKI239 | `FunctionId`, `ConformanceId`, `TypeId` | R60/R62 (invariant text only; not a stable output) | open |
| D18 | `Codegen/RuntimePlan.fs:536, 541, 553, 1213`; `RuntimeProgramVerify.fs:114, 164, 304, 318, 328`; `LlvmTypes.fs:314`; `LlvmAsyncTypes.fs:28` ABI018 | `FunctionId`, `TypeId`, `CaseId` | SYMBOLS | open |

Recommendation for D7-D18: invariant text is not a stable product (it only reports a compiler
defect); the ruling should state whether it may change under the decided renumberings and
which member updates the tests that pin it (G2).

## E. Diagnostic selection and order

| # | Site | Leak | Output | Owner | Status |
| --- | --- | --- | --- | --- | --- |
| E1 | `Mir/MirVerification.fs:1057-1061` (list built at 262: `body.Functions @ templates @ applications`) `verifyScopedWithStructures` | allocation order | first failing function selects the reported error | DIAG T4.4 | open |
| E2 | `MirVerification.fs:1186-1192` | same list order (`List.tryFind SourceViolation`, `List.tryHead problems`) | diagnostic selection | DIAG T4.4 | open |
| E3 | `Mir/Relations.fs:1417` → `Compiler/MirSourceDiagnostics.fs:233-236` | `Seq.sortBy string` over unions holding `PointId`/`LoanId` (text order: `…10` < `…9`) | which conflict witness wins a `minBy` tie; conflict order | DIAG T4.4 | open (IDs per function) |
| E4 | `Binding/TypeDefinitions.fs:1168-1172, 1314-1331, 1362-1379` `recursiveTypeProblems` | `TypeId` order (application TypeIds allocated on demand); `reportedSyntaxes` first wins | which SEM150 text is kept; path text via `tryPick` | DIAG T4.4 (DS1) | suspected (new row) |
| E5 | `Binding/DeclarationCompletion.fs:3245-3279` (SEM080), `7077-7117` (SEM385); `InstantiationGrowth.fs:119-122` `claimReport` | demand/allocation traversal order | which site and message is reported once per growth cycle | DIAG (R16) | suspected |

## F. Tooling output (facts, explain, unsafe map)

| # | Site | Leak | Output | Owner | Status |
| --- | --- | --- | --- | --- | --- |
| F1 | `Semantics/Concurrency.fs:264-270` `renderPlace` (518, 561, 579, 750-751, 803-804) → `SemanticOperations.fs:485-494` | `local#{LocalId}` | `facts concurrency` before/after (SEM305 stays clean, `Binding.fs:2236-2247`) | DIAG follow-up | open |
| F2 | `Mir/BorrowDiagnostics.fs:71, 77` vs `SemanticOperations.fs:429-447` | `function {FunctionId}` via union `ToString` ("FunctionId N") vs replacement keys `function {FunctionId.value}` | `facts borrow`; the replacement likely never matches, and "function 1" also matches inside "function 12" | DIAG fix (R68) | suspected (possible existing defect) |
| F3 | `SemanticOperations.fs:490` | `function#{FunctionId}` fallback | facts subject | DIAG follow-up | open |
| F4 | `Compiler/SemanticExplanations.fs:88, 91, 103, 370, 589` | `FunctionId`, `TypeId` | explain JSON; hashed into a query fingerprint (`CompilerSession.fs:721`) | MIRQ (R17, explain as a query) | open |
| F5 | `SemanticExplanations.fs:376, 426, 472, 750, 791, 804-814`; `CompilerSession.fs:619, 682` | package offsets | explain identities and text | MIRQ (R17) | open |
| F6 | `SemanticOperations.fs:809, 817-825` `unsafeMap` | package offset (sort key and printed value) | unsafe-map text/JSON | SYNTAX T4.2 (file-relative ranges) | open |

## G. Tests that pin raw IDs, names or offsets

| # | Test | Pins | Moved by |
| --- | --- | --- | --- |
| G1 | `NativeCollectionTests.fs:991` | `@buk_text_0 = private constant [5 x i8]` | SYMBOLS (T4.6, R6) |
| G2 | `MirVerifierTests.fs:4418, 4487, 4549, 4550` | `function#1, source offset Some(13)`, `MIR055 MustDrop owner 4 in function 2 escapes edge 1->3`, `function 1 block 10`, `local#2:Resource` | MIRID (T4.5), per the D7-D18 ruling |
| G3 | `tests/fixtures/perf-parity/t1-7.json:2`; `InterfaceRequestTests.fs:17` | object hashes with an accepted `.Lbuk_fn_N` delta | nobody edits (R8); INT re-captures under CS-NATIVE2 |
| G4 | `FiniteScalarNativeTests.fs:333` | regex `@(?<name>buk_fn_\d+)` | SYMBOLS (T4.6) |
| G5 | `BackendTests.fs:1084, 1372` | `buk_reclaim_recursive_\d+` | SYMBOLS (T4.6) |
| G6 | `ClosureContextTests.fs:330, 356, 366, 479` | `StartsWith("closure_at_")` | SYNTAX (T4.3) |
| G7 | `SemanticFoundationOwnershipTests.fs:149` | `%buk_exit_` | SYMBOLS (if A17 changes) |
| G8 | `SemanticFoundationTests.fs:646-647` | `call func#`, `local#` in the HIR dump | FRONT (overlay interner merge reassigns dense IDs) |

Guards that keep IDs out of user diagnostics already exist: `CorpusTests.fs:454-458`
`internalIdentities` (regex `#\s*\d` over message, notes and related labels; self-test
879-881), `tests/corpus/README.md:70`, `BorrowDiagnosticTests.fs:255`.

## H. Reflective `string`/`ToString` over unions (ruling R35; NR1 debt)

None of these carries a dense ID; each renders F# union case names (stable while the case
names are), so they are NR1 debt (reflective text), not ID leaks. Severity follows the
output reached.

| # | Site | Text | Reaches | Owner | Status |
| --- | --- | --- | --- | --- | --- |
| H1 | `Semantics/StableIdentity.fs:459-460` `callableTypeIdentity` | `string invocation`, `parameterModes \|> List.map string` (`PassingMode` case names) | callable type stable identity (content hash → stable keys, `.bki`, symbols) | DIAG (R35: byte-identical replacement) | open |
| H2 | `Hir/Hir.fs:126` (HIR dump) | `mode.ToString()` | `emit-hir` dump text only | DIAG (debt) | open, low |
| H3 | `SignatureBinding.fs:492` | `kind.ToString().Substring(6)` (`AccessKind` case name) | user diagnostic text (access contract error) | DIAG | open |
| H4 | `Codegen/RuntimePlan.fs:1520-1522` `normalizedHost` | `BodyParameterModes`/`BodyParameterPassing \|> List.map string`; `string program` (`%A` text of a record whose `TypeId`/`CaseId`/`FunctionId` operands are normalized, 1474-1499) | `AsyncAbiDigest` → `__buk_async_abi_<digest>` symbol | SYMBOLS (symbol identity) with DIAG (NR1) | open; no dense ID found (every ID-bearing operation, `RuntimePlanModel.fs:212, 250-251`, is normalized) |
| H5 | `Compiler/SemanticExplanations.fs:214` | `Effects.Domains \|> List.map string` | explain/facts output | DIAG (debt) | open, low |
| H6 | `SemanticExplanations.fs:285` | `RelationDescriptor.relations >> List.map string` (`BoundaryRelation` over `BoundaryPlace`: parameter index and field path) | explain output | DIAG (debt) | open, low |
| H7 | `Mir/BorrowDiagnostics.fs:40` | relation expansion `List.map string` | `facts borrow` text (with F2) | DIAG (debt) | open, low |
| H8 | `Hir/HirCallContracts.fs:2006` | `List.map string` over `TypeId.value` | invariant text (D15) | FRONT (with D15) | open |
| H9 | `Binding/TypeDisplay.fs:97` | relation fallback `List.map string` | type display in user diagnostics | DIAG | open |

## I. Context isolation (ruling R30)

| # | Site | Problem | Owner | Status |
| --- | --- | --- | --- | --- |
| I1 | `Compiler/PackageCompilation.fs` `sessionFromLoaded` | binds `LibraryCompilationMemo.shared` into every session's `consumerImports`, whatever memo the build entry receives | DRIVER (R30) | open; the comparator builds its sessions with `sessionFromSnapshot memo` meanwhile |
| I2 | `Mir/BorrowIssue.fs:194` `viewMemos` | a `ConditionalWeakTable` keyed by the object identity of `BorrowOriginFacts` (plan §4.5 rules out request-scoped object-identity keys) | MIRQ (confirm under R30) | open; a weakly held pure memo of an immutable value, not a cross-request product |
| I3 | `ToolchainFileLease.fs:266-269`, `StructuralFingerprint.fs:70, 213`, `Builtins.fs:155` | module-level tables | none | ruled out: toolchain-file identity records, reflection shape caches and a constant index; no request product |

## Ruled out

- `MemberDemand` (`ImportedTypeCatalog.fs:42-44`, built `DependencyImports.fs:159-200`,
  compared `SourceFreeDependencies.fs:1925-1948`): member-name strings and
  `BuiltinTypeIdentity` pairs only; coarse, but no dense ID or offset. (The packet listed it
  as a DRIVER leak; no ID was found.)
- `LibraryCacheKey.fs` (key-id hex), `ImportAdmission.fs` (keyed by bundle content hash; only
  inherits `.bki` leaks).
- `Diagnostics.order` (`Diagnostics.fs:221-229`): `SourceFileId` then package-space `Start`,
  monotone in member order, so relative order is stable.
- LLVM local value and block names (`bb{BlockId}`, `local_{LocalId}`, …; `LlvmFunctions.fs`,
  `LlvmTerminators.fs`, `LlvmValues.fs:440`, `LlvmAsyncFunctions.fs`): `.ll` text only, never
  symbols; still visible in `emit-llvm` and the raw/optimized `.ll` parity hashes.
- Per-function block/point sorts and sorts by `LocalId` within one body (relative order is
  preserved under unrelated edits).
- `Execution.fs:98` (fixed point independent of order); `MirTransforms.fs:832`
  `orderedSelections` (feeds only B7).
- Async ABI digests other than H4/A21 (built from `stableSemanticTypeIdentity` and sorted).
- `ProjectionGenericBody.fs:190-205`: locals and cleanups renumbered by first use.
- Positional names (`Member{index}` sorted by stable key, `__buk_using_{index}`,
  `capture{index}`, `Item{n}`, `T{index}`, `arg{n}`) and parameter-index sorts.
- Debug dumps (`Hir.fs:56-75`, `Pipeline.fs:62-84`) and `VerificationShadow.fs:84, 102`
  (`file#{id}`, Shadow mode only).
- `MirSourceDiagnostics.fs:186-198` `conflictKey` (grouping only, never printed); edit-ordering
  sorts (`CanonicalFixes.fs:694`, `SemanticOperations.fs:732`).
- Function emission order: no sort by `FunctionId` over `mir.Functions`; emission follows the
  MIR list order (stable once MIRID and FRONT order functions by stable key).

## Method (rerunnable)

ripgrep over `src/` (all projects) unless noted:

- `buk_fn_|buk_text_|closure_at_|defer_at_|"buk_`; `AddFunction\(|AddGlobal\(|CreateNamedStruct\(|Comdat|SetSection`;
  `NativeThreadThunkIndex`; `functionSymbols|Symbol = \$|mangle|"__buk_|\$"__buk`; `codeSymbol|emittedSymbols|functionPath`.
- ID kinds: `^\s*(type|and)\s+\w+Id\s*=`;
  `(FunctionId|TypeId|LocalId|BodyId|CleanupId|FieldId|CaseId|InterfaceId|ConformanceId|BlockId|ModuleId|SourceFileId|LoanId|PointId)\.value`;
  `mutable next\w*|Next\w+\s*<-|member \w+\.Next\w+|Interlocked\.Increment`;
  `\$"[^"]*\{[^}:]*(typeId|TypeId|functionId|FunctionId|\.Id)[^}]*\}`;
  `\$"…\{…(\.Count|\.Length|List\.length|Index|index|ordinal|counter|next)…\}…"` (Llvm, Codegen, Projection, Compiler);
  `Name = \$"|Name = "[^"]*" \+`; `List\.indexed|mapi` in Projection.
- Offsets: `rebase|\.Base` (SourceSyntax, CompilerSession); `\{[^}]*(\.Start|Range\.Start|Origin\.Start)[^}]*\}`;
  `\.Start\b|TextRange|\.Origin\b` (Projection); `UnsafeSiteId|unsafeEvidence`.
- Keys: `ParseFile|ContentHash.ofString|QueryIdentity|QueryKey|Fingerprint`; `MemberDemand|Demand\b` (SourceFreeDependencies);
  `BorrowEnvironment|[Cc]ertificate|compatibleFlow`.
- Selection and order: `sortBy|sortWith|List\.sort\b|Seq\.sort\b|distinct\b|Seq\.sortBy string|compare `;
  `tryHead|tryPick|Seq\.head|List\.head`; `SEM080|SEM385|claimReport`; `reportedSyntaxes`.
- Diagnostic text: `(function|local|type|block|field|case|interface|conformance|body|cleanup|loan|point|file) ?#\{` (-i);
  `Diagnostics.render|renderPlace|"<for|\$catch`.
- Reflective text (R35): `List\.map string|\.ToString\(\)|string \w+\.\w+` at the R35 sites.
- Context isolation: module-level `ConcurrentDictionary|ConditionalWeakTable|Lazy|lazy|LibraryCompilationMemo.shared`.
- `tests/`: `buk_fn_|buk_text_|closure_at_|defer_at_|function#|local#|type#|Closure[0-9]|\$catch[0-9]|file#|buk_[a-z_]+_[0-9]+`.

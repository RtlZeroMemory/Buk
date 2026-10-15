# PERF-REDUNDANT-001 member FRONT: completion matrix

Member FRONT of the Sprint 1 integration wave of
[PERF-REDUNDANT-001](../../../slices/PERF-REDUNDANT-001.md): T1.10(a)(c), T1.9,
T1.7 (in that order), on branch `slice/perf-redundant-001-front`, base
`5ee3fece`. Rulings: plan §10.2 and the coordinator journal (R15: MirLowering
is FRONT's; the pathology gate covers independent and chained shapes; MIRA and
BORROW own the phases routed to them). Numbers are task evidence on a shared
machine (six writers on one host); sprint gates are measured by the
coordinator.

Dispositions: `open`, `implemented-unverified`, `done`, `killed`,
`skipped-ruling`, `dependency(<member>)`, `out-of-scope(<reason>, <spec>)`,
`measured-short` (R17: acceptance number short, no KILL; kept).

Pricing inputs (local generator, never committed): one function `Main` of N
`let` statements. Independent: `let v{i}: i32 = {i % 100};`. Chained:
`let v{i}: i32 = v{i-1} + 1;` (v0 = 1). Each returns 42. Measured with
`bukc build --report` (exclusive span ms), cache cleared per run; exponent =
least-squares slope of log(ms) over log(N).

## T1.10(a)(c): linear, constant-stack statement sequences

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| 10a.1 | Reproduce the crash with the base compiler, default CLI configuration | done | base `bukc build` (CommandStackBytes 1.5 MB): independent 500/700/1000 stack overflow in `MirLowering.lowerStatements`/`lowerStatementSequence` (418 frames); independent 2000 overflow in `HirOwnershipVerification.verifyCleanupStatementsWithFacts`; chained 500 and 1000 overflow in MirLowering | the baseline's "1,000 lets crash in ownershipExpressionWithFacts" is the same recursion seen from another top frame |
| 10a.2 | HIR statement sequences as loops with explicit scope state | done | bf6182a0: ownership, cleanup, empty-case, deferred-liveness and `verifyStatementsWithFacts` walks are loops or `List.fold`s | per-statement step named `next` so FactProducerGate allowlist paths stay unchanged |
| 10a.3 | Binder statement superlinearity | done | c5978e6d: `BodyState.LexicalScope` maintained per write (insertLocal/setLocal/removeLocal/addConstant/restore*); sf-bind 8000 independent 10,814 -> 425 ms; CheckedArithmeticSemanticTests "constant repeat counts share the local constant work budget" 18-40 s (assessment) -> 0.80 s / 1.04 s (TRX 37e78810, 3d8c2059) | constantScope rebuilt a Map of all locals per annotated let |
| 10a.4 | MIR lowering statement sequence (R15: FRONT's) | done | ece135ee: `lowerStatements` loop, `lowerStatement` per statement; expression control restored once | |
| 10a.5 | Invariant: diagnostics, HIR and MIR unchanged | done | Slice=semantics\|syntax\|mir\|Category=HIR 2133/2133 (TRX bc6657da rerun after allowlist fix); Category=Corpus 4735/4735 (TRX d22628d6, at the lowering loop); Slice=mir\|HIR\|borrow 1053/1053 (at aea682a0); Slice=mir\|MIR\|HIR 766/766 (at 3970fe8b); object sha256 equal base vs branch for 300 independent and 300 chained statements | full corpus not yet rerun at aea682a0/3970fe8b |
| 10a.6 | Corpus `run/` 8,000-statement function, exit 42 | done | `tests/corpus/run/statements/straight-line-8000.buk` passed (CorpusTests10, 8.9 s in-process) | independent shape; a chained 8000 case waits for BORROW (affineValueFor overflow) |
| 10a.7 | Crash regressions on the CLI stack, failing before (R18: unit regression per own mechanism; failing-before by a base CLI run) | done | HirVerifierTests "HIR verification of a long statement sequence runs on the command stack" (independent 4000, chained 900) and "MIR lowering of a long statement sequence runs on the command stack" (independent 2000, chained 500, chained 900), threads of `Program.CommandStackBytes`; failing before: base CLI `bukc build` overflows the stack for the same shapes (row 10a.1: independent 500/700/1000 and chained 500/1000 in MirLowering, independent 2000 in HirOwnershipVerification); the rows also crashed the base test host in the detached base worktree `perf-s1-front-exp` (never in the shared host) | all rows pass on the branch; no red tests (R18) |
| 10a.8 | INTEGRATION-ONLY (R18): end-to-end corpus cases that need several members' fixes | dependency(integration) | specified here for the integration writer: `tests/corpus/run/statements/` chained 4,000 and 8,000 statements (`let v{i}: i32 = v{i-1} + 1;`, v0 = 1, return 42) and independent 4,000 (8,000 independent already on this branch); each must build and exit 42 on the integration tree (needs BORROW T1.10a-BORROW for chained 4,000+) | not added on the member branch: chained 4,000 overflows in BorrowPlaces at base |
| 10c.1 | Price per-phase growth exponents | done | see phase table below | |
| 10c.2 | Superlinear phases of other owners reported | done | QUESTION sent; R15 routed MirFlowVerification (verifyControlledExit, unresolvedLocalOwner, resolvedByCopyOnlyCase, hasUnreclaimedStorage) and mir-instantiate constants to MIRA; BorrowPlaces.affineValueFor (overflow at chained 4000, superlinear), deriveBoundaryLoans, valueCompletions to BORROW | |
| 10c.3 | Lexer quadratic (`afterMemberDot` reversed the lexeme buffer per number) | done | 08a1ce55: sf-parse 8000 independent 1,393 -> 34-56 ms | touches Buk.SourceSyntax: the integration pre-check is the full run §10.1 requires |
| 10c.4 | MirLowering constant factors (R15) | done | aea682a0 source-point index (addSourcePoint scanned all points; MirLowering samples 599 -> 89 at 8000 independent); 3970fe8b open-draft tracking in lowerExpression (scanned all drafts twice per expression; sf-mir-lower chained 2000 7,091 -> 1,026 ms) | rest of sf-mir-lower at 8000 independent is MirSummaryScheduler.inferContract (MIRA) |
| 10.acc1 | 8,000 statements compile and run in <= 3 s | dependency(MIRA, BORROW) | independent 8000 wall 7.5 s at 3970fe8b (instantiate 2.58 s, mir-lower 1.07 s, codegen-ready/primitive/specialize ~0.5 s each); chained 4000+ overflows in BorrowPlaces | gate measured on the integration tree (R15) |
| 10.acc2 | Growth exponent <= 1.2 per phase | dependency(MIRA, BORROW) | FRONT phases all <= 1.0 in both shapes (table); chained MIR phases of other owners 1.6-2.1 | |
| 10b | Repeat arrays (RA1) | out-of-scope(member partition, NATIVE) | packet front.md | T1.10(b) belongs to NATIVE |

Phase table at 3970fe8b (exclusive ms; exponent):

| Phase | Independent 1k/2k/4k/8k | exp | Chained 500/1k/2k | exp |
| --- | --- | ---: | --- | ---: |
| sf-parse | 8 / 11 / 30 / 56 | 0.98 | 2 / 9 / 25 | 1.67 (tiny) |
| sf-bind | 322 / 373 / 387 / 475 | 0.17 | 340 / 420 / 544 | 0.34 |
| sf-hir-lower | 29 / 30 / 46 / 34 | 0.12 | 32 / 39 / 35 | 0.07 |
| sf-hir-verify | 236 / 237 / 257 / 295 | 0.11 | 192 / 245 / 304 | 0.33 |
| sf-mir-lower | 268 / 375 / 574 / 1069 | 0.66 | 381 / 652 / 1026 | 0.71 |
| sf-mir-instantiate (MIRA) | 547 / 798 / 1599 / 2581 | 0.77 | 1334 / 4324 / 15633 (cw3) | 1.78 |
| sf-mir-codegen-ready | 54 / 91 / 188 / 429 | 1.00 | 343 / 1403 / 5841 (cw3) | 2.05 |

## T1.9: HIR verifier per-body prologue

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| 9.1 | Hoist body-only bindings of `verifyExpressionWithFacts` into one per-body record | done | 862a132b: `HirExpressionBodyFacts` (41 body-level bindings: the six `HirCallContracts` closures, opaque/sealed access, conversions, conformance selection, pattern verification, ...) built once per body by `HirExpressionVerification.expressionScope`, carried in `HirExpressionScope` { BodyContext; VerifyingBody; LoopDepth; BodyFacts }; `HirOwnershipVerification.verifyBody` builds the one scope and threads it in place of the used-unsafe-call set | `LoopDepth` moved out of the program-wide `HirBodyVerificationContext` into the scope, so no body fact can read it |
| 9.2 | Same for `verifyStatementsWithFacts` and `verifyConditionWithFacts` | done | the statement verifier takes the scope and makes one `{ scope with LoopDepth }` per sequence (was three 60-field context copies); the condition verifier reads `IsBox`, `DispositionCopy` and `VerifyPattern` from the facts | |
| 9.3 | Invariant: identical HIR verification results and diagnostics | done | Slice=semantics\|syntax\|mir\|Category=HIR\|FactProducerGate 2136/2136 (TRX ee2573f3); focused HIR 408/408 (TRX e814c8c1) full Category=Corpus 4,709 case rows at 14bba01a (TRX deeeea42) | |
| 9.4 | Tests: `HirVerifierTests`, HIR suites, corpus | done | HirVerifierTests within Slice=mir (TRX ee2573f3, 2136/2136); corpus TRX deeeea42 | |
| 9.5 | Acceptance: `sf-hir-verify` at 50k falls >= 30% (indicative, A/B) | measured-short (R24) | 50k scale program (generator from MEAS 5c8bc4cf, seed 1, 49,641 lines), interleaved A/B N=5, fresh program compile per build, DOTNET_PROCESSOR_COUNT=2, shared machine: base median 1,670 ms (1,477-1,962), T1.9 1,694 ms (1,375-1,899) | no measurable change: see 9.6 attribution |
| 9.6 | Acceptance: its allocation falls >= 40% (indicative, A/B) | measured-short (R24) | same runs: 1,615 -> 1,349 MB (-16.5%, deterministic, every run within 1 MB) | allocation-tick attribution of the 1,349 MB (trace under `HirVerification.`): `HirCallContracts.analyzeCalls` 362 MB (checkExecution 246; invalidInterfaceMetadata -> prerequisitesSatisfied -> Specialization.prove 147), ownership statements 206, conformance matching 132, expression verifier 145 inclusive, ownership per-expression prologue about 50; the spec's estimate ("most of its allocation") does not hold |
| 9.k | KILL check: closures capturing per-expression state stay per expression | done | the per-body builder has no `locals`, `expression` or loop depth in scope, so a hoisted binding that read them would not compile; `mutablePlace`, `mutablePlaceOrScopedCallable`, `verifyObserved`, `verifyPassed`, `placeRoot` and the recursive `verifyExpression`/`verifyCondition` stay per expression | |
| 9.L | Loop depth moved from the program-wide context into the scope: every reader sees the same value | done | before: `HirVerification` built the one context with `LoopDepth = 0`; only `verifyStatementsWithFacts` changed it (`{ context with LoopDepth = loopDepth }` for its nested condition/expression/statement calls); the one reader was the value-block arm of `verifyExpressionWithFacts` (passes the depth to `verifyStatementsWithFacts`); the ownership verifier passed the unchanged context (depth 0). After: `expressionScope` starts at 0 in `verifyBody`; `verifyStatementsWithFacts` makes `{ scope with LoopDepth = loopDepth }` for the same nested calls; the value-block arm reads `expressionScope.LoopDepth`; the ownership verifier passes the body's scope unchanged (depth 0). Same producer and consumer edges, so each read returns the same value | no other reader exists (grep `LoopDepth` over `src/`) |
| 9.F | Carried finding -> PERF-VERIFY-001 allocation gate (R24) | out-of-scope(different mechanisms, PERF-VERIFY-001) | allocation-tick attribution of `sf-hir-verify` at 50k after T1.9 (1,349 MB): `HirCallContracts.analyzeCalls` 362 MB (checkExecution 246; invalidInterfaceMetadata -> prerequisitesSatisfied -> Specialization.prove/TypeNormalization 147), ownership statements 206, conformance matching `HirTypes.matchConformance`/`selectExactConformanceIn` 132, expression verifier 145 inclusive, ownership per-expression prologue about 50 (skipped, R24) | for the integration writer: move into the sprint report's findings for later sprints |

## T1.7: remove the binder's eager per-implementation requests (FB4)

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| 7.1 | Delete the `applySelected` per-implementation request loop; keep the slot request | done | 14bba01a: `DeclarationCompletion.resolveInterfaceSlotWith` keeps `requestInterfaceFunctionApplication` for the slot; the loop and its now-unused `errors`/`headers` bindings are gone | the post-pass `completeInterfaceDependencies` requests the selected implementation |
| 7.2 | Delete `MemberBinding.interfaceImplementationRequests` | done | 14bba01a (only caller was the loop) | |
| 7.3 | Invariant: residual applications do not reach projection keys (`ProjectionSourceIndex.fs`) | done | removal only; every Std `.bki` payload (which holds the projected application keys) equals the parent golden (7.4) | |
| 7.4 | Golden `tests/fixtures/perf-parity/t1-7.json` captured at the parent; every Std `.bki` byte-equal (R17: manifest signature envelope excluded and named) and objects compared (review r1 F1) | done | aad9a562: first golden (20 Std `.bki` payloads via `Projection.physicalContentIdentity`, manifest `authority` and `signature` rows excluded), captured twice at 862a132b, identical; the 17 Std payloads also in NATIVE's t1-11 golden (5ee3fece) are equal. Review fix: the golden now holds all 20 Std payloads and objects plus the r1 library repro (`t17-probe` `.bki`, object, consumer object), captured at the parent aad9a562 (detached worktree `perf-s1-front-parent`, same test file) and at the head; `.bki` payloads all equal; objects equal except the accepted delta (7.k) | test helper `payloadHash` duplicates NATIVE's `NativeOutputParity.payloadHash`: integration writer keeps one |
| 7.5 | Diagnostics (IDs, positions) unchanged | done | after 14bba01a: Category=Corpus\|Slice=semantics\|Slice=projection\|Slice=syntax 6679/6679 (TRX deeeea42; 4,709 corpus case rows, every compile-fail expectation exact) | |
| 7.6 | Corpus case: method-generic slot implementation chosen at the post-pass | done | `tests/corpus/run/interfaces/method-generic-slot-post-pass-selection.buk` (exit 42) passes before (aad9a562, TRX caa656a7) and after (TRX 310e1df3) | a parity guard, not a failing-before case (a pure removal); 7.9 pins the requested set |
| 7.7 | Source-free consumer test through a Std generic (`Display.Format`) | done | `InterfaceRequestTests` "T1.7 a source-free consumer calls DisplayFormat.Display through Std conformances": i32/bool/i32 through `Display[Sink]`, source path and source-free (published Std bundles only), exit 42 before and after | |
| 7.9 | Test pins the requested implementation set (review r1 F3) | done | TRX 75d80001 (5/5 T1.7 rows); `InterfaceRequestTests` "T1.7 a method-generic slot call requests only the selected implementation": the bound module's conformance applications are exactly [Small.Visit[Total]]; at the parent aad9a562 it fails with [Large.Visit[<parameter>], Small.Visit[<parameter>], Small.Visit[Total]] (the eager symbolic requests inside the generic `Measure`); passes at the head | |
| 7.8 | Acceptance: mirWork falls >= 1% (of 9,655,514) | measured-short | `numeric-policy -Strict`: parent aad9a562 9,655,514 (= baseline); 14bba01a 9,591,002 twice (-64,512, -0.67%); importedBytes 14,090,827 unchanged | exact, not noise: the eager requests were 0.67% of the whole-lib work |
| 7.k | KILL: any `.bki` or diagnostic change; objects (FB4-OBJ, R27') | done (not triggered; accepted object delta) | `.bki` payloads and diagnostics unchanged (7.4, 7.5). Objects, parent aad9a562 vs head (llvm-objdump `-d -r -t -h -s`, llvm-nm): 19/20 Std objects, the probe consumer object and all 33 bsum/Rift/Weave objects and executables (CLI builds, each compiler with its own grants) byte-equal. `t17-probe.obj`: only `.Lbuk_fn_13` -> `.Lbuk_fn_10` (equal after normalizing the label). `Buk.Std.Memory.obj`: the parent holds one more private function `.Lbuk_fn_325` (0x83 bytes at the end of `.text`, its xdata/pdata entries, two relocations to existing external `buk_` symbols) that no relocation or call site references; head `.text` equals the parent's up to it; `.rdata`, `.data`, `.bss`, `.drectve` and every global symbol equal. Golden records both hashes (`#parent` keys, `#accepted-delta`) | decision FB4-OBJ (R27'): renumbered private labels and dropped unreferenced private functions; no exported symbol, ABI, `.bki`, diagnostic or behavior change |

## Member gate

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| G.1 | Corpus directories the changes can affect | done | full Category=Corpus at 14bba01a (TRX deeeea42, with Slice=semantics\|projection\|syntax: 6679/6679) | covers T1.9 and T1.10 (aea682a0, 3970fe8b) too |
| G.2 | `pwsh ./tools/buk.ps1 check` | done | PASS at 825bc5dd (truth, architecture, format, build, lock-check, scalars, diff-check; 33 architecture-gate tests) | also PASS at the review-fix commit (this row's commit) |

## Integration notes

- NATIVE's `tests/fixtures/perf-parity/t1-11.json` holds `Buk.Std.Memory.obj` hashes for its corpus cases that depend on Std.Memory; on the integration tree they take the same FB4-OBJ delta (R27') as `std/Buk.Std.Memory.obj` here.
- `InterfaceRequestParity.payloadHash` duplicates `NativeOutputParity.payloadHash`; keep one.

## Failed hypotheses

- The binder's statement loop itself was not the superlinear part (bindStatementSequence
  is already a loop); the cost was BodyState.constantScope's whole-scope rebuild.
- First FactProducerGate failure after the loop rewrite: renamed per-statement
  functions changed allowlist paths and pushed verifyEmptyCaseUpdatesWithFacts over
  the 150-line ceiling; fixed by keeping the name `next` and using List.fold.

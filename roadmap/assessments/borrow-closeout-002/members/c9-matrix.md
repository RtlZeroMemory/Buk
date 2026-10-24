# BORROW-CLOSEOUT-002 C9: explain and diagnostics quality (completion matrix)

Member C9 of [BORROW-CLOSEOUT-002](../../../slices/BORROW-CLOSEOUT-002.md#c9-explain-and-diagnostics-quality-witnessdiagexplain-area).
Branch `slice/borrow-closeout-002-c9-001`, merge base integration `f275c0b8d`. Kind: diagnostics only; no
verdict moves (accept/reject and codes identical) except the DQ-14 row, which has decision CLOSEOUT-C9-ARGRETIRE1.

## Rows

| Row | Owner function | Before | After | Pin | State |
| --- | --- | --- | --- | --- | --- |
| diagnostic/bp-r232-reborrow-escape-wording | `MirModel.BorrowEscapeDestination.BackingNotKept` (new case), `BorrowForwarding` BP-R232 producer, `MirSourceDiagnostics.ruleDiagnosticsWith` | SEM351 @ 11:53 "'x' in 'Main' escapes into storage, a result or a failure, which outlives 'b'" / "return or store an owned value instead of the borrowed one" | SEM351 @ 11:53 "a value borrowed through 'x' in 'Main' is used here, but it needs the allocation backing of 'b', which bukc cannot track through 'x'" / "read the value through 'b' directly, or move it out of 'b' before borrowing it" | BorrowDiagnosticTests "a reborrow that loses its backing names the backing, not an escape" (`fail/borrow-core/bp-r232-var-holder-box-get-is`) | implemented |
| diagnostic/sem351-heap-local-names-allocator-as-source | `MirSourceDiagnostics.ruleDiagnosticsWith` (BorrowedResultEscape: an allocator source is no source) | "'t' in 'Fill' escapes into 'l', which outlives 'storage'" (+ related "'storage' is declared here"); "'m' in 'Build' escapes into 'l', which outlives 'storage'" | "'t' in 'Fill' escapes into 'l', which outlives what it borrows from"; "'m' in 'Build' escapes into 'l', which outlives 'a'" (its local array, since the C1-wording follow-up: `borrowedSource` skips backing loans; no allocator related span) | BorrowDiagnosticTests "a heap-owned local's escape does not name its allocator as the source" (bp-r271-closure-heap-span-escape, carried-loan-look-list-element-stored-callee-local); probe `roadmap/assessments/borrow-final-integration-001/probes/sem351-heap-local-direct-store.buk` renders the same | implemented |
| diagnostic/j-renderer-pins-removed | `RelationDescriptorError.describe` (J-1), `MirSourceDiagnostics.contractDiagnostic` (J-5), `functionNameIn` (J-6) | no pin since BP-R192 | text pinned on live cases | CorpusTests `CorpusDiagnosticTextTests` (restored): `fail/diagnostics/j1-stated-exclusive-pair-conflict` (SEM201 @ 7:1, new), `fail/borrow-joins/callable-owned-for-borrowing-reading` (SEM359 contract side "the callable's environment", absent "captured environment"), `fail/diagnostics/j6-internal-producer-named` (SEM358 @ 10:92 names the `internal func` 'Make', absent "a closure", new) | implemented |
| diagnostic/bp-r144-per-arm-forged-input-pins | `BorrowSolve.solveBoundaryLoans` unlocated suspension arms | no per-arm pin | each arm pinned with a forged demand at an absent point: ContextRequirement send -> UnprovenCrossingRequirement send naming the place root; NoSuspend, RetainedSharedBacking -> UnwitnessedBorrowConflict; ClosureEnvironment, ErasedSelectableDispatch -> refused by the solver as invalid input (no rule) | BorrowRelationTests "an unlocated suspension demand is reported by its own arm" | implemented |
| diagnostic/g4b2b3-fail-change-param-aggregate-unlocated | `MirLowering` match arm lowering: a non-block arm value is its own source point | SEM202 @ 14:97 (the `F(change h) catch` expression) | SEM202 @ 14:122 (`W(e.Span)`) | corpus header `fail/memory-safety/g4b2b3-fail-change-param-aggregate` | implemented |
| (moves of the arm-point repair, attributed to the row above) | same | `fail/memory-safety/shared-downgrade-match-binding-write` SEM202 @ 13:5; `g10-stable-owner-union-payload-take` 3 x SEM202; `g4b-y6-option-match-take-drop-read` 2 x SEM202 | 13:35 (the arm value); + SEM202 @ 24:234; + SEM202 @ 22:214 (an arm's move, formerly folded into the statement's location, is its own located report of the same unnamed place; codes and verdicts unchanged) | the three corpus headers (the two inserted header lines shift the source one line down: `g10-stable-owner-union-payload-take` 24 -> 25, `g4b-y6-option-match-take-drop-read` 22 -> 23, columns unchanged, fixed at the READY run) | implemented |
| diagnostic/defer-reset-primary-span | `MirLowering` sequence end: a scope end that runs a `defer` is a source point at that `defer` (`deferOrigins`); exits (`return`, `break`) keep their own point | SEM202 primary and activation at `let borrowed = Borrow(cell);` (350:28) | primary and activation at `defer { Reset(change cell); }` (381:29); borrow-issued stays at the `let` | ExplainBorrowGoldenTests `defer.json`/`defer.txt` re-captured (only those two; diff is the activation/primary location) | implemented |
| diagnostic/thread-scope-spawn-loan-origin-unnamed | `MirSourceDiagnostics.conflictDiagnosticsWith` reservation branch: the reservation's issue point is the start call | "'left' is changed here while a structured child's reservation of it is still live" / related "'left' is borrowed here" | "'left' is changed here while the structured child started by the call to 'Spawn' still reserves it" / related "the call to 'Spawn' starts a structured child that reserves 'left' here" | ThreadScopeNativeTests/ThreadScopeCaptureNativeTests SplitAtMut cells, ThreadBoundaryTests (2), WitnessDiagnosticTests reservation test | implemented |
| diagnostic/bp-r255-replace-span-payload-escape-wording | `MirModel.BorrowEscapeDestination.ReturnFromUntracedView` (new), `BorrowExports.authenticateReturn` (loan left on a non-parameter view/token local), renderer | SEM351 @ 13:5 "a borrowed value in 'Swap' escapes through this return, which outlives 'span'" | "a borrowed value in 'Swap' is returned here, but it is read out of 'span', and bukc cannot trace it to an input the function's result relation lists" / "list every input whose values may reach this return in the result relation (`backed_by(result, <source>)`), or return an owned value" (all four replace-span-payload pins) | CorpusDiagnosticTextTests (put-before) | implemented |
| backlog/DQ-14 | binder: `BodyState.retiredUse`, `ArgumentBinding.retireExplicit` (records the taking argument), call argument binding in `BodyBinding` (scoped per call); shared text `CallAuthorityText` (Diagnostics.fs) also used by MIR's SEM125 | `Pick(take bx, bx)`, `Pick(take bx, take bx)`: SEM117 "binding 'bx' was retired"; `Pick(bx, take bx)`: SEM125 | SEM125 in all three, one text ("conflicting call authority: the arguments of this call use 'bx' at the same time, ..."), binder form with a related span at the taking argument; a use after the call stays SEM117. Decision CLOSEOUT-C9-ARGRETIRE1 (the one allowed code move) | BorrowDiagnosticTests "a binding taken by an earlier argument is the call's conflicting authority"; corpus `fail/diagnostics/dq14-{take-then-look,take-then-take,look-then-take,take-then-use-after-call}`; matrix `tests/borrow-matrix/diagnostics/take-then-look-current` re-pinned SEM117 -> SEM125 (census: CO-INT applies the code move); READY corpus run (same-call shape, attributed to this row): corpus `fail/borrow-diagnostics/take-then-look-current` (7:72), `fail/borrow-diagnostics/rr30b-current-control` (12:27), `fail/borrow-fix-g6c/match-binding-taken-again` (12:45) and matrix `diagnostics/rr30b-current-control`, `g6c/match-binding-taken-again` SEM117 -> SEM125 (the 39 other matrix SEM117 cases unchanged) | implemented |
| diagnostic/sf-default-body-application-unlocated | `BorrowDiagnostics.invokingSite` (new, diagnostics only) read by `sourceOrigins`: an application with no `InstantiationOrigin` whose template has no source (a published default body that `MirMaterialization.internConcreteConformanceMethods` applies, its default binding rebound to the application) is located at the first executable call that reaches it (a direct call, or an interface call whose receiver is its Self and whose slot a default binding fulfils with it); no reaching site leaves it unlocated | SEM358 unlocated, "this return in 'Lib.Src.Src_Again_default' borrows from a source outside the function's stated result relation", note "bukc does not yet report the exact spans for this rule" (matrix `total-verify/tv4-sf-default-stated-violated`, published-artifact) | SEM358 located at the consumer statement `let s = h.Again(b.AsSpan());`, related "this call instantiates the generic body", note "the operation is in the body of 'Lib.Src.Src_Again_default', instantiated by this call" (no "exact spans" note); verdict and code unchanged | CapsuleDispatchTests "a source-free default body application that breaks its stated relation is located at the consumer call" | implemented |
| residual/D3-6 (PRJ032 hides genuine errors; CO-R73 shape 2) | `CompilationDriver.bound` (counterfactual `rebind`: the same tree bound once more without body reuse, diagnostics only), `DriverImportProduct.PresentBind : DriverRebind -> ...`, `FfiBindgen.explainWithCaptured` (issues the missing requested authority for that binding only, receipt `counterfactual:explanation-only`, never written) and `explainCapturedAuthority` (keeps the counterfactual's binder diagnostics beside PRJ032; an explained list is not explained twice); callers CompilerSession, PackageCompilation (leaf and dependent library), NativeBuild root | an ungranted package with a genuine binder error reports only PRJ032 (the error is folded into the cascade note or never reported) | PRJ032 plus the genuine error, located; success path unchanged (the rebind runs only on a failed binding with an uncovered request); no grant written | CompilerCliTests "an ungranted package keeps a genuine binding error beside the grant command" (trusted root + a Std.Kernel-shaped canonical dependency); moved pin (attributed): "trusted declarations require authority while builtin protocol spellings do not" now PRJ032 + SEM230 (the bare `trusted` callee is the suspend primitive, so once granted its un-awaited call is an error no grant fixes); the other PRJ032 pins unchanged | implemented |
| diagnostic/bp-r211-retention-token-and-call-unnamed | `BorrowRecovery` diagnostics-only side table (CO-R107/CO-R108 REPAIR): `DerivedWriteJoins.OriginSites` (each pending step carries its contributing write-token site in lockstep, `PendingSites`; a step's recorded origins are attributed first-contributor-wins beside the walk in `runRecoverySteps`; `derivedWriteSites` returns the token it writes through), `recoverAllocationBackingWithSites`, `BorrowIssue.scratchBackingOwners`/`issueScratchBackingLoans` (kept on the loan as `BorrowCollectedLoans.ScratchRetentionSites`), `BorrowExports.retainedThroughToken` fallback | SEM351 names the region and the function only | SEM351 as before plus related "'slot' is declared here" and "the value is retained through write token 'slot' here" at the `Move(slot, ispan)` call; a site is named only when its input contributed the origin. No step, work charge (`work.Value`/`JoinWork`) or origin reads the table; `RecoveredOrigin` and every dedup set are unchanged | BorrowDiagnosticTests "a scratch escape retained through a write token names the token and the call" (restored; span starts with "Move"); MirVerifierTests "scratch retention sites are read only to name the escape" (only BorrowModel/MirBorrow/BorrowRecovery/BorrowIssue/BorrowExports name it, so forwarding, authentication and the solver cannot read it) | implemented |
| diagnostic/c1-element-route-names-allocator (CO-R107, C1's `storesFilledElements` wording) | `BorrowForwarding.reportEscapingStore`'s `borrowedSource` skips allocation backing loans (a backing loan is no borrow; allocation-backing escapes name their source through `allocationBacking`/`localRegion` instead) | "'v' in a closure escapes into 'slot', which outlives 'storage'" (the inner list's allocator) on `c1-r2f1-closure-inner-list-view-store-{,clobber-}write`; "'m' in 'Build' escapes into 'l', which outlives what it borrows from" | "...which outlives 'bytes'" (the local the stored view borrows from); "'m' in 'Build' escapes into 'l', which outlives 'a'" (its local array) | BorrowDiagnosticTests "an element escape names the borrowed local, not the allocator"; the heap-owned theory's second text re-pinned to 'a' | implemented |
| diagnostic/io-1-inline-call-origins | `MirOperandOrigins` (new: `calls`, `record`, `resolve`), `MirModel.MirOperandOrigin` + `UncheckedMir.OperandOrigins`, `MirLowering.lowerExpression` (registers call values) and the lowered body product, `BorrowDiagnostics.operandOrigin` (design `designs/c9-io1-operand-origins.md`, CO-R82 GO, CO-R108 variant) | a conflict whose change, issue or later use is an inline call is located at the whole statement (e.g. `let borrowed = Borrow(cell);`, `return r + First(v);`) | located at the deepest call holding every load of the place there (`Borrow(cell)`, `First(v)`); a load outside it keeps the statement; codes, counts and verdicts unchanged | BorrowDiagnosticTests "inline calls locate the borrow and the later use at the calls" (corpus `fail/diagnostics/io1-nested-call-origins`, new); MirVerifierTests "operand origins change no verdict input, declaration digest or backend input" (identity: stripped body admitted, declaration digest equal, only MirModel/MirLowering/MirOperandOrigins/BorrowDiagnostics name it); MirWorkTests "operand origins leave the lowering work trace and declaration digest exact" (CO-R82 mirWork-exact follow-up: metered lowering's request mir-work and phase work trace equal fresh and retained-replayed, origins non-empty, declaration digest equal stripped); explain goldens re-captured (9 fixtures, location-only: issue/activation/later-use spans narrow to the call, plus the item's own "declared here" now that it differs from the issue span); 32 corpus headers re-pinned by `members/c9-io1-repin.py` (position-only, script stops on any code/count move; listed below), Production verdicts and positions agree for all 33 (probe run, CO-R82 (3)) | implemented (calls); BA13 panic-free index operations and rule-violation points (SEM351/SEM358) not covered: REPAIR, same mechanism with index forms as operand nodes |

## Spec extras

| Item | Owner | Before | After | Pin | State |
| --- | --- | --- | --- | --- | --- |
| `compiler/diagnostics.md:140` journal ids | doc | "(the owned-payload ceiling, BP-R228) ... (decision FR1, FAIL-EXIT1, BP-R245)" | decision ids only (FR1, FAIL-EXIT1); row names the new ceiling text | truth | implemented |
| SEM358 under an empty failure set (rev-final-s2 r2 N2) | `MirModel.FailOutsideStatedRelation` gains `ownedCeiling` (stated failure facts empty, `BorrowExports.verifyStatedFailureExit`); renderer | "this fail in 'F' borrows from a source outside the function's stated failure relation" | "this fail in 'F' fails with a borrowed value, but 'F' states no failure relation, so its failure payload must be owned" / "fail with an owned value, or state the borrow on the function: `borrows(failure, <source>), backed_by(failure, <source>)`" | BorrowDiagnosticTests "an input payload under the empty failure ceiling is SEM358 with the failure facts as advice" | implemented |
| SEM170 suspension advice for generic `take a: List[T]` (N3) | `PatternBinding.exitEdgeDiagnostic` | suggested `use retained = take a;` | closed by C6 (advice offers `use` only for a registrable type) | C6 `OwnershipPrecisionTests` advice test (c6-matrix row C3) | closed by C6 |
| F11 failure-payload shorthand | decision log | - | proposal CLOSEOUT-C9-FAILREL1 (language change; not implemented) | - | proposed |

## EXPLAIN E13 (residual/explain-e13-pricing)

Command (one, committed): `pwsh -NoProfile -File roadmap/assessments/borrow-closeout-002/members/c9-e13.ps1 -Rounds 7 -Out <json>`
from the worktree root (ExplainPricingTests in `tests/Buk.Tests/ExplainBorrowGoldenTests.fs`: per workload one
untimed warm-up of each route, then 7 interleaved rounds of fresh `explain borrow` and build-then-explain on one
retained session, both through `createSession` + `explainWithRepairs`; documents asserted equal each round; current
thread managed allocations per step). Without the environment it runs one smoke round in the suite.

Indicative pass (machine not quiet; other writers running), medians of 7, sample
`c9-evidence/indicative-1.json`, summary `c9-evidence/indicative-1.summary.json`:

| Workload | Fresh ms | Build ms | Explain after build ms | Fresh bytes | Explain after build bytes |
| --- | --- | --- | --- | --- | --- |
| composite | 58.38 | 48.04 | 16.18 | 5,765,080 | 2,987,200 |
| generic-reachable | 136.82 | 52.60 | 98.36 | 19,197,568 | 15,380,912 |
| kernel-closure | 453.01 | 400.39 | 255.88 | 118,569,376 | 73,006,480 |
| two-functions | 43.73 | 37.79 | 24.85 | 7,217,800 | 3,837,584 |

Reading: explain after a build costs 37-72 % of a fresh explain in time and 52-80 % in allocation; the build's
instantiated MIR is not what explain needs (explain reads SemanticGeneric witnesses), so build + explain exceeds a
fresh explain. E8's counters (equal work, zero accepted recomputes) stand. The gate (quiet) run is CO-INT's, once,
at code freeze (CO-R61).

## READY evidence (C9-2, CO-R97)

- Focused selection under `BUK_VERIFY=shadow-assert` (BorrowDiagnosticTests, BorrowRelationTests, ExplainBorrowGoldenTests,
  CompilerCliTests, FfiTests, ImportAdmissionTests, LibraryCompilationMemoTests, PreparedStdTests, ModulePackageTests,
  CompileHostTests, CompilationDriverTests, LinkReceiptTests, LibraryArtifactCacheTests, the sf-default pin): 812/814;
  the two CompileHostTests failures do not touch this diff: "the pipe belongs to the current user" fails on this
  elevated host (pipe owner S-1-5-32-544, Administrators) also alone, "an unhandled exception ends its connection"
  passes alone (broken pipe under load).
- One corpus run under shadow-assert: 6035/6040; the five failures were the three DQ-14 same-call moves and the two
  header line shifts above, re-pinned; rerun of those five cases passes. No other verdict, code or position moved.
- IO-1 follows as later commits on this branch (CO-R97).

## IO-1 corpus moves (position only, attributed to diagnostic/io-1-inline-call-origins)

- `fail/borrow-closeout/box-get-noncopy-payload-move-while-viewed.buk`: SEM202 15:5 -> 15:14, IO-1
- `fail/borrow-closeout/box-get-noncopy-payload-returned-span-move.buk`: SEM202 15:5 -> 15:13, IO-1
- `fail/borrow-fix-g2b1/generic-caller-sharedlend-next.buk`: SEM202 24:5 -> 24:18, IO-1
- `fail/borrow-joins/opaque-mixed-exclusive-source-twice.buk`: SEM202 17:119 -> 17:127, IO-1
- `fail/borrow-precision/callable-result-field-projected-by-call.buk`: SEM202 18:13 -> 18:21, IO-1
- `fail/borrow-precision/callable-result-field-stored-through-identity.buk`: SEM202 18:13 -> 18:21, IO-1
- `fail/borrow-precision/callable-result-field-through-identity.buk`: SEM202 17:13 -> 17:21, IO-1
- `fail/borrow-precision/callable-result-snapshot-argument-nested.buk`: SEM202 20:13 -> 20:21, IO-1
- `fail/borrow-precision/callable-result-stored-through-identity.buk`: SEM202 20:13 -> 20:21, IO-1
- `fail/borrow-precision/change-capture-inner-result-through-identity.buk`: SEM202 19:13 -> 19:21, IO-1
- `fail/borrow-precision/change-capture-result-through-two.buk`: SEM202 19:13 -> 19:21, IO-1
- `fail/borrow-precision/overwritten-param-mutable-view-read.buk`: SEM202 13:5 -> 13:16, IO-1
- `fail/box-parameter/read-while-mutable-view-live.buk`: SEM202 11:5 -> 11:16, IO-1
- `fail/memory-safety/argument-authority-take-inline-token-beside-view.buk`: SEM202 13:5 -> 13:13, IO-1
- `fail/memory-safety/call-access-by-value-array.buk`: SEM202 14:5 -> 14:13, IO-1
- `fail/memory-safety/call-access-by-value-copy-field.buk`: SEM202 14:5 -> 14:13, IO-1
- `fail/memory-safety/call-access-by-value-last-argument.buk`: SEM202 14:5 -> 14:13, IO-1
- `fail/memory-safety/call-access-by-value-receiver.buk`: SEM202 12:5 -> 12:13, IO-1
- `fail/memory-safety/call-access-by-value-struct-scalar-read.buk`: SEM202 14:5 -> 14:13, IO-1
- `fail/memory-safety/call-access-by-value-struct.buk`: SEM202 14:5 -> 14:13, IO-1
- `fail/memory-safety/call-access-element-of-field-pass.buk`: SEM202 20:5 -> 20:13, IO-1
- `fail/memory-safety/call-access-nested-pass-only.buk`: SEM202 17:5 -> 17:13, IO-1
- `fail/memory-safety/g11c/carrier-final-change-pass.buk`: SEM202 36:5 -> 36:12, IO-1
- `fail/memory-safety/inferred-parameter-invalidation-transitive.buk`: SEM202 42:5 -> 42:17, IO-1
- `fail/memory-safety/sequenced-lend-change-exclusive-view-live-loan.buk`: SEM202 16:5 -> 16:17, IO-1
- `fail/memory-safety/sequenced-lend-change-self-exclusive-view-live-loan.buk`: SEM202 26:5 -> 26:17, IO-1
- `fail/memory-safety/shared-pointer-carriers-distinct-borrows.buk`: SEM202 38:5 -> 38:18, IO-1
- `fail/memory-safety/snapshot-read-under-exclusive-loan.buk`: SEM202 13:5 -> 13:13, IO-1
- `fail/memory-safety/split-source-span-read.buk`: SEM202 13:5 -> 13:16, IO-1
- `fail/memory-safety/split-source-take.buk`: SEM202 24:13 -> 24:21, IO-1
- `fail/memory-safety/take-inline-view-under-exclusive-loan.buk`: SEM202 13:5 -> 13:13, IO-1
- `fail/relations/el1-composite-consume-conflict.buk`: SEM202 33:5 -> 33:20, IO-1

## Follow-up READY evidence (C9-4: IO-1 proof + bp-r211 + C1 wording, CO-R97/CO-R107/CO-R108)

MERGE-BASE integration `ae72a580f` (merge commit on this branch), rebuild and grants pass.

- Focused selection under `BUK_VERIFY=shadow-assert` (BorrowDiagnosticTests incl. the restored
  bp-r211 pin and the C1-wording pin, MirVerifierTests IO-1 identity + side-table readers,
  MirWorkTests IO-1 work-trace): the C9 tests pass; two FactProducerGateTests fail on the merged
  base itself (BorrowIssue `inferredCallContract` catch-alls, MirBorrow `collectBoundaryLoans`
  size; neither site is in the C9 diff - CO-INT's allowlist).
- One corpus run under shadow-assert (`.buk/c9/corpus-ready2.log`, TRX
  `.buk/test-results/2b59712d1199438fbc438bacbc6449bc/k3nig_NULLPTRXDE_2026-10-24_20_27_52_net10.0.trx`):
  6548 passed, 14 failed, 6562 total. Zero verdict moves attributable to C9:
  - 8 failures reproduce identically with the integration worktree's `ae72a580f` compiler
    (src-identical to that head): `described-exit-beside-callable-result-generic-valid` (SEM358),
    `g10-g10-rr11-unrelated-owner-valid` (SEM351), `list-intoiter-next-return-change-helper-generic`
    (SEM358), `c1-f4-owned-array-init-captures-temp-returns-storage-box-valid` (SEM329),
    `bounded-template-async-consumed` (SEM358), `described-exit-beside-callable-result-generic-escape`
    and `chain-view-type-drop-escape` (SEM351 header, SEM358 actual at base too),
    `bp-r193-thread-join-payload` (MIR062 CompilerInvariantFailure). Pre-existing on the merged
    base; not re-pinned (a verdict move is never re-pinned) - CO-INT's triage.
  - 6 failures are IO-1 position-only moves on the merged base (same code, same count), re-pinned
    with `members/c9-io1-repin.py` (it stops on any code/count move), Production agrees on all six:
    `inferred-parameter-invalidation-field` SEM202 43:5 -> 43:17;
    `inferred-parameter-invalidation-use-after` SEM202 37:5 -> 37:17;
    `callable-result-snapshot-argument` SEM202 21:13 -> 21:21;
    `change-capture-result-through-identity` SEM202 19:13 -> 19:21;
    `env-helper-caller-view-move-out` SEM202 25:5 -> 25:13;
    `token-overwrite-store-reads-local` SEM202 16:5 -> 16:9.
- `format` clean (it also formats one merged C2 line in MirSummaryScheduler.fs, whitespace only).

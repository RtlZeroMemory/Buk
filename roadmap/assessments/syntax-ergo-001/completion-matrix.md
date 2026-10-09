# PR67 completion matrix (SYNTAX-ERGO-001 bundle)

Writer: Claude takeover writer for PR67 (Opus 5.5, medium), from the frozen
[consolidation handoff](consolidation-handoff-2026-10-07.md) at `1db8a1ad`.
Members: [SYNTAX-ERGO-001](../../slices/SYNTAX-ERGO-001.md),
[TEXT-CONST-001](../../slices/TEXT-CONST-001.md),
[PRELUDE-RESULT-001](../../slices/PRELUDE-RESULT-001.md),
[PATTERN-ALTERNATIVE-001](../../slices/PATTERN-ALTERNATIVE-001.md), with the
empty-product dependency (D15) and fallible-Main reporting (D18).

Dispositions: `open`, `implemented-unverified`, `done` (executed evidence),
`invalid-input`, `obsolete-oracle`, `dependency(<PR/owner>)`,
`out-of-scope(<reason>, <owning spec>)`. Evidence names the exact tests, the
local run id under `.buk/test-results/` and passed/failed/total of that run.
Historical failures and rejected hypotheses are kept in the log at the end.

## Integration

| ID | Disposition | Owner | Evidence | Notes |
| --- | --- | --- | --- | --- |
| K1 merge of PR66 `5b05b3e5` | done | MirLowering, HirExpressionVerification, ledgers | merge commit `21361600`; run `eade6d508b254c8f982c92649405bf9c` 2367/0/2367 over control/patterns/text/memory-safety/failure corpora, BindingHirTests, EntryFailureNativeTests, CompilerCliTests | Conflicts resolved at owners: PR66 pattern origins (`HirBinding`/`BoundBinding` third field) carried through alternatives (binder rename, HIR014 verifier, MIR variant replacement); PR66 adjacent `MirDeclareLocal`+`MirInitializeLocal` kept in `bindPattern`, scope registration through `declarePatternInScope`; the shared logical alternative locals are initialized once per selected variant path (`MirInitializeLocal`, never overwrite); every variant's guard bindings collect into the arm's guard scope once; `lowerGuard` keeps PR66 iteration copy-argument backing inside the mutually recursive statement lowering. Ledgers: both sides' rows, main's compact layout restored. 34 PR66 Buk sources/fixtures and two F# fixture strings drop now-redundant prelude imports (blank line kept). |

## Handoff items

| ID | Disposition | Owner | Evidence | Notes |
| --- | --- | --- | --- | --- |
| A1 borrowed value-block tail provenance | done | `BorrowIssue.viewedPlace` | `BindingHirTests.held token aliases are admitted independently by HIR and MIR` (3 cases), corpus `run/control/value-block-held-token.buk`, `fail/control/value-block-held-token-conflict.buk` (SEM202 on the viewed storage), `fail/control/value-block-held-token-escapes.buk` (SEM354 for a block-local holder); run `eade6d508b254c8f982c92649405bf9c` 2367/0/2367 | A write token read out of a holder field now views the enduring field place, so the scoped alias slot is a reborrow-only view (no ScopeEndAccess) while loans on the original storage remain. No global scope-end suppression, no extended local backing, GC4 unchanged. |
| A2 startup format selection after specialization | done | `MirContracts.verifyProgramMetadata`, `EventEffectAuthority.EntryFailureReports` | `EntryFailureNativeTests.startup reporting orders Main cleanup formatting and error cleanup` (normal/panic/sink-failure), `BindingHirTests.fallible Main rejects missing or forged reporting metadata` (HIR006; MIR009 at SemanticGeneric for missing/forged Formatted; MIR063 for the same forgeries at SemanticGeneric and Instantiated admission); run `eade6d508b254c8f982c92649405bf9c` 2367/0/2367 | Nominal Display selection is re-derived only at SemanticGeneric, where conformances exist; the derived map is captured in the phase authority and compared at every later phase. No raw-flag trust, no retained conformances. |
| A3 text visibility matrix | done | ConstantBinding, ModuleScope | `fail/modules-text-constant-private/` (SEM362 naming both files), `run/modules-text-constant-internal/`, `fail/text/constant-export-private-owner.buk` (SEM328), `ModulePackageTests.an internal declaration is rejected from a dependent package with its declaring file(constant: true)` (SEM212 naming the declaring file), export across packages in `NativeGenericTests.ordinary surface survives deleted producer sources`; run `7d0d9fed445b4b24b63ceb48727b99f9` 5390/0/5390 (commit `865ae57d`) | |
| A4 associated text guard and negative initializer matrix | done | ConstantBinding, ConformanceBinding | `fail/text/constant-associated{,-conformance,-member,-unrequired}.buk` (SEM322, SEM322, SEM327, SEM107) plus the other `fail/text/constant-*` negatives; run `7d0d9fed445b4b24b63ceb48727b99f9` 5390/0/5390 (commit `865ae57d`) | Associated text stays rejected (out of scope by spec). |
| A5 Result identity and import repair matrix | done | CanonicalFixes, ModuleScope (CAN011), TypeDisplay.mismatchWithOrigins | `NativeGenericTests.canonical generic attempt survives source deletion and Result shadowing` (local and imported user Result: mismatch names `module Main`/`package 'outcomes'` and `package 'Buk.Std.Kernel'`; no CAN011 for a user Result in the source report or the source-free candidates; source-free CAN011 parity removes only the redundant member), `CorpusTests.canonical prelude repair preserves unrelated imports and rechecks` (identical emitted HIR before and after the repair; `From, Range` kept), `NativeDogfoodTests.first-party sources omit redundant prelude imports`; run `7d0d9fed445b4b24b63ceb48727b99f9` 5390/0/5390 (commit `865ae57d`) | Never broadened by spelling. |
| A6 value-control boundary matrix | done | BodyBinding, HIR facts, MirLowering | `run/control/value-if-context-chains.buk` (generic borrowed block alias `Pick[T]`, closure in a branch, else-if conditions once, catch over the chain), `run/control/value-if-take-exits.buk` (partial Take cleanup on every exit), `run/control/discard-once.buk` and `fail/control/discard-generic-unknown.buk` (constrained versus unknown generic), `fail/control/value-if-effect-ceiling.buk`, `fail/control/value-block-defer-ceiling.buk`, `fail/control/value-if-one-branch-move.buk` (SEM117), `run/control/value-if-await-loan.buk` (Runtime native 42) and the T5 corpus; run `7d0d9fed445b4b24b63ceb48727b99f9` 5390/0/5390 (commit `865ae57d`) (36 `control/` corpus cases) | GC4 unchanged; no local backing extension. |
| A7 alternative boundary / hostile transport | done | PatternBinding, PatternCoverage, HIR verifier, MirLowering (`branchVariants`), projection | all 29 `patterns/` corpus cases including new `run/patterns/alternative-residuals.buk` (nested `.A(1 \| 2)`, Close count 3, `is` subject once), `run/patterns/alternative-guard-armed-cleanup.buk` (guarded and irrefutable-last variants under an armed cleanup, Close once), `fail/patterns/alternative-unmatched-resource.buk` (SEM170 residual), `fail/patterns/alternative-nonexhaustive.buk` (SEM065), `fail/patterns/alternative-is-member-unreachable.buk` (SEM062 in `is`); `BindingHirTests.forged alternatives reject binding identities modes types and arity`, `BindingHirTests.alternative Cartesian expansion charges the MIR work budget`, `NativeGenericTests.ordinary surface survives deleted producer sources`; run `7d0d9fed445b4b24b63ceb48727b99f9` 5390/0/5390 (commit `865ae57d`) | |
| A8 D18 complete phase/native matrix | done (Windows); POSIX executed in the ERA1 Linux lane (run `f0b3b2bb`, 90/90: `startup reports the selected error to stderr` 5 rows, `typed stderr failure discharges the original escaped error`, the `fallible-main` corpus); the startup-ordering theory hooks kernel32 WriteFile and stays Windows-only | EntryFailureBinding, startup codegen | `EntryFailureNativeTests` 13/13 including `startup reporting orders Main cleanup formatting and error cleanup` (normal, panic, trap, sink-failure) and `startup reports the selected error to stderr` (5); `BindingHirTests.fallible Main rejects missing or forged reporting metadata`; 15 `fallible-main` corpus cases; run `7d0d9fed445b4b24b63ceb48727b99f9` 5390/0/5390 (commit `865ae57d`) | Trap: `[M]error: [F]`, no cleanup, status not 0/1/101. |
| A9 migration completion | done | first-party fixtures | `CompilerCliTests` has no Option import (125/125 passed); `NativeCollectionTests` duplicate closure binding still SEM011 (72/72 passed); intentional repair fixture and first-class `Nothing` cleanup negatives kept; run `7d0d9fed445b4b24b63ceb48727b99f9` 5390/0/5390 (commit `865ae57d`) | |
| A10 broad migration / Std validation | done (focused); authentic stdlib-core S3 is the coordinator's | lib, dogfood, tests | `grants`: numeric policy 37 sources, 0 violations; full corpus (Category=Corpus) and dogfood goldens in run `7d0d9fed445b4b24b63ceb48727b99f9` 5390/0/5390 (commit `865ae57d`); Std/Runtime/Sync/IO/Platform native classes in run the same run (Category=Native, StdCore, Runtime, Sync, Buffered, Arguments, Platform) | |
| A11 docs and truth reconciliation | done (pending S3 confirmation of the cited tests) | language docs, specs, ledgers | the four specs `Status: landed (PR67, bundle SYNTAX-ERGO-001)`; `lang.value-control`, `lang.pattern-alternatives`, `lang.text-constants`, `lang.prelude-result` promoted to `validated` with evidence IDs that each map to exact passing test names of run `ef5cb70505254af78ddc850f0f5f6c11` (5419/0/5419 on `df95f1b2`) (claims list sent with READY-PREMERGE); `std.foundation` gains two SYNTAXERGO001 evidence IDs; roadmap L1/L2 rows, slices README, CONTEXT lane table and `project-state.json` `nextGoal` (L1 MODULES-003, L2 NEVER-VALUE-001); decision-log F2/F4 name the landing; bsum PAIN-POINTS rows 15/16 closed; `language/failure.md` attempt identity; decision-log PR67-1..6 | DIAG-003 item 19 already narrowed; its wording stays DIAG-003's by spec. |
| A12 final gates | dependency(coordinator) | harness | | Writer runs `check`; tier C reviews, S3 and land are the coordinator's. |

## Member acceptance

Evidence run for every `done` row below: `7d0d9fed445b4b24b63ceb48727b99f9` 5390/0/5390 (commit `865ae57d`), unless named otherwise.

### SYNTAX-ERGO-001

| ID | Obligation | Disposition | Evidence (corpus under `tests/corpus/`, F# by class.member) | Notes |
| --- | --- | --- | --- | --- |
| SE1 | Mismatched branch types rejected with expected and found types | done | `fail/control/value-if-branch-types.buk` | |
| SE2 | Missing and malformed `else` rejected | done | `fail/control/value-if-missing-else.buk`, `fail/control/value-if-malformed-else.buk` | |
| SE3 | Never branch joins | done | `run/control/value-if-effects-and-scope.buk` (`if false { panic; }`), `run/control/value-if-blocks.buk` (`return` branch) | |
| SE4 | Expected types reach every branch; anchors as match arms | done | `run/control/value-if-context-chains.buk` (`.None`/`.Some` both orders), `run/control/value-if-effects-and-scope.buk` | |
| SE5 | Condition once, only the selected branch, along else-if chains | done | `run/control/value-if-effects-and-scope.buk` (trace 111), `run/control/value-if-context-chains.buk` (trace 123) | |
| SE6 | Failing call in a branch propagates through the single direct From | done | `run/control/value-if-direct-from.buk` | |
| SE7 | await in condition and branch, loans across the suspension | done | `run/control/value-if-await-loan.buk`, `run/control/value-if-await-block.buk`, `fail/control/value-if-await-block-missing.buk` (SEM230) | |
| SE8 | Postfix and outer catch apply to the whole chain; inner catch stays local | done | `run/control/value-if-effects-and-scope.buk`, `run/control/value-if-context-chains.buk` (catch over else-if chain) | |
| SE9 | Tail expressions only in value-position branches and arm blocks | done | `run/control/value-if-blocks.buk`; `fail/control/statement-arm-tail.buk`, `fail/control/function-tail-still-rejected.buk` | |
| SE10 | Discard: Copy, MustDrop rejected, unknown generic rejected, constrained accepted, once | done | `run/control/discard-once.buk`, `run/control/discard-owned-storage.buk`, `fail/control/discard-mustdrop.buk`, `fail/control/discard-generic-unknown.buk` | |
| SE11 | `{}` Unit arms in match and catch | done | `run/control/value-if-blocks.buk`, bsum/Rift goldens | |
| SE12 | Fallible Main: status 1 and stderr; cleanup order; i32/Unit success; MustDrop discharge; no-cleanup rejection | done | `run/failure/fallible-main-*.buk`; `EntryFailureNativeTests.startup reports the selected error to stderr` (5); `fail/control/fallible-main-mustdrop-no-cleanup.buk` | |
| SE13 | D18 formatting matrix | done (A8) | | |
| SE14 | Borrowing and ownership inside branches behave like match | done | `fail/control/value-if-one-branch-move.buk` (SEM117), `fail/control/value-block-borrow-escapes.buk`, `run/control/value-block-cleanup.buk`, `run/control/value-if-take-exits.buk`, `run/control/value-block-statement-facts.buk`, held-token cases (A1) | |
| SE15 | Source-free contract equality and source-deleted consumer | done | `NativeGenericTests.ordinary surface survives deleted producer sources`, `ProjectionFormatTests.value if and equivalent match publish identical contracts` | |
| SE16 | Formatter idempotence | out-of-scope(formatter does not exist, FORMAT-001) | | Recorded obligation of FORMAT-001. |
| SE17 | Statement-position arm blocks (D12) | done | `run/control/value-if-blocks.buk`, `run/control/value-block-loop-exits.buk`, bsum/Rift migrations | |
| SE18 | First-party migration (Ignore, `let ignored`, CollectAddItem, Rift `is not`) | done (A9, A10) | | |
| SE19 | Documents and ledger row | done (A11) | `lang.value-control` validated | |

### TEXT-CONST-001

| ID | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| TC1 | Module and inherent constants print exact bytes (SC3 escapes, non-ASCII) | done | `CorpusTests` `EntryFailureNativeTests.text constants print exact SC3 bytes`, `run/text/literal-constant-escapes.buk`, `run/text/literal-constants.buk` | |
| TC2 | Return, store in a field, pass to a Std StringView API without borrows | done | `run/text/literal-constants.buk` | |
| TC3 | Visibility: private cross-module (both files named), internal package-wide, export across packages, exported member on a private owner | done (A3) | | |
| TC4 | Negative initializers and declared types | done | `fail/text/constant-{concatenation,reference,call,integer,wrong-declared-type,missing-type}.buk` | |
| TC5 | Local text constant rejected with the scope message | done | `fail/text/constant-local.buk` | |
| TC6 | Byte character rejected; associated requirement and conformance member rejected | done (A4) | | |
| TC7 | Generic owner `Box[i32].Label` and through an alias | done | `run/text/inherent-constant-owners.buk` | |
| TC8 | Source-free consumer reads an exported constant | done | `NativeGenericTests.ordinary surface survives deleted producer sources` (`Public`, `Labels[i32].Text`) | |
| TC9 | Generic function using a private constant instantiated from another package | done | `EntryFailureNativeTests.private text edit rebuilds native and source deleted consumers` | |
| TC10 | OC10 hashing: exported literal, private-in-generic, private-unused | done | `ProjectionFormatTests.text constant edits obey OC10 contract and capsule identity` (3 scenarios) | |
| TC11 | Std survey | done | survey recorded in the handoff: `Std.Json.BooleanText` selects two literals; no single-literal helper to convert | |
| TC12 | bsum Heading conversion and documents | done (A10); documents A11 | | |

### PRELUDE-RESULT-001

| ID | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| PR1 | attempt without an import; Result annotation without an import | done | `run/failure/prelude-result.buk`, `run/modules-attempt-result-unimported/`, `run/modules-prelude-without-import/` | |
| PR2 | Local user Result plus attempt yields canonical Result; mismatch names both identities | done (A5) | | |
| PR3 | Imported user Result from another package plus attempt | done | `NativeGenericTests.canonical generic attempt survives source deletion and Result shadowing(imported: true)` | |
| PR4 | Explicit `import Std.Kernel.{Result}` behaves like the prelude | done | canonical repair test (identical HIR before and after removal) | |
| PR5 | Source-free consumer uses prelude Result | done | `NativeGenericTests.canonical generic attempt …` (both cases) | |
| PR6 | Exported generic attempt instantiated source-free by a consumer with its own Result | done | same test, fresh `bool` instantiation after deleting sources | |
| PR7 | OD8 warning cases | done (A5) | | |
| PR8 | No first-party non-canonical prelude import | done (A5) | | |
| PR9 | SEM132 only where the canonical Result is unavailable; documents | done (A11) | `fail/failure/prelude-result-unavailable.buk` | |

### PATTERN-ALTERNATIVE-001

| ID | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| PA1 | Scalar, Boolean, case, tuple, product alternatives at top level and nested | done | `run/patterns/alternatives.buk`, `run/patterns/alternative-residuals.buk` (nested case payload `.A(1 \| 2)`) | |
| PA2 | Same names run; missing name, take mode, type mismatch rejected | done | `fail/patterns/alternative-binding-{names,modes,types}.buk` | |
| PA3 | u8 exhaustive by alternatives; covered member SEM062; non-exhaustive | done | `run/patterns/alternatives.buk`, `fail/patterns/alternative-member-{unreachable,covered-by-earlier-arm}.buk`, `fail/patterns/alternative-nonexhaustive.buk` | |
| PA4 | Subject once; cleanup and ownership of payloads unchanged; unmatched resource alternatives | done | `run/patterns/alternative-guard-once.buk`, `run/patterns/alternative-owned-payloads.buk`, `run/patterns/alternative-residuals.buk` (cleanup count), `fail/patterns/alternative-unmatched-resource.buk` | |
| PA5 | Source-free generic use; forged HIR rejected | done | `NativeGenericTests.ordinary surface survives deleted producer sources`, `BindingHirTests.forged alternatives reject binding identities modes types and arity`, `BindingHirTests.alternative Cartesian expansion charges the MIR work budget` | |
| PA6 | bsum byte classification | done | bsum goldens | |
| PA7 | Documents and ledger | done (A11) | `lang.pattern-alternatives` validated, `language/control-patterns.md` | |

## Defects found during takeover

| ID | Disposition | Owner | Evidence | Notes |
| --- | --- | --- | --- | --- |
| T1 HIR edge retirement disagreed with MIR (8 memory-safety corpus failures: HIR027 on `g4b-o2`, `g4b-o5`, `view-write-pattern-payload-token`, `shared-downgrade-look-option-mutview-write`; extra SEM202 witnesses) | done | `HirOwnershipVerification` (edgeAvailable), `MirLowering` (single-variant patterns) | first failing run `f85dcc27…` (16 failed / 2201); fixed in run `eade6d508b254c8f982c92649405bf9c` 2367/0/2367 | The candidate retired an `is` subject on the unmatched edge for non-negated tests and for borrowed subjects; MIR retires an unmatched local only for `is not` and never a borrowed subject. Alternative-free patterns again bind directly (no branch-local projection locals), removing the extra unnamed borrower witnesses. |
| T2 value-block `use` + `continue` duplicated cleanup identities (HIR020 ICE) | done | `HirCallContracts.statementCleanups` | `run/control/value-if-take-exits.buk` (Loop); run `eade6d508b254c8f982c92649405bf9c` 2367/0/2367 | `statementRoots` is deep; compound statements were visited twice. |
| T3 binder Take-failure analysis ignored value blocks (SEM174 / HIR049 ICE) | done | `FunctionSummaries.analyzeTake` | `run/control/value-if-take-exits.buk` (Use, UseMatch); run `eade6d508b254c8f982c92649405bf9c` 2367/0/2367 | Now mirrors HirCallContracts' block-aware re-derivation. |
| T4 CAN009 fix-id collision (is-ladder rewrite and prelude import repair) | done | `ModuleScope.redundantPreludeImports` | `CorpusTests.canonical prelude repair preserves unrelated imports and rechecks`; run `7d0d9fed445b4b24b63ceb48727b99f9` 5390/0/5390 (commit `865ae57d`) | CAN011 free on PR69/PR70 branches. |
| T5 value-block walker audit (24 walkers, F1–F24) | done | shared part views `HirPart`/`BoundPart`/`SyntaxPart` (BM1) and each walker | run `7d0d9fed445b4b24b63ceb48727b99f9` 5390/0/5390 (commit `865ae57d`); probes recorded in handoff-g2: closure capture HIR004 fixed (exit 42, SEM015 non-change); nested return MIR049 fixed (exit 41); await in block ok, missing await SEM230; defers SEM168/SEM154/SEM155; lock order theory; imported-generic relocation through source-free surface; local origins name block borrowers | Corpus: `run/control/value-block-statement-facts.buk`, `run/control/value-if-await-block.buk`, `fail/control/value-if-await-block-missing.buk`, `fail/control/value-block-defer-{ceiling,transfer,liveness}.buk`, `fail/control/value-block-borrow-named.buk`. |
| T6 regressions from T5 in run `a34883d3…` | done | HirTypes transfer validation (block tail), HIR edge retirement (Change params), corpus oracles | run `7d0d9fed445b4b24b63ceb48727b99f9` 5390/0/5390 (commit `865ae57d`): `BooleanTests.negated pattern borrows a Change parameter`, `g4b2b5-whole-alias-union-*` (2), `alternative-owned-payloads`, `value-block-held-token-escapes` (SEM202), `value-block-borrow-escapes` (SEM351) all passed | |
| T7 MIR049 guarded match over a use-armed subject | done | MirLowering `branchVariants`/`patternCanFail` | `run/use-construction/guard-subject.buk`, `run/patterns/alternative-guard-armed-cleanup.buk`; run `7d0d9fed445b4b24b63ceb48727b99f9` 5390/0/5390 (commit `865ae57d`) | Cause: the variant loop always made a failure block for each variant; after a wildcard it was never entered, but its jump into the next test joined that block with an empty defer stack (the verifier seeds unreached blocks empty). PR66 guard/cleanup structure kept. Same chain now serves `is`; an alternative member chain stops at an irrefutable member. Also found: `is` alternatives lacked SEM062 for a member covered earlier in the alternative (fixed, `unreachableAlternativeMembers`). |
| T8 guarded arm whose guards all diverge lowered its value anyway (MIR013 in `ResidualCaptureNativeTests` captures, match-cleanup programs); stale residual fixture replace target (SEM086 `unknown interface 'From'` in set-small/set-owned) | done | MirLowering match arm (`valueEntered`), `NativeResidualPayloadTests` fixture | first seen in run `ac511cb31a8b4071ba4f52b99a20f48c` (3 failed / 272); fixed in run `7d0d9fed445b4b24b63ceb48727b99f9` 5390/0/5390; corpus `run/patterns/guard-diverging-arm.buk` | The first came from the generation-2 variant chain (PR66 marked its valueBlock unreachable; restored). The second was an import-migration leftover: the replace target still named `Option`. |
| T9 `_ if panic` followed by an arm that moves an armed resource: MIR052 invalid cleanup disarm (pre-existing on origin/main `5b05b3e5`) | done | MirLowering match arms (`branchVariants` failure report, guard failure edge, `testEntered`) | commit `aacb660e`; run `0909a92f77ba4f0289054d50d577fc77` 4183/1/4184 (Category=Corpus, StdCore, BindingHir, Boolean, HirVerifier, NativeGeneric, NativeDogfood, CorpusTests; the one failure was the new case's header comment read as a directive), fixed at `d71d4641`, run `2a0852753c7e4549b5f2bf2eab451ff6/` 2/2 (`run/patterns/guard-diverging-irrefutable.buk`, `run/patterns/guard-diverging-arm.buk`) | The coordinator assigned it to this PR. Arms after an irrefutable arm whose guard cannot fail are never entered and are no longer lowered. |

## Review round 1 findings (consolidation `.buk/reviews/syntax-ergo-001/consolidation-r1.md`)

| ID | Disposition | Owner | Evidence | Notes |
| --- | --- | --- | --- | --- |
| P1 break/continue in a while condition miscompiled | done | binder SEM398 (SE-W1, proposed), BoundFlow, HirFacts, HIR leavesLoop | commit `028f43d3`, `d008d794`; `fail/control/while-condition-loop-exit.buk`, `run/control/while-condition-nested-loop.buk`; run `95dcae710da043919b46a15b0ff1d8f4` 4361/2/4363 on `38a1fbf2` (only the two FactProducerGateTests failed) | The closure-body reset of `whileConditionDepth` pushed `bindRepeatedCallback/body` over the 60-line nested ceiling (gate failure, open). |
| P2 alternative guard locals MIR009/MIR015 | done | MirLowering `renameGuardCopy`, `MirIdentityRename` | commit `1abe93ce`; `run/patterns/alternative-guard-locals.buk` (is/match/let/use, once-per-evaluation cleanup); run `95dcae710da043919b46a15b0ff1d8f4` 4361/2/4363 on `38a1fbf2` (only the two FactProducerGateTests failed) | ICE before the fix (MIR009, MIR015, MIR064 probes). |
| P3 value-if as a block tail | done | Syntax `valueIfTail`, grammar.md | commit `38a1fbf2`; `run/control/value-if-block-tail.buk`, `fail/control/value-if-statement-tail.buk`; run `95dcae710da043919b46a15b0ff1d8f4` 4361/2/4363 on `38a1fbf2` (only the two FactProducerGateTests failed) | |
| P4 value-if condition bound as a guard | done | BodyBinding (pre-bound value-if condition), HirOwnershipVerification (`valueIf` shape) | commit `38a1fbf2`; `run/control/value-if-consuming-condition.buk`, `fail/control/value-if-condition-retires.buk` (SEM117 in else); run `95dcae710da043919b46a15b0ff1d8f4` 4361/2/4363 on `38a1fbf2` (only the two FactProducerGateTests failed) | The `valueIf` shape match in HirOwnershipVerification is a new catch-all site (gate failure, open: allowlist as `selects` or make exhaustive). |
| P5 tail after divergence unchecked | done | BodyBinding ArmBlockExpression | commit `38a1fbf2`; `fail/control/unreachable-tail-checked.buk`; run `95dcae710da043919b46a15b0ff1d8f4` 4361/2/4363 on `38a1fbf2` (only the two FactProducerGateTests failed) | |
| P6 discard vs BF-G3 | done | BodyBinding discard (`isMustDrop`, `bindLocalInitializer`) | commit `38a1fbf2`; `run/control/discard-generic-unbounded.buk`, `fail/control/discard-generic-mustdrop.buk`; `discard-generic-unknown` removed; control-patterns rule 8 and spec amended; run `95dcae710da043919b46a15b0ff1d8f4` 4361/2/4363 on `38a1fbf2` (only the two FactProducerGateTests failed) | Look T discard only reads the borrow (accepted). |
| P7 value-if diagnostic wording | done | BodyBinding match join (`construct`, `branchNoun`) | commit `38a1fbf2`; `ExpressionInferenceTests.value if diagnostics name the if and report expected and found`; run `95dcae710da043919b46a15b0ff1d8f4` 4361/2/4363 on `38a1fbf2` (only the two FactProducerGateTests failed) | |
| P8 ledger states per spec | done | ledgers | commit `bd3bbe66`: lang.value-control, lang.text-constants, lang.prelude-result, lang.pattern-alternatives are `implemented`; value-control and std.foundation list the POSIX fallible-Main startup blocker (post-merge linux-test) | claims use state:implemented |
| P9 std.foundation evidence honesty | done | ledgers/claims | commit `bd3bbe66`; the claim now cites `run/iterator-map-filter-collect.buk` and `run/memory-safety/g10b-collect-shared-claim-valid.buk` (execute CollectStep's arm block) beside the import scan; run `428eea49db294581b096c46e1c16626f` 5223/0/5223 on `a053ab44` (Corpus, Native, StdCore and the focused classes) | |
| P10 empty-product header leak | done | Syntax `withEmptyProductContext` (parseBlockCore, parseMatchArms) | commit `104dd9fd`; `run/control/empty-products-header-blocks.buk`; run `428eea49db294581b096c46e1c16626f` 5223/0/5223 on `a053ab44` (Corpus, Native, StdCore and the focused classes) | pre-fix failure from the s1-F6 probe |
| P11 GC4 Look T through a value join (MIR032) | done | BodyBinding `bindOrdinaryTransferInto` (`borrowedJoin` via `BoundFlow.retainedOwnerLocals`) | commit `825ab93f`; `fail/control/gc4-join-value-if.buk`, `gc4-join-arm-block.buk`, `gc4-join-match.buk` (each MIR032 before the fix, SEM207 after); run `428eea49db294581b096c46e1c16626f` 5223/0/5223 on `a053ab44` (Corpus, Native, StdCore and the focused classes) | observing a borrowed join through a Look argument stays admitted |
| P12 test pins | done | tests | commit `f703969c`; `@ line:col` on 15 SEM322/SEM047/SEM167/SEM138/SEM005 cases; `CorpusHeaderTests.spec-mandated diagnostics keep their wording` (9 cells); `fail/control/statement-catch-unit-handler.buk`; SE8 `fail/control/value-if-inner-catch-local.buk` + `run/control/value-if-inner-catch-propagates.buk`; `WindowsOnlyTheory` skips the startup ordering matrix off Windows; run `428eea49db294581b096c46e1c16626f` 5223/0/5223 on `a053ab44` (Corpus, Native, StdCore and the focused classes) | the ProjectionFormat value-if/match tautology (s1-F8) stays: the parser emits one MatchExpression, so the source-free consumer test carries the evidence |
| P13 value-block result initialization | done | MirLowering `blockResultLocals` | commit `1f5d76cf`; `BooleanTests.value block results are initialized not overwritten`; run `428eea49db294581b096c46e1c16626f` 5223/0/5223 on `a053ab44` (Corpus, Native, StdCore and the focused classes) | |
| P14 reporter identity authentication | done | HirVerification (HIR006 `EntryFailureReport.reporterName`), MIR063 seal | commit `ee371f93`; `BindingHirTests.fallible Main rejects missing or forged reporting metadata` (user `Swallow` reporter, HIR and MIR063); run `428eea49db294581b096c46e1c16626f` 5223/0/5223 on `a053ab44` | decision PR67-8 |
| P15 startup platform calls inventory rationale | done | decision log | commit `bd3bbe66`, decision PR67-7 (no inventory row, coordinator ruling) | |
| P16 tests/ prelude-import migration | done | corpus fixtures, idiom scan | commit `7e0911cd`: 81 fail cases migrated (blank line kept), maybe.buk restored, `NativeDogfoodTests.first-party sources omit redundant prelude imports` scans tests/ with two named exemptions; run `428eea49db294581b096c46e1c16626f` 5223/0/5223 on `a053ab44` (Corpus, Native, StdCore and the focused classes) | |
| P17 document defects | done | decision log, PAIN-POINTS, Std/Rift padding | commit `bd3bbe66`; locks regenerated, grants pass | |

## Review round 2 findings (reports `.buk/reviews/syntax-ergo-001/s{1,2,3}-*-r2.md`)

| ID | Disposition | Owner | Evidence | Notes |
| --- | --- | --- | --- | --- |
| s2-N1 value-if condition consuming a MustDrop owner (MIR055/HIR047) | done | `HirValueIf.tryParts` (HirModel); HirOwnershipVerification cleanup join; MirLowering `lowerValueStatements` via a statement `HirIf`, `disarmedCleanups` | commit `a6b95b2a`; `run/control/value-if-consuming-mustdrop-condition.buk` (Take parameter, else-if chain, `use` local, early-return branch; exact Close counts; MIR055 and HIR047 before the fix); run `da3ee1f254304dc58ed3aaa2ef6924e0` 5359/0/5359 on `a591ddd6` | contained path taken, decision PR67-9; no split |
| s2-N2 alternative guard semantics unwritten | done | decision PA-G1 (proposed), control-patterns.md | commit `a591ddd6`; `run/patterns/alternative-guard-first-member.buk`; run `da3ee1f254304dc58ed3aaa2ef6924e0` 5359/0/5359 on `a591ddd6` | `(v, _) \| (_, v)` is SEM062 (second member unreachable), so the case uses `(v, 7) \| (1, v)` on (1,7), (8,7), (1,9), (9,9) |
| s1-N1 valueIfTail speculation not transactional | done | Syntax `valueIfTail` | commit `14c46f2b`; `NumericPolicyTests.a failed value if tail speculation records each initializer once`; run `da3ee1f254304dc58ed3aaa2ef6924e0` 5359/0/5359 on `a591ddd6` | |
| s1-N2 borrowed join as a take argument (MIR032) | done | BodyBinding `borrowedJoinValue` (shared by transfers and take arguments) | commit `633807c2`; `fail/control/gc4-join-argument.buk`; run `da3ee1f254304dc58ed3aaa2ef6924e0` 5359/0/5359 on `a591ddd6` | |
| s1-N3 SE-W1 at loop depth 0 | done | BodyBinding SEM398 guard | commit `633807c2`; `fail/control/while-condition-loop-exit.buk` (top-level case); run `da3ee1f254304dc58ed3aaa2ef6924e0` 5359/0/5359 on `a591ddd6` | |
| s1-N4 grammar note placement | done | language/grammar.md | commit `14c46f2b` | docs |

## Log

- 2026-10-07: takeover start at `1db8a1ad`; K1 merge of PR66.
- 2026-10-07: rotation at `f74c8875` (handoff `.buk/rotation/handoff-g2.md`).
- 2026-10-07: generation 2: T7 fixed at `da8fe167`, T8 at `865ae57d`, T9 at `aacb660e`; first T7 hypothesis (guard lowering order versus PR66) rejected: the guard structure matched PR66, the never-entered variant failure block was the cause.
- 2026-10-08: A11 reconciled; `check` passed on `df95f1b2` after the fact-producer gate repairs (exhaustive `HirExpression.parts`, moved selection sites, size ceilings), regenerated locks and a whitespace fix; run `ef5cb70505254af78ddc850f0f5f6c11` 5419/0/5419 on `df95f1b2` (Corpus, Native, StdCore and the focused classes, FactProducerGateTests).
- 2026-10-08: review round 1 (three tier-C reports blocked). Generation 2 fixed P1-P7 (commits `028f43d3`..`38a1fbf2`) and rotated at ~590k (handoff `.buk/rotation/handoff-g3.md`).
- 2026-10-08: g3 round-2 fixes `825ab93f`..`bd3bbe66` (P1/P4 gates via withWhileConditionDepth and a catch-all-free valueIf; P8-P17). Run `c18bffac0e894723b68a5c792bfd68b0` 4379/1/4380 failed only the P14 test source (fixed); final run `428eea49db294581b096c46e1c16626f` 5223/0/5223 on `a053ab44`, FactProducerGateTests included.
- 2026-10-08: review round 2 (s1, s3 clear; s2 blocked on N1). Fixes `a6b95b2a`..`a591ddd6`; run `da3ee1f254304dc58ed3aaa2ef6924e0` 5359/0/5359 on `a591ddd6`.

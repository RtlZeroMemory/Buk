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
| A3 text visibility matrix | done | ConstantBinding, ModuleScope | `fail/modules-text-constant-private/` (SEM362 naming both files), `run/modules-text-constant-internal/`, `fail/text/constant-export-private-owner.buk` (SEM328), internal across packages SEM212 (probe; F# case pending), export across packages in `NativeGenericTests.ordinary surface …`; run `eade6d50` | |
| A4 associated text guard and negative initializer matrix | done | ConstantBinding, ConformanceBinding | `fail/text/constant-associated{,-conformance,-member,-unrequired}.buk` (SEM322, SEM322, SEM327, SEM107) plus existing negatives; run `eade6d50` | Associated text stays rejected (out of scope by spec). |
| A5 Result identity and import repair matrix | open | CanonicalFixes, DependencyImports, ModuleScope | | |
| A6 value-control boundary matrix | open | BodyBinding, HIR facts, MirLowering | | |
| A7 alternative boundary / hostile transport | open | PatternBinding, PatternCoverage, HIR verifier, MirLowering, projection | | |
| A8 D18 complete phase/native matrix | open | EntryFailureBinding, startup codegen | | |
| A9 migration completion (CompilerCliTests imports, NativeCollectionTests Ignore) | open | first-party fixtures | | |
| A10 broad migration / Std validation | open | lib, dogfood, tests | | |
| A11 docs and truth reconciliation | open | language docs, specs, ledgers | | |
| A12 final gates | dependency(coordinator) | harness | | Writer runs `check`; tier C reviews, S3 and land are the coordinator's. |

## Member acceptance

(Filled in below as evidence is executed.)

## Defects found during takeover

| ID | Disposition | Owner | Evidence | Notes |
| --- | --- | --- | --- | --- |
| T1 HIR edge retirement disagreed with MIR (8 memory-safety corpus failures: HIR027 on `g4b-o2`, `g4b-o5`, `view-write-pattern-payload-token`, `shared-downgrade-look-option-mutview-write`; extra SEM202 witnesses) | done | `HirOwnershipVerification` (edgeAvailable), `MirLowering` (single-variant patterns) | first failing run `f85dcc27…` (16 failed / 2201); fixed in run `eade6d508b254c8f982c92649405bf9c` 2367/0/2367 | The candidate retired an `is` subject on the unmatched edge for non-negated tests and for borrowed subjects; MIR retires an unmatched local only for `is not` and never a borrowed subject. Alternative-free patterns again bind directly (no branch-local projection locals), removing the extra unnamed borrower witnesses. |
| T2 value-block `use` + `continue` duplicated cleanup identities (HIR020 ICE) | done | `HirCallContracts.statementCleanups` | `run/control/value-if-take-exits.buk` (Loop); run `eade6d508b254c8f982c92649405bf9c` 2367/0/2367 | `statementRoots` is deep; compound statements were visited twice. |
| T3 binder Take-failure analysis ignored value blocks (SEM174 / HIR049 ICE) | done | `FunctionSummaries.analyzeTake` | `run/control/value-if-take-exits.buk` (Use, UseMatch); run `eade6d508b254c8f982c92649405bf9c` 2367/0/2367 | Now mirrors HirCallContracts' block-aware re-derivation. |
| T4 CAN009 fix-id collision (is-ladder rewrite and prelude import repair) | implemented-unverified | `ModuleScope.redundantPreludeImports` | commit `f74c8875`; CAN011 free on PR69/PR70 branches (checked) | Coordinator approved CAN011. Repair test renamed; rerun pending. |
| T5 value-block walker audit (24 walkers, F1–F24) | implemented-unverified | shared part views `HirPart`/`BoundPart`/`SyntaxPart` (BM1) and each walker | commit `f74c8875`; run `a34883d3472f4c9b8ba6905682f834d6` (4345/7/4352, before the last fixes); probes: closure capture HIR004 ICE now ok (exit 42) and SEM015 for a non-change callable; nested return MIR049 ICE now ok; await in block statement ok and missing await SEM230; defer ceiling SEM168, defer transfer SEM154, defer liveness SEM155 in blocks; block-local borrower named in SEM202 | All 24 walker findings fixed at their owners (see handoff-g2). Corpus: `run/control/value-block-statement-facts.buk`, `run/control/value-if-await-block.buk`, `fail/control/value-if-await-block-missing.buk`, `fail/control/value-block-defer-{ceiling,transfer,liveness}.buk`, `fail/control/value-block-borrow-named.buk`; F#: lock order in value block, CAN005 value-block writes, source-free surface with call/use inside a block. Rerun required. |
| T6 regressions from T5 in run `a34883d3…` | implemented-unverified | HirTypes transfer validation (block tail), HIR edge retirement (Change params), corpus oracles | commit `f74c8875` | 7 failures: 2 oracle updates (`value-block-borrow-escapes` now SEM351, `value-block-held-token-escapes` now SEM202 naming holder/alias, both better located after local origins); 3 HIR027 on Change-parameter `is` (fixed: Change params never retired); HIR048 on value-if with owned tail (fixed: block tail is a transfer position); MIR049 `run/use-construction/guard-subject.buk` OPEN. |
| T7 MIR049 guarded match over a use-armed subject | open | MirLowering match-arm/guard lowering | reproducer: `let n = prior.N; use r = match n { _ if n == 1 => MakeH(42, s), _ => MakeH(7, s), };` fails; Boolean match without guard passes; PR66 main binary passes | Not yet bisected to merge vs candidate. |

## Log

- 2026-10-07: takeover start at `1db8a1ad`; K1 merge of PR66.
- 2026-10-07: rotation at `f74c8875` (handoff `.buk/rotation/handoff-g2.md`).

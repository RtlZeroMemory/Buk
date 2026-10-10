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
`skipped-ruling`, `dependency(<member>)`, `out-of-scope(<reason>, <spec>)`.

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
| 10a.7 | Crash regressions on the CLI stack, failing before | done | HirVerifierTests "HIR verification of a long statement sequence runs on the command stack" (independent 4000, chained 900) and "MIR lowering of a long statement sequence runs on the command stack" (independent 2000, chained 500, chained 900), threads of `Program.CommandStackBytes`; on the base compiler (detached worktree `perf-s1-front-exp`) the HIR 4000 row and all three lowering rows crash the test host with stack overflow | |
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
| 9.1 | Hoist body-only bindings of `verifyExpressionWithFacts` into one per-body record | open | | reading notes in the rotation handoff |
| 9.2 | Same for `verifyStatementsWithFacts` | open | | its per-statement prologue now runs once per sequence (bf6182a0) |
| 9.3 | Invariant: identical HIR verification results and diagnostics | open | | |
| 9.4 | Tests: `HirVerifierTests`, HIR suites, corpus | open | | |
| 9.5 | Acceptance: `sf-hir-verify` at 50k falls >= 30% (indicative, A/B) | open | | |
| 9.6 | Acceptance: its allocation falls >= 40% (indicative, A/B) | open | | |
| 9.k | KILL check: closures capturing per-expression state stay per expression | open | | |

## T1.7: remove the binder's eager per-implementation requests (FB4)

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| 7.1 | Delete the `applySelected` per-implementation request loop; keep the slot request | open | | |
| 7.2 | Delete `MemberBinding.interfaceImplementationRequests` | open | | |
| 7.3 | Invariant: residual applications do not reach projection keys (`ProjectionSourceIndex.fs`) | open | | |
| 7.4 | Golden `tests/fixtures/perf-parity/t1-7.json` captured at the parent; every Std `.bki` byte-equal (R17: manifest signature envelope excluded and named) | open | | |
| 7.5 | Diagnostics (IDs, positions) unchanged | open | | |
| 7.6 | Corpus case: method-generic slot implementation chosen at the post-pass | open | | |
| 7.7 | Source-free consumer test through a Std generic (`Display.Format`) | open | | |
| 7.8 | Acceptance: mirWork falls >= 1% (of 9,655,514) | open | | |
| 7.k | KILL: any `.bki` or diagnostic change | open | | |

## Member gate

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| G.1 | Corpus directories the changes can affect | open | full corpus passed at the lowering loop; rerun needed at the final commit | |
| G.2 | `pwsh ./tools/buk.ps1 check` | open | | |

## Failed hypotheses

- The binder's statement loop itself was not the superlinear part (bindStatementSequence
  is already a loop); the cost was BodyState.constantScope's whole-scope rebuild.
- First FactProducerGate failure after the loop rewrite: renamed per-statement
  functions changed allowlist paths and pushed verifyEmptyCaseUpdatesWithFacts over
  the 150-line ceiling; fixed by keeping the name `next` and using List.fold.

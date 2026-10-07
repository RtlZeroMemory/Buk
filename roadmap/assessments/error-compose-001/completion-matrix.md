# ERROR-COMPOSE-001 bundle completion matrix (PR70)

Writer: Claude Opus 5.5 (medium), persistent PR70 writer under the
2026-10-07 Claude takeover. Base: PR65 `4972dbcc`; frozen Sol handoff
`7b3d6a77`. Every row below has an explicit disposition; historical failures
and failed hypotheses stay in the [handoff](consolidation-handoff-2026-10-07.md),
the [manifest](README.md) and the [execution inventory](execution-evidence-2026-10-07.md).

Dispositions: `open`, `implemented-unverified`, `done` (executed evidence),
`invalid-input`, `obsolete-oracle`, `dependency(<PR/owner>)`,
`out-of-scope(<reason>, <spec>)`.

## Handoff items

| ID | Subject | Disposition | Owner | Evidence | Notes |
| --- | --- | --- | --- | --- | --- |
| C01 | Direct Map/Filter/Collect SEM095 | open | DeclarationCompletion / TypeNormalization associated-item substitution | — | No speculative Copy/MustDrop; IT10 untouched |
| C02 | Bare private `fails` inference + rejection matrix | open | Syntax, declaration signatures, BodyState, failure summaries | — | Absent functionality |
| C03 | Generic duplicate typed arms / residual collapse | open | PatternBinding, Bound/Hir pattern models, capsules, MirMaterialization | — | |
| C04 | Set shape inference/unification | open | TypeNormalization matchShape/tryUnify | — | |
| C05 | Nested Result member arms, attempt, closure capture matrix | open | PatternBinding, BodyBinding, ClosureBinding | — | |
| C06 | Owned failure cleanup, canonical ABI/authority | open | OwnershipObligations, HIR/MIR cleanup, projection | — | |
| C07 | Stable identity/projection/layout completeness | open | StableIdentity, SemanticTypeCatalog, Projection* | — | Reconcile to PR69 catalog at its merge |
| C08 | Missing-member fix, explain, conversion dependency audit | open | CanonicalFixes, SemanticExplanations, CompilerDerivation | — | |
| C09 | Failure API diff and presentation | open | ProjectionPresentation, API diff | — | |
| C10 | Adapter error algebra (Kernel) + LineReader/flagship adoption | open | lib/Std.Kernel, iterator binding; LineReader part dependency(PR67) | — | |
| C11 | Recursive/mutual derive, GR1 | dependency(PR69 nested SEM150) | CompilerDerivation | — | Non-recursive parts and GR1 can proceed |
| C12 | Six Std.Memory Box/List Eq/Hash/Ord | open | lib/Std.Memory | — | D17 |
| C13 | Empty/zero-case derive matrix | open (zero-case); dependency(PR67 empty products) for fieldless native | CompilerDerivation, CanonicalFixes | — | D15/D17 |
| C14 | Box authority matrix and old ban negatives | open | binder/HIR/MIR Box owners | — | D19; keep unrelated SEM149/SEM153 |
| C15 | Execution final contract matrix | open | ExecutionBinding/FunctionSummaries | — | |
| C16 | PR66 memory integration | implemented-unverified | MirLowering captureFailure (MirInitializeLocal), HirExpressionVerification | merge commit pending | Conflicts: 10 MirLowering hunks (kept unified `captureFailure`, now `MirInitializeLocal`), HIR duplicate `patternHasTake` removed in favor of module-level one |
| C17 | PR67/PR68/PR69 shared ownership integration | dependency(PR69, PR67, PR68) | coordinator order | — | |
| C18 | Std.Sync markers | open | lib/Std.Sync | — | |
| C19 | Whole-repository try/await migration | dependency(PR69, PR67, PR68 landed) | canonical fixes, each source owner | — | Once, after predecessors |
| C20 | Docs/ledgers/status closeout | dependency(all predecessors landed) | slice canonical owners | — | |

## Member acceptance obligations

| Spec | Obligation | Disposition | Evidence |
| --- | --- | --- | --- |
| DERIVE-001 | From per eligible case + propagation | done (pre-merge) | derive-from corpus 4/4 (TRX 7fc2bac9…); recheck after merge |
| DERIVE-001 | Duplicate payload rejection | done (pre-merge) | derive-from corpus |
| DERIVE-001 | Non-unary skipped (D13) | implemented-unverified | |
| DERIVE-001 | Generic Eq/Hash/Ord requires synthesis | implemented-unverified | |
| DERIVE-001 | Missing field conformance with path | done (pre-merge) | phase regression TRX 008471f3… |
| DERIVE-001 | Hash/Ord without Eq rejected | implemented-unverified | |
| DERIVE-001 | Empty types (fieldless struct) | dependency(PR67 D15) | |
| DERIVE-001 | Vacuous derive rejection (From, zero-case union) | open (zero-case part) | |
| DERIVE-001 | Recursive Box/List + mutual | dependency(PR69) / C11, C12 | |
| DERIVE-001 | Source-free derived conformance | done (pre-merge) | TRX fb95c97d… |
| DERIVE-001 | Explain lists generated conformances | open (C08) | |
| DERIVE-001 | Flagship error unions use @derive(From) | open | |
| ERROR-COMPOSE-001 | Existing-program identity | open | |
| ERROR-COMPOSE-001 | Normalization incl. generic | done (pre-merge, non-generic duplicate arm part open C03) | failure-set 18/18 TRX 9342bed0… |
| ERROR-COMPOSE-001 | Injection | done (pre-merge) | failure-set 18/18 |
| ERROR-COMPOSE-001 | Source-free sets + API diff | partial: source-free done; API diff open (C09) | |
| ERROR-COMPOSE-001 | Boundary conversion + missing member fix | partial: conversion done; derived-From fix open (C08) | |
| ERROR-COMPOSE-001 | Partial-catch narrowing + match over Result | partial (C05) | |
| ERROR-COMPOSE-001 | Bare `fails` inference | open (C02) | |
| ERROR-COMPOSE-001 | Pipeline example IO/Parse/Alloc native | open (C01, C10) | |
| ERROR-COMPOSE-001 | Adapter signatures; Map[Error=E] removed | open (C10) | |
| TRY-MARKER-001 | Missing try rejected + fix | done (pre-merge) | marker 10/10 TRX 0c62d733… |
| TRY-MARKER-001 | One try covers nested | done (pre-merge) | same |
| TRY-MARKER-001 | Result re-entry two-step | done (pre-merge) | same |
| TRY-MARKER-001 | Redundant warning/fix; generic no warning | done (pre-merge) | same |
| TRY-MARKER-001 | Closure boundary | done (pre-merge) | same |
| TRY-MARKER-001 | try in catch arm / try await / value if | partial; value-if dependency(PR67) | |
| TRY-MARKER-001 | Imported failing functions require try | open | |
| TRY-MARKER-001 | Whole migration + embedded parse check | dependency (C19) | |
| EXEC-ERGO-001 | Direct pipeline without await | open (C01) | |
| EXEC-ERGO-001 | Suspending still requires await | partial (C15) | |
| EXEC-ERGO-001 | Generic I: Iterator still requires await | partial (C15) | |
| EXEC-ERGO-001 | Redundant await warning/fix | done (pre-merge) | TRX e585287b… |
| EXEC-ERGO-001 | Source-free parity | done (pre-merge) | TRX e585287b… |

## Integration log

- 2026-10-07 K1: merge `origin/main` PR66 `5b05b3e5` into `7b3d6a77`.
  Conflicts resolved at owners: MirLowering failure capture keeps the unified
  `captureFailure` (subset/set conversion) and now emits `MirInitializeLocal`
  for the fresh error local, matching PR66's initialize-versus-overwrite rule;
  the generated set-dispatch result local also initializes once per branch.
  HirExpressionVerification keeps one module-level `patternHasTake` with PR66's
  three-field `HirBinding`.

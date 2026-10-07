# Worker A consolidation handoff, 7 October 2026

**Incomplete interim integration.** The human authorized opening the remaining
draft PRs before final clearance, Astra merging them, and one new Sol 6.1 XHIGH
consolidation session repairing the combined functionality and evidence. That
instruction supersedes this worker's previous REVIEWED/READY/S3 sequence for
this interim PR. Normal final review and validation remain required after
consolidation. No review clearance or passing S3 receipt exists for this work.

## Frozen scope and identity

- Worktree: `F:/Buk-worktrees/syntax-ergo-001`; branch:
  `slice/syntax-ergo-001`; original HEAD and slice base:
  `4972dbcc5f7c74685849201647009906e4d4f860`.
- Members: [SYNTAX-ERGO-001](../../slices/SYNTAX-ERGO-001.md),
  [TEXT-CONST-001](../../slices/TEXT-CONST-001.md),
  [PRELUDE-RESULT-001](../../slices/PRELUDE-RESULT-001.md),
  [PATTERN-ALTERNATIVE-001](../../slices/PATTERN-ALTERNATIVE-001.md).
- This document is part of the freeze commit. Obtain that commit and tree with
  `git rev-parse HEAD` and `git rev-parse HEAD^{tree}`; the exact identities are
  also supplied in the HANDOFF message and draft PR description. No sibling
  branch was rebased or merged into this worktree.
- Only this worker wrote implementation. No implementation or review subagents
  were launched. The final active test invocation completed; none remains
  running. All implementation and evidence are retained, including failing work.
- No merge/cherry-pick/rebase conflict was present at freeze. The draft is for
  Astra's interim integration; this worker does not merge it.

## Decisions and execution constraints

The controlling records are in [the decision log](../../../development/decision-log.md).

- **D12:** Statement-position match/catch arm blocks contain ordinary statements;
  fallthrough is Unit and divergence is Never. Return/fail/enclosing-loop exits
  retain ordinary cleanup. No statement tails or implicit function returns.
  Catch success joins handlers, preserving success and MustDrop obligations.
- **D15:** Empty products are distinguished by grammar context. Outer control
  header braces start the control body; nested call arguments and grouped
  expressions admit `Empty {}`. Never use capitalization or name resolution to
  choose the parse. This context distinction is implemented and tested.
- **D18:** Use canonical `Std.Kernel.Format.DisplayFormat.Display` through
  ordinary nominal conformance and generic calls, and the real
  `Std.Platform.ErrorOutput.Standard`/TextWriter from the declared graph. Do not
  fetch dependencies or insert imports. Selected Display without Platform is a
  located Main diagnostic; absent canonical protocol/conformance uses the type
  name on stderr without Platform. Write prefix, Look-format the original error,
  then newline on success, without buffering, allocation or sanitization. Typed
  sink failure stops, disposes its error normally, never retries or recurses,
  discharges original error once, and exits 1. Main cleanup precedes reporting;
  original cleanup follows reporting or sink failure. Arm original cleanup before
  formatting so Panic cleans up and exits 101; Trap remains fatal without cleanup.
- **D24:** Preserve Rift/Weave/bsum explicit catches, stderr policies and chosen
  exit mappings. Rift operational failure 2 differs from unequal-input 1. Do not
  add artificial `fails E` to fully handled Main or remove application handlers.
  Dedicated native startup tests qualify escaped failures; CLI goldens qualify
  application policy. No extra broad review/test round was authorized by D24.
- OC10 text public/private/capsule hash distinctions, PR1 authenticated `attempt`
  Result identity, OD8 identity-proved prelude import removal, SB7 migrations and
  greenfield single ownership still apply. No new primitive was intended.
- Execute repository commands only through this worktree's
  `pwsh ./tools/buk.ps1`. All build/test runs used
  `DOTNET_PROCESSOR_COUNT=1`, `DOTNET_DefaultStackSize=2000000`,
  `COMPlus_DefaultStackSize=2000000`. Do not edit compiler/tests while a run is
  active. Preserve ignored evidence in this worktree. Never clean it for handoff.

## Implemented with executed focused evidence

These are individual results, not whole-slice or final-tree clearance. Later
regressions below override earlier success for the affected surface.

| Member/mechanism | Implementation and actual evidence |
| --- | --- |
| Value control | Value `if` normalizes to ordinary match joins; mandatory else, branch context, Never, postfix/catch, is-binding scope, value-position statement-plus-tail blocks, empty Unit arms and discard are represented through Bound/HIR/MIR and generic capsules. Native basic/direct-From/effect/scope cases passed. Empty products and control headers passed. Value-block cleanup and inherited loop exits have focused cases. One-branch move and escaping-local-loan negatives passed in the final run. |
| Borrow/ownership owner repairs | Rift HIR046 was traced to unconditional obligations on negated Copy-pattern bindings. `HirOwnershipVerification` now derives pattern types with the canonical pattern verifier and applies the existing Take-parameter obligation rule: non-borrowed MustDrop or fallible non-Copy. Regression, Rift facts and every Rift native golden passed in run `7e1c16e680894b46a005994933237ac7`. Runtime MIR056 was traced to `Std.Runtime.TakeOperationValue`, not await itself: product declarations/stores were separated. Shared `bindPattern` now emits adjacent declaration/store pairs; the generic product regression and real `value-if-await-loan.buk` passed every required/native path in that run. Neither verifier was weakened. |
| Text constants | Explicit StringView single-literal module/inherent admission; static decoded UTF-8 values normalize through existing string lowering and the authenticated constant-member projection, using strict existing `t:` encoding. Native return/store/pass and generic-owner/alias paths exist. Exact SC3 bytes (`NUL`, tab, LF, CR, backslash, double quote, apostrophe, lambda) passed; every nominal inherent-owner corpus case passed. All three OC10 public/private-unused/private-capsule hash cases passed. Private literal edit rebuilt native output from `first` to `second`; after deleting copied producer and Std `.buk` files, a fresh bool generic consumer linked real dependency objects and printed `second\n`, exit 42. |
| Prelude Result | One authenticated prelude path shared with Option/Never; availability follows the resolved Std.Kernel graph. `attempt` uses authenticated Result regardless of local/imported spelling. Genuine source-deleted generic attempt with a fresh bool instantiation passed for both local and imported user Result in the final run. User-type mismatch rejection passed, although its assertion still needs exact identity-strengthening. Missing canonical Result graph gives SEM132 and passed. CAN009 repair removes proven-redundant Option/Result members together, retains other members, rechecks and executes 42. |
| Alternatives | Left-associative top-level/nested match/is/is-not syntax, same logical bindings across members, shared coverage union/member-unreachable checks, HIR/capsule transport, finite bounded MIR Cartesian expansion with fresh branch projection IDs and shared bindings. Native scalar/Boolean/case/tuple/product, owned payload, negated alternative, subject-once/guard-once cases passed. Forged HIR alternatives and work-budget rejection passed. A source-deleted fresh-u8 ordinary-surface generic consumer passed. |
| Contract transport | Value-if versus equivalent match compared equal in public contract/hash, shape and relations. `ImportedGenericHir.complete` now preserves/remaps EntryFailureReports (Main, reporter and cleanup); earlier clearing of this map caused formatted native failures and was repaired. Source-free execution tests actually deleted sources and instantiated previously unused types. |
| Startup/ABI | Fallible i32/Unit Main, typed failure dispatch and ordinary generated Take reporter/Look formatter are implemented. Earlier exact native fallback, lookalike protocol, canonical Display, MustDrop error cleanup, formatter Panic and closed-stderr cases passed. Earlier ordered trace was normal `[M]error: [F]owned\n[E]`/1, Panic `[M]error: [F][E]`/101, prefix-write failure `[M][E]`/1. The final metadata-strengthening change currently regresses all three ordered formatted cases; see bug A2. These earlier results must not be called current clearance. |
| Dogfood | bsum heading selector and Heading enum were deleted and callers use named literal constants; classifiers use alternatives; source arms/discard/prelude imports are migrated. Full bsum goldens passed after that deletion. Rift's is-not rewrite and explicit policy passed complete goldens after the HIR owner fix. Weave goldens passed earlier. D24 policy is preserved. |

## Confirmed bugs on the frozen candidate

| Item/reproducer | Expected / actual | Owning mechanism and latest diagnosis |
| --- | --- | --- |
| **A1: borrowed value-block tail provenance.** `test -Filter 'DisplayName~held token aliases\|DisplayName~value-block-held-token'` (use the ordinary `|` filter separator). `BindingHirTests.held token aliases are admitted independently by HIR and MIR`, the new block-tail InlineData, and `run/control/value-block-held-token.buk`. | Lending `holder.Token` through a block-local alias and value-if result should preserve holder authority, allow Count/Write, end the loan, and permit later buffer write. Binder and HIR now succeed; raw pipeline reports MIR061 `ConflictingAccess(PointId 16, LoanId 2, ScopeEndAccess)`, source LocalId 5, result item LocalId 11. Corpus reports SEM202 at 7:26: block alias goes out of scope while result is live. | `BodyBinding` ArmBlock binding records removed borrowed aliases in `borrowedResultLocals`; `PatternBinding.borrowedValue` consumes that provenance. `HirBorrowedFacts` now walks nested block stores, propagates tail origins, and supplies `valueIsBorrowed`. `MirLowering` marks the block-result spill borrowed. These changes fixed the earlier SEM207 mixed-owned/borrowed binder join, but do not finish MIR provenance. Trace stores and reborrows through `BorrowIssue.viewedPlace`, `BorrowAccesses.reborrowedViewOnly` and scope-end access production. Held MutableSpan aliases are currently tied to the scoped alias slot rather than the enduring holder. Do not suppress scope-end conflicts globally, extend a real local loan, or weaken GC4. Existing direct match and is-token aliases still pass. No repair after this diagnosis was started. |
| **A2: startup format selection validation after specialization.** `test -Filter 'DisplayName~startup reporting orders'`, three scenarios normal/panic/sink-failure in `EntryFailureNativeTests`. | Previously verified native D18 traces should compile and run. Final candidate rejects every scenario before execution with `CompilerInvariantFailure "MIR009 invalid startup failure report"`. | New `HirVerification`/`MirContracts` checks rederive Display selection and compare Formatted/MissingFormattingSink instead of trusting flags; hostile flag mutation passes its rejection test. `MirTransforms` deliberately strips compile-time interface conformances at Specialized, so unconditional MIR re-selection then finds no Display even for valid reports. This is a phase/authority transport regression introduced by the last strengthening change. Follow `MirAuthority` sealing and admitted phase metadata rather than trusting a raw flag or retaining all compile-time interfaces as a workaround. Current EventEffectAuthority does not explicitly seal EntryFailureReports. Examine valid reporter substitution/body and metadata mutations as part of the finished proof. No fix was begun after freeze direction. |

Latest failure details are in the final TRX below. No other current failure is
confirmed from that narrow run; lack of a failing result is not evidence for
untested acceptance or migrated paths.

## Implemented but unverified, and acceptance still incomplete

Every row names a consolidation action and expected result. These are unfinished
requirements/evidence, not all confirmed implementation bugs.

| Item | Reproducer or required case; expected / present state | Owner, caution and known loops |
| --- | --- | --- |
| **A3 text visibility matrix** | Add text-specific package cases: private cross-module rejection naming both files; internal import usable within package but rejected across packages; exported dependency constant usable; export inherent member on private owner rejected. Existing text native paths pass, but this explicit acceptance matrix is missing and scalar-only visibility tests are insufficient. | `ConstantBinding`, `DeclarationCompletion`, `ModuleScope`, projection declarations/index verification; follow existing visibility mechanism. No identified new parser issue. |
| **A4 associated text guard and negative initializer matrix** | `tests/corpus/fail/text/constant-*` covers byte, call, concatenation, integer, local, missing annotation, reference, wrong declared type and interface associated requirement. A conformance supplying an associated StringView constant has not been added/qualified. Run all text negatives and assert located user diagnostic/admitted literal/scope wording; compilation alone is inadequate. | `ConstantBinding`, associated/inherent completion, Syntax. Associated text remains explicitly out of scope and must reject; do not accidentally admit it to obtain a positive case. |
| **A5 Result identity and import repair matrix** | `NativeGenericTests.canonical generic attempt survives source deletion and Result shadowing` passes both cases, but mismatch assertion only checks text containing Result. Assert diagnostic names both canonical and user identities. Add/qualify before/after resolved-identity comparison, user/dependency Result no-warning cases, mixed Option/Range removal and source-free warning/fix. Existing repair native case proves behavior/retained From, not every identity matrix cell. | `CanonicalFixes`, `DependencyImports`, `ImportedDeclarations`, `ModuleScope`, authenticated applications. Do not broaden CAN009 by spelling; remove only proven redundant identities and recheck. Local-shadow fixture import must precede declarations (earlier SYN004 was fixture order and is fixed). |
| **A6 value-control boundary matrix** | Existing corpus run/control and fail/control cases cover many cells; qualify generic borrowed block aliases/closures, partial Take cleanup on every exit, generic discard constrained versus unknown, selected branches/else-if condition exactly once, nested catch/postfix chains, and effect ceilings. Complete A1 first. `value-if-await-loan` passed real Runtime native 42 after shared transfer fix, not merely a stub await. | `BodyBinding`, BoundFlow, HirBorrowedFacts/HirOwnershipVerification, HirCallContracts, MirLowering/borrow summaries. Unproven Look T must remain borrowed under GC4. Block result must be spilled before cleanup without extending local backing. One-branch move expected SEM117 (not SEM125); escaping-loan fixture uses annotated `[i32;1]` (untyped numeric array earlier caused SEM392 instead). Those corrected negatives passed final run. |
| **A7 alternative boundary/hostile transport completion** | Run all run/fail/patterns, `BindingHirTests` forged alternatives and Cartesian budget, source-deleted native ordinary-surface case; add any missing member-coverage/binding mode/type/residual-cleanup combinations derived from spec. Existing focused successes do not replace the complete negative/cleanup matrix or full changed-owner tests. | `PatternBinding`, `PatternCoverage`, HirExpressionVerification/HirOwnershipVerification, MirLowering and ProjectionGenericBody. Fresh branch-local projections prevent one alternative's locals leaking into another; shared logical binding identity and one guard evaluation must stay. |
| **A8 D18 complete current phase/native matrix** | After A2, rerun fallback/lookalike/Display/owned/Panic/closed-sink/missing-Platform/MustDrop-without-cleanup tests, Unit and i32 success, every ordered scenario. Windows ordered probe redirects native WriteFile to fail the prefix; require exact stderr and status. POSIX startup path and actual Trap behavior were not freshly executed here. | `EntryFailureBinding`, EntryPoint, ImportedGenericHir, HIR/MIR admission, Codegen AbiPlan/CodegenModel, LlvmStartup and actual Platform writer packages. Preserve one Look view of original error, one cleanup, reporting sink-error disposal, authentic imported members/declared graph, and unchanged panic ABI. Generated reporters are ordinary functions, not an intrinsic. |
| **A9 migration completion** | `CompilerCliTests.fs` still contains three noncanonical Std.Kernel Option imports at kernelMain, clean facts source and failing facts source (lines 88/365/372 at freeze). They should be removed and facts cases still have empty diagnostics. The one explicit import in CorpusTests is intentional canonical-repair evidence. NativeCollectionTests' empty Ignore fixture was manually migrated and not rerun; it must still reject duplicate closure binding SEM011. Inspect line-sensitive negative oracles changed by deleting empty helper lines. | First-party source and native fixture owners; use canonical repair identity rule. No lib/dogfood redundant Option/Result imports or empty Ignore helpers remained in the performed survey. Intentional first-class `Nothing` in cleanup-callable-call negative is needed to express its unsafe callable cleanup contract; do not delete it by regex. |
| **A10 broad migration/Std validation** | Roughly 415 borrow-matrix canonical imports, 172 earlier helper/arm files, 63 unused ignored-result bindings and additional 25 files/61 no-op calls were migrated. Only focused representatives were run. Run changed corpus/borrow-matrix/native owners and authentic combined stdlib-core after integration. Verify Linux target sources, grants, numeric policy, locks and generated scalar ownership. | `lib/Std.Kernel`, Memory, Runtime, Sync, IO.Buffered, Sys.Arguments, Platform; corpus/F# fixtures and dogfood. `Std.Json.BooleanText` selects two literals, so is not a pure literal-returning helper; survey found no single-literal Std helper to convert. Capsule/numeric-policy before/after measurement was not performed here. Preserve existing authority and cleanup, never trim them to make migrations compile. |
| **A11 docs and truth reconciliation** | Capability rows/specs say implemented candidate with pending review/S3. They need actual final combined evidence, missing acceptance addressed, and truth reconciliation. `language/failure.md` and DIAG-003 item 19 were not changed in this candidate; check PR1 wording and narrowed SEM132 obligation explicitly. The ignored acceptance manifest contains historical stale open failures until handoff append. | Canonical language owners, all four slice specs, language/Std ledgers, architecture row for EntryFailureBinding, standards, AI/CONTEXT, bsum pain points. Never mark slice landed or facilities evidenced from candidate compilation. F#/Buk standards were changed and need exact final review hashes. |
| **A12 final gates** | No combined `check`, test -Affected, full suite, Linux lane, independent reviewer reports, final full build/grants or authentic `validate -Profile stdlib-core` was run. Require normal tier C three distinct independent surfaces and exact final standards/tree identity, then receipt. | Harness/validation/review policy owners. No exemption, fabricated receipt, broadened allowlist, or invented reviewer attestation. Human authorized this incomplete draft/integration only. |

## Inherited/dependency failures and rejected hypotheses

- Rift HIR046 and Std.Runtime MIR056 are **repaired with focused execution**,
  not still-open dependency blockers. Earlier TRXs retain those failures. Rift
  Copy pattern obligations were the owner error, not application catch policy.
  Runtime `TakeOperationValue` projection adjacency was the owner error, not
  awaiting a loan. Do not repeat local await workarounds or remove catches.
- An earlier bsum missing-Help-arm failure was fixed; current complete bsum
  goldens passed after Heading selector deletion. Keep that application policy.
- Earlier native Display failures traced to `ImportedGenericHir.complete`
  clearing EntryFailureReports. That transport is now preserved/remapped; the
  new MIR009 failure is the later specialization metadata check, not that old
  clearing bug.
- Earlier tests failed due to F# compile order: NativeGenericTests precedes
  CorpusTests, so it cannot invoke Corpus. Private-edit native test lives in
  EntryFailureNativeTests in CorpusTests.fs. A temporary compile failure was
  fixed; latest build has zero warnings/errors. The old fixture order/diagnostic
  failures are distinguished from real compiler gaps above.
- No other current inherited/sibling failure was measured on the combined tree:
  this worktree still has its original base and has not integrated B/C or the
  review-tier predecessor. Report future combined failures against real results.

## Incoming dependencies and merge overlaps

Astra owns ordering and merging. Worker B owns float/number/interpolation; worker
C owns derive/error sets/try and await spelling migration. This worker did not
implement those facilities or perform sibling spelling changes. Likely overlaps
are Syntax.fs, BodyBinding/ExpressionInference/DeclarationCompletion, semantic
and HIR schemas/walkers, generic-capsule projection/rehydration, MirLowering/
MirFacts/MirContracts, compiler dependency/session owners, language/decision/
status documents, Std.Kernel and shared native tests. Preserve both owners'
semantic additions in recursive walkers and normalized identity paths. Review
language/tier predecessor changes must be integrated by Astra/consolidation,
not guessed from old policy. No type/ABI/interface format relaxation was intended.

Genuinely out of this bundle: general function/statement tail expressions,
`if let`/`let else`, associated/local/computed text constants, text patterns,
binding `name @ pattern` and alternative for-patterns, float/interpolation work
assigned to B, derive/error-set/try work assigned to C, full borrow roadmap
successors, HashMap/Arena, formatter/LSP, i128/u128 and general CTFE/Freeze.
Missing acceptance listed above is not moved into this out-of-scope list.

## Commands, results and retained evidence

Last executed test command (before the workflow switch), from this worktree:

```powershell
$env:DOTNET_PROCESSOR_COUNT='1'
$env:DOTNET_DefaultStackSize='2000000'
$env:COMPlus_DefaultStackSize='2000000'
pwsh ./tools/buk.ps1 test -Filter 'DisplayName~held token aliases|DisplayName~value-block-held-token|DisplayName~value-block-borrow-escapes|DisplayName~value-if-one-branch|DisplayName~canonical generic attempt|DisplayName~fallible Main rejects|DisplayName~startup reporting orders|DisplayName~native stderr matches'
```

It completed exit 1: **7 passed, 5 failed, 12 total**. Build succeeded, zero
warnings/errors; incremental changed compiler and tests plus ReadyToRun publish
completed. `native stderr matches` matched no extra case in that filter.
Successful final tests: both Result-shadow source-free cases, missing/forged
startup metadata rejection, direct-match and is held-token aliases, one-branch
move negative, escaping-local-loan negative. Five failures are A1/A2 above.

The last separate full build succeeded after fixing the test compile-order
mistake; no build was started during handoff. Earlier `truth` passed. Final
`check` and S3 were never run. `format` was used during implementation; no
handoff-time format or measurement was run. Current build cache record:
`F:/Buk-worktrees/syntax-ergo-001/.buk/build/release.json`.

All TRXs are preserved under
`F:/Buk-worktrees/syntax-ergo-001/.buk/test-results/`. These are absolute local
evidence locations, ignored by Git and retained in this worktree. Inspect their
full UnitTestResult/ErrorInfo instead of treating aggregate mixed runs as green.

| Run directory / local timestamp | Passed / failed / total | Evidence interpretation |
| --- | --- | --- |
| `3febcdc8433346488638c14d5b782b1d` / 19:11:00 | 7 / 5 / 12 | Latest command above; A1/A2 and corrected fixtures |
| `3c1af7ce1c0143eda4ce4d13d84f2822` / 19:03:55 | 37 / 5 / 42 | Exact SC3, native private edit/deleted consumer, contract equality, bsum updated goldens, representative migrations passed; two true block-tail binder failures plus three corrected fixture failures |
| `7e1c16e680894b46a005994933237ac7` / 18:50:14 | 10 / 0 / 10 | Rift facts/all goldens, product transfer regression and actual await-loan native path passed |
| `8231cf8cb75f4a188e6e514e405fd405` / 18:47:18 | 3 / 2 / 5 | Rift obligation repair passed, product/await transfer failures before shared fix |
| `de9feba0cc9f414693dd9462758ed5a6` / 18:40:28 | 1 / 2 / 3 | Located Rift Main.Run and Runtime TakeOperationValue failures |
| `2cc605343cd44fd7895dc7e3447fc8de` / 18:35:47 | 2 / 1 / 3 | Simple await phases/bsum passed; Rift failed before repair |
| `ca764431a5a240e0bf47fe757d2ccab4` / 18:31:02 | 2 / 2 / 4 | bsum complete goldens/facts passed; Rift/await failed before repair |
| `edf901548580464fba0f6a6bc99e41d0` / 18:19:43 | 6 / 10 / 16 | Three native order scenarios and canonical repair passed before A2 |
| `d86d8bf152e94473950ede005afd9ddf` / 18:16:44 | 5 / 5 / 10 | Forged alternatives, OC10 three hashes and Cartesian budget passed |
| `0e48881892f64b23b1df955370a5959a` / 17:52:44 | 18 / 1 / 19 | Native Main output/cleanup matrix and value-if cases passed; await failed before repair |
| `d19109fa18174f8ebe02ffc855e55048` / 17:34:49 | 3 / 8 / 11 | Native owned/negated alternatives and subject/guard once passed |
| `27e06937cb484d159c74797e62729a10` / 16:59:09 | 12 / 4 / 16 | Genuine source-deleted fresh-u8 ordinary surface, empty products/header cases and value-block cleanup passed |

The [final complete TRX](F:/Buk-worktrees/syntax-ergo-001/.buk/test-results/3febcdc8433346488638c14d5b782b1d/k3nig_NULLPTRXDE_2026-10-07_19_11_00_net10.0.trx)
contains all twelve final test results and the five exact failure traces.
The filenames in other rows use the same host/date/row timestamp pattern.
Earlier exact filter strings are not reconstructed as executed commands; their
actual selected tests and errors are recorded in each TRX. Additional older
TRXs remain in the same root. No fresh run was made merely to create this record.

Debug snapshots, now no longer written by tests, are retained beside the
[acceptance manifest](F:/Buk-worktrees/syntax-ergo-001/.buk/acceptance/syntax-ergo-001/manifest.md):
`rift-hir.txt`, `rift-types.txt`, `product-generic.txt`,
`await-generic.txt`, `callee-generic.txt`, `retirement-generic.txt`.
They describe prior failing phases, not final clearance. Native outputs and
probe archives remain in `.buk/test-artifacts`; dependency caches/grants and
compiler outputs remain in `.buk`. Do not delete these before consolidation.

No current-scope reviewer reports exist and no reviewer covered any candidate
commit. Other historical `.buk/reviews/*` were present in the checkout and are
not this bundle's attestations. The consolidation worker must supply fresh
normal final reviews/checks after fixing combined functionality.

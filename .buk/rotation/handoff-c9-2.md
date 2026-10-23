# Handoff C9-1 -> C9-2 (BORROW-CLOSEOUT-002 C9, explain and diagnostics quality)

## Head and tree
- Worktree `F:/Buk-worktrees/borrow-closeout-002-c9-001`, branch `slice/borrow-closeout-002-c9-001` (pushed).
- Head `e7f79dff3`. Commits: 9d5901836 MERGE-BASE integration f275c0b8d; e9ba51434 batch1; 1c8e55048 E13;
  035109f56 spans; e7f79dff3 DQ-14/BP-R255/IO-1 design. Tree clean except ignored `.buk/`.
- Build: last full build at e7f79dff3 minus two test-only edits (take-then-look-current re-pin in
  BorrowDiagnosticTests and the matrix file): rebuild before testing. Grants done (rerun after a rebuild).

## Read first
- Binding: `F:/Buk/.buk/orchestration/borrow-closeout-002/writer-addendum.md` (CO-R15: no rm/del/Remove-Item/git clean/
  reset --hard/checkout --/stash; no `cd X && ...` across dirs; probe batches as script files under `.buk/`).
- Role card `F:/Buk/.buk/orchestration/borrow-closeout-002/roles/c9.md`; spec section C9 in
  `roadmap/slices/BORROW-CLOSEOUT-002.md`.
- Completion matrix (current, every row with before/after): `roadmap/assessments/borrow-closeout-002/members/c9-matrix.md`.

## Rulings (verbatim gist)
- Prompt: no verdict may move (accept/reject and codes identical), except DQ-14 with a decision-log row "decided by the
  coordinator under the owner's delegation" (done: CLOSEOUT-C9-ARGRETIRE1). Every changed message pinned; moved goldens
  attributed per row (CO-INT re-captures unrelated ones once); one owner per message. F11 is a proposal only (done:
  CLOSEOUT-C9-FAILREL1). Evidence CO-R57: focused selections once under shadow-assert + ONE corpus shadow run before READY
  proving zero verdict moves. No member review (final review surface 2). Events: RESUMED, PLANNED, QUESTION, BLOCKED,
  IMPLEMENTED, READY, ROTATED, each ending `ctx ~<n>k`. Rotate at 500k (hard 550k). READY within 8 h of spawn (spawned
  ~19:45 GST 2026-10-23).
- CO-R61 (GO): plan accepted. E13: single committed command, gate run ONCE by CO-INT in a quiet window at code freeze.
  DQ-14: one shared message function + decision row naming the shape and why SEM125. IO-1 and D3-6: verdict before start.
- CO-R73 (owner: nothing postponed): order after DQ-14, bp-r255, sf-default, bp-r211: (1) D3-6 shape 2 GO as the REPAIR
  (counterfactual re-bind on the PRJ032 failure path only, diagnostics only, no artifact; owner
  FfiBindgen.explainCapturedAuthority + its PackageCompilation caller); prove no success-path change (no artifact/identity
  moves). (2) IO-1 in scope: design note written (`roadmap/assessments/borrow-closeout-002/designs/c9-io1-operand-origins.md`),
  PLANNED sent; ruled GO by CO-R82 (below).

- CO-R82 (verbatim): "IO-1 design (c9-io1-operand-origins.md) is GO, with three conditions: (1) no fact-producer gate
  allowlist: if the gate trips, lift helpers / make the matches exhaustive; (2) the identity test is mandatory
  (OperandOrigins do not change the MIR fingerprint, body replay key, .bki or codegen goldens) plus mirWork exact in the
  numeric policy; (3) the re-pin script stops on any code or count difference, and verdicts must agree across
  Production/shadow-assert (VC1) for every re-pinned case."

## Done (evidence in the matrix)
bp-r232 wording (BackingNotKept), sem351 heap-local allocator, SEM358 ceiling text (FailOutsideStatedRelation ownedCeiling),
J-1/J-5/J-6 pins (CorpusDiagnosticTextTests restored in CorpusTests.fs), BP-R144 per-arm forged pins (BorrowRelationTests),
diagnostics.md:140, F11 proposal, SEM170 (closed by C6), E13 command + indicative pass, g4b2b3 (arm value = own source
point in MirLowering), defer-reset span (deferOrigins at scope end), thread-scope Spawn naming, bp-r255
(ReturnFromUntracedView), DQ-14 (binder ArgumentRetirements + CallAuthorityText in Buk.Semantics/Diagnostics.fs).

## Remaining (next steps, in order)
1. Rebuild; run the DQ-14 re-pinned test: `pwsh -NoProfile -File .buk/c9/test.ps1 -Shadow -Filter "FullyQualifiedName~BorrowDiagnosticTests"`.
2. sf-default-body-application-unlocated: matrix case `tests/borrow-matrix/total-verify/tv4-sf-default-stated-violated`
   (lib.buk + main.buk; published-artifact mode). SEM358 is unlocated and says "a closure": `MirSourceDiagnostics.ruleDiagnosticsWith`
   names `functionName` from EnclosingFunctionOrigin or TemplateName; source-free the default body has neither, and
   InstantiationOrigin is missing. Owner: where `Pipeline.locateSourceViolation` / `BorrowDiagnostics` sets InstantiationOrigin
   and TemplateName for an imported default-body application (look for `InstantiationOrigin` in src/Buk.Mir/BorrowDiagnostics.fs
   ~line 80-90: applications map; an interface default applied through a conformance may not be in that list). Probe in
   published-artifact mode: `tools/borrow-matrix.ps1` with `-LibraryMode published-artifact -Filter tv4-sf-default` (read its
   usage block; or build a test with `CapsuleChains` in tests/Buk.Tests/CapsuleDispatchTests.fs: build lib, `deleteSources`,
   `sourceFree`). Pin: a test asserting Range.IsSome and the note "the operation is in the body of '<Src.Again>'".
3. bp-r211-retention-token-and-call-unnamed: `scratch-claim-container-token-claim-call` lost "retained through write token
   'slot' here" (the Move call) since BP-R211's derived-write join. Producer: `BorrowExports` ~1210
   (`retainedThroughToken` finds no `context.Retentions` entry; rule becomes PastScratchRegion). The join lives in
   `BorrowRecovery.recoverDerivedWrites`/`derivedWriteSites` (point + incoming values; the token is in `inputs`'
   `tokens`). REPAIR idea: expose from BorrowRecovery the first derived-write site (point, token local) whose incoming value
   carries the scratch backing loan, and use it when retainedThrough is None -> RetainedPastScratchRegion(token, at). Never
   name a site that does not carry the loan (else carry with record). Pin: BorrowDiagnosticTests
   "a scratch escape retained through a write token names the region and the function" (restore the token/call related span).
4. D3-6 shape 2 (GO): FfiBindgen.explainCapturedAuthority (src/Buk.Compiler/FfiBindgen.fs ~923) currently replaces every
   binding/const-eval diagnostic of the package with PRJ032. Repair: on that failure path only, bind the package once more
   with the missing request's canonical semantics granted (counterfactual; diagnostics only; no artifact, no store write)
   and keep beside PRJ032 the diagnostics that persist. Callers: CompilerSession.fs:178, NativeBuild.fs:897,
   PackageCompilation.fs:1129 (`explainWithCaptured`). Evidence: a Std-shaped canonical package with a genuine error plus a
   missing grant keeps the error beside PRJ032; the existing CompilerCliTests PRJ032 pins unchanged; success path unchanged.
5. IO-1: GO under CO-R82 (conditions above); implement per the design note.
6. READY: ONE corpus run under shadow (`pwsh -NoProfile -File .buk/c9/corpus.ps1 -Tag ready`, heavy, ~25 min; log
   `.buk/c9/corpus-ready.log`); zero verdict moves except DQ-14 (any SEM117->SEM125 header in the same-call shape: re-pin and
   attribute). Then `pwsh ./tools/buk.ps1 format`, `check`, identity, matrix final, push, READY event with TRX paths.

## E13 command
`pwsh -NoProfile -File roadmap/assessments/borrow-closeout-002/members/c9-e13.ps1 -Rounds 7 -Out <json>` from the worktree
root (ExplainPricingTests in tests/Buk.Tests/ExplainBorrowGoldenTests.fs; writes <json> and <json>.summary.json).

## Tools (ignored, under .buk/c9/)
- `probe.py <case.buk|dir>...`: builds corpus-style cases (deps header honoured, auto-grant) with bukc-host `facts check` and
  prints id @ line:col, message, notes, related. Private cache under .buk/c9/cache.
- `build.ps1` (machine.ps1 light build), `test.ps1 -Filter <f> [-Shadow]`, `corpus.ps1 -Tag <t>`, `golden.ps1` (rewrites
  explain goldens: only run when a row owns the move; check `git diff --stat tests/fixtures`).
- Cases under `.buk/c9/cases/` (dq14 boxes, defer-bare, ts-same-half/parent-write, sem410, j1/j6 variants).

## Owning functions learned
- MirSourceDiagnostics.ruleDiagnosticsWith (rule texts), .conflictDiagnosticsWith (SEM202 texts, reservation branch),
  .contractDiagnostic (SEM356/359), functionNameIn/nameIn/callNameIn/allocatorDeclaration.
- MirLowering: addSourcePoint, blockStatements (IO-4), match arm loop (~4585), sequence end (~4814, defer point), HirDefer.
- BorrowForwarding ~829 (BP-R232 producer), BorrowExports.authenticateReturn (~1190-1235), verifyStatedFailureExit (~1350).
- BorrowSolve.solveBoundaryLoans unlocated arms (BP-R144). BodyState.retiredUse; ArgumentBinding.retireExplicit.

## Cautions
- Each `build` is a full rebuild (~5 min) here; batch edits. Never edit sources while a build/test/corpus run is active.
- Corpus headers pin code+position only; text pins go in BorrowDiagnosticTests (Std.Kernel-only cases) or
  CorpusDiagnosticTextTests (any deps).
- Failed hypothesis: SEM351 heap-local "owner local" naming: the value local itself is the owner, so the generic fallback
  "what it borrows from" was chosen per spec.
- Census and census-pinned docs are CO-INT's; report dispositions in the matrix only.

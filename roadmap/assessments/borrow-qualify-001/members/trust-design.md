# TRUST design note (T5.4, T5.6 skeleton)

- **Owner.** One new document, `compiler/trusted-base.md`, is the inventory. It names code by
  module and function, never by line, so later sprints edit rows, not prose.
- **Shape.** One table per class: admission owners (HIR `HirVerification`, MIR `MirAdmission`,
  projection `ProjectionBundle`/`ImportAdmission`); Production post-SemanticGeneric transforms
  (`MirTransforms` instantiate/specialize/primitive, `MirPhaseChain` ready chain, `AbiPlan`,
  `LayoutPlan`, `LinkPlan`, `Buk.Backend.Llvm`); authority roots (`FfiBindgen` protect/verify,
  `ProjectionAuthority.createEphemeral`, `ProjectionBundle.reseal`, `LibraryCacheKey`,
  `LibraryArtifactStore`); product reuse (memo, store, body replay, MIR families, partition
  cache); trusted Std and primitive families; the platform (.NET runtime pack, FSharp.Core,
  LLVM 20.1.2 via libLLVM/LLVMSharp, lld-link/clang, OS loader). Each row: what is trusted,
  why it is justified (decision id, evidence test), what Paranoid/Shadow adds, and its
  `Get-ReviewTier` C-path status.
- **Verification-mode contract.** Restated from `VerificationPolicy`, `VerificationShadow`,
  `MirAdmission.skippedCheck`, HIR `HirContractCheck` (PublishedClaims / ResolvedComparison /
  ResolvedReport), VC1, VC1-R, VC1-T, CORPUS1; the inventory links them, it does not re-decide.
- **MirCallContracts.** `analyze` is the MIR verifier's independent call-summary reconstruction,
  called only from `MirVerification` (and `callableTargetSafe` from `MirValueVerification`). It is
  not on the producer path. Recommendation: accept, with the inventory as record (QUESTION).
- **Review-tier check.** A recorded script evaluates `Get-ReviewTier` (AST-extracted from
  `tools/harness-state.ps1`, run in isolation) on every path the inventory names; the result
  table goes into the document; every non-C trusted path gets a note.
- **Later sprints.** A "pending later sprint" table lists PriorBackedBy, Reclaimed of TypeId,
  CRS1 Change-source backed_by, joins A/B/B0, the T2.12b refinement/export rule and the relation
  meter: each a new row at MERGE-BASE.
- **T5.6 skeleton.** `roadmap/assessments/borrow-qualify-001/README.md`: gate table (§2 gates 1-9,
  all `open`), named limits, Std-facility readiness rows (plan §4/§7), all `open`.
- **Contracts needed.** None from other members; PARITY and FORGERY rows are cited as `open`.
- **Risks.** Overclaim (a trust stated as verified). Mitigation: every "justified" cell names an
  executed test or decision; anything else is a follow-up stub.
- **KILL plan.** Docs only; if an inventory row exposes a reproduction (an unverified Production
  transform that admits wrong code), report BLOCKED and stop (spec: VC1 change returns to owner).
- **Evidence.** `check` (truth, links), the tier script output, no build needed (docs only).

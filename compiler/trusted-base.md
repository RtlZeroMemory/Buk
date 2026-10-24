# Trusted base of the compiler

This document owns the inventory of the code and platform that Buk's safety
claims trust without an independent check. It was written by
[BORROW-QUALIFY-001](../roadmap/slices/BORROW-QUALIFY-001.md) T5.4. It names
owners by module and function, never by line. Decisions stay with the
[decision log](../development/decision-log.md), and each mechanism's contract
stays with its owner document ([MIR](mir.md), [HIR](hir.md),
[projection](projection-interface.md), [borrow solver](borrow-solver.md),
[LLVM backend](llvm-backend.md), [incremental compilation](incremental-compilation.md)).
This document records which of those owners a verdict rests on, and why that
trust is justified.

"Trusted" here means that a defect in the owner can produce an accepted
program that should have been rejected, or wrong code, without a later check
catching it in Production. Code that only produces candidates for a later
verifier is not trusted: a defect there is a rejection or an internal error,
never an unsound acceptance.

## Scope and threat model

- **In scope:** a well-formed source package, its dependencies' `.bki`
  bundles (admitted as untrusted input), and the compiler's own phases.
- **Out of scope:** a hostile `.bki` signed by a trusted authority, distribution
  signing and source-free distribution (DIST-001, parked). The exact residual
  assumption and what a consumer still checks behind the signature are in
  "The producer signature (FN7)" below. Code running as the
  same user can read the per-user keys (decision OD4), so the keys defend
  against corruption, stale entries and other users, not against that code.
- **Language-level trust.** `unsafe` sites, `trusted` Std primitives and raw FFI
  are trusted by the language's own contract. Their authority is checked (the
  authority roots below); the semantic claim their author makes is not.

## 1. Admission owners

Three owners admit facts. Each is an opaque type with no public constructor,
so no other code can manufacture an admitted value.

| Owner | Admitted type | What it checks | Trusted part |
| --- | --- | --- | --- |
| HIR: `HirVerification.verify` / `verifyLibrary` (`Hir/HirVerification.fsi`) | `VerifiedHir` | HIR typing, ownership (`HirOwnershipVerification`, HIR046 Panic edges), call contracts (`HirCallSummaries`), authority seals (`HirAuthority`) | The HIR verifier checks HIR's internal consistency, not that it means what the source says. A binder false acceptance of a rule the HIR or MIR verifier re-checks (typing, ownership, borrows, contracts, seals) is caught there; semantic fidelity of elaboration is trusted (see "Semantic fidelity" below). |
| MIR: `MirAdmission` (`MirAdmission.fsi`) | `MirBody<'phase>`, `VerifiedCodegenReady` | Every phase transition through `MirVerification`: CFG, facts, ownership, Take dispositions, relation descriptors, StorageReclaim, cleanup, Panic edges, and the **borrow analysis** (`MirFlowVerification.verifyBoundaryLoans` runs the solver: `MirBorrow`, `Borrow*`) | The borrow solver is the verifier, not a producer it checks. Its user diagnostics and its admission verdict come from one owner, so its correctness is the programme's main claim, evidenced by the census, the borrow matrix, the fuzz soak and the memory-error oracle (plan §2 gates 1-6). `MirAuthority` seals effect, primitive and unsafe authority at trusted lowering and checks later phases against the seal. |
| Projection: `ProjectionBundle` (`Projection/ProjectionBundle.fsi`), sessions through `ImportAdmission` | `AuthenticatedBundle`, `AdmittedBundle`, `VerifiedBundle`, `VerifiedGenericCapsule` | Archive canonical form and section hashes, manifest signature against the trust (`authenticate`: BKI402-BKI404), then index, conformance and generic-capsule verification (`ProjectionIndexVerify`, `ProjectionConformanceVerify`, `ProjectionGenericVerify`). Imported capsule HIR, completed by `ImportedGenericHir`, is checked with the consumer's HIR invariants (for example HIR027, `ArgumentAuthority`). | Imported `.bki` is always fully verified, in every mode (VC1). A well-formed change to a producer-trusted conclusion of a native-only body (`Disjoint`, stable exported conclusions) is not detectable by the consumer: decision FN7, pinned by T5.3, authenticated at the producer by `BorrowExports.disjointAuthenticated`. What the consumer still checks behind the signature is listed in "The producer signature (FN7)". |

### Semantic fidelity of elaboration and lowering

The parser and the binder's elaboration (overload and conversion choice,
constants, desugaring), `HirLowering` and `MirLowering` are trusted to
preserve the source's meaning. The HIR and MIR verifiers check that their
output is internally consistent, not that it is the program the source wrote:
a wrong overload, conversion, constant or desugaring yields well-typed,
well-borrowed HIR and MIR that is wrong code. As for LLVM lowering (§2), the
check is native execution evidence: the corpus run cases, the dogfood builds
and the memory-error oracle.

### The `MirCallContracts` re-solve (FN6, VERIFY-CONSOLIDATE-001 item 4, MIR half)

**Disposition: accepted, with this inventory as its record** (ruling BP-R118,
decided by the coordinator under the owner's delegation of 2026-10-15,
2026-10-16).

- **What it is.** `MirCallContracts.analyze` reconstructs, from MIR bodies,
  the cleanup-safety, exit (no_panic, no_trap), effect, non-blocking, panic and
  fallible-Take disposition summaries. `MirVerification` calls it once per
  verified body (the `callFacts` of the verifier's type facts). Its readers are
  all verifier modules: `MirFlowVerification`, `MirContracts`, `MirFacts`
  (cleanup and drain predicates) and `MirValueVerification`, which also calls
  `MirCallContracts.callableTargetSafe` over it. No production transform and no
  producer reads it.
- **Why it stays.** It is the MIR verifier's own independent reconstruction.
  Replacing it with a check of the binder's published claims (as HIR's
  Production `PublishedClaims` mode does) would put `FunctionSummaries` and
  `HirCallSummaries` inside the MIR verifier's trusted base: a weaker verifier,
  not a consolidation. The 2026-09 [borrow audit](../roadmap/assessments/borrow-audit-2026-09.md)
  rows "Cleanup safety, SEM168", "Function may-panic summary" and "Take needs a
  failure disposition" record the three implementations disagreeing (for
  example SEM168 for `a + b` inside `@cleanup`: the binder rejects, HIR accepts,
  MIR rejects).
- **Cost.** Under VC1 it runs once per SemanticGeneric verification in
  Production; Paranoid adds the later phases. No performance sprint (PERF-*)
  measured it as a hot spot, and the mirWork gates do not depend on it.
- **Re-open trigger.** A measured verify-cost share: if the gate protocol
  (decision GT1) attributes a material share of Production compile time to
  `MirCallContracts.analyze`, a new slice may propose a certificate check with a
  Paranoid re-solve, under its own decision. Agreement among the three
  implementations of the may-panic and cleanup predicates remains the binder's
  and HIR's concern (HIR046 and HIR088 in Paranoid).

### The producer signature (FN7)

The trust root of an imported `.bki` is the producer signature: this process's
projection signer, or the library store's reseal of an entry the store
authenticated (§4). The residual trust assumption, exactly:

> A party holding the producer signing key can ship arbitrary native code;
> borrow contracts are as trusted as that code.

A contract published for a native-only body (no executable capsule) is read as
it is, so a key holder can weaken it, as it could ship a body that violates any
contract. Re-verifying shipped native bodies is DIST-001. Behind a valid
signature, a consumer still guarantees (BP-R170):
- **Capsule contracts cover their bodies.** A generic template ships its
  body as an executable capsule; the consumer lowers it, and at
  SemanticGeneric admission, before the borrow verifier, P6's capsule check
  (`MirSummaryScheduler.capsuleContractProblem`) re-infers its relations under
  the template's own and its slot reading. One reading must cover, kind by
  kind (`capsuleFactArms`, the check's one extension point), every fact the
  body produces: its result facts (an exclusive, shared, backing or
  prior-payload fact of the result), its retention facts
  (`backed_by(<Change input>, …)`) and its FR1 failure facts (`failure:<atom>`,
  compared only with published failure facts). A published contract that omits
  one is refused as an invalid imported fact (BKI253, naming the template's
  declaration key and the fact kind), never accepted and never reported as the
  consumer's own diagnostic (borrow-solver.md, owner decision 9; BP-R244,
  BP-R244a; BORROW-CLOSEOUT-002 C10b). Executed: `TrustBoundaryTests` "a
  re-signed capsule contract weaker than its body is refused while its twin
  runs" (result facts) and "a re-signed capsule contract that drops a
  non-result fact fails closed while its twin runs" (retention and failure
  cells: BKI253 for consumer and violation; before C10b SEM351, and SEM358 /
  SEM202). What the check cannot re-derive stays with the verifier, which fails
  closed:
  - a forged `Disjoint` that passes BKI255: inference never produces a
    `Disjoint` fact, and only the borrow solve authenticates one (distinct
    exclusive loans): `BorrowExports.authenticateReturn` (`forgedDisjoint`),
    MIR061 "declared Disjoint is not produced by distinct exclusive loans", at
    the consumer's verification of the capsule body (by code reading; no
    executed cell);
  - a contract on a deferred template (TEMPLATE-RESULT1, BP-R236) that
    inference cannot describe: BKI253 leaves it to the verifier, and each
    application of an Explicit template is checked against the substituted
    contract (`BorrowModel`, P3c), SEM358 at the template's return (by code
    reading; no executed cell).
- **Contracts stay bound to their function and build.** Each declaration names
  its relation sections and native symbol by content, the manifest signs every
  section hash (BKI301-BKI304, BKI404), a capsule declaration must agree with
  its executable definition (BKI229), and a library's `.bki` and objects come
  from one producer run or one authenticated store entry (§3, `LibraryArtifactStore`). A contract
  cannot be moved onto another function or build under the same signature.
- **Published places name the signature.** Every relation place must fit the
  function's signature and authority (BKI223), and every `Disjoint` place must
  be one of the function's own exclusive result paths that exists in its
  declared result type (BKI255).
These checks are pinned by `TrustBoundaryTests` against natively built
libraries re-signed by the trusted signer (the FUZZ re-seal route).

## 2. Production transforms after SemanticGeneric (VC1)

Production verifies MIR once, at SemanticGeneric (decision VC1 and its
amendments R52, R53, R63, R68, R61, R70), plus the functions that are
Selectable at SemanticGeneric and resolve Suspending at Specialized. Every
later transform is trusted in Production:

| Transform | Owner | Production check | Justification |
| --- | --- | --- | --- |
| Instantiate (applications, devirtualized interface sites, opaque erasure) | `MirTransforms` via `MirAdmission.instantiateWithWork` | none (Paranoid: Instantiated verifier) | VC1-T (templates verified at SemanticGeneric), CONFREF1 refinement at admission (P6 for source, BKI202 for imports). Shadow run with the Instantiated scope found no record, so R70 deleted the narrowed verifier. |
| Specialize | `MirTransforms` via `specializeWithWork` | Selectable-to-Suspending functions only (R63, R68) | VC1 shadow run with the Specialized scope: 0 records over the corpus, the borrow-matrix sample and the MIR verifier, hostile and native suites. Removing the Specialized class is [TEMPLATE-SUSPENSION-FACTS-001](../roadmap/slices/TEMPLATE-SUSPENSION-FACTS-001.md). |
| Primitive (defer expansion, reclaim plan, async frames, materialization) | `MirTransforms`, `MirDeferPlan`, `MirReclaimPlan`, `MirAsync`, `MirMaterialization` via `primitiveWithWork` | none (Paranoid: Primitive verifier) | PERF-VERIFY-001 moved the defer-exit, reclaim and await facts to SemanticGeneric before VC1 took effect; the Primitive phase only realizes them. VC1-L records the one location class that moved. |
| Ready chain | `MirPhaseChain` passes via `codegenReadyWithChain` | none (Paranoid: each pass's hook, CodegenReady verifier) | Each pass is an admitted transform with a registered Paranoid hook (R73, R102). |
| P6 contract re-derivation | `MirAdmission.verifiedContracts` | contract-covers-result check stays | VC1-R: re-derivation yields only an internal MIR062, so it runs in Paranoid only. |
| ABI, layout, link and runtime planning | `AbiPlan`, `LayoutPlan`, `LinkPlan`, `RuntimePlan` | `RuntimeProgramVerify` checks runtime programs independently; `PackageCompilation.publishedExitProblem` pairs projected and emitted exits (BKI505, EI-PUBLISHED-PANIC) | Planning reads verified CodegenReady only. |
| LLVM lowering | `Buk.Backend.Llvm` (`LlvmLowering.emit`, `LlvmModule`) | LLVM module verification before and after the pass pipeline in every mode (LLVM004); per-pass verification in Paranoid only | The lowering is trusted for semantics: LLVM's verifier checks IR well-formedness, not agreement with MIR. Native execution evidence (corpus run cases, the memory-error oracle) is the check. |

**Trusted in every mode: empty interface slots.** The MIR verifier's
conformance invariant (`MirContracts.invalidConformanceTarget`) skips empty
slots, and Paranoid runs the same verifier, so for an empty slot every mode
rests on CONFREF1's refinement at admission (P6 for source, BKI202 for
imports), not on the verifier. This holds for instantiated and devirtualized
bodies as well as at Specialize (R70). Owner:
[VERIFIER-CONFORMANCE-EMPTY-SLOT-001](../roadmap/slices/VERIFIER-CONFORMANCE-EMPTY-SLOT-001.md)
(pending in §10).

**Forged input after SemanticGeneric (VC1 boundary, BP-R130).** Production
admits MIR at SemanticGeneric. A CodegenReady body is produced only by the
transforms above, and the only CodegenReady input Production accepts is the
content it authenticated, so a forgery that is well formed at SemanticGeneric
and wrong only at CodegenReady is outside Production's admission, not a
verifier gap. The forgery suite pins the boundary as such
(`MirVerifierTests`): a payload projection with forged field ids is refused at
SemanticGeneric (MIR022, BP-R130 (d)); a forged CodegenReady type definition is
refused only by the CodegenReady content authentication (MIR064 "CodegenReady
body differs from authenticated content", BP-R130 (e)), which the test names as
the refusing owner. Paranoid runs the CodegenReady verifier over both.

S3 runs the test suite under Shadow-assert (decision CORPUS1), so every
skipped check runs over the corpus and the suites at every landing, and a
rejection that only a skipped check produces fails S3.

**Parameter roles (BP-R130 (c), closed under BP-R170).** The phase authority
(`MirAuthority`, `EventEffectAuthority.ParameterRoles`) seals each function's
and template's parameter roles as trusted lowering copied them from verified
HIR, and extends the seal to instantiated functions. A forged body that
relabels an `in storage: Allocator` destination as an ordinary parameter is
MIR063 at every phase (`MirVerifierTests` "an allocator parameter relabelled
Ordinary is refused by the authority seal").

## 3. Product reuse

A reused product is trusted to equal what a fresh compilation would produce.
Each reuse owner keys on every input it reads, and the verification policy is
an input of every key (CP1 as amended by PERF-VERIFY-001 R6), so Paranoid and
Shadow never read Production products.

| Owner | Products | Justification |
| --- | --- | --- |
| `LibraryCompilationMemo` | process-lifetime library `.bki`, receipts, object sets | Content-addressed key of every input (PC1-PC5, CP1); bundles are still admitted through the ordinary route. |
| `LibraryArtifactStore`, `LibraryCacheKey` | persistent library, partition and link receipts | Per-user HMAC over schema, key id, complete key and payloads (OD4, PC1); a hit is re-signed by `ProjectionBundle.reseal` and re-admitted (`admitStored`). |
| `BodyReuse` | stage-1 body products | Body text and declaration-layer hashes (PERF-IDENTITY-001); a product read outside its declared inputs is transient (R95). |
| `MirPhaseChain` cached passes, MIR query families | per-function MIR products | Key hashes the input function and every declared read, including absent rows; an undeclared read makes the result transient (R95). |
| `NativeObjects`, `EmissionPlan` | partition objects | Stable partition identity (PERF-PARALLEL-001). |
| `ToolchainFileLease` | toolchain and link-input file hashes | File identity tuple revalidated before each use (LK1, LK1a). |

## 4. Authority roots

| Root | Owner | Mechanism | What it authorizes |
| --- | --- | --- | --- |
| Authority grants and bindgen receipts | `FfiBindgen` (`protect`, `verify`), `UserDataProtection` | Windows current-user DPAPI with purpose entropy; other hosts HMAC-SHA256 under an injected `BUK_AUTHORITY_SIGNING_KEY` (absent key fails closed) | RawFfi, trusted primitives and canonical Std identities for a package graph (F3, GRANT-SCOPE-001 lists open cells) |
| Projection signer | `ProjectionAuthority.createEphemeral` (`ProjectionContracts`), held by `CompilationHost.projectionAuthority` | A process-ephemeral RSA-2048 key, created on first demand (PERF-PRODUCTS-001 R6) | That a `.bki` was emitted and verified by this process. It never becomes distribution trust. |
| Library-cache reseal | `ProjectionBundle.reseal`, called by `PackageCompilation` for store hits | Re-signs an intact archive's manifest with the process signer after the store authenticated the entry; the result passes `authenticate` and verification like any emitted bundle | Nothing beyond what emit already grants (its contract comment). |
| Library-cache key | `LibraryCacheKey` | DPAPI on Windows; a 0600 file in a 0700 directory on Linux; macOS unavailable | Store entry authenticity against corruption and other users (OD4). |
| Compile host channel | `CompileHost`, `CompileHostProtocol`, `Buk.Client` (`PipeIdentity`, `HostLaunch`) | Pipe named by the user's SID (uid on Linux) and the compiler image identity (decision HOST1) | The client shows the verdict the host returns. `CompilationHost` (C) computes it; the channel and client paths (B, §9) are trusted to transport it faithfully. Same-user boundary, as for the cache key. |

## 5. Trusted Std and primitive families

- The primitive families of [`status/compiler-primitives.json`](../status/compiler-primitives.json)
  (scalar, storage, FFI, semantic-support, atomic-support types, protocols,
  suspend-execution, process arguments, runtime host entry, trusted runtime
  bridges, retained foreign callbacks) enter by authenticated identity
  (`Builtins`, `Ffi.TrustedPrimitive`, `FfiTreaty`), never by spelling. Their
  forgery evidence is T5.2's matrix.
- Std code under `unsafe` or `trusted` (the `unsafeStd` paths of the review
  tier, and any `lib/` source the tier's content scan marks) is trusted by
  the language contract and needs a canonical-Std grant to bind.

## 6. Platform

| Component | Pin | Trusted for |
| --- | --- | --- |
| .NET runtime and SDK | `global.json` (SDK 10.0.303), runtime packs `BukRuntimePackVersion` 10.0.13 (`Directory.Build.props`, BUILD-RUNTIME-PATCH-001) | executing the compiler |
| FSharp.Core | 10.1.301 (`Directory.Packages.props`) | compiler semantics of collections and structural equality |
| LLVM | libLLVM, LLVMSharp and LLVMSharp.Interop 20.1.2 (`Directory.Packages.props`) | optimization and machine code; module verification is LLVM's own |
| Linker and system libraries | lld-link or link.exe on Windows, clang on Linux, held through `ToolchainFileLease` | linking; Linux native execution is not claimed |
| OS | Windows loader, DPAPI, `ResolveDelayLoadsFromDll` (NATIVE-LLVM-IMAGE1) | loading and key protection |

## 7. The Production, Paranoid and Shadow contract

`VerificationPolicy` is the one owner of the modes; `BuildRequest` reads
`BUK_VERIFY` and nothing else selects a mode. An unknown value is an error.

| Mode | HIR call contracts | MIR | LLVM | Use |
| --- | --- | --- | --- | --- |
| Production (`BUK_VERIFY` absent) | `PublishedClaims`: each body is checked against its own and its callees' published claims | SemanticGeneric, plus Selectable-to-Suspending at Specialized; P6 checks without re-derivation | module verified before and after optimization | every build |
| Paranoid (`paranoid`) | `ResolvedComparison`: claims checked and every summary re-solved; a difference is HIR088 | every transition verified fresh, bodies lowered fresh (`lowerUnderPolicy`), P6 re-derivation; Paranoid-only work charged to `verify-work` under `MaxMirWork` | per-pass verification | MIR verifier and hostile tests (by trait) |
| Shadow (`shadow`, `shadow-assert`) | `ResolvedReport`: differences returned as data | Production's route plus every skipped check through `MirAdmission.skippedCheck`; `VerificationShadow` records (ShadowRecord) or fails on (ShadowAssert) a later-only rejection | as Production | S3 (`shadow-assert`, CORPUS1); records feed the VC1 evidence |

The reported outcome of a Shadow compilation is Production's; a library
product whose compilation recorded a shadow finding is neither memoized nor
stored (`ShadowFindingCount`).

## 8. Production-only trusts

Every trust that only Production takes, with its justification:

| Trust | Justified by |
| --- | --- |
| Later MIR phases unverified | VC1 shadow evidence; CORPUS1 runs them at every S3 |
| HIR summaries not re-solved | `PublishedClaims` still checks every claim against its body; Paranoid compares (HIR088) |
| P6 not re-derived | VC1-R (only an internal MIR062 can result) |
| LLVM passes not verified one by one | the module is verified after the pipeline; per-pass verification checks LLVM, not the program |
| Reused products | keys include the policy (CP1/R6), so no mode reads another's product |

No other Production-only trust was found, so T5.4 adds no new follow-up slice.
The empty-slot gap is not Production-only; it is the every-mode note in §2.

## 9. Review against `Get-ReviewTier`

The harness's review floor (`Get-ReviewTier` in `tools/harness-state.ps1`)
was run, by AST extraction and in isolation, over every source path this
inventory names
([script](../roadmap/assessments/borrow-qualify-001/evidence/trusted-base-tier-check.ps1),
[paths](../roadmap/assessments/borrow-qualify-001/evidence/trusted-base-paths.txt),
[result](../roadmap/assessments/borrow-qualify-001/evidence/trusted-base-tier-result.txt):
97 paths, 82 C and 15 B). All are tier C except these, each with its note:

| Path | Tier | Note |
| --- | --- | --- |
| `src/Buk.Compiler/BuildRequest.fs` | B | Reads `BUK_VERIFY`. A defect could select a weaker mode, but `VerificationPolicy.ofSetting` (C) owns the parse and rejects unknown values; the read itself is one call. Candidate for the C list. |
| `src/Buk.Compiler/ToolchainFileLease.fs` | B | Toolchain identity for physical reuse (LK1). Candidate for the C list. |
| `src/Buk.Compiler/CompileHost.fs`, `CompileHostProtocol.fs`, `src/Buk.Client/PipeIdentity.fs`, `HostLaunch.fs` | B | Same-user host channel: trusted to transport the verdict faithfully (a defect could change the verdict shown); `CompilationHost` (C) computes it. |
| `src/Buk.Semantics/Binding/BodyReuse.fs` | B | Body-product reuse identity. Candidate for the C list. |
| `src/Buk.SourceSyntax/Syntax.fs` and the binder's ordinary elaboration owners (for example `ConstantBinding`, `NumericBinding`, `MemberBinding`, `RangeBinding`) | B | Trusted for semantic fidelity only (§1), checked by native execution evidence. `Get-ReviewTier` keeps ordinary feature owners at B by design; its ownership-bearing binder owners are C. Not a C-list candidate: this trust is the same as for every feature owner, and runtime evidence is its check. |
| `Directory.Packages.props`, `Directory.Build.props`, `global.json` | B | Platform pins (LLVM, runtime packs, SDK). |

The C list is wider than this inventory: it also covers owners that only
produce candidates for a verifier. No trusted owner is missing from both
lists. Promoting the four "candidate" paths is a review-policy change for a
harness slice; this record only names them.

## 10. Rows added by later sprints

These facts landed with Sprints 2-4 and are added here as rows as they merge
(BP-R116). A row states the trusted owner on the integrated tree of
[BORROW-FINAL-INTEGRATION-001](../roadmap/assessments/borrow-final-integration-001/integration-record.md)
and the tests that pin its admission; the executed counts are the pre-check's and
S3's, recorded in the [qualification record](../roadmap/assessments/borrow-qualify-001/README.md),
not here.

| Fact | Sprint member | Trusted owner | Admission pinned by | State |
| --- | --- | --- | --- | --- |
| `.bki` relation atom `PriorBackedBy` | PRECISION RELATIONS (FN2) | projection admission (`ProjectionEncoding` codec, `RelationDescriptor.validateSignature`), export check in `BorrowExports` | `ProjectionHostileTests` "prior payload and subsumed source rows decode canonically or are refused", "a forged prior payload of a Look input is refused"; `BorrowRelationTests` "prior payload atoms name one Change write token and refine only themselves" | on the integrated tree; the cohort moved `relation-2` to `relation-3` |
| `.bki` relation atom `Reclaimed of TypeId` (BB1) | PRECISION OWNERSHIP | projection admission (codec tag `k:`, `ReclaimedContract`), MIR reclaim verification (MIR057) | `MustDropUseTests` "MIR authenticates an imported Reclaimed disposition", "source-free consumers keep the Reclaimed hand-back and generic MustDrop verdicts" | on the integrated tree; the cohort step is done (`f6996d853`, `projection-20` to `projection-21`) |
| CRS1 Change-source `backed_by` | PRECISION RESIDUALS (BP-R101) | projection admission (`RelationDescriptor.validateSignature`, BKI223: forged Change-source refusal) | `ProjectionHostileTests` "an imported Change-source retention names a whole input that is not a write token" | on the integrated tree; own final-review surface (Tier C public semantics) |
| FN3 stage-2 joins A, B, B0 (BP-R114) | PRECISION JOINS | `refines`, `CallableContract.admits`, `refinesConformance` | JOINS record rows J1-J2 ([joins](../roadmap/assessments/borrow-precision-001/members/joins.md)) | on the integrated tree; class D carried (residual) |
| Refinement and export backing rule (T2.12b, BP-R105, BP-R111) | CORE EXITS | `BorrowExports`, `BorrowCalls` caller-default reading | Sprint 2 record | landed on main with Sprint 2 (`6560eba58`) |
| Relation metering unit (BP-R109) | CORE SOLVER | `MirWork` (`BorrowSolve` metering) | Sprint 2 record | landed on main with Sprint 2 (`6560eba58`) |
| Empty-slot conformance check (TV-3: the verifier stops skipping empty slots) | CORE TOTAL-VERIFY (BP-R95) | one holds-no-view classification for P6, `MirContracts.invalidConformanceTarget` and BKI202 (MIR027) | `MirVerifierTests` empty-slot tripwire; hostile projection and forgery tests (TOTAL-VERIFY rows TV-3a-c) | landed on main with Sprint 2 (`8d8139842`); the VERIFIER-CONFORMANCE-EMPTY-SLOT-001 stub status is reconciled at T5.6 |
| Suspension-conditional SemanticGeneric facts | CORE TOTAL-VERIFY (BP-R95, BP-R13) | `MirBorrow.collectBoundaryLoans`, `MirTransforms.specializedPlannedUses`; type-dependent crossings stay per application (R35(2)) | TOTAL-VERIFY row TEMPLATE-SUSPENSION-FACTS-001 | landed on main with Sprint 2; the TEMPLATE-SUSPENSION-FACTS-001 stub status is reconciled at T5.6 |
| `.bki` relation row `failure:<atom>` (FR1, BP-R220, BP-R228) | CLOSEOUT EXITS FR1 (`241927c20`) | projection codec (`ProjectionEncoding.parseRelationAtom`) and `RelationDescriptor.create` (a failure fact only in its four kinds, owned, shared, exclusive and backing, with a result-rooted target, never nested), importer admission (a failure fact only on a failing function, its path inside the failure type); the consumer's fail-exit checks (`BorrowExports.verifyStatedFailureExit`, `authenticateReturn`) for a capsule's body | `ProjectionHostileTests` "an imported failure fact is admitted only in its four kinds on a failing function" (seven malformed rows refused by the decoder, two by the importer; the test pins the refusal, not its code); `TrustBoundaryTests` "a re-signed capsule contract that drops a non-result fact fails closed while its twin runs" (failure cell: BKI253 for consumer and violation since BORROW-CLOSEOUT-002 C10b's failure arm of the capsule cross-check; before it SEM358 and SEM202, BP-R244, BP-R245 `2bd025cbb`) | on the integrated tree; the `.bki` cohort step is done (`f6996d853`, `projection-20` to `projection-21`) |
| BKI253 capsule contract cross-check (FN7, BP-R170 item 1) | CLOSEOUT-TRUST; retention and failure arms BORROW-CLOSEOUT-002 C10b | `MirSummaryScheduler.capsuleContractProblem` (P6 at SemanticGeneric, before the borrow verifier; `BorrowExports.statedCovers`, `inferContract`); result, retention and FR1 failure facts, one arm each (`capsuleFactArms`); `Disjoint` is authenticated only by the borrow solve (MIR061) | `TrustBoundaryTests` "a re-signed capsule contract weaker than its body is refused while its twin runs" (exclusive, backing, both: BKI253; a stronger contract admitted and runs 42); "a re-signed capsule contract that drops a non-result fact fails closed while its twin runs" (retention and failure cells: BKI253) | retention and failure arms on the C10b branch; `Disjoint` stays with MIR061 |
| BKI255 structural `Disjoint` places at import (FN7 row F3s) | CLOSEOUT-TRUST | `Projection.disjointPlaceMismatch` in `SourceFreeDependencies` beside BKI223; `ProjectionIndexVerify.validResultPlacePaths` | `StructuralDisjointTrustTests` "trusted-signer Disjoint rows outside the signature are refused at import" (past arity BKI223; unknown field, unknown exclusive field, empty path, empty field BKI255; the SplitBoth twin runs 42) | on the integrated tree |
| MIR063 parameter-role seal (BP-R130 (c), BP-R170) | CLOSEOUT-TRUST | `MirAuthority` (`EventEffectAuthority.ParameterRoles`, captured from the lowered body, extended by `afterInstantiation`, checked for every function and template) | `MirVerifierTests` "an allocator parameter relabelled Ordinary is refused by the authority seal"; "a parameter role relabelled in either direction, in a template or an application, is refused by the authority seal" (reverse direction and template at SemanticGeneric, an application at Instantiated; unforged bodies admitted at both) | on the integrated tree |
| Stack-scope memory-error oracle (RUNTIME-ORACLE-STACK-001, BP-R121) | follow-up after BORROW-QUALIFY-001 | runtime oracle | none yet | not in this programme: the "heap-only oracle" named limit stays in the qualification record |

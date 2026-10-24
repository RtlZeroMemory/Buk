# C12 design: independent result-contract verifier (CO-R141)

Base: MERGE-BASE `2cdc4fff0` (merge `17f98bcdf`). Read: `BorrowExports.verifyResultContract:554`/`inferReturning:320`/`statedCovers:40`/`callerDefaultCovers:493`; `BoundaryRelations` (`RelationDescriptor`, `BoundarySignature`, `ContractState`); `MirModel`; C6 `MirTakeRetention` + SemanticGeneric site in `MirCallContracts` (c6-001); FIX-1 `fix-1.md` §5 + `r4-co-r133-defect15.txt`; VC1/-R/-T, CORPUS1; `language/borrowing.md` (FR1, FN2, TEMPLATE-RESULT1/DEFER1, CONFREF1, §265ff). Nothing below changes what inference states (FIX-1/C2 own that).

## 1. Invariant (one sentence, sharpened from the role card)

For every body-bearing function whose published result/failure contract is `Verified` or `Explicit`, every receiver/parameter/environment **storage origin** — as shared borrow, exclusive borrow,
allocation backing, or Take transfer (BA1) — that the body can make reachable from a value at a `MirReturn`/`MirFail` exit, or leave stored in a Change input at exit (retention), is covered by a
contract fact at a covering target path with a compatible kind; and this is recomputed by an analysis that calls no origin computation of `MirRelationInference`, `BorrowRecovery` or `MirStoreRecovery`.
(The retention sink is the sharpening: without it #8/#13, store-exit understatements, escape scope.)

## 2. The analysis (`MirResultOrigins`, new file)

- **Domain.** Per MIR place (local + projection path): a set of origins `{Root: Receiver|Parameter i|Environment; Path: field/element steps; Kind: Shared|Exclusive|Backing|Transfer}`.
  Copy-typed values carry nothing (`MirRelationCatalog` type queries only). A view-typed load from place `q` yields a borrow origin at `q`'s root/path; a descriptor load yields the backing origins
  already attached to `q` (moving a descriptor moves its backing, borrowing.md:126). Take-parameter storage is never a borrow origin (BA1) — only `Transfer` of the supplied value's own origins.
- **Flow.** Forward, flow-sensitive over blocks, join = union, fixpoint at loops. Whole-place definitions are strong updates (kill); partial projections, aggregate fields, element and token
  writes are weak updates (union into the referent place at the written path). This is the precision floor: it kills an origin only where the semantics does (reassignment), never by shape. Sinks are
  read per exit block, so one bad exit fires even if other exits are clean.
- **Calls are modular** (the C6 inductive argument): an invoke's success value gets the callee's published `RelationDescriptor` with callee roots substituted by the actual argument places
  (source path = argument place path ++ callee source path) and kinds mapped Shared/Exclusive/ Backing/Transfer; the failure value likewise from `FailureRelation` facts (FR1). This is exactly
  where #15 fires: `Arr`'s `SharedFrom(param.A)` applied to argument place `p0` yields origin `p0.A` at `Arr2`'s return, which `Owned` does not cover — computed without reading store recovery,
  whose field selection was the defect. Undescribed/deferred callees, callable invocations without an exact contract, and sourceless open values (iterator step) yield the caller-default **Top** for that
  result path: may borrow/back from every borrow-carrying argument (fail closed, §3).
- **Token/element writes** do not mint result origins; they weak-update the referent (§2 flow), so a view written through a token into a Change input or a returned aggregate is seen at the sink. A
  `Replace` moved-out payload emits `Exclusive` of the token place — the sound upper bound (borrowing.md:143); §3 lets `PriorBackedBy` cover it, so FN2 precision needs no exemption.
- **Closures:** a closure literal's origins are its captures' origins (kind from capture mode); a returned callable therefore carries them (RR-10). Invoking a callable uses the callable type's
  contract as an upper bound (FN3), else Top. Closure *bodies* are verified as functions in their own turn (environment root), never inlined.
- **Generic/open values** keep the provenance of the place they were loaded or destructured from (pattern bindings are MIR projections, TEMPLATE-PATTERN1), so open-typed payloads need no special
  case; a template the scheduler deferred (TEMPLATE-DEFER1) is checked only on its non-deferred paths, and its deferred paths must stay undescribed — the verifier reads the deferral *state*,
  never inference's origins for them.
- **Independence, mechanically enforced.** The file sits in the fsproj **after `MirRelationCatalog.fs` and before `BorrowRecovery.fs`/`MirRelationInference.fs`/`BorrowExports.fs`**,
  so F# compile order makes calling inference, recovery, `inferReturning`, `statedCovers` or `callerDefaultCovers` impossible. `MirStoreRecovery` (earlier in the order) is excluded by rule,
  pinned by a source-scan test (IO-1 precedent). Shared, deliberately: `MirModel` types, `BoundaryRelations` vocabulary/canonicalization, catalog *type* facts (`canCarryBorrow`, leaves,
  copy), callee published contracts, `MirWork` charging. Honest residual: both sides read the same lowered MIR and type definitions, so a lowering bug can hide from both; §6's runtime witnesses
  are the cover for that class, and the note does not claim otherwise.

## 3. Coverage rule

Origin `(root, path, kind)` at exit target path `t` is covered iff some contract fact has target `t'` a **prefix of** `t` (a fact on `result` covers `result.F`; the reverse does not) and a source with the
same root whose path is a **prefix of** `path` (whole-input covers field; field does not cover whole), with kind compatibility: Shared←`SharedBorrow` or `ExclusiveBorrow` (exclusive refines shared,
borrowing.md:681); Exclusive←`ExclusiveBorrow` or `PriorBackedBy(·, that place)`; Backing/Transfer← `BackedBy` (a Take source is the BA1 transfer reading). `Owned(t')` covers only the empty origin set
at `t'`. Retention sinks check identically against `BackedBy` facts with a Change target
(`isRetentionTarget`). Failure sinks check against `FailureRelation` facts; no failure facts = owned ceiling (FR1). Non-origin facts (`Disjoint`, `GenerationBound`, suspensions) are out of scope.
- **Undescribed contract** (`UnspecifiedRelationDescriptor`, or stated with no result fact — CO-R139:
  unstated ≠ stated-empty; `.Independent`→`[]` *is* stated): the caller default is the ceiling, so every computed origin must lie inside what a caller-default reader assumes (borrows/backing from
  borrow-carrying Look/Change inputs and allocation-backed arguments, EL1/G10B). An origin outside that envelope — e.g. exclusive authority a default reader never grants, or a frame-local root — fires.
- **Stated (`Explicit`) and inferred (`Verified`)** are checked by the same rule; only the report differs. Existing SEM358/MIR062 paths run first (verifier order, DS1), so no user diagnostic moves:
  an `Explicit` miss inference already catches stays SEM358; a miss only C12 catches on a `Verified` contract is by definition an inference defect and reports the new internal code (§5).
- **`.bki` import:** bodies are absent, so nothing to recompute — imported contracts stay owned by full import verification (VC1). A capsule template whose body *is* in this compile is verified like
  a local function; applications are not re-verified (VC1-T argument, as C6 CO-R119).

## 4. Zero false alarms

The verifier must never invent an origin the semantics excludes. Its only over-approximations are union joins, weak updates, Top for undescribed callees, and the `Replace` upper bound — each is an
origin a *correct* contract must already cover, because contracts are ceilings and coverage (not equality, C6/CO-R64) is checked. Known precision risks, named now: view-struct descriptor-vs-storage
paths (#14/#15 class), `PriorBackedBy` sites, deferred templates, allocator-destination backing. Proof plan: ship Shadow/Paranoid first (§5), run over corpus, the borrow-matrix store, Std and
dogfood; keep a triage ledger in the member matrix where **every** alarm is closed as (a) a true inference defect → census row, `BLOCKED` at once, never worked around here, or (b) a verifier
precision gap → fixed by a domain/coverage precision rule with a pin, never a shape exemption. Production is recommended only at zero untriaged alarms (§5).

## 5. Placement, modes, cost, layout

One check site at **SemanticGeneric** inside `MirVerification.verifyFunction`'s per-function path, beside C6's `InvalidTakeRetentions` site (type facts exist; VC1 verify-once; templates checked at
the template, VC1-T). It runs after the summary scheduler has published contracts, so recursive SCCs need no fixpoint over functions. **Modes:** Shadow and Paranoid always (CORPUS1 makes S3 a
detector from day one). **Production: recommended, conditional** — the analysis is one linear-ish pass per function versus inference+recovery's graph work, so the estimate is a small fraction of
existing SemanticGeneric borrow work; the binding evidence is the Std numeric-policy `mirWork` delta measured at implementation (own work per package, grants-clean). If that delta exceeds the
threshold the coordinator sets (propose 5%), Production stays off and Shadow/Paranoid + S3 remain the gate — recorded as a VC1/validation-policy wording row either way. Work is charged per visited
value/instruction through `MirWork` (as `inferReturning` charges `MaxMirWork`); exhaustion fails closed (MIR061 family), never skips. **Code:** next free MIR internal code — observed max MIR089,
so **MIR090** "published result contract does not cover a body origin" (confirm at implementation). **Files:** `src/Buk.Mir/MirResultOrigins.fs` (analysis + coverage; maintainer header; split a
`MirResultOriginsCoverage` part only if it outgrows ~600 lines), small wiring in `MirVerification.fs`
(no growth of inference files, CO-R4), fsproj slot per §2, `status/compiler-architecture.json` entry, `tests/Buk.Tests/ResultContractVerifierTests.fs` + a narrowing `development/test-affinity.json` rule.

## 6. Tests that would have caught #15 and its siblings

- **Seeded-defect proofs.** A test-only seed (internal, settable only from `Buk.Tests`, absent from any production path) that post-processes the *published* descriptor before admission, one mode per
  historical defect: `DropForwardedProjection` (#15: drop facts whose source path is non-empty), `DropStorageBacking` (#14), `StatedEmptyForUndescribed` (#12: publish `[]` where the exit was
  undescribed), `DropRetention` (#8 store exit / #13: drop Change-target `BackedBy` facts). For each:
  the defect's own witness packages (FIX-1 m5/o7 + d01–d07 cross product; C2 c5/c7/v1; C4b a01/a06;
  C5 store probes; rev-fix-1 viewstruct set) compile clean seed-off (post-fix heads) and must report **MIR090 seed-on**, in Production-equivalent and shadow-assert runs; plus valid twins (d12–d14
  class) that stay clean seed-on, proving the seed — not the verifier — caused the fire. Seeded-proof method follows C10b's (re-introduce, observe failure, revert, observe pass; ht-seeded precedent).
- **Borrow-matrix forwarding-chain axis** (generator `tools/borrow-matrix.ps1`, `BorrowMatrixArtifact.fs` schema): helper depth 1–3 × projection (field / nested field / index /
  generic payload) × Look/Change/Take × return/fail exit × source-path/published library mode. Each cell's expected verdict is derived from the chain's composed contract, and the sample must show
  zero MIR090 on unseeded heads — this axis is the regression net inference changes run against.
- **Frame-local stale reads (#16 class)** are *not* claimed for the stack oracle: C10b's `LlvmStorage.poisonDeadFrames` poisons escaping slots of dead frames (CO-R121), and an intra-frame
  token write/read does not diverge (CO-R135). Coverage here is (i) the verifier's token/element weak updates (§2), which catch a contract that understates such a write's escape, and (ii)
  discriminating value witnesses (stale 1 vs correct 42, C1's #16 form) as matrix cells run native + oracle — the oracle leg still earns its place for the cross-frame variants of the same cells.
- Unit pins for the coverage relation itself (prefix directions, kind table, unstated-vs-`.Independent`, owned ceiling on fail exits) and a forged-summary test in the MIR057 style: hand-built MIR whose
  `Relations` understates its body must yield MIR090 with no source involved.

## 7. Risks, alternatives rejected, steps

Risks: false alarms concentrated in §4's named classes (mitigated by Shadow-first triage, never by exemptions); `mirWork` growth on pathological bodies (bounded: path depth capped at the contract
path bound, widening to the root origin — still fail-closed under prefix coverage); diagnostic-order drift (verifier runs last among SemanticGeneric borrow checks; DS1 comparator untouched).
Rejected: (a) differential re-inference — the status quo that passed #15; (b) equality with inference — conservative contracts and the caller default are legitimate (CO-R64); (c) HIR-level checking —
contracts are published from MIR by the summary scheduler, and MIR is where body and contract meet
(C6 precedent); (d) Primitive/CodegenReady placement — VC1 cost and facts already consumed. Steps, each ending in committed evidence: **1** analysis + coverage + MIR090 in Shadow/Paranoid only,
unit + forged-summary tests; **2** seeded-defect suite (§6) green; **3** shadow runs (corpus, matrix store, Std, dogfood) with the triage ledger at zero; **4** matrix forwarding axis + sample (heavy, once);
**5** `mirWork` measurement → Production recommendation to the coordinator (VC1/validation-policy + decision-log "new verifier: trust" rows drafted for CO-INT's spec edit); **6** docs
(`language/borrowing.md` verification paragraph only if Production lands), matrix, `check`, READY. Open for the ruling: the Production `mirWork` threshold (propose 5%), and whether an imported-capsule
template miss should also surface as a BKI253 arm (C10b's list is pre-type-facts; recommend no — MIR090 with provenance text, as C6's local/imported split does for MIR057/BKI253 at one check site).

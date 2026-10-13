# PERF-PARALLEL-001 MIR5: T5.3 design proposals awaiting coordinator ruling

MUSE-MIR g4, worktree `perf-parallel-001-muse-mir`, base `1b5e63a5` plus the
audited stage-2 diff (contract batches, primitive waves). These are proposals
only; no implementation is started. Each names its owner, capture/validation,
canonical fallback and proof plan, per S5-R74 (no copied/reset budgets, no
opaque `unit -> T` flights, Query never reaches workers, one production owner).

> **Implementation record (MUSE-MIR g5; designs APPROVED as designed, S5-R92).**
> Proposal A is implemented as designed (`ec14a3e6`): private per-task contexts
> over copy-on-write catalog forks with journaled-write invalidation (the ruled
> memo/Offer = non-speculative semantics), fresh recorded crossing state replayed
> in recorded order, R78 receipts spent only through the serial owner, validation
> inside the `Verified` product, serial fallback exact by construction.
> Proposal B is implemented as speculative rounds with ONE mechanism deviation,
> flagged for coordinator disposition: dense identities are still allocated by
> the serial schedule in its existing demand order, not by caller-side sorted
> stable keys per round. Sorted-key allocation would reassign dense IDs (and
> every structural fingerprint/parity golden with them) and put exact mirWork at
> risk, contradicting this proposal's own proof list; the speculative form keeps
> allocation canonical and job-independent with the same proofs. Conformance
> interning was sequenced after the main materializer as ruled (the ≈8% share g5
> reported is unverified — no raw measurement was preserved, RM-3 — and was
> sequencing rationale only), no separate mechanism. If sorted-key allocation itself is wanted, it is a
> decided canonical-ID change needing golden recapture at integration, separable
> from this implementation. Full evidence: mir5.md execution log (g5 entry).

## Proposal A: Production verification dispatch (PAR.2)

### Traced blockers (verified in source, g1 handoff confirmed)

`MirVerification.verifyScopedWithStructures` builds one
`MirFunctionVerificationFacts` and verifies each function through
`MirFlowVerification.verifyFunction` (or `verifiedFunction`, the families
product at SemanticGeneric). Four shared mutable effects block dispatch:

1. `Dispatch.Substitution` is the one `MirSubstitutionCatalog`
   (`MirMaterialization.fs:16`): mutable `Context`, interning dictionaries,
   `ConstantBudget` (the sealed `ConstantEvaluationBudget`), counters
   `SubstitutionRequests`/`ConstantNormalizationRequests`, and the shared
   `ConstantFailures` list whose final order forms the MIR015 concatenation
   (`MirVerification.fs:1226`). In verification `InternMissingApplications`
   is false, but `substituteWithCatalog` still counts requests, spends the
   constant budget through normalization, and reads `SemanticTypeCatalog`
   memo/Offer state.
2. `Crossing` is one `Concurrency.CrossingState` (`Concurrency.fs:21`):
   memo dictionaries plus cumulative `Edges`/`Work` under fixed ceilings.
   Per-root results are a closure fixpoint, but cumulative work is
   order-dependent; per-worker states would reset budgets (forbidden).
3. `BorrowReads` is one `MirReadLog` cleared per product
   (`MirFlowVerification.fs:3696`).
4. `verifiedFunction` wraps `families.Product` (caller-only executor) and
   decides R95 transience from shared-counter deltas (`sharedRequests`,
   `MirFlowVerification.fs:3622`: substitution requests, normalization
   requests, constant-failure count, crossing queries). Lazy program facts
   (`BoundaryLoans`, `Types` lazies) charge when forced; the families route
   already forces them on the caller (`MirVerification.fs:1183`).

### Proposed mechanism (one owner: `MirVerification` + `MirFlowVerification`)

Speculative per-function verification with canonical validation, mirroring the
contract-batch shape that stage 2 proved:

- **Caller freeze first.** All lazies a task may force are forced on the
  caller before dispatch, exactly where the families route forces them today
  (extend that fixed point to `BoundaryLoans` when jobs > 1; same charges,
  earlier owner). Whole-program prep, shape pre-pass, cleanup gates and the
  DS1 problem selection stay on the caller, unchanged.
- **Private task context.** Each task verifies one function against a copy of
  `MirFunctionVerificationFacts` differing only in: a fresh `MirReadLog`; a
  fresh `CrossingState` used only to compute that function's own crossing
  facts; and a substitution facade that (a) counts requests locally, (b)
  records constant-normalization attempts as data (the normalized inputs),
  never spending the shared `ConstantBudget`, and (c) collects constant
  failures into a per-task list. Interning that would mint a new identity
  (`InternMissingApplications` paths) refuses privately, marking the outcome
  non-speculative. Semantic-catalog reads that touch memo/Offer state are
  the one open sub-question below.
- **Canonical validation and merge (caller, function order).** For each
  outcome in canonical order: replay its constant work through the R78
  receipt owner (`Meta.captureConstantWork`/`tryReplayConstantWork` over the
  original budget — receipts validate the exact spend sequence; a receipt
  the current balance refuses invalidates the outcome); replay its crossing
  queries against the shared `CrossingState` (root set replayed in the
  task's recorded query order, so cumulative Edges/Work and ceilings are the
  serial ones; the task's facts are accepted only if the replayed roots
  return them); check the read log with the existing `covered` rule. A valid
  outcome's charges replay through `work.Traces.Replay`, its constant
  failures append to the shared list at its canonical position, and its
  R95 transience is decided from the now-real counter deltas. Any invalid
  outcome is discarded whole (charges never replayed) and that function is
  verified serially on the caller — the exact serial result by construction.
- **Product publication stays caller-side.** `verifiedFunction`'s
  `families.Product` compute consumes a validated outcome the way
  `contractsProduct` consumes a precompute; on a product hit the speculation
  is ignored. `functions-verified` counting stays inside the compute.

### Open sub-question for the ruling

Substitution reads `SemanticTypeCatalog` memo/Offer state
(`MirMaterialization.fs` catalog `SemanticCatalog`/`Normalization`): are
those reads pure once the caller has forced the verification catalog (so a
task may read them), or must any substitution that would Offer/memo-miss
also mark the outcome non-speculative? Recommendation: treat a memo miss
that would mutate as non-speculative (serial fallback), and prove the
hit-only path with a counter; if the trace shows mutation on ordinary
verification hits, verification dispatch shrinks to functions whose
substitution is hit-only, still exact.

### Proof plan

Jobs 1/2/8 over `MirVerifierTests`, hostile admission, `VerificationPolicy`,
borrow-matrix sample and the ready chain: identical diagnostics (including
MIR015 concatenation order and DS1 first problem), work, transience counts
and capacity crossings (a constant-budget crossing and a crossing-work
ceiling crossing inside a wave); a discarded-speculation counter fact;
Production mirWork unchanged at 5,344,379.

## Proposal B: Instantiation canonical rounds (PAR.4/PAR.5)

### Traced blockers

`MirTransforms.instantiateWithWork` drives `MirMaterialization` materializers
whose new identities are decided in demand order: shared interning
dictionaries and `catalog.Context` mutation in the substitution catalog
(`MirMaterialization.fs:610` intern paths, `:801` substitute), the one
`ConstantBudget`, FIFO queues (`pendingFunctions`/`pending`,
`MirMaterialization.fs:1907`), and sequential `nextIdentity` allocation
(`MirMaterialization.fs:1776`, `:2303`) that assigns new
`FunctionId`/`BodyId`/`TypeId`s in the order demands arrive. Parallelizing
the current materializer would make dense IDs, constant-budget crossings
and growth outcomes scheduling-dependent. The GR1/SEM080 growth chain is
decided by the front-end ledgers (`InstantiationGrowth`, consumed in
`DeclarationCompletion`/`ImportedGenericHir`); MIR instantiation must keep
consuming applications in an order that cannot change which demands exist
or which identity each receives.

### Proposed mechanism (one owner: `MirMaterialization`, driven by `MirTransforms`)

Replace demand-order interning inside the materializers with canonical
rounds over stable application keys; no second scheduler, the round driver
is the existing materialization entry:

- **Round = collect, sort, allocate, then materialize.** Each round first
  collects the round's new demands as stable keys only (template stable key
  + argument identity keys, through the existing `FunctionKeys`/catalog key
  owners — never dense IDs or arrival order). The caller sorts the new keys
  canonically, allocates every new dense identity for the round in that
  order (the existing `nextIdentity` counters, advanced only on the caller),
  and records each demand's constant-work position. Only then do per-demand
  materializations run (parallel under `mapCanonical`), each reading the
  frozen round allocation and interning nothing: a demand that would intern
  a type/callable/tuple outside the round allocation instead returns it as a
  next-round demand.
- **Budgets and growth decided on the caller in canonical order.** Constant
  normalization during materialization is captured per demand as R78
  receipts and replayed in sorted-key order at the round merge, so the
  first budget crossing is the serial one; a demand whose receipt the
  current balance refuses makes the round fall back to serial
  materialization of the remaining demands (exact by construction, charges
  of discarded work never replayed). GR1/SEM080 ledger reads stay with
  their front-end owners; the round order is a pure function of stable
  keys, so the set and order of applications reaching any growth decision
  is job-independent.
- **Catalog state transitions stay serial and explicit.** `catalog.Context`
  assignments and `InternMissingApplications` flips (today at fixed points
  in the serial flow, e.g. `MirMaterialization.fs:1848`, `:2490`) become
  round-boundary steps on the caller; worker tasks receive the frozen
  context snapshot for their round and never assign it.

### Open sub-question for the ruling

Two materialization entries intern functions (`:1776` conformance-method
interning and `:2303` the main materializer). Recommendation: rounds land
first in the main materializer behind `instantiateWithWork` (the 50k cost),
with conformance-method interning kept serial until its demands are
expressed as round keys in the same driver; alternatively both convert in
one step. Either way there is one round driver; the choice is sequencing,
priced by how much of the 50k instantiation cost the conformance entry
carries (to be measured before implementation).

### Proof plan

Jobs 1/2/8: identical instantiated bodies (byte/fingerprint), dense-ID
assignment, diagnostics, work and capacity over generic-heavy corpus
neighbors, bsum and 50k; a SEM080-class growth program whose limit is
crossed inside a round (canonical first crossing and chain at every width);
deep generic instance chains; R95 transience and Production mirWork
5,344,379 unchanged.

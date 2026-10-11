# PERF-VERIFY-001: coordinator decisions

Sprint 3 of the [compiler performance plan](../../compiler-performance-plan.md) ran as an
integration wave of seven members (POLICY, PLANS, AWAIT, DENSE, HIR, REPEAT, MEAS) under
the Claude coordinator on 10–11 October 2026, from base `efbff990`. The owner delegated
ambiguous choices to the coordinator ("decide what is best according to Buk architecture
long term and record that solution"); only irreversible public language semantics outside
the plan's decided rows wait for the owner. This file records every ruling with its
rationale. Rows marked **decision-log** also have a row in the
[decision log](../../../development/decision-log.md); rows marked **owner** wait for the
owner.

## Process rulings

| ID | Ruling | Rationale |
| --- | --- | --- |
| R0 | Ambiguous writer questions are decided by the long-term architecture (plan §4: one route, stable content identity, determinism, unchanged trust boundaries, greenfield) and recorded here. | Owner instruction: autonomous finish. |
| R1 | Members branch from `efbff990` and stay there; members push branches without PRs; inner loops `DOTNET_PROCESSOR_COUNT=2`; member timings indicative, mirWork exact. | One integration point; honest evidence. |
| R2 | Entry: PERF-PRODUCTS-001's gate was measured under GT2 except host rows 1a–1d. The SGC1 interleaved A/B (T3.16(b)) ran in the quiet read-only phase on the landed compiler; rows 1a–1d are measured on Sprint 2's compiler with the landed T3.16 route in the first quiet window after this sprint lands, before Sprint 3's own gate rows. | One quiet window per phase on a shared machine; a fixed compiler's rows do not depend on when they run; no gate number from a broken route. |
| R3 | Seven members by owning mechanism; T3.2 and T3.3 in one member (reclaim liveness must see planned defers); T3.12 after T3.7 in one member (one dense toolkit); T3.14 measurement only. | Critical path PLANS/AWAIT → POLICY's switch; everything else beside it. |
| R4 | The spec's pre-reviews after M1 and M2 are the early adversarial reviews of POLICY, PLANS and AWAIT (soundness lens, new probes). | Same evidence, no extra round. |
| R5 | POLICY implements the final policy on its branch; Production differs there exactly by the shadow-list programs; the integration merges PLANS and AWAIT before POLICY; the combined shadow run must be empty and mode parity zero. | VC1 is conditional on the facts moving first: parallel implementation, ordered integration. |
| R15 | No member except MEAS uses `scale -ViaHost` before T3.16 lands; member timings are one-shot or in-process. | Invalid edit rows must not produce numbers. |
| R16 | POLICY runs T3.1 first and its shadow list is forwarded to PLANS and AWAIT. | VC1 needs the full matrix early. |
| R22 | Fact-producer members may raise mirWork on their own branch (facts move earlier while later verifiers still run); reported exactly; gated on the combined tree; no corpus case may change outcome. | Honest member deltas; one gate. |
| R67 | Owner asked for speed: POLICY merged before AWAIT (the intermediate tree's Production failures were exactly the listed await-fact cases); AWAIT+APPFACTS and CONFREF+FIX merged back to back with one combined run each; APPFACTS and CONFREF skipped early review and got dedicated final surfaces; the final round has four surfaces (FINAL-ANALYSES, FINAL-FACTS, FINAL-POLICY, FINAL-CONFREF), each started when its parts merged and rechecked the final tree by delta. | Nothing lands in between; a never-reviewed member gets a dedicated final surface. |

## Technical rulings

| ID | Member | Ruling | Rationale |
| --- | --- | --- | --- |
| R6 (**decision-log VC1 implementation**) | POLICY | `VerificationPolicy` in `Buk.Base`; `BUK_VERIFY` read only through `BuildRequest` (absent = Production, `paranoid`, `shadow` + `BUK_VERIFY_SHADOW_DIR`, `shadow-assert`; other values fail closed); explicit `MirAdmission` parameter; `BUK_LLVM_VERIFY_EACH` and every reader deleted (Paranoid implies per-pass LLVM verification); the policy is one more input of every memo and store key. | One reader, explicit inputs, one key schema. |
| R7 | POLICY | Shadow runs Production's route plus, fresh, every check Production skips (later verifiers, P6 re-derivation); per-pass LLVM verification is Paranoid only; skipped-check work goes to `verify-work` (capped); mirWork and capacity identical across modes. | CORPUS1 must catch a Production-only unsoundness. |
| R8 | POLICY | `TestHelpers` default Production; Paranoid for MIR verifier and hostile tests; `validate` runs the tests step under `shadow-assert`; the Primitive relocation is kept (§10.4). | Plan §10.4 overrides the spec text. |
| R9 (**FP1**) | AWAIT, INT | The one FP1 change is AWAIT's MIR shape change; members prove it structurally; the integration writer re-captures once. | Decided change, proved, captured once. |
| R10 | PLANS | Plans are pure producers computed where consumed, with an equality test across phases; a `MirFunction` field only if phases diverge. | No new carried state without need. |
| R11, R30 | HIR | One explicit `HirContractCheck` parameter (PublishedClaims, ResolvedComparison, ResolvedReport); Production checks claims; Paranoid re-solves and raises HIR088; Shadow returns differences as data in canonical order; the policy-less test facade is Paranoid with an architecture test. | One route per mode; determinism. |
| R12 | REPEAT | The wire closure has one route in every mode. | Trust is the same in every mode. |
| R13 | INT | T3.14 is measurement: INT attributes, the gate decides. | No separate mechanism. |
| R14, R48, R49, R54 | MEAS | The Linux lane runs on MEAS's branch; failures outside the base set are fixed at their PERF-PRODUCTS-001 owners: the Linux store identity (`APP_CONTEXT_DEPS_FILES` is `;`-joined on every platform; splitting on `:` made every Linux key unique per process), ETXTBSY (bounded retry at `ChildProcess.start`), `which clang` spawned through the request PATH (in-process PATH search); 13 base failures recorded with causes (vendor and toolchain). | T3.15; fix owners, bounded docker budget. |
| R17 | POLICY | T3.11 is a shape pre-pass before every fact producer, every mode. | Verifiers never throw on hostile input. |
| R18 | all | VC1's multi-error allowance: every first-error change listed; a single-error ID/position change is a KILL unless a later ruling classifies it. | Plan VC1. |
| R19 (**decision-log SGC1**) | MEAS | Interleaved quiet A/B: direct bsum `unchanged` +8.1% under server GC (control band ±3%), so the one-shot part of SGC1 reverts; the host keeps server GC. | The decided adoption rule, followed as written. |
| R20, R28, R41 | AWAIT | No stored relation on `MirAwait`; the SG borrow solver analyses the await-stripped body (`MirAsync.awaitStripped`, one function); `collectBoundaryLoans` extracted for the loan-equality test. | One owner of a contract fact; exact by construction. |
| R21 | AWAIT | At SG a Selectable function's awaits are checked as Suspending; a rejection of an accepted program would fall back to Production keeping the Specialized suspension check. | Never a Production-only acceptance. |
| R23 | AWAIT, PLANS, INT | Await liveness takes planned uses (`exitUses`, `pointUses`) with existing types; PLANS produces them from its plans; INT wires them. | Each member builds its half against a fixed contract. |
| R24 | MEAS | MEAS owns `generate-scale.ps1`; per-round edit recipes on every route; no Linux-lane step for a one-time check. | One recipe; gate code is not a scratchpad. |
| R25, R36, R43, R46 | DENSE | Flow keeps its exact visit order (only provable no-op repeats may skip); the exits-by-predecessor index lives on `MirFunctionGraph`; a per-point `storeChangedAt` memo; `transientFacts` on an explicit stack (stack overflow); T3.7 re-scoped to its measured owner: `MirFunctionGraph`'s five maps become one `DenseMap` (one mechanical commit) and relation inference builds one graph per pass; flow-state and cleanup densification measured-short. | Identical first problems and work counters; take the measured lever. |
| R26 | POLICY | Production callers use explicit-policy entry points only; the policy-less `Pipeline` conveniences are Paranoid and test-only (architecture test); `verifyVerifiedWithWork` split: re-derivation Paranoid/Shadow only, imported capsule coverage stays in Production; shadow-assert fails as `CompilerInvariantFailure`; corpus case labels for the shadow merge. | VC1-R; `.bki` import always verified. |
| R27, R34 | REPEAT | T3.8's exact memo replays its charges (mirWork delta 0) and its measured ceiling is < 0.2% of wall: not committed, carried to PERF-IDENTITY-001 (contract inference by SCC); T3.13's cross-round carry refuted (13.K1 killed); a staged per-round verification context and bundle-invariant facts instead; §10.4 T3.8's key amended (generation counter plus reader tag). | Plan §5.2 price first; exactness. |
| R29, R31, R32, R39 | PLANS | `MirDeferPlan` plans every cleanup action at its real SG sites in Primitive's call form (§10.4's shape amended, principle kept); planned events only before Primitive; planned executions and reclaims enter the solve as synthetic points (`MirFacts.withPlannedPoints`) used only by the borrow solve; approach 1 (shared site points) failed its KILL (5 accepted programs rejected) and is recorded. | §10.4's principle with the real MIR structure; two-approach limit honoured. |
| R33, R40 (**decision-log VC1-L**) | PLANS | A location the base computed from Primitive indices its relocation did not map (expandDefers' shifts) is corrected once; the relocation is repaired at its owner. Cases: `write-before-pending-defer` 10:7 → 10:74, `g10b-ownedarray-set-outer` 18:5 → 13:5. | Pinning a demonstrated defect is not parity. |
| R35, R42, R51 | AWAIT, PLANS | Multi-error programs whose additional true witnesses the base hid (each reproduced by a Primitive-only experiment): `generic-guard-across-await`, `rr24-copy-view-cannot-outlive-use-owner`, twelve view-temporary cases and their matrix mirrors; template bodies carry no suspension demands (their applications do). | VC1's allowance; every case proven and listed. |
| R37 | HIR | The HIR014 joined-failure text may differ only in multiplicity and order on forged or inconsistent HIR. | No route kept for an invariant message. |
| R38 | POLICY | The async planner's SEM349 conflicts are transform output that Production keeps. | Not a verifier; zero cost. |
| R44 | POLICY | SG borrow-certificate reuse misses for Std importers because dense `TypeId`s cross the product boundary: carried to PERF-IDENTITY-001; the invalidation test kept where reuse hits. | A dense-ID leak is Sprint 4's mechanism. |
| R45 (retracted), R50, R52, R53 (**decision-log VC1 amended**) | AWAIT, POLICY, INT | SG's and Instantiated's verdicts are unordered for materialized applications (source-local mapping erased) and for functions in which `resolveInterfaceCalls` devirtualizes an interface call; today's acceptance is their conjunction. Production keeps the Instantiated verifier, narrowed to the functions the instantiation reports as rewritten (every application and every replaced function; 31% of the 50k program's functions, 3.7% of Std's). R45's interim (SG without the mapping) was retracted because it accepted `generic-let-holder-token`. | T3.5's KILL principle per function; acceptance unchanged. |
| R55, R56 | POLICY | Review fixes: no new reflection (NR1 gate with a shrink-only allowlist); deterministic Shadow mechanism tests (records, transform-failure, assert, verifier crashes recorded); Shadow compiles with findings are neither memoized nor stored; the parsed policy travels in `CompilationWork`. The shape pre-pass keeps its place (after header checks, SG materialization and the P6 refinement check, before every fact producer), documented, with a forged guard test; moving it ahead of refinement is a PERF-IDENTITY-001 item. | One reader, honest tests; no whitespace churn across three members' code. |
| R57 (**decision-log VC1-T**) | PLANS | Owner-ratified BA12 ("templates are checked at the template"): a generic template whose only error is a type-independent defer or reclaim fact is now rejected at the template (accepted before only because the fact first existed at Primitive), and an applied template reports the error at the template with its true ID (SEM202 where the base said SEM125). Function-head fallback positions recorded, stub PLANNED-SITE-ORIGIN-001. | Implements a ratified semantic; no template special case. |
| R58, R59 | PLANS, INT | The integration's full-diagnostics comparison (complete diagnostics including related spans, every fail case and the borrow-matrix sample) found unlisted changes: VC1-L-class location corrections (accepted only where a Primitive-only experiment reproduces them, all listed), a "used later" witness moved onto a planned point (7 cases) and "is changed here" rendered as "is moved here" at overwritten holders (11 cases), both fixed at their owner; extra related labels accepted only when reproduced by the Primitive-only experiment. The same comparison, base against the final candidate, is integration evidence. | Headers pin only ID and primary position; diagnostics are output. |
| R47 | HIR | `FfiBinding.tryScalar` allocation-free; the `TypeNormalization` remainder carried to PERF-IDENTITY-001. | Exact cut at the owner. |
| R60 | AWAIT | Three cases lose the related span "this call instantiates the generic body" because SemanticGeneric now rejects the template `Serve[C]` itself (its violation does not depend on `C`): accepted under VC1-T and listed. | BA12: a type-independent error is reported at the template; no instantiation is its cause. |
| R61 (**owner**, **decision-log APPFACTS1, CONFREF1**) | AWAIT, CONFREF, INT | The owner ratified both recommended defaults on 2026-10-11 ("Go on and do your proposals and finish the sprint"); both joined the sprint. After both merged, the integration writer re-decided the Instantiated scope by a shadow run with the scope empty. | Owner ratification; the seam existed only for what the two rows did not cover. |
| R62, R64 (**decision-log APPFACTS1**) | APPFACTS | `UncheckedMir.ApplicationLocals` (function, template, locals), projected at lowering from `FunctionApplications` (extended by conformance interning), sealed by `EventEffectAuthority.ApplicationLocals` (equality at every phase, MIR063), read only by `boundaryLoanProgram`; its shape delta joins the single FP1 re-capture. | The rows cannot survive instantiation; a narrow sealed field is the smallest owner; one FP1 re-capture. |
| R63 | AWAIT | R21's fallback fired: SG takes no suspension demands for functions Selectable at SG; Production verifies the Specialized phase for exactly the functions Selectable at SG that resolve Suspending (`resolvedSuspending`); producer and checker share one type-facts function (`semanticClosureTypes`). | A Selectable application resolving Direct must stay accepted; one type-facts owner. |
| R65, R66 (**decision-log CONFREF1**) | CONFREF | One refinement with a backing mode (`BoundaryRelations.refinesConformance`) at every conformance-versus-slot check: P6 SEM356 (internal `BackingMismatch`), P3b associated-relation inference (falls back to the member's exact relation, as `iteration.md` says), the verifier invariant, BKI202 for imports. Violators migrated: 9 corpus, 9 matrix and Std.Kernel `Iterator.Collect` (the slot states `backed_by(result, storage)`; Std `.bki` bytes change by exactly that relation; objects identical). No new public diagnostic ID or syntax. | One owner for refinement; migrate violators, never delete them. |
| R68 | FIX, INT | FINAL-FACTS P1: a Selectable function resolving Suspending that keeps a local alive across the await only through a pending defer was accepted in Production. Fix at the plan producer: the Specialized await plan takes R23's planned uses (before `expandDefers`). The P2 codegen dependency on a skipped verifier's invariant became the structured internal-error class (CGN004) on every route. | R23's contract applied at every phase; Production never accepts what a later verifier rejects. |
| R69 | INT | Interaction of AWAIT and CONFREF at the merge (ICE MIR061): with an exact conformance, `BorrowCalls.effectiveInterfaceRelations` resolves result paths against the bound member's result type. | The devirtualized call reads that type; one route. |
| R70 (**decision-log VC1 amended**) | INT | R61's shadow run, both scopes empty: 4 programs, all Selectable at SG and Suspending at specialization; zero Instantiated records. The Instantiated seam is deleted. Production verifies once at SemanticGeneric, plus once at Specialized for exactly that class: the phase where its suspension facts become complete. Instantiated, devirtualized and residual interface-rewritten bodies rest on VC1-T and CONFREF1 (P6 for source, BKI202 for import), not on the verifier's conformance invariant (FINAL-CONFREF F3). Gate: the final-tree shadow run has 0 records. | Plan §4: one route, verify where the facts are complete, trust boundaries unchanged (Shadow detects, Paranoid verifies every phase), no interim seam. TEMPLATE-SUSPENSION-FACTS-001 owns removing the Specialized class. |

## Owner items

- **APPFACTS1, CONFREF1:** ratified by the owner on 2026-10-11 and implemented in this sprint (R61).
- **Callable coercions (SEM359):** keep today's backing rule; the same asymmetry CONFREF1 removed for conformances (R65). This is a follow-up for the owner, outside CONFREF1's text.

## Process lessons

- A fact-producer member's READY includes a full-diagnostics comparison against its parent
  (R59): corpus headers pin only the ID and primary position.
- A coordinator premise that "fewer facts is more conservative" was wrong (R45, retracted by
  R52): facts at different phases are unordered; preserve today's acceptance by the
  conjunction of verdicts, never by guessing an order.

## Carried to later sprints

- PERF-IDENTITY-001: contract inference by SCC with dependency recording (T3.8's 12.3% charge
  volume, R34); SG certificate keys by stable identity (R44); binder `TypeNormalization`
  remainder of HIR verification (R47); the chained-statement pathology remainder (DENSE:
  `survivesBoundary` per exit, `transientFacts` per cleanup call).
- The narrowed Instantiated verifier is deleted (R70). The remaining Specialized class (Selectable at SG, Suspending at specialization) goes to TEMPLATE-SUSPENSION-FACTS-001.
- Bug-slice stubs: PLANNED-SITE-ORIGIN-001 (function-head fallback positions of planned
  sites); BND001 surfacing as CMP001 instead of a capacity diagnostic; BA12 completeness for
  type-independent suspension facts in unapplied templates.
- PERF-PARALLEL-001: `HirCallSummaryOracle` is request-scoped and single-threaded (HIR review
  F4).

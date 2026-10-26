# 15. Plan outline (decision and sprint shape; the task cards follow in the slice)

> Amended 2026-10-26 with BORROW-FINISH-PLAN-001: execution is serial (FOUNDATION-9), the Std code gate is
> qualification T not G15 (FOUNDATION-8 as amended), MIR090 defaults to Shadow/S3 (FOUNDATION-7 as amended).
> The operative text is [BORROW-FOUNDATION-001](../../slices/BORROW-FOUNDATION-001.md) §4-§6; this outline
> keeps the member/mechanism shape (M1-M9 below map to its serial steps S1-S10).

## Decision: (b) staged

**Stage 0: the CLOSEOUT-002 landing** (one integration, strict harness; serial, gated by L-0 replication): merge C1 `11692067a`
(re-merge across C2/FIX-1 rewrites), C3 `191cbf712`, C4b `693184606`, C11's finished ICE fixes; fix the two
sprint-introduced interactions (MIR057 binder-vs-MIR: MIR derivation is the reference, binder follows, CO-R173;
C2's bounded-template SEM358 REPAIR); merge C12 only as the Shadow/Paranoid station it is (zero untriaged alarms
or carried); NEVER merge C78 phase 3 (keep its merged #9 fix); then the landing checklist (goldens re-capture,
two ratchets, ContractSchedule re-pins, census re-pin of the two pinned docs, dated record header, pre-check,
Tier C final review on three surfaces, S3, `land -Rebase`). Every unlanded NEW row and every WIP (C5 b-d, C2
phase 2, C78 phase 3, C12 steps 2-5, C1 r2 REPAIR, the unification) is carried into Stage 1 by name with its
branch head recorded (CO-R56).

Why not (a) finish everything inside the integration: the architecture work is many serial cards; the
integration already diverges by 1,300 files; every unlanded card keeps 15 fixed wrong-code defects off main and
keeps C1's seven on a main-based branch that drifts further from the other members' rewrites of the same two files.

Why not (c) a new sprint that subsumes CLOSEOUT-002 without landing first: same reason; and the reviewed fixes
would be re-reviewed against moved code.

**Stage 1: BORROW-FOUNDATION-001** (the new sprint; the plan's main deliverable): foundation first, then the carried
rows on the foundation, then qualification. CO-R176's "unification in-sprint" is honored as the first code
member of Stage 1 (M4), built against the escape generator (M3) that makes its verification systematic; recorded
as proposed decision row FOUNDATION-1 with the reasoning (a unification done inside the landing would be the
highest-risk loan-check edit verified only by the existing adversarial probe sets, i.e. the pattern this plan
ends).

## Stage 1 members (by mechanism; each a member spec with task cards)

| Member | Mechanism | Builds on | Deletes |
| --- | --- | --- | --- |
| M1 CONTRACT (docs, tier C) | `compiler/borrow-contract.md` cemented; `language/borrowing.md`, `arrays.md`, `callables.md` paragraphs; decision rows; the semantics-change checklist in `development/agent-workflow.md`; reviewers' surface = contract sections | this slice's draft | prose that contradicts the contract (D-list) |
| M2 CATALOG (code, tier C) | one operation record (`valueClassification` extended: element effect, stores, consumption, hand-back, origin transparency, result views; terminator operations; `operationOf` unwrapping `MirInvokeSuccess`); type-property catalog with agreement tests (writeToken x5); gate: no operator-name arm outside `MirModel`/catalog; delete the eight hand lists with set-difference evidence | W7 catalog | `TransparentBorrow`, `storageView`, `derivedMode`, main `elementRootOf`, `mutablePlace` list, `elementStorageCore` list, `valueViews` override arms, partition name lists x4 |
| M3 GENERATOR (tests/tools, tier A/C) | `escape` family in `generate-borrow-matrix.ps1` with contract-derived expected verdicts and a `wrong-contract` judge over `explain borrow`; value twins; forwarding-chain and callable-contract families; the reference interpreter as `Get-Expectation`; seeded-defect runner; S3 sample; stack-oracle leg | W5 sketch, C12 §6 | nothing (adds) |
| M4 VIEWED STORAGE (code, tier C) | `BorrowViewedStorage.fs` before inference; `valueViews` and `elementWriteSources` read it; BorrowIssue split; `BorrowPlaces` as the only place walk (MRI, MFV, C12); the two readers' repoint facts as explicit inputs | C1 design | `elementWriteSources`/`elementRootOf`, `valueViews` family, private place walks |
| M5 PROVENANCE AND ACCESS (code, tier C) | callee-first access phase before relations (CO-R172 REPAIR); one caller-default predicate on every tree (already [int]); type-carry predicates one each (Q9); closure-walk owner (Q11); element backing EB owner (Q6) with C1 phase 2 | W3 Q2/Q3/Q6/Q9/Q11 | the private predicates |
| M6 VERIFIERS (code, tier C) | take retention one owner (MIR derivation; binder consumes); MIR090 as the Shadow/S3 gate (C12 steps 2-5) with the token-write sink, Production only by a later row; MIR062 retirement decision; seeded proofs for every fixed class | C12, C6 B2 | binder `TakeRetention` as a producer; the three disposition copies |
| M7 SPLIT AND GATES (code, tier C/A) | CO-R4 split per mechanism (pure moves); `inferFrom` decomposed; FactProducerGate: core open arms to 0, "one owner per question" test (named owner function per catalogued question; second definition fails), operator-name-arm rule | W2, W7 | allowlist "open" entries in core producers |
| M8 RESIDUALS (code, tier C) | the carried NEW rows on the foundation: C5 (b)-(d) callable environment facts (CO-R9 design), C78 phase 3 nested-token retention (invariant P, CO-R158), C2 phase 2 (DeferredOpen form, opaque-holder, BP-R257e), C6 Keep3/BB2 partial move/BB1 ClosureInvoke, C4 derivation-after-overwrite, C1 phase 2 EB(C) separation, C9 IO-1 gap, the C11 leftovers | designs on the branches | fail-closed refusals those rows replace |
| M9 QUALIFY (evidence, tier C) | the nine gates closed on a dated tree + the new gates (below); census closure; Std-readiness rows; `roadmap/borrow-final-plan.md` and `BORROW-PRECISION-001.md` re-pinned | qualify record | the "skeleton" header |

Serial order (FOUNDATION-9; the total card order is sprint spec §4): Harness residuals, Stage 0, E0b, M1,
M2 subset, M3, M4 (+ callee-first access), M5 rest, M6, M7 close, qualification T, M8 (Std-pull), M9 full.
One writer; one reviewer-run trailing by one card; measurement runs in the background.

## Exit gates ("borrow checker finished"; the full Std rewrite starts at T, sprint spec §6)

G1-G9 the plan's nine (borrow-qualify-001), closed on a dated tree. New: G10 one owner per catalogued question
(architecture test green with an empty exception list); G11 operation catalog exhaustive and the only source
(gate green, eight lists deleted; S2 lands the MutView/token subset first); G12 escape/forwarding/callable
lattices green with the `wrong-contract` judge, sampled in S3; G13 MIR090 in Shadow with S3 as the gate
(Production only by a later row) with seeded proofs for every class in `defects.csv`; G14 zero open fail-open
arms in the core borrow producers; G15 the contract cemented in `language/` and `compiler/` with every D-list
item resolved; G16 the churn rule from T. Owner-decided: STD-REWRITE-OWNERS-001 (E0b, docs) is serialized
after Stage 0; Std code starts at qualification T, RESIDUALS pull-driven after T.

## Decision rows to propose (defaults)

FOUNDATION-1 (staged landing; unification first in Stage 1); FOUNDATION-2 (one owner per question is a gate);
FOUNDATION-3 (operation catalog as the single source; operator-name arms outside it forbidden); FOUNDATION-4
(expected verdicts of generated cells derive from the contract; `wrong-contract` is a verdict class);
FOUNDATION-5 (take retention: MIR derivation is the owner); FOUNDATION-6 (callee-first access before relations);
FOUNDATION-7 (MIR090 Shadow/S3 default; Production by a later row); FOUNDATION-8 as amended (Std rewrite
entry: E0b serialized after Stage 0, code at T); FOUNDATION-9 (serial execution); plus the semantic rows W1's
D-list produces.

## Risks

Stage 0 rework if the C1 re-merge is large; reviewer-run budget for three Stage-0 Tier C surfaces; precision
loss when readers move onto one model (measured with valid halves first); mirWork exactness; the Std rewrite
waiting on T (mitigated: E0b serialized early, RESIDUALS never gate packages that do not need them).

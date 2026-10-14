# TOTAL-VERIFY design note (Phase A, base `ef13ad251`)

Five T2.13 rows; each fixes its owning phase and never weakens a verifier. Order: TV-2, TV-1,
TV-4, TV-3, TV-5 (smallest owner first; TV-5 waits for its ruling).

**TV-2 CLOSURE-RAW (HIR083), binding.** Owner: site naming in binding.
`BodyBinding.bindUnsafeReconstruction` calls `ForeignExpressionBinding.reconstructionEvidence`
with the enclosing `header`, so the site carries the declaration's name and, for an `unsafe func`,
the full proof-class set; the closure body is verified as its thunk (`ClosureBinding.thunk`:
`GeneratedNames.name steps`, `UnsafeCallerObligation = false`). The steps are known from
`closureRange` before the body binds. Fix: the body state carries the current body owner (name,
obligation) set when a closure body binds (nested closures stack); `reconstructionEvidence` takes
that owner instead of the header. One owner, verifier untouched. Check `ProjectionRehydration`
(capsule sites) and `MirContracts.validUnsafeEvidenceSites` read the same identity.

**TV-1 SPAN-INDEX (HIR054), binding vs HIR.** `HirViewRead` requires the operand to be
`View[payload]` with the expression type `payload` and Copy. Hypothesis: the indexed span element
view and the `Shared.Get()` view nest, and binding emits one `HirViewRead` whose operand type is the
outer view (or an element-of-view type) rather than the inner `View[State]`. Execute the Sprint 1
probe first, dump HIR, and repair whichever side disagrees with the documented reading rule
(`language/borrowing.md`, views). Expect binding to be the owner (HIR's rule is exact).

**TV-4 FORWARDED (MIR062), relation inference.** `BorrowExports.verifyResultContract` reports
"inference failed" when `inferReturning` yields None for a non-template. Trace in
`MirRelationInference` / P3b `associatedRelations`: the specialized `Again` calls a slot whose
contract `applies(Self.R, result, self)` is instantiated with `.Forwarded`; expected gap: the
forwarded associated relation is not resolved to the member's contract before `Again`'s
summary is inferred (component order or missing substitution). Repair the inference so the
forwarded relation instantiates to the member's inferred relation; the default body then
infers `result <- self`. Corpus q1 (42), q1d (39), live-after-write (SEM202).

**TV-3 EMPTY-SLOT (MIR027), classification + verifier.** Three classifier constructions feed
`BorrowClassifier.holdsNoView`: the scheduler's (P6 `refinesContract`), the verifier's
(`targetHoldsNoView`, rebuilt from `MirParameterPassing.borrowClassifier` with template type
parameters) and BKI202's `projectedHoldsNoView`. PERF-VERIFY-001's failure came from the
first two disagreeing on `From` members taking their input. Plan: one refinement entry in
`RelationDescriptor`/`SemanticModel` taking (signature, holds-no-view, expected, actual) and
applying the Owned-only empty-slot carve-out, used by P6, the verifier and BKI202; the verifier
builds its classifier through the same MIR facts P6 uses. Then remove the empty-slot skip.
Tripwire in `MirBorrowTests`/`MirVerifierTests` (hand-built MIR). Evidence: the three g10 sample
cases accepted, borrow-matrix sample parity.

**TV-5 TEMPLATE (BA12), MIR borrow demands.** `MirBorrow.collectBoundaryLoans` clears a
template's `AwaitPlan`. Plan: keep the plan entries whose crossing locals' types mention no type
parameter (closed over the type graph, including associated projections); drop only the dependent
ones. Unify `specializedPlannedUses` inputs with the frame check (read the specialized body's
effective definitions). Verdict flip: unapplied templates with a type-independent crossing error
become rejected (Q4).

**Needs from other members.** None of SOLVER's record or metering; if a fix needs a budget/
capacity route, ask SOLVER via the coordinator (BP-R12 1). TOTAL-MIR may touch MIR lowering of
closures (MIR051 async generic closure frame) and the async planner: I tell the coordinator
before editing `MirAsync`/`MirBorrow.collectBoundaryLoans` (TV-5).

**Verdict flips expected.** Internal error → accepted: q1, q1d, span probe, closure probe.
Internal error → user diagnostic: live-after-write (SEM202). TV-3 none (verifier tripwire only).
TV-5: accepted → rejected for unapplied templates (needs ruling Q4).

**Risks.** TV-3 may need a classification change that alters P6 verdicts (stop and report if
any sample case flips). TV-4 may reveal that `.Forwarded` over a default body is not inferable
in finite form; then a located user diagnostic is the fallback. TV-5 type-dependence over
associated projections may be imprecise; conservative = dependent (status quo).

**KILL plan.** Two failed approaches to one invariant stop that row with data; a TOTAL member
not converging after two review rounds is ejected under OR5 (rows stay programme-owned and
open). Any accepted-unsound reproduction → `BLOCKED` at once.

**Evidence plan.** Per row: corpus cases (`tests/corpus/`), focused F# tests (GeneratedNameTests,
MirBorrowTests tripwire), `Slice=architecture`, corpus verdict parity for HIR/MIR-affected
slices and the borrow-matrix sample through the heavy wrapper, job-count parity for TV-3/4/5,
numeric policy if mirWork moves (reported with attribution), `check`.

# OWNERSHIP member design note

Order: EMPTY-CASE (smallest, repair) → FALLIBLE-TAKE (BB1) → GENERIC-PANIC (BB3) → PARTIAL-MOVE (BB2).

**EMPTY-CASE (repair, two twins kept identical).** Owners: `BoundFlow.unprovenEmptyCaseUpdates`
(SEM203) and `HirOwnershipVerification.verifyEmptyCaseUpdatesWithFacts` (HIR044). Facts become
`(place, case, polarity)`. (1) Match arms: arm k starts from the subject facts refined by the false
edges of the earlier guards; its value starts from `refine true` of its own guard. (2) Blocks keep
their exit facts. Loops iterate to a fixpoint: head = entry ∩ end-of-body ∩ every `continue`; after
the loop = (`while`: false edge of the condition at the head) ∩ every `break`. Problems are recorded
only from the final iteration (monotone, finite). (3) The false edge of `is C(irrefutable payload)`
adds `not C`; an update is proven when a positive fieldless fact exists or every case not excluded
is fieldless. MIR057 reads the CFG and is expected to agree; native runs and a forged check confirm.

**FALLIBLE-TAKE (BB1, NEW).** `TakeFailureDisposition.Reclaimed of TypeId`. Binder: in
`FunctionSummaries` the owner walk recognises the discard's hidden-local declaration of a retiring
whole-parameter transfer and records `Reclaimed parameter.Type` (named-local move stays incomplete).
HIR `HirCallContracts` mirror plus validity (own type, storage owner, no MustDrop root). MIR057
validity, import/capsule substitution, `.bki` codec and cohort, generative-carrier predicate.
Priority shape (BP-R87): `use x = T.Create(take owner)` and `use lock = Keep(take incoming)`: the
owner continues in a hand-back call's value; `use` of that value registers its cleanup on every later
edge. Proposed rule: a `use` whose value is a direct hand-back call taking the owner is the owner's
disposition `Discharged(cleanup of the use target)` when the declared result type's cleanup covers it;
evaluated against BB1's text first (QUESTION if it exceeds it).

**GENERIC-PANIC (BB3).** Reach SEM095 at the instantiating call for an obligation-bearing argument to
an unbounded `T` (gp01 via `use` inference, gp02 bare call), on source, capsule and source-free routes;
locate the route that skips the existing BF-G3 check. `requires T: MustDrop` templates are checked
at the definition under MP1 on every edge.

**PARTIAL-MOVE (BB2, NEW; largest).** Binder place analysis gains a partially-moved owner state
(set of moved field paths per path, joined exactly); HIR/MIR cleanup plans reclaim the remaining
storage fields field-wise on every exit; LLVM lowering reuses per-field drop. Scope limited to
obligation-free storage aggregates (no custom cleanup, no MustDrop).

**Contracts from other members.** None required; shared owners touched: `FunctionSummaries`,
`HirCallContracts`, `MirContracts` (MIR057), projection codec. MIR055 (GENERIC-PANIC) is shared with
TOTAL-MIR (Sprint 2): QUESTION before editing it.

**Risks.** PARTIAL-MOVE touches cleanup lowering (wrong-code risk): every case runs natively and under
the poison-quarantine oracle with reclaim counters. FALLIBLE-TAKE changes the `.bki` schema (cohort).

**KILL plan.** Two failed approaches to one invariant stop that task (plan §8) with data; the other
tasks continue. PARTIAL-MOVE is the most likely to be reported unfinished.

**Evidence plan.** Per flip: run cell 42 native and oracle, unsafe twins, source-free twin where a
contract is published; focused selections in both verification modes; corpus slices
`memory-safety`, `control`, `recursive-storage`, `generics`; borrow-matrix sample; `check`.

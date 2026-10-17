# RESIDUALS design note (T4.2, T4.5)

**T4.5 owning functions.** `MirSummaryScheduler.inferContract` (the one producer of body-derived
contracts, BA6) adds, beside the result atoms and `inferRetentions`, the parameter self-events the
body's calls cause. One shared reading in `BorrowExports`: `callBoundaryEvents` maps a call's
`InvalidatedBy(t, e(t))` through `BorrowCalls.boundaryPlace` and the caller-origin map to
`InvalidatedBy(b, e(b))` on the caller boundary. `authenticateCallEvents` (MIR064, SEM353) keeps
authenticating every event against the function's contract through that same reading; the scheduler
collects the same reading over direct calls (`directCall`) and terminators (`terminatorCall`).
Data flow: callee contract (monotone input) -> events -> descriptor -> fixed point -> projection
(`.bki` already encodes `InvalidatedBy`) -> caller `addBoundaryEventAccesses`.
Stated (Explicit) contracts are not inferred, so a stated contract that omits the event keeps
SEM353 (upper bound). Bodyless and imported declarations keep SEM353. A budget ceiling states no
event, so an exhausted component fails closed (SEM353), never accepts.
Soundness: an inferred event only adds a caller-side access (Reset/Rewind/Release/Write); it
removes no access, so it can only reject more at callers; the body's own verdict moves from
SEM353 to accepted exactly when the event is exported.

**T4.2.** For each row: reproduce on `ffe430cce`, trace the rejecting rule, decide REPAIR (an
existing mechanism's defect within its ratified contract) or NEW (a missing mechanism or a public
contract change: decision row or FN3 stage 2). REPAIR rows get the fix at the owner, a run case and
an unsafe twin; NEW rows get owner, trigger and Std impact in the census. CB1: verdict and
recommendation to the coordinator first (BP-R94 item 3); SEM351 stays until ruled.
Shared owners (`BorrowForwarding.incomingDependencies`, `BorrowIssue.writeTokenRetentions`,
`RelationDescriptor.lending`) are touched only after a QUESTION when another member is named.

**Contracts needed.** None from other members for T4.5. R4/R11 ownership from the coordinator.

**Risks.** mirWork: event collection reuses cached call readings, charged nothing new; checked by
numeric policy. Determinism: events are a set in the canonical descriptor. A conformance member
whose inferred event breaks slot refinement was SEM353 before (no regression).

**KILL plan.** Two failed approaches to one invariant stop that row with data. Any accepted-unsound
repro pre-empts: BLOCKED. A REPAIR that needs a public contract change becomes NEW.

**Evidence plan.** Corpus pairs per flip (run + unsafe twin), source-free pairs, the borrow-matrix
sample with BP-R38 moves, the C33/BP-R89-R92 probe set, both verification modes, native and oracle
runs, census re-pin script, `check`.

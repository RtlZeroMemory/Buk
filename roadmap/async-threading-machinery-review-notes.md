# Final async design review and resolutions

Reviewed 25 September 2026. Claude's resolutions were assessed against the
original F01–F10 findings, canonical owners, implementation substrate and primary
OS documentation. The owner then authorized remaining repairs and acceptance.
The [accepted machinery](../std/runtime-machinery.md) is the final owner; this
file records review disposition, not a second algorithm specification.

## Verdict

Accept the architecture **with the corrections now in the canonical design**.
Do not accept the provisional repair sketches verbatim. The original ten
findings were real; several proposed resolutions introduced counter-wrap or
reference-lifetime gaps. Those protocols have been replaced rather than patched
with wider counters. Design acceptance and executed runtime qualification remain
separate. A0 models/litmus/mutation and exact-platform native tests are mandatory
implementation gates in [the plan](async-threading-machinery-proposal-plan.md).

## Findings and final disposition

| Finding | Claude resolution assessment | Final accepted repair / required regression |
| --- | --- | --- |
| F01: root and parent use after release | Correct direction; parent/result ownership must precede free, with a separate root path | Trampoline copies parent before releasing nested slot. CompleteTask transfers typed root to observer, claims Defer mode under scope gate and discharges outside it. Test root/late-Defer race and no post-publication record read |
| F02: Direct child/root-result budget omitted | Accepted with complete accounting | TaskDemand=max(1, FrameDemand), typed root bytes include captures and output, terminal unobserved root retains one credit. Test oversized result, Direct task and full pool of completed unjoined children |
| F03: registration reuse/readiness | In-word generation closes a check/mutate race but not full wrap; 16-bit tick can wrap across clear | Retire native event batches before reuse. Use registration gate and clear-before-syscall, restore hint after progress, park only after WouldBlock and waiter recheck. Test stale HUP, full wrap, partial read without a new edge |
| F04: terminal operation/Abandon | Key/version coupling and second-event wake help, but KEYVER8 wraps; late cancel rights can resurrect a terminal record | One record gate protects key, result, rights and disposition. Pre-reserve original/issuing/control rights. No access after final release except copied hints. Test waiter retarget, every Abandon/complete/last-release order and legal disposal lane |
| F05: elapsed timer repeatedly wakes shielded drain | Accepted | Settle each deadline source once before resume, latch shielded cancellation, heap tracks only unsettled minima. Test one expiry followed by arbitrary shielded turns |
| F06: submission cost and Windows inline success | Distinguishing submit/completion is necessary; a second SubmissionEffect axis is redundant. Inline success publication is wrong with IOCP suppression off | Reuse existing Blocking facts; Windows file submission explicitly uses configured pool, with request and job capacity before handoff. Accepted success/pending publishes only from IOCP; issuing right handles packet-before-return. Test TRUE+packet and no-packet failure separately |
| F07: ring exhaustion and cancellation | Queueing/tickets are right; models omit producer rights and partial SQ acceptance | Stable frame/operation request core, one explicitly provisioned pump/ring, 2B SQ/CQ for B tickets, pre-reserved control right, Queued/Staged/Accepted ownership, no hidden blocking on task lanes. Test cancel/original CQE order, partial enter, overflow and write-before-flush |
| F08: wrapping counters | Hint-only principle accepted; registration mutation was an exception that invalidated it | Only task Notify may outlive a generation wrap. Mutation needs retained lifetime; descriptor/event-batch retirement before reuse. No readiness tick, KEYVER or signal epoch correctness dependence |
| F09: unbounded lock-held broadcast/fail-fast | Batching accepted; signal setCount still wraps, scope walk used unsynchronized state | Immutable signal cohorts with same-gate cursor invalidation; pool bounded by frames+operations. Scope closes admission then walks pinned records with atomic cancellation/key fields. Test paused Set with last-waiter reclaim, concurrent Reset, closed-slot reuse and fail-fast Spawn |
| F10: IOCP zero-read errors, UDP and clocks | Accepted with completed-error preservation | Store actual zero-read submit/completion errors once. WSARecvFrom completion retains all datagram storage, no overlapped MSG_PEEK. Active monotonic deadlines never early, with no portable lateness bound. Test empty datagram versus EOF, truncation and suspend/rounding |

## What was actually executed during this review

Claude's ten small sequentially consistent models all passed. The root reran
them and a separate deterministic counterexample script; the latter reproduced
five omissions in the proposed repairs: stale HUP after full generation wrap,
readiness-tick wrap erasing an edge, KEYVER8 notifying the wrong consumer,
consumer reclaim before a late cancel CQE, and Signal grant loss at wrap.

These scripts remain local review artifacts in the original
`F:\Buk-worktrees\async-thread-design-001` worktree, under
`.buk/reviews/async-thread-design-001/claude-repair-models.mjs` and
`.buk/product-workers/async-thread-design-001/reviewers/freeze-protocol-check/remaining-protocol-traces.mjs`.
Their existence is not an implementation prerequisite or a portable evidence
claim. A0 must check in maintained models of the **final** protocol and wire
them into the normal harness, including weak-memory and mutation coverage.

This publication changes documents only. It does not execute the new runtime,
add target support, run native async qualification or advance capability states.
The publication receipt records the docs truth/link/diff checks and independent
tier-C review; it is not an advanced-concurrency runtime receipt.

## Why these changes are smaller and safer

One metadata gate removes the need to prove a coupled state/key/version scheme.
Explicit native retirement removes the need to pretend a wide counter cannot
wrap. Immutable cohort grants preserve Set semantics without tracking elapsed
epochs. A single explicitly provisioned io_uring pump isolates submission cost
without asserting that asynchronous completion makes every syscall nonblocking.
All retain the language's colorless functions and its explicit ownership model.

The final public changes include reusable scope slots/Next, lossless typed
DrainSet results, no redundant Select allocation, full root-frame reservation,
explicit file-provider costs and typed service outcomes. Canonical language,
Std, MIR/projection owners and roadmap have been reconciled. The implementation
must migrate all real callers and remove old mechanisms in their owning slices.

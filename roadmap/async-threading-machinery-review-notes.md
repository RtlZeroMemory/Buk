# Final async design review and resolutions

Reviewed 25 September 2026. Claude's resolutions were assessed against the
original F01–F10 findings, canonical owners, implementation substrate and primary
OS documentation. The owner then authorized remaining repairs and acceptance.
The [accepted machinery](../std/runtime-machinery.md) is the final owner; this
file records review disposition, not a second algorithm specification.

The latest disposition is the [coordinator self-review](#coordinator-self-review-after-claudes-final-pass)
below, amended by the [7 October 2026 reconciliation](#2026-10-07-reconciliation)
of the GPT-6 Pro review and Astra's cross-check (AT2–AT8). Earlier review tables
are retained as history; where they describe a superseded repair, the latest
section and canonical machinery take precedence.

**Final publication decision, 25 September 2026:** after the coordinator's
repairs, the owner explicitly instructed publication and cementing on origin/main
without further checks or reviewers. The design and roadmap are ratified;
the review history below is historical, not an outstanding approval request.
No additional validation or independent-review receipt is claimed. A0 and
the implementation/native qualification gates remain required.

## Verdict

Recommended: accept the architecture **with the corrections now in the canonical design**.
Do not accept the provisional repair sketches verbatim. The original ten
findings were real; several proposed resolutions introduced counter-wrap or
reference-lifetime gaps. Those protocols have been replaced rather than patched
with wider counters. Design acceptance and executed runtime qualification remain
separate. A0 models/litmus/mutation and exact-platform native tests are mandatory
implementation gates in [the plan](async-sprint-plan.md).

## Publication review stopped at the owner's request

The owner stopped the three publication reviews and will have Claude re-review.
No reviewer clearance or publication receipt is claimed. The committed candidate
before this handoff note was `028c438`, tree
`64f5532457f914cdefb755d3b67d368f303d7866`. It had not landed on origin/main at that handoff.

The following observations arrived before interruption and were saved for Claude
to resolve against the actual candidate. They are not a completed review report;
[their dispositions](#saved-observations) are recorded below:

1. **Signal's current cohort pointer.** Machinery section 10 explicitly clears
   a broadcaster cursor when the last waiter releases a cohort, but does not
   explicitly clear `signal.current` when that cohort is still ungranted.
   Required clarification: under the signal gate, last-waiter removal clears
   current if it names that cohort, clears any cursor, then returns pool storage
   outside the gate. Regression: cancel the sole pending waiter, reuse its
   cohort slot for another signal, then Set/register on the original signal.
2. **Direct Begin during association.** Section 12 says a contender parks while
   a registration is Associating. A Direct split-phase Begin must instead return
   its admitted Operation without suspending. Define an embedded
   QueuedAtAssociation request state/link with retained registration, local
   pre-submit cancellation and association-completion servicing of both direction
   cores. Only a paved wait or subsequent await may park. Check first concurrent
   read/write admission and association failure ownership.
3. **Stale language example.** The opening Operation example in
   `language/async-execution.md` still uses a borrowed buffer and a usize-only
   completion, contradicting the new owned-buffer start/result contract. Replace
   it with consistent accepted source or a generic non-IO Result example, keeping
   explicit try separate from await.

Claude should check these repairs with the rest of the new protocol, public
declarations and roadmap. Do not call the interrupted reviews clear or present
the earlier small SC models as qualification of the final design.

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

## What was executed during the earlier F01–F10 review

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
When a publication receipt is produced, it will record only the docs
truth/link/diff checks and the independent tier-C review; it is not an
advanced-concurrency runtime receipt.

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

## Claude re-review of the freeze candidate (25 September 2026)

Claude (Opus 5.5) re-reviewed commit `e72a376` against origin/main at the
owner's request. It resolved the three saved observations, repaired further
gaps at their owners, and ran three independent read-only tier-C reviewers
(Opus 5.5, `buk-reviewer`). Their surfaces were:
- semantics, ownership and projection;
- internal protocols;
- OS/native claims, evidence and plan.

All three returned *blocked*. Every finding was then addressed as listed
below. At the owner's instruction, no second review round was run. The owner
and Astra re-review this final text. Nothing was executed beyond
`buk.ps1 truth` and searches: no runtime, model, native test, receipt or
landing.

### Saved observations

| Observation | Disposition | Where |
| --- | --- | --- |
| 1. Signal current cohort | Resolved. Last-waiter removal clears `signal.current` if it names the cohort, nulls the cursor and unlinks, all under the signal gate. It returns the cohort to the pool outside the gate | Machinery §10; WAITABLES regression |
| 2. Direct Begin during association | Resolved. A full association protocol: claim, inline association, then publish. A Direct Begin queues as `QueuedAtAssociation` and returns Started. Detach moves a core to `Issuing`. Faulted association and Close during association are defined. The undefined "offload" is removed | Machinery §12; WORKERS (fake driver) and WINDOWS/LINUX (native) rows |
| 3. Stale language example | Resolved. The example now uses declared `BlockingExecutor.Run` → `Operation[Result]`, with `try` separate from await, and points to the owned-buffer IO contract | `language/async-execution.md` |

### Additional repairs found during the re-review

- **Two-gate records.** Source-registered claim and grant records have two
  gates, and each field has one owner. The source gate owns link, `Granted`
  state and key; the record gate owns mode, rights and disposition. A grant
  is one source-gate transition, so no half-delivered state exists and
  retargeting cannot notify a stale key (§6, §11).
- **Next termination.** Next returns None when no deferred event is pending,
  so joinable children cannot self-deadlock it (§8, Runtime).
- **Late Defer.** It is scheduled through the embedded root-envelope link on
  the home lane's disposal queue (§3).
- **Missing declarations.** `IoStart[R]` and `IoCompletion[R]`;
  `Semaphore.BeginAcquire` and `ManualResetSignal.BeginWait` (grant-kind
  Select inputs); `Child.Index`.
- **Runtime Once.** No Runtime Once is added; `Std.Sync.Once` stays Blocking
  (§9).

### Reviewer findings and dispositions

In this table, S is the semantics/ownership/projection review, P the protocol
review and O the OS, evidence and plan review.

| Finding | Disposition |
| --- | --- |
| S1 / P3: association error has no start-rejection shape | Fixed differently from the S suggestion. `OperationStartError` stays runtime-admission-only. Native association errors are completion data: a terminal Started operation carries the same recorded code on every path (§12) |
| S2: no root budget capacity case | Fixed: `RuntimeCapacityError.RootFrameBudget` with a meaning table (Foundation, Runtime, §2). FRAMES updates the primitive roles |
| S3: uninvoked child/service Work | Fixed: committed bodies are always invoked; cancellation is observed at the first suspension point (§8, Runtime) |
| S4: `try await Serve` example | Corrected in the other direction. Decision D1 requires `try` on propagating failure, so Runtime was right and `syntax.md` §G was stale; §G now uses `try await` |
| S5: zero or oversized budgets | Fixed: rejected before consuming work (§2, Runtime) |
| S6: FakeMonotonic.Run budget | Fixed: `rootFrames` added |
| S7: ScopeEvent Index | Fixed: `Child.Index` added |
| S8: exit drain on return | Fixed (MIR) |
| S9: stale facts | Fixed (projection) |
| P1: grant delivery middle step | Fixed: single-transition grant; the delivery right is removed (§6) |
| P2: detach versus cancel race | Fixed: detach moves cores to `Issuing`; only linked cores settle locally (§12) |
| P4: zero-byte probe ownership | Fixed: the probe belongs to the registration read core (§13) |
| P5: Publish overwriting Closing | Fixed (§12) |
| P6: queued submission job cancel | Fixed (§13) |
| P7: Abandon retarget/unlink wording; readiness claim exception | Fixed (§6) |
| P8: sleep recheck ordering | Fixed: locked or SC-fenced recheck, including the disposal queue (§4) |
| O1: missing acceptance rows | Fixed in SCOPES, WORKERS, WINDOWS, LINUX and WAITABLES |
| O2: ambiguous shared owners | Fixed. WORKERS solely owns the registration, association and retirement core, `IoStart`/`IoCompletion` and the BlockingExecutor re-export. STD-RUNTIME-001 and STD-PLATFORM-001 now point to it |
| O3: stale notes and handoff | Fixed: this section; conditional receipt wording; the handoff note was removed (it remains in commit `e72a376`) |
| O4: GQCS per-entry status | Fixed: status recovered via `WSAGetOverlappedResult`/`GetOverlappedResult`; the `ERROR_NETNAME_DELETED` case is named (§13, WINDOWS) |
| O5: unreachable CQ overflow | Fixed: overflow is an invariant check, and the flush is qualified by fault injection (§14, §18, LINUX) |
| O6: epoll per-direction registration | Fixed: full mask at ADD, never MOD; both kqueue filters in one change list (§12) |
| O7: file association queue bound | Fixed: bounded by the admitted per-handle count (§12) |
| O8: exact Windows flag and KB | Fixed (§13) |
| O9: lane table | Fixed (roadmap lane M) |
| O10: vague dependencies and A0 timing | Fixed: named where known, otherwise "slice to be specified"; A0 may start once the design lands |
| O11: AT1 status | Fixed: owner-authority wording, owner notified, re-review repairs listed, landing pending the owner and Astra |

### Open before landing (owner decisions or mechanics, not design gaps)

This was Claude's handoff list. The owner subsequently requested the
coordinator's own review and repairs without further subagent verification;
that work is recorded below. Rust highlighting was explicitly requested by the
owner for this proposal, so it needs no further fence-convention decision or
repository-wide migration.

**Publication mechanics remain separate.** origin/main moved to `260fe06` (IMPORT-ONCE-001) during this
   review. It touches `roadmap/roadmap.md`, `roadmap/slices/README.md`,
   `development/decision-log.md` and `compiler/*.md`. The candidate must be
   reconciled with main before landing through the repository harness. This
   self-review does not claim fresh independent clearance or a publication
   receipt. No subagent review or verification was started for it.

## Coordinator self-review after Claude's final pass

25 September 2026. Scope: personally trace Claude's dirty candidate in
`async-thread-freeze-001`, repair the remaining design contradictions, reconcile
the canonical owners and implementation slices, and report. No delegated
review, second set of agent checks, runtime implementation or publication is
part of this pass. Claude's existing changes and staged handoff-file deletion
were preserved. A local pre-edit snapshot is under
`.buk/reviews/async-thread-freeze-001/self-review-baseline`.

### Assessment

Keep the architecture. It fits Buk's semantic return values, explicit await,
Direct specialization, explicit storage, retained borrowing, typed failure,
structured cleanup and source-free contracts. Fixed task homes make its
NoSend/ThreadLocal story considerably easier to implement and verify. The
bounded pools and ordinary metadata locks are a realistic first implementation.

Claude's last text was **not yet internally consistent**. Some repairs solved
the immediate observation but left a different owner with an incompatible
rule. The largest examples were source/record locking, association dispatch,
and deadline observation. Those required changing the shared protocol, not
adding reassuring comments to individual backends.

The repaired design is a concrete contract for A0 and the implementation
verticals. It is not proof that the future runtime is correct. A0 may still
find a counterexample, and native qualification may invalidate an API-specific
assumption. In either case the owning contract must be repaired before the
dependent feature is exported. No capability state has advanced here.

### Remaining findings and repairs

| ID | Gap in the candidate | Repair and implementation owner |
| --- | --- | --- |
| SR01 | Source fields and settlement fields used two locks, while classification needed both; some text treated unlinked grants as terminal without checking remaining rights | One immutable settlement gate chosen at construction. Source-bound requests retain and use the source gate for their whole lifetime; independent requests use their own gate. Queue list ownership remains separate and hands off retained rights outside locks. Machinery §6; A0/B/D/E |
| SR02 | Select's unclaimed loser both retained FIFO position and was unlinked; Abandon could drop an unclaimed buffer without disposition; retarget allegedly prevented all stale hints | Select removes only its subscriber key from unclaimed inputs. Source membership/FIFO and owned inputs remain live. Cancel/Abandon settle inputs exactly once. A copied old key may still notify, so the new consumer rechecks its predicate. Machinery §6/§11; B/D/H |
| SR03 | Association detached an unbounded number of cores inside a gate and allowed the associator to issue every request; this could put Windows file submission on a task lane | One retained event-home association command, fixed-size service batches, explicit dispatch rights and provider-specific handoff. Windows files retain their reserved blocking job; socket submissions use a long-lived event-home thread. No selector read is consumed by association. Machinery §12/§13; E/F/G/I |
| SR04 | A two-filter kqueue change list could partially succeed, yet Faulted implied no native registration existed | Per-change EV_RECEIPT results, zero timeout, installed-or-possibly-installed filter tracking and event-home rollback/retirement. Close cannot reuse a registration merely because association failed. Machinery §12; E/I |
| SR05 | Cancellation could reclaim a request still referenced by a dispatcher/pool queue; close had no guaranteed capacity once the public pool was full | Admission reserves queue/dispatch rights; only a queue owner removes its node. Each handle reserves its close job in handle backing. Potentially blocking close executes on its selected pool/pump and retains registration until return. Machinery §6/§12/§16; B/E/F/G |
| SR06 | Task Notify could read an old home lane before its CAS retained a reused slot; sleep rechecks had an unspecified fence alternative | Read root payload/home only after the successful Queued transition owns the enqueue right. All producer-list sleep rechecks take their actual list lock. No fence-plus-relaxed-peek alternative. Machinery §4; A0/B/E |
| SR07 | Windows status normalization did not establish which output fields were valid on errors; a failed WSAGetOverlappedResult leaves its count output untouched | Separate status from count validity, retain the issuing handle, normalize with fWait=false and capture the error immediately. IoTransferError carries exact Some(n) or unknown None progress. Returned IO memory is initialized; unknown progress never becomes zero or an automatic retry guarantee. Machinery §6/§13; Foundation; E/F |
| SR08 | Zero-byte user reads, zero-byte probes, stream EOF and empty UDP messages were insufficiently distinguished; probe cancellation omitted issuing/control retirement | Zero-capacity stream reads do no IO and do not establish EOF. A probe never establishes EOF by its count. Empty UDP is a real message. Probe storage retains original/issuing/control rights before reuse. AcceptEx receives no initial bytes and completes context setup before exposure. Machinery §13; F |
| SR09 | Native aliases could bypass direction ownership or retain epoll subscriptions after one descriptor closed; native close retry/Blocking rules were incomplete | Safe aliases share one registration and close authority; foreign adoption must establish that treaty. Native interest/event retirement precedes reuse. File close stays on its provider, positive socket linger is excluded, and Linux close errors are not blindly retried. Machinery §12; E/F/G/I |
| SR10 | Lexical deadlines were promised without an entry point; root cancellation had no public outcome; a timer could choose timeout before the promised ready-first scan | Added WithDeadline, RuntimeRunError.Cancelled and explicit Shield entry/masking. Timer expiry marks timeout due; the consumer commits the result after checking its source. Cooperative cancellation, timeout data and mandatory FrameBudget drain remain distinct. Machinery §7/§16; Runtime/Foundation/MIR/projection; A0/A1/D |
| SR11 | A retained Child or BeginNext could accidentally imply a whole-scope Change loan, blocking ordinary Spawn; Finish's returned event backing was unspecified | Authenticated record/event access partitions and retained backing relations. One event consumer, no Scope consumption with live external handles, and ScopeOutcome owns its event backing through iteration/discharge. Machinery §8; Runtime/projection; C |
| SR12 | Below-static-demand explicit budgets, generated drain-frame demand and root rejection closure ownership were underspecified | Reject insufficient budgets before commitment; account for final generated suspending adapters; Run discharges its taken uninvoked body while Spawn/Start return Work. Mandatory FrameBudget drain cannot be masked. Machinery §2; MIR/Runtime; A1 |
| SR13 | Private-body frame changes could be mistaken for public contract changes; nominal types without C could evade host noescape checks | Digest-bound executable/async summaries invalidate admission plans independently of an unchanged PublicContractHash. Hidden generative host/backing relations survive aggregates and captures. Source-free nongeneric calls need authenticated summaries too. Machinery §17; projection/MIR; A1/B |
| SR14 | Several prerequisites and regression owners remained unnamed, and the final checks did not cover the new transitions | A0 capability probes name execution, relation/borrow and capsule owners. Std.Platform owns reused Sync/Thread evidence. Darwin has an explicit ABI/link/Thread/clock admission milestone. Each affected slice now carries the corresponding positive, negative, boundary and race cases. Plan and A0–I slices |

### Why these races matter

For SR02, consider A waiting at a semaphore's FIFO head while B is selected.
Returning A as Unclaimed promises the caller the same live request. Unlinking A
during classification silently changes fairness and may leave the returned
Operation with no producer registration. The repaired transition changes only
who is subscribed to its notification. A later grant remains durable even when
there is temporarily no awaiting task.

For SR03/SR05, suppose a file request is queued behind association. Association
finishes on an execution worker while cancellation runs elsewhere. Merely
marking the core Issuing does not make it safe to invoke ReadFile there, and
publishing a cancellation result does not remove a pointer from a blocking
queue. The dispatch right now transfers through each queue owner, and the
provider boundary determines which thread may invoke the native call. The
operation cannot be reused until the final dispatcher also retires.

For SR04, the first kevent filter may be installed when the second change
fails. If Faulted immediately returns the registration to the pool, a native
event can later mutate a different registration occupying that slot. An error
does not undo the successful first change. The installed-interest set and
event-home retirement acknowledgment close that lifetime hole.

For SR06, an old hint can read lane A, pause while a slot is reused on lane B,
then pass a wrapped-generation CAS. Harmless generation wrap only remains
harmless if the notifier takes lane B from the live incarnation it just
pinned. Reading before the pin could violate same-thread resumption for a
ThreadLocal value. The strengthened ordering is therefore an affinity and
memory-safety requirement, not a scheduling optimization.

For SR10, a semaphore may grant just before its deadline, while the task has
not resumed yet. If a timer callback commits timeout first, it contradicts the
grant-preservation rule. The timer now supplies a due hint; the actual consumer
checks the retained grant under the same gate before choosing a timeout. A
lexical deadline is different: it requests structured cancellation, after
which any committed resources still require normal disposition and drain.

### Public contract changes made in this pass

The additions are small but observable and are recorded in AT1:

- `IoTransferError[E] { Cause: E; Progress: Option[usize]; }` for byte-count
  completion errors, with Some(n) exact and None unknown.
- `Runtime.WithDeadline(deadline, action, outcomeDischarge)` for the previously
  undocumented lexical cancellation boundary.
- `RuntimeRunError.Cancelled(CancellationReason)` after root drain.
- Root `Panicked` carries the common nominal `PanicReport`, matching the other
  containment boundaries instead of exposing its raw i32 representation.
- `Shield` is `suspends always`, so a Direct action does not erase its explicit
  cancellation-control boundary. WithDeadline has the same execution class.
  Both invoke their committed action once; an entry poll cannot skip it.
- Shield masks cooperative task cancellation observation, including a nested
  WithDeadline request. It does not mask explicit Until result data or mandatory
  FrameBudget drain. Children inherit deadline values, not a parent's shield.

Existing Reader/Writer contracts remain intact: a typed error may follow
observable progress and need not provide a count. The new IO wrapper preserves
available native evidence without pretending that all platforms expose the
same progress information on every error. No universal Future, async destructor,
new language color or independent lowering route was added.

### Current implementation and verification limits

The substrate inspected includes `src/Buk.Mir/MirAsync.fs`,
`src/Buk.Codegen/RuntimePlanModel.fs`, `RuntimePlan.fs` and the LLVM async
owners, together with the language/Std/architecture ledgers. The current
runtime schema still names SingleWorkerNonReentrant, BoundedFifo,
QueueCapacity and host capacity roles. It is useful existing compiler work,
not evidence that this multiworker/native design already runs. The planned
replacement slices remain necessary; this pass edits documents only.

The OS checks used primary Microsoft API documentation, Linux man-pages and
Apple's kevent reference. Canonical machinery links the specific sources next
to the affected contracts. API-specific datagram metadata, kernel/filesystem
qualification, weak memory and each supported architecture still require their
assigned implementation evidence. No amount of paper review replaces that.

Executed for this pass: `pwsh ./tools/buk.ps1 truth` passed the ledger/profile/
agent-guide and Markdown link/anchor checks; `git diff --check` and the staged
diff check passed. These are documentation checks only. No production
test, protocol model, weak-memory litmus or native async qualification was run;
there is no new independent-review report or publication receipt. The earlier
local model results above do not certify these new revisions. No subagents
were started or asked to verify the patches.

## 2026-10-07 reconciliation

The owner had GPT-6 Pro review the accepted design. It rated the architecture
8.5/10 and proposed changes to memory, scheduling, callbacks, adapters and
selection.

Claude verified its claims against these owners and found no wrong statement
about the current design:
- the canonical language, Std and Foundation owners;
- the callable and ownership rules;
- this machinery.

Claude then proposed AT2–AT7. GPT Astra cross-checked that proposal read-only
at `0cbfa430`. The owner instructed Claude to reconcile both and cement the
final design, which is decisions
[AT2–AT8](../development/decision-log.md#2026-10-07-async-review-reconciliation)
and the [async sprint plan](async-sprint-plan.md).

### Corrections accepted from Astra

| Claude's claim | Correction | Effect |
| --- | --- | --- |
| No test shows an explicit discharge for a resource-owning closure | `ThreadNativeFixtureTests` defines `BodyDischarge` as `use rejected = take body` over a closure that takes a resource | Callbacks and adapters register the callable for ordinary cleanup; no new Discharge parameter |
| The frame stride must fit the largest frame anywhere in the program | Only the frames of the work a host admits matter; other work can be rejected | The region rationale is stated per admitted work |
| Regions cost 39 MiB against 45 MiB for per-frame classes | The example charged the 512-byte root a 1 KiB class; with a 512-byte class both cost 4 KiB per task | No memory superiority is claimed; regions are kept for call cost and accounting, and memory is measured |
| Only fail-fast and Abandon can cancel children | Parent cancellation, shutdown and inherited deadlines also do | The finding is narrowed to "no selective `Child.Cancel`" |
| A `RequireStarted` method on `ScopeSpawn` gets the no-op discharge for ordinary closures | The per-value default needs the callable as an argument of the same call (`FunctionApplications.fs` default-noop evidence) | Adapters take the Work as an argument (`SpawnRequired`) and dispose of rejected Work by ordinary cleanup |

### Additional obligations Astra found

- A byte budget needs a logical end separate from the pool's physical end. It
  also needs:
  - an alignment convention and checked arithmetic;
  - a root-envelope minimum, enforced even for Unbounded graphs;
  - root storage that fits before committed entry;
  - a FrameBudget exit that uses only already-admitted states;
  - a precise reclamation theorem.

  These are machinery section 2, with A0 mutations for premature bump rewind,
  class-slack overrun, queued-disposal reuse and stale-key cancellation.
- ChildSet needs a transfer phase before publication, because publication
  forbids later producer access and gates forbid unbounded copying. It also
  needs consumer partitions, crossing and legal disposal lanes. See machinery
  section 8.
- Fail-fast masking is broader than join order: a Spawn can see Closed after
  an earlier failure, and an induced cancellation could overtake a delayed
  trigger. The trigger is now published in the same transition that closes
  admission, and the guidance is to collect owned outcomes before choosing a
  primary error.
- Runtime `WithLock` delivers its outcome after the grant commits, so no
  outcome discharge is needed. The old "observe after the critical section"
  text was amended explicitly. Non-cancellable acquisition is rejected: Direct
  callbacks need not terminate, and poison can prevent invocation.
- Dependency corrections:
  - `JoinValue` needs ERROR-COMPOSE-001;
  - service adapters belong with the services implementation (Sprint 3);
  - the integration sprint keeps explicit Windows and Linux prerequisites;
  - native Select rows need the portable selection (Sprint 4) first;
  - "no allocation after admission" means runtime bookkeeping only;
  - FakeMonotonic `rootFrames` and the authenticated capacity roles migrate
    with the regions.

### Dispositions of GPT-6 Pro's proposals

| Proposal | Disposition |
| --- | --- |
| Lay out frames by liveness before computing demand | Partly existing (MIR keeps values live across suspension); storage reuse inside a frame belongs to ASYNC-FRAMES-001 |
| Fuse thin wrappers and frames | Stays in OPT-GEN-008, by measurement |
| Slot-size classes | Replaced by per-task regions (AT2) |
| Split completion and execution storage | Deferred for Scope children; ChildSet's transfer covers bounded fan-out |
| No overcommit; storage provider owns backing; dense headers | Adopted (AT2) |
| Ready path without queueing | Adopted as an invariant (AT3) |
| Batch queue work | Already private policy |
| `Runtime.Checkpoint` | Adopted, stated against a private fairness policy (AT3) |
| Warnings for Direct loops | Rejected |
| Placement by runnable pressure | Kept private and chosen by measurement (AT3) |
| CPU jobs through ParallelExecutor | Era 4; Era 3 uses Checkpoint chunking or BlockingExecutor |
| One-shot `WithLock` with two discharges | Adopted as one-shot callbacks with ordinary cleanup and committed delivery (AT4) |
| `RequireStarted` and `JoinRequired` | Adopted as `SpawnRequired`-style adapters and `JoinValue`; a child Panic resumes as Panic (AT5) |
| Rename `Next` to `NextEvent` | Rejected |
| `ConcurrentMap` | Replaced by the `ChildSet[T,E]` primitive (AT6); the adapter comes later as Std code |
| `Race.FirstSuccess` | Deferred to Std code over ChildSet |
| Explicit selection start index | Adopted (AT7) |
| Deadline entry idiom, protocol owners, checkout, no `cancel_safe` | Adopted as Runtime guidance |
| Explain drain delays, runtime plan report, structural assertions | Adopted in the sprint acceptance criteria |
| Exercise selection early with fake drivers | Adopted as the Select reorder (AT7) |

Nothing here executed runtime code, models or native tests. The sprint plan's
gates remain the evidence.

### Corrections from the cementing slice's first review round

Three independent reviewers (protocol soundness, design contracts and sprint
plan executability) blocked the first candidate. Every finding was confirmed
and repaired in the owners above:
- **ChildSet.** No region is retained until delivery: Work without the facts
  that show its outcome is independent of the region is rejected. `Abandon` is
  Direct and never waits; it transfers the set, Transferring records included,
  to containment. Only `Finish` waits.
- **FailFast.** A Cancelled outcome caused by `Child.Cancel` does not close the
  scope. Every cancellation requester uses one first-wins compare-exchange.
- **Runtime Mutex.** A grant of a poisoned mutex never invokes the WithLock
  action; the waiter releases, cleans up the action and Panics, as Std.Sync
  does.
- **Regions and the ready path.** The alignment charge states its preconditions,
  `TaskTooLarge` no longer mentions alignment, `MaxTaskPools` is 8, and the
  ready path observes cancellation before its attempt and delivers what the
  attempt commits.
- **Send bound.** The generic adapters and ChildSet state BF-G1C2's Send bound,
  and [GENERIC-SEND-BOUND-001](slices/GENERIC-SEND-BOUND-001.md) delivers it, so
  no adapter needs a trusted role.
- **Plan executability.**
  - Sprint 1 adds harness self-tests to its profile, derives the container's
    grants (moved from LINUX-LANE-001), enforces four platform-test rules and
    the required pre-review, and has 32 mutations (34 after the second
    round).
  - LeafLock and the `runtime-test` test builds have owners in Sprint 2.
  - Acceptance cases dropped in the merge were restored.
  - Every sprint names its landable milestone boundaries.
  - Sprints 6 and 7 share one wait-source abstraction from Sprint 5.
  - STD-PLATFORM-001 validates with the Linux lane.
- **Examples.** Closures propagate failure with `try`, a fan-out loop gives
  each child its own value, and a closure parameter is declared name-first.

The second round cleared the design and protocol surfaces and left minor
repairs, all applied:
- each task has one first-wins cancellation cell, which its own deadline expiry
  also sets, and only a `Child.Cancel` request that won the cell exempts an
  outcome from FailFast;
- ChildSet `Abandon` switches the set into containment mode under the set gate,
  and a later step 4 delivers to containment;
- the ready path names its committed-entry and exit-drain exceptions;
- the scheduled spawn primitives keep an authenticated role that anchors
  SEM297, and a non-Send E is SEM095 at the bounded `Scope[E]`;
- a capability that a sprint builds itself (the `runtime-test` option,
  `PanicReport.Resume`) is probed only to record its gap, so no sprint waits on
  itself, and `runtime-test` is an option beside the optimization profile.

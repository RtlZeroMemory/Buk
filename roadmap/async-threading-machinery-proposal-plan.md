# Async and threading: accepted implementation plan

**Accepted design, 25 September 2026.** The owner authorized independent
verification, remaining repairs and publication. [AT1](../development/decision-log.md#2026-09-25-async-and-threading-machinery)
records that authority. This replaces the proposed-plan status and provisional
CA/F repair algorithms. The detailed final design is
[Runtime machinery](../std/runtime-machinery.md); public semantics are in
[Runtime](../std/runtime-async.md), [async execution](../language/async-execution.md)
and [Foundation](../std/foundation-api.md).

## Start here

Read the machinery document in order on first pass. Sections 1–4 explain the
function/frame/task distinction, capacity reservation, trampoline and parking.
Sections 5–11 define synchronization, operation ownership, cancellation, scopes,
signals and lossless selection. Sections 12–16 explain each OS and its lifetime,
submission and clock boundary. Sections 17–18 connect compiler/.bki ownership
and the required proof/test matrix.

[The final review notes](async-threading-machinery-review-notes.md) show exactly
which Claude resolutions were accepted and which required further repair. The
original drafts remain in the original `async-thread-design-001` worktree for
conversation provenance; they are not another normative owner on main.

The high-level design was sound: colorless functions, explicit await, semantic
results, structured ownership, explicit backing, typed failure distinct from
cancellation, and drain before memory release. The difficult remaining work was
the interaction of those rules with publication, retirement, bounded capacity
and OS submission. The accepted baseline uses ordinary small metadata locks
where they remove fragile multi-atomic protocols. Optimizing them requires
equivalent proof and measured benefit, not a second implementation path.

## What acceptance means

Accepted now: observable semantics, provider selection and costs, lifetime
owners, admission/rejection, state-transition rules and delivery dependencies.
Required before dependent implementation: executable A0 models, weak-memory
litmus and mutation sensitivity for those exact transitions. Required before
capability claims: the corresponding compiler, source-free and native evidence.
None of those future tests are claimed to have passed by design publication.

The current code has useful execution inference, bounded continuations,
authenticated async plans, cleanup and native Thread support. It does not yet
provide this production event-driven runtime. Reuse evidenced machinery where
its contract survives; replace its old owner in one slice where it does not.
No fake export, hidden fallback, parallel MIR route or compatibility layer is
authorized by this plan. State/evidence rows are deliberately not advanced.

## Relationship to the roadmap

Runtime delivery remains **Era 3, lane M**, after the existing Std system and
compiler prerequisites. This design slice changes neither current lane heads
nor the priority of existing correctness bugs. STD-RUNTIME-001 becomes the
integration umbrella for the concrete sequence below. The older
[advanced concurrency inventory](advanced-concurrency-production-completion-plan.md)
retains historical evidence and unaffected obligations; this accepted contract
replaces its old queue/capacity, Select allocation/disposal and runtime-provider
design where they differ.

## Ordered slices

| Order | Slice | Deliverable | Hard predecessor |
| --- | --- | --- | --- |
| A0 | [ASYNC-PROTOCOL-001](slices/ASYNC-PROTOCOL-001.md) | Executable transition models, invariant inventory, weak-memory and mutation gates; checked declaration fixtures | This accepted design |
| A1 | [ASYNC-FRAMES-001](slices/ASYNC-FRAMES-001.md) | Typed root envelopes, demand reservation, budget exits, trampoline and `.bki` facts | A0; EXEC-ERGO-001, GENERIC-EFFECT-001, RELATION-SOURCE-001, CAPSULE-PRIVATE-DISPATCH-001 and named retained-backing probes |
| B | [ASYNC-OPERATIONS-001](slices/ASYNC-OPERATIONS-001.md) | Single-worker real parking, operation/producer rights, exit-drain and containment | A1 |
| C | [ASYNC-SCOPES-001](slices/ASYNC-SCOPES-001.md) | Scheduled heterogeneous children, reusable slots, Next, fail-fast and root observation | B |
| D | [ASYNC-WAITABLES-001](slices/ASYNC-WAITABLES-001.md) | Mutex/semaphore/signal cohorts, channel claim semantics and timers | C; Std.Sync foundation |
| E | [ASYNC-WORKERS-001](slices/ASYNC-WORKERS-001.md) | Multiple fixed-home workers, Local/Workers proofs and real BlockingExecutor | D; native Thread/Platform substrate |
| F | [ASYNC-WINDOWS-001](slices/ASYNC-WINDOWS-001.md) | IOCP vertical, registration retirement, sockets, explicit files/stdio | E |
| G | [ASYNC-LINUX-001](slices/ASYNC-LINUX-001.md) | epoll parity, explicit Blocking and io_uring file providers/pump | E; provider obligations from F apply |
| H | [ASYNC-SELECT-001](slices/ASYNC-SELECT-001.md) | Two/typed DrainSet, supervisor/services, bounded server dogfood | F and G |
| H2 | [STD-SELECT-N-001](slices/STD-SELECT-N-001.md) | Positive static-N Any with returned loser outcomes | H |
| I | [ASYNC-DARWIN-001](slices/ASYNC-DARWIN-001.md) | Exact arm64/x86_64 target admission and kqueue parity | E; Darwin compiler/link/ABI prerequisites |
| J | [STD-RUNTIME-001](slices/STD-RUNTIME-001.md) | Cross-layer integration, published evidence and removal of displaced bridges | H2; I for Darwin claims |

F/G/I may proceed independently after E with one writer per slice and coordinated
shared-owner changes. E owns the portable registration, association and retirement
core and the `IoStart`/`IoCompletion`/`IoTransferError` types (fake-driver tested); F/G/I supply only
their native backends. A0 may start as soon as this design lands, because it needs
no Era-3 production work. Each publishes a useful tested vertical; do not accumulate
one enormous runtime branch. H needs Windows/Linux parity before server claims.
Darwin remains unadmitted until its exact native receipts exist; Windows/Linux
delivery need not wait for unavailable Darwin hardware. A1/B still require
source-free proof of the foundation they introduce, not a final-stage promise.

## A0 is an implementation gate

A0 checks models into the normal repository test ownership and wires them into
the harness. Do not promote ignored review scripts into production proof by
renaming them. Its finite models must cover the final gate-based protocols,
not Claude's superseded KEYVER/tick/setCount variants.

1. Specify state domains, actors, linearization points, rights and reclamation
   assertions for task parking, operation settlement, native request cancel,
   event retirement, root publication, scope closure and signal cohorts.
2. Exhaust bounded schedules at capacities one and two, with explicit pauses
   at every unlock/publication/last-release edge. Introduce reduced-width
   task generations and full-modulus delayed hints. Native mutation keys must
   be retained, not assumed nonwrapping.
3. State liveness assumptions separately: OS scheduling fairness, terminating
   native calls and eventual external callbacks. Safety must hold without
   eventual completion; liveness claims cannot assume away the missing wake.
4. Add weak-memory litmus for atomic headers, release/acquire payload, queue
   publication/sleep and ring barriers. A sequentially consistent model alone
   does not establish ARM64 correctness.
5. Mutate one rule at a time and demonstrate a failing invariant: root freed
   before reading parent/result; issuing right omitted; late cancel reference;
   event reused before batch retirement; lost readiness after partial read;
   reset revoking a grant; relaxed sleeping handshake; early root-credit return.
6. Parser-check the accepted declaration sheet and examples; record normal
   diagnostics for features awaiting their scheduled compiler slice. Repair
   declaration mistakes here without inventing alternative semantics. Any
   material semantic counterexample changes the canonical owner and decision
   log before dependent implementation.

A0 exits only with executable commands, passing outputs, seed/schedule replay,
mutation failures, reviewed memory-order arguments and a table mapping every
invariant to its later native test. A model which explores ten small cases but
omits lifetime rights does not clear this gate. No production scheduler or OS
request implementation proceeds while a confirmed model counterexample remains.

## Follow-up review: required vertical regressions

The [self-review record](async-threading-machinery-review-notes.md#coordinator-self-review-after-claudes-final-pass)
records the remaining contradictions found and patched after Claude's last pass.
The normative owners now require one immutable settlement gate per request,
retained dispatch/queue rights, bounded event-home association, partial native
installation retirement, documented-or-unknown IO progress, explicit lexical
deadline control and authenticated scope/host relations. These are requirements
for A0 and the existing verticals, not a second architecture or new review gate.
Each affected slice names its regressions. A0's capability probe matrix must
identify an exact owner and blocker before dependent implementation starts;
no agent is expected to invent an intrinsic to bridge a missing language fact.

## Every implementation slice's definition of done

- Positive, negative and boundary corpus for its accepted syntax, effects,
  ownership and failure behavior. No unsupported accepted example is silently
  reclassified as a different API to make a test compile.
- Deterministic races at each transition, native success/error/cancel/Panic
  cleanup, and minimum/full/overflow capacity. Cancellation verifies actual
  storage retention, not just a returned status code.
- Source-present/source-free parity, hostile `.bki` facts, exact target ABI and
  no source fallback when the slice changes projected/compiler facts.
- Greenfield removal of displaced code, primitives, tests and documentation;
  primitive inventory shrinks as Std replaces expressible bridges. New machine
  primitives require an irreducible reason and hostile verifier evidence.
- Capsule import/size evidence for new generic Std code under SB15. Use thin
  generic shells over shared non-generic policy cores.
- Full tier-C independent review for affected surfaces, matching standard
  hashes and exact candidate identity, then the applicable S3 receipt and land.
  Reuse unchanged evidence; do not rerun the whole compiler suite during prose
  editing or present a docs receipt as runtime proof.

## Native qualification

Windows: true pending IOCP, completion-before-submit-return, immediate success
packet, documented no-packet failures, CancelIoEx races, zero-read error/EOF,
partial writes, datagram truncation/empty messages, handle churn, saturated
submission pool and shutdown with pending packets. Linux: epoll partial drain
without a new edge, descriptor reuse/current batch retirement, EINTR, error/HUP,
single-shot io_uring partial acceptance, both CQE orders, queued cancellation,
NODROP overflow flushing, blocked pump with responsive task timers, and ordered
write/flush. Darwin: kevent EV_CLEAR/EOF/error, user doorbells, event retirement,
clock conversion and native Thread behavior on each admitted architecture.

All platforms: fake-clock deadline/completion ties, settled shielded deadlines,
cross-lane notifications, retained NoSend/ThreadLocal cleanup, bounded signal
broadcast, overload rejection, unjoined result retention, fail-fast Spawn race,
all startup rollback steps and final handle/allocation counts. Test borrowed
and owned IO as separate lifetime routes through the same request core.

Native qualification runs in the harness and records exact OS/build, architecture,
compiler/runtime schema, provider/features, filesystem for file claims, and
test names. Windows x64 success does not certify Windows ARM64; Linux x64
Docker does not certify Darwin. Before adding support, add that target's lane
and receipt evidence. A watchdog is a test harness protection, never proof that
an arbitrary native call is cancellable. Nonterminating-foreign-work tests use
process isolation and verify retention before external termination.

## What remains deliberately private or unsupported

Private and replaceable after proof/measurement: ready queue implementation,
batch sizes, worker placement tie-break, slot-size classes and ring sizing above
the minimum. Fixed now: one consumer, producer quiescence, home-lane affinity,
no early backing release, explicit provider costs, task-local budget failure,
lossless loser ownership and signal grant semantics.

There is no safe detached task, forced thread kill, hidden general-purpose
reactor/pool, universal Future, unbounded scheduler allocation, hard real-time
deadline bound, migratory NoSend task, or guaranteed completion of arbitrary
foreign work. io_uring initially excludes multishot/link chains, SQPOLL,
IOPOLL and deferred taskrun; add an operation only with revised ticket/ref and
native progress evidence. No speculative framework is needed for these limits.

## Acceptance versus completion

The owner ratified the reconciled design as the common implementation contract
and explicitly authorized publication without further checks or reviewers.
The largest known paper-design gaps have explicit repairs
and tests assigned. It is not a proof that no gap will be found. When a model
or native test supplies a counterexample, fix the owning protocol and update
its evidence before continuing; do not weaken a verifier, guess a fallback,
or claim the original design was already qualified.

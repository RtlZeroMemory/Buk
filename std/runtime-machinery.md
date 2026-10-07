# Runtime machinery: accepted design

Accepted on 25 September 2026 under the owner's explicit delegation to verify,
repair and cement the async design, and amended on 7 October 2026 after the
GPT-6 Pro review and Astra's cross-check. This is the implementation contract,
not a claim that the mechanisms below already exist. The capability ledgers
remain the evidence owners. [AT1](../development/decision-log.md#2026-09-25-async-and-threading-machinery)
records acceptance and [AT2–AT8](../development/decision-log.md#2026-10-07-async-review-reconciliation)
the amendments:
- per-task continuation regions;
- `Runtime.Checkpoint` and the ready path;
- one-shot lock callbacks;
- child cancellation and the required adapters;
- `ChildSet[T,E]`;
- selection rotation.

[The async sprint plan](../roadmap/async-sprint-plan.md) orders delivery and its
gates.

This document owns internal task, waiter, operation, driver and retirement
protocols. [Async execution](../language/async-execution.md) owns language law;
[Runtime](runtime-async.md) owns public semantics and
[Foundation](foundation-api.md) the declaration inventory. Platform IO,
native Thread, temporal values and memory-model law keep their existing owners.
There is one implementation of each mechanism. Earlier proposal algorithms and
Claude's provisional repair sketches are review history, not alternate paths.

Examples use Rust highlighting as requested. Blocks marked *mechanism
pseudocode* are algorithms, not new Buk syntax. Buk examples describe the
accepted future surface; parser, semantic and native evidence are required in
the owning slices before export. A paper review cannot substitute for them.

## 1. What runs

A Buk function returns its semantic value. It does not return a Future. After
specialization, a Direct call is an ordinary native call; a genuinely
Suspending call uses one stackless continuation ABI. `await` identifies a
possible suspension and cancellation boundary. A Direct specialization erases
that boundary. There is no ambient scheduler in `Main`, no hidden allocator,
and no alternate async trait protocol.

Five objects have different jobs:

| Object | Owns | Ends when |
| --- | --- | --- |
| Frame | One invocation's locals, cleanup state and at most one child continuation, placed in its task's region in call order | Its result/control has moved out and dependent loans have drained |
| Task | A continuation region holding the root envelope and a linear chain of frames, plus its home lane, cancellation, timer and ready link | Work has exited; its result owner may retain the region longer |
| Operation | One movable split-phase consumer obligation and its stable request record | One terminal disposition and all producer/native rights have retired |
| Registration | A handle's event identity, direction waiters and native request accounting | Close, native retirement and copied-event retirement are complete |
| Scope | Bounded child admission and observation records | Every child and deferred event is consumed or discharged |

Normal calls do not spawn tasks. Spawn commits independent work to a lane and
returns a Child without invoking the child's user body inline. The host root,
children and services use the same task machinery. Operations are for real
split-phase capabilities, including an armed claim on an external waitable;
they are not a universal wrapper for ordinary functions.

`runtime.Local()` preserves the caller's execution context and native thread.
`runtime.Workers()` admits a crossing and chooses a home lane before starting.
Both keep that home for the task's entire life. Workers has no public placement
order. The placement metric and tie-break are private policy, chosen by
measurement in ASYNC-WORKERS-001 (candidates include live-task count,
ready-queue depth and sampled two-choice); the initial placeholder is fewest
live tasks with round-robin ties. Placement never relocates a started task.
Crossing checks captures, results, failure values and discharge providers.
Runtime task bodies, including Direct roots/children and cleanup on execution
lanes, obey the existing nonblocking ceiling. Direct does not erase Blocking;
unclassified foreign calls still require the explicit provider/pool boundary.
NoSend is not ThreadLocal; NoSuspend remains a separate prohibition even on one
lane. A task may create local NoSend/ThreadLocal values after crossing and keep
them across suspension on its fixed home.

## 2. Bounded storage and admission

The host allocates its complete Buk-owned backing from the explicit storage
destination before invoking the body. All multiplication, addition, alignment
and platform limit conversions are checked. Native stacks and kernel objects
are reported separately; a Buk noalloc promise does not mean the OS allocates
nothing internally.

| RuntimeConfig field | Contract |
| --- | --- |
| workers | Positive number of execution lanes; caller is lane zero |
| workerStackBytes | Explicit reserve for additional execution workers; target minimum checked |
| taskPools | One to `RuntimeConfig.MaxTaskPools` (8 on every target) task pools, each `TaskPool { Bytes, Count }`: Count continuation regions of Bytes bytes. Bytes strictly increase and are multiples of the target's region alignment; every Count is positive. One pool is the paved configuration |
| operationCapacity, operationBytes | Split-phase records, including terminal unobserved records; zero disables them |
| handleCapacity | Registrations, including closing and retired-but-not-reusable records |
| blockingWorkers, blockingStackBytes, blockingCapacity | Explicit pool and accepted queued/running/unobserved job limit; all counts zero disables it |
| fileProvider | Explicit Disabled, Blocking, WindowsOverlapped, or LinuxIoUring selection |
| uringTickets, uringStackBytes | Only LinuxIoUring: positive request-ticket limit and one dedicated submission-pump native stack; otherwise zero |

`queueCapacity` is removed. Each task has one intrusive ready link; state
permits at most one outstanding queue entry. There is no independent ready
allocation to fail. Timer nodes are embedded, one per task. Request cores live
in the active callee frame for paved calls or the operation record for movable
operations. Native command lists use those same nodes. A task has at most one
active paved wait, including the transient reservation and return work charged
to it; Select attaches to existing Operations. With `totalRegions` the sum of
every pool's Count, the signal cohort pool therefore has
`totalRegions + operationCapacity` entries (section 10), allocated once at host
startup. Every task, Direct roots included, owns one region, so that term covers
them. Scope/channel payload storage remains explicit at construction.

Startup is a transaction: allocate backing (every pool and its dense header
array), create wake/driver resources,
create configured execution/blocking/provider threads, wait for their startup
acknowledgments, then invoke the body. An error stops and joins every started
thread, closes every acquired handle, returns backing and discharges the
uninvoked body. `RuntimeStartError` distinguishes Allocation, Platform with
backend and native code, and Unsupported capability. No user callback runs on
a partly initialized host.

### Task regions and demand

Every admitted task (the host root, a child or a service, Direct work included)
owns one contiguous **continuation region** from one task pool, from admission
until reclamation. The typed **root envelope** sits at the region base. It
contains the task metadata, the capture environment, typed result/control
storage and, when needed, the root continuation. The root result can be much
larger than any local in the function; it participates in admission.

Nested suspending frames follow the root envelope in call order and are
released in reverse. A task's frames form one linear chain (section 3), so the
region is a bounded LIFO stack of continuation frames. A nested call or return
moves a bump offset on the home lane; it takes no pool operation and no
synchronization.

Specialization computes, on the final specialized call graph and for the exact
target layout, the largest simultaneously live chain in bytes, not the total
number of calls made over time. The graph includes generated suspending
adapters and exit-drain states.

```rust
// Mechanism pseudocode. Unit is the target's frame unit (its maximum fundamental
// alignment). RegionAlign is the alignment of every region base.
Charge(g)     = RoundUp(FrameBytes(g), Unit) + max(0, FrameAlign(g) - Unit)
ChainBytes(f) = max(0, max over suspending callees g of Charge(g) + ChainBytes(g))
TaskBytes(w)  = RoundUp(RootEnvelopeBytes(w), Unit) + ChainBytes(w)
// Direct callees contribute 0. A frame or root alignment above RegionAlign rejects.
```

The charge relies on three target preconditions, which the layout owner checks:
- Unit, every FrameAlign and RegionAlign are powers of two;
- RegionAlign is at least Unit;
- the first frame starts at a Unit-aligned offset, because the root envelope is
  rounded up to Unit.

At run time, a push places frame g at `AlignUp(top, FrameAlign(g))` and
advances `top` past it by `RoundUp(FrameBytes(g), Unit)`; a pop restores the
exact earlier `top`. Every `top` is therefore Unit-aligned, so a push pads by
at most `FrameAlign(g) - Unit`. The charge bounds that padding, and an admitted
chain always fits. All size, alignment and offset arithmetic is checked, and
overflow rejects the work.

Each region has a **logical end** distinct from its **physical end**:
- the logical end is the base plus TaskBytes for finite demand, or the base plus
  the explicit budget;
- the physical end is the base plus the pool's `Bytes`.

Every runtime check uses the logical end, so pool rounding never becomes extra
budget. A 3 KiB budget placed in a 4 KiB region still stops at 3 KiB.

An acyclic closed call graph gets a finite TaskBytes; sealed dispatch uses the
maximum over all targets. A suspending cycle or an open dynamic target set has
Unbounded demand, with a diagnostic witness, and needs an explicit byte budget:
`SpawnBudgeted(bytes:, work)`, `StartBudgeted(bytes:, service)` or the host's
`rootBytes:`. The budget includes the root envelope.

A budget is rejected before invocation or admission commitment when it is zero,
larger than the largest pool region, smaller than a known finite TaskBytes, or
smaller than the root envelope (even when the rest of the graph is Unbounded):
- for Spawn and Start, with `Capacity { Limit: TaskBytes }`, returning the Work;
- for the host root, with `RuntimeCapacityError.TaskTooLarge` when the budget
  exceeds every pool, and `RootBudget` otherwise.

Admission atomically reserves the scope or supervisor slot, if any, and one
region from the smallest pool whose `Bytes` covers the logical size. It checks
that the root envelope fits before admission commitment, so a committed entry
never lacks root storage. There is no fallback to a larger pool: each pool's
Count stays the predictable capacity for its size. Smallest fit is an admission
policy, not a soundness requirement, and one pool is the paved configuration.

A task admitted with finite demand cannot exhaust storage in nested calls.
Pushes of statically admitted frames need no runtime check when the
authenticated summary proves the chain. Dynamically dispatched frames and
budgeted tasks check against the logical end.

A budgeted task exits with `FrameBudget` when a push would pass its logical end,
or when a dynamically dispatched frame needs an alignment above RegionAlign. It
drains and cleans up, and does not cancel unrelated work. The failing push
happens at a call site of an already-admitted frame. That frame's pre-reserved
exit state disposes of staged Take arguments and begins the drain, so reporting
exhaustion needs no new frame. For the host root, admission failure and overrun
become `RuntimeRunError.Capacity`:

| `RuntimeCapacityError` | Meaning |
| --- | --- |
| `RegionsExhausted` | The smallest pool that fits the root has no free region |
| `TaskTooLarge` | The root's TaskBytes or explicit budget exceeds every configured pool |
| `RootBudget` | The explicit root budget is invalid (zero, below a known TaskBytes or below the root envelope), or a budgeted root ran past its logical end |

**Reclamation.** A region returns to its pool only when all of these hold:
1. the task's work has exited;
2. every exit-drain obligation of its frames has settled: no operation, loan,
   native request or containment record still refers to region storage;
3. the root envelope's result or control has been transferred to its observer or
   disposed (Join, deferred home-lane disposal including a late Defer, a ChildSet
   transfer, or host return);
4. no ready, disposal, timer, command or association list still links region
   storage;
5. its permanent header generation has advanced, so every earlier copied key is
   a harmless hint.

Within a live task, the bump offset rewinds past a frame only after that frame's
exit-drain has settled; the frame is then the region's suffix. Regions in use
never exceed a pool's Count. A terminal producer cannot return a region while a
Child still owns its result.

A terminal Child whose result has not been observed retains its whole region,
so regions are not universally smaller than per-frame slots. Workloads that keep
many completed children unjoined pay one region each, which ChildSet avoids
(section 8). The implementing sprints measure retained completions and stranded
pool capacity; no memory superiority is claimed here.

Source-free summaries and generic instantiation use the same computation; no
second `.bki` estimate is allowed. An adapter sharing an existing frame adds no
bytes beyond its charge. Compute on the final specialized call graph, not merely
the source calls. A bounded explicit budget reserves the stated budget; an
omitted budget reserves TaskBytes. There is no silent overcommit.

The host's taken body has already transferred to Run at its call boundary.
Root admission rejection discharges that uninvoked body through bodyDischarge;
it does not return a closure through RuntimeRunError. Spawn/Start instead return
Work in their declared rejection variants. Native resource startup and root
admission must both succeed before body invocation.

Admission failures return every unstarted owned input: closure, IoBuffer,
native handle candidate or payload. Operation-record size and blocking-job
capacity are checked before foreign handoff. No completion, cancellation,
containment transfer or wakeup requires new capacity after commitment.
Nonconsuming BeginReceive/BeginNext and ExternalCompletion.Create report
OperationStartError on disabled/full/oversized admission, without changing
the source waitable. A consuming IO start instead returns its original buffer
in typed rejection data. A paved wait uses its already-admitted frame core and
does not secretly allocate a split-phase record.

## 3. Worker trampoline and completion

Only a task's home worker invokes its resume functions. One resume activation
is on the native stack at a time; calls and returns are worker-loop steps.

```rust
// Mechanism pseudocode.
WorkerTurn(task):
    frame = task.leaf
    loop:
        match frame.Resume(context):
            Call(child):                    // child placed at the region's bump offset
                task.leaf = child
                frame = child
            Complete:
                if frame.isTaskRoot:
                    CompleteTask(task)
                    return
                parent = frame.parent       // copy before releasing frame
                MoveOutcome(frame, parent)
                PopFrame(task, frame)       // exit-drain settled; restore the exact earlier offset
                task.leaf = parent
                frame = parent
            Parked: return CommitPark(task)
            Yielded: return Requeue(task)
```

CompleteTask removes the task timer, proves its containment list empty and all
exiting-frame obligations settled, and makes the permanent scheduling header
terminal. It then publishes through its result owner. The region stays reserved
until the reclamation conditions of section 2 hold, because the root envelope
inside it still holds the result. It never treats root completion as
nested-frame release. Nested completion copies the parent before releasing the
child.

Scope mode and outcome ownership are claimed under the scope gate. If the
child remains joinable, the root envelope is transferred to the child record;
publishing makes it available to Join/Defer. The producer subsequently touches
neither root nor scope; only copied notification keys may be used. If deferred,
the completing home lane claims disposal, releases the scope gate, discharges
T there, then publishes E/status under the scope gate and releases the region.
A racing late Defer claims the already-published result under that gate and
schedules the same home-lane disposal path. It links the root envelope, which
carries an embedded disposal link, into the child's home-lane disposal queue,
and rings that lane's doorbell. That queue is the one host containment uses
(section 6), so no allocation or live task is needed. No user discharge runs under a
metadata gate. The scope record remains pinned until this path finishes.

Every possible suspension point charges a cooperative turn budget before
attempting the operation. Once exhausted, the next such point yields to the
ready tail before committing anything.

**Ready path.** A possible suspension point observes unmasked cancellation
before it attempts its operation, except where a more specific rule applies:
a committed entry (Shield, WithDeadline, and a committed child or service
body) is entered before its first cancellable boundary (section 16), and an
exit-drain park never observes cancellation as a fresh exit (section 7). With
no cancellation to observe and budget left, the point continues in the same
turn when the operation completes on that first attempt through a successful
terminal observation or claim. It does not park,
enqueue its task or allocate. A claim or grant that the attempt commits is
delivered even if a cancellation request arrives during the attempt; that
request is observed at the next possible suspension point, as for a committed
Mutex grant (section 9). A readiness hint alone is not a completion.

Direct loops cooperate only through an explicit `Runtime.Checkpoint` or
`Yield`:
- **Checkpoint** settles the task's due lexical deadline sources, observes
  unmasked cancellation and charges the shared budget once. It yields to the
  ready tail only when the private fairness policy decides (initially, when the
  budget is exhausted). After a yield it rechecks deadlines and cancellation
  before returning, and a task that keeps calling it yields at least once per
  budget period.
- **Yield** always yields.

Both are `suspends always`, so a caller becomes Suspending and NoSuspend values
cannot be live across them. Shield masks cancellation observation only; the
budget and yielding still apply.

Drivers and due timers are serviced between bounded batches of tasks. Batch
sizes and the initial budget of 128 are private named policy constants, not a
millisecond latency guarantee.

## 4. Parking, queues and publication order

Permanent region headers exist for the entire host allocation: one per region,
in a dense per-pool array separate from region payload, so initializing them
touches no payload page. A task notification key contains pool, region index
and generation. Notify uses one atomic transition that checks generation and
live phase. It never follows a pointer from an unchecked header.

| Phase | Notify action | Worker action |
| --- | --- | --- |
| Running | Set Notified | Before parking, observe notification and retry/requeue |
| Parked | Change to Queued; winning notifier enqueues once | Dequeue changes Queued to Running |
| Queued | Coalesce | Exactly one queue consumer owns this entry |
| Terminal/free | Ignore | No resume is possible |

Prepare-to-wait clears the old hint while Running, installs the waiter under
the waitable/operation gate, then checks the durable predicate. Publication
updates the predicate before issuing Notify. CommitPark atomically changes
Running-without-Notified to Parked. If a notifier won earlier, the worker
rechecks instead. If it wins later, it owns the enqueue. A hint never means
that the operation has completed; each resume checks its predicate again.

The baseline ready queue is an intrusive MPSC list protected by a lane
LeafLock. Push and pop each change a fixed number of links. This deliberately
avoids a second lock-free reclamation proof. A producer that won Queued retains
its enqueue right until the link has been published; that right prevents region
reuse. Only after winning that transition may the notifier read the root's
home lane or ready-link payload. Reading home before the CAS can observe an
old incarnation and enqueue a reused region onto the wrong worker. A Running
notification sets the atomic hint without reading task payload. The consumer
cannot retire a queued entry behind the producer. Release
unlock / acquire lock publishes links. Task-header CAS is acquire-release;
failed tests need acquire only when consuming published facts.

The sleeping worker sets `sleeping = true` with sequential consistency, then
rechecks queue, driver commands, the disposal queue and due timers. Every
recheck of a producer list takes that list's LeafLock. There is no alternate
fence-plus-relaxed-peek protocol. A relaxed peek can reintroduce the store-buffering failure on x86
and ARM64. The late-Defer disposal queue and doorbell use this same
handshake. Producers publish work before
SC-testing `sleeping` and signal the lane's coalescing native doorbell when
true. The worker clears sleeping after return. A native notification pending
before sleep must make the wait return. IOCP posted control packets, eventfd
and EVFILT_USER provide the respective doorbells. EINTR is retried after a
work/time recheck. Fatal driver errors enter controlled host shutdown if safe
drain remains possible; lost kernel ownership information is fatal, never
invented successful completion. Model the store-buffering interleaving that
would fail with two independent relaxed sleeping/queue observations.

Generation wrap is permitted **only for harmless Notify hints**. A complete
wrap may spuriously wake a new task; its predicate recheck is sufficient. A
raw key cannot authorize cancellation, value access, unlink, close or native
event mutation. Those require a retained owner, a gate-protected stable record
or the event retirement protocol; `Child.Cancel` (section 8) acts through the
Child's retained record for the same reason. No counter width is a
memory-safety proof.

## 5. Metadata gates and memory model

LeafLock is one authenticated internal primitive, implemented with an SRW
exclusive lock on Windows and a normal nonrecursive pthread mutex on POSIX.
Its backing is initialized once and destroyed only after all possible users
are gone. It may spin briefly or park on OS scheduling; it never waits for
application-controlled progress. This narrow runtime-bookkeeping exception
does not reclassify public Std.Sync locks, arbitrary syscalls or fallback
atomics as nonblocking.

Verifier rules: no nested LeafLock; no user callback, discharge, syscall, await,
allocation, failure/Panic exit, or unbounded traversal while held. Critical
regions have a static small bound (one record or a fixed-size batch). Copy
keys/ownership work under the gate, unlock, then notify or discharge. Pool
reservation is done before taking an object gate, and unused pool storage is
returned after releasing it. Callers retain lifetime rights through unlock.
Gate contention is not wait-free and carries no wall-clock upper bound. Async
Sprint 2 ([ASYNC-FRAMES-001](../roadmap/slices/ASYNC-FRAMES-001.md)) creates
LeafLock, its primitive-inventory entry and this region verifier.

Operation and registration multi-field transitions use these gates. Task
scheduling still uses the atomic header. Native ring acquire/release barriers
obey the OS ABI, not the metadata lock. Protected payload publication uses
release unlock and acquire lock; an atomic predicate read cannot by itself
authorize a non-atomic payload read without the corresponding acquire and
lifetime right. Any lock-free optimization must pass the same executable model,
weak-memory and native gates before replacing the one owner.

## 6. Operation settlement and foreign lifetime

Each operation has one consumer authority, a captured terminal disposition
policy, a request core, one waiter key, and one immutable settlement gate. Consumer
mode is Owned, TaskContained, HostContained or Disposing. Producer rights are
explicit finite obligations, not arbitrary refcount increments. Admission
reserves every right the selected provider can use, including dispatcher/queue
rights. Rights can be transferred or retired; they cannot be created after
terminality. A request linked on a native command or disposal list is not free
merely because its native IO has finished.

Keep three facts separate: result/control published, all producer/native rights
retired, consumer disposition completed. Terminal means the first two. Reuse
requires all three and removal of every waiter/list/native link. Producer
quiescence means no later read or write of the record, buffer, OVERLAPPED,
callback environment or result storage, not merely that an answer is known.

```rust
// Mechanism pseudocode: settlementGate has retained stable backing.
ChangeRecord(owned_right, change):
    lock(record.settlementGate)
    change(record)                 // fixed metadata steps, no user code
    terminal = record.ready && record.producerRights == 0
    action = DecideOnce(record, terminal) // consumer or disposal right
    key = record.waiterKey          // copied before last publication/release
    unlock(record.settlementGate)
    Notify(key)                    // key-only; never reads record again
    PerformOwnedAction(action)     // only if this transition retained its right
```

DecideOnce grants a single consuming or disposing right. A terminal record in
HostContained mode is put on its owner's preallocated disposal queue; in
TaskContained mode its owner task is notified. Even a fast terminal Abandon
uses that owner path if discharge has affinity. Result disposal is never
silently relocated to a foreign callback thread. The final gate unlock happens
before the slot is returned to the pool. A selected consumer may reclaim only
after it owns disposition and no producer can still touch the gate.

Publish may precede final producer release. Both transitions evaluate the same
terminal predicate and notification rule. Retargeting, publication, last
release, cancellation and Abandon use the same settlement gate; no key-version
counter or two-lock reconciliation is required. The record cannot become
terminal and then gain a late cancel or dispatch reference.

Three kinds share this lifetime core:

| Kind | Commitment | Selection loser |
| --- | --- | --- |
| Completion | Native/provider work may already have consumed bytes or inputs; publishes T once | Retain result or request cancellation and drain |
| Claim | Readiness offers a chance to consume; value moves only on successful TryClaim | Return the live unclaimed Operation |
| Grant | FIFO reservation of a fungible resource or broadcast grant | Return live Operation if not granted, otherwise retain grant/result |

Channel receive and scope-event receive are claim-kind. Semaphore acquisition
and ManualResetSignal wait are grant-kind. Windows accept/write/datagram/file
operations are completion-kind; readiness socket reads are claim-kind. A stale
readiness hint is normal and TryClaim may fail without consuming anything.

**Choose one gate at construction and retain its owner until final retirement.**
A source-bound request uses its channel/semaphore/signal/scope/registration gate
for all shared request fields: source links, grant/result, waiter key, consumer
mode, cancellation, rights and disposition. This remains its gate after unlink.
A completion request bound to an IO registration also uses that registration's
gate. Only independent records, such as ExternalCompletion, use an embedded
record gate. Generic settlement uses this immutable gate identity; it never
takes a source gate and then a second record gate.

Transport queues have a separate, narrower owner: their gate protects their
list links only. A pre-reserved queue right keeps each linked core live. Pop
transfers that right to the dispatcher, which unlocks before changing request
state under the settlement gate. Request cancellation marks a durable flag;
it does not unlink a foreign queue behind its owner. Requeue transfers an
existing live right. Registering a new producer after all rights retired is
forbidden. No payload/discharge runs while either gate is held.

The source-bound transitions are:

| Action under the settlement/source gate | Result and retained ownership |
| --- | --- |
| Grant a permit | Unlink FIFO head, publish its owned permit, retire the source grant right, copy key |
| Set a signal | Mark/detach its cohort once; every member observes that retained cohort's grant; no per-waiter grant loop under the gate |
| Attach/retarget consumer | Replace waiter key, then recheck the durable predicate before parking |
| Classify an unclaimed Select loser | Detach only the selector key; retain the Operation, its source membership, FIFO position and owned inputs unchanged |
| Cancel/abandon an uncommitted request | Withdraw source membership, retire its source right, settle returnable inputs or transfer their disposition; queued/native rights still have to drain |
| Consume a committed grant/result | Move it once to the consumer, or claim an outside-gate disposal action on its legal lane |

A granted unit is published by that grant transition; there is no later
half-delivered unit. Signal membership's source right is withdrawn under the
signal gate when a consumer settles it; Set itself never loops over all rights
under the gate. Readiness is not terminality: no result or grant permits reuse
while any native/issuing/dispatcher right remains. Giving a permit back can
grant at most one successor under the source gate, then notify outside it.
Owned IO input still needs a disposition even when no byte was claimed.

A publisher may already have copied the old key when retargeting occurs.
That stale Notify is a harmless hint. The new consumer's gate-protected
predicate recheck supplies the missing wake; retargeting does not retract a
copied hint. A source never uses a key to mutate consumer-owned state.

A successful channel/event claim transfers an already-formed value under its
source gate using compiler-verified bounded metadata/value moves, with no
user conversion or cleanup. Large payloads remain in their explicitly owned
stable slot and transfer a disposition right; their copying happens outside
the gate before source storage is reused. A readiness IO claim reserves its
single consuming action under the registration gate, retains backing and an
issuing right, unlocks for the syscall, then settles under that same gate.
Cancellation cannot publish an unclaimed buffer while that syscall is using it.

Movable Operations own their byte backing. `BeginRead(take buffer)` has a start
result owning either the operation or the rejected original buffer. The shared
declaration shapes are Foundation's `IoStart[R]` and `IoCompletion[R]`. Each
provider slice declares its concrete byte Begin* entries with them. Starts
that consume no buffer (accept, connect) report `OperationStartError`. Terminal T
always returns that buffer plus Result/status, including native cancellation,
zero-byte reads, truncation and partial completion. An owned-backing producer
may not fabricate a bufferless Cancelled/Panicked control outcome. Provider
wrappers capture errors into T before retiring. Completion-only control outcomes
are available only where T carries no returnable backing, with a verified
disposition for other owned input. `await op` propagates cancellation/Panic
control without fabricating T; CancelAndDrain observes CancellationOutcome.

Byte-count completions use `IoCompletion[Result[usize, IoTransferError[E]]]`.
Success reports an exact valid prefix within the offered length. On failure,
`Progress = Some(n)` reports the exact documented transferred prefix; None
means it is unknown, not zero and not a retry guarantee. A pre-handoff rejection
or cancellation that proves no native action occurred has known zero progress
(the rejected IoStart itself carries no IoTransferError).
This preserves [Reader/Writer failure law](platform-io.md): errors may follow
observable progress. Paved adapters may propagate the domain error without
inventing a count or rolling back IO.

IoBuffer's exposed extent contains initialized bytes. Register initializes its
allocated byte extent; implementations may optimize only with equivalent
definite-initialization proof. IO owns exclusive access until drain. Returning
the buffer on an error makes its memory safe to recover, but only documented
progress identifies newly received data; old contents are not a successful
read. Datagram results carry separate truncation and optional peer/wire-length
facts instead of treating a byte-count Result as a complete message contract.
The provider slice must declare that domain result before exporting it and
qualify each valid output field/status; this is a domain API obligation, not an
OS-dependent ownership choice left to implementation.

Borrowed buffers belong only in paved suspending calls. Their request core
lives in a stable callee frame, not inside a movable Operation. Compiler loan
proof retains that frame and its caller backing through native drain on every
exit. Registered IoBuffer is a stable-backing contract, not an assertion of
OS page pinning or io_uring fixed-buffer registration. Raw stack/frame spans
without this retained-backing proof remain rejected.

ExternalCompleter is paired at construction with one operation. Inline
callback, callback-before-submit-return and delayed callback use the same
rights. The issuer owns a right until its last access after return; a callback
owns its own right. Registration failure before handoff returns ownership;
duplicate completion is misuse, detected before corrupting an owner. A callback
which never terminates keeps backing retained indefinitely. Cancellation alone
cannot manufacture its quiescence.

### Cancellation rights

Every cancellable native request reserves an original right, an issuing right
if submission can race completion, and a control right before exposure. The
control state is Reserved, Claimed, or Retired. Under the settlement gate, Cancel
sets the first reason and claims Reserved only if the original result has not
published. Original publication retires an unclaimed Reserved control right.
If already Claimed, the controller retires it after its documented terminal
event/API return. Repeated Cancel adds neither commands nor rights.

On Windows the control right covers CancelIoEx's return; the original packet
right still covers the later original IOCP event. On io_uring it covers the
cancel SQE's own CQE, including not-found. An original completion cannot release
storage merely because cancellation returned success. Cancel while submission
is queued or still issuing is remembered; the submitting path serializes the handoff
before allowing one native cancellation. No syscall runs while the gate is held.

## 7. Cancellation, exit drain and shutdown

The first cancellation reason wins. Catch/attempt do not intercept cancellation;
Panic follows controlled safe cleanup; Trap ends the fatal domain. A request
does not undo committed IO, a dequeued message, a grant or a started blocking
call. Ownership is settled from the actual winner of that operation's
linearization point. When unhandled cancellation reaches the host root,
Requested, ParentFailed and DeadlineElapsed become RuntimeRunError.Cancelled
after drain; FrameBudget uses the already-declared Capacity mapping. The host
must not turn cancellation into successful R or lose its reason.

Compiler exit-drain and containment servicing do not observe the same pending
cancellation again as a fresh early exit. They keep requesting producer
cancellation and waiting for real quiescence; an elapsed timer cannot skip this
state. This is an internal cleanup rule, not a user-visible success result.

Each task holds an intrusive containment list. Abandon is Direct/infallible:
it transfers the request, backing, policy and loans to that list, never releases
them. The compiler inserts an exit-drain state before any loan target can be
cleaned, moved, reset, rewound or accessed incompatibly. The frame parks until
the relevant operations are terminal; only then does it run ordinary Direct
cleanup, and only then may the task's bump offset rewind past the frame.
Checks apply to intervening accesses as well as to final cleanup. Direct code
that would need to suspend to preserve a caller-local loan is rejected.

Independent owned backing may transfer to host containment if its allocator,
provider and payload crossing/affinity facts permit. Otherwise the original
task/frame is retained. Host containment is serviced throughout host operation,
not only at shutdown, on the recorded disposal lane. Cross-lane transfer never
turns NoSend or ThreadLocal into Send.

Shield commits to invoking its one-shot action, defers task cancellation
observation while its action is active, and does not clear the request. An elapsed outer deadline is
latched/settled while shielded so it cannot wake repeatedly. If cancellation is
pending when the outermost shield action exits, the shield's captured result/error discharge
owns its outcome before propagating cancellation. Inner explicit timeouts can
still return DeadlineElapsed data. Critical draining code must not accidentally
re-enter a settled cancellation timer.

Shutdown closes admission, requests cancellation of tasks/services/queued
blocking jobs, continues drivers/timers/disposal and drains every accepted
native obligation, joins threads, retires registrations, then frees backing.
An uninterruptible blocking call or foreign callback can prevent completion
forever. No deadline, shutdown flag or force-close shortcut grants permission
to free memory still owned by the kernel/foreign code. Applications needing
hard termination use a process boundary.

## 8. Scopes and services

Scope capacity means live child slots. Spawn reserves one scope slot and one
continuation region (section 2), which holds the child's result envelope,
before consuming work. Capacity returns Work and Slots/Regions/TaskBytes;
Closed returns Work without invoking it. Each child result T has its own discharge provider; E is shared by that
scope. Heterogeneous T does not require a public erased value or union.

**A committed child or service body is always invoked**, on its home lane,
even when cancellation is requested before its first turn: fail-fast, parent
cancellation or shutdown. Cancellation is then observed at the body's first
suspension point, and Direct work runs to completion. The captures therefore
always leave through ordinary body cleanup. This is the same commitment rule
as Shield. Spawn and Start need no uninvoked-Work discharge, unlike
BlockingExecutor.Run, whose queued jobs may legitimately never start. A body
that must do nothing when it is already cancelled begins with
`await runtime.Checkpoint()`.

The scope gate serializes admission, completion publication, Join/Defer mode
selection, failure closure and event consumption. Join consumes the child's
result and frees its slot. Defer transfers observation to the scope; successful
T is discharged on its legal lane, and a typed E/status event is queued.
Next/TryNext/BeginNext consume deferred events in completion-publication order
and free their slots. Join does not also emit an Observed event. Slot indices
are reusable positions, not permanent task identities. `Child.Index()` reports
the child's current slot index. It is valid until Join or DeferToScope, and
it equals the Index of that child's deferred event. Each delivered event is
complete ownership data; an old index gives no authority over a later child.

Finish closes spawning, waits for children, and returns only remaining
undelivered events, preserving queue order. Events already delivered by Next
and outcomes already delivered by Join are not duplicated. Storage holds at
most capacity live/unobserved records; no unbounded historical event log.
Next waits only while at least one **deferred** child has not yet delivered
its event. It returns None when no deferred event is pending or undelivered,
even if joinable children are still live. A joinable child publishes no event
unless its Child handle is later deferred, and waiting for handles owned by
the Next caller would be a self-deadlock. A later DeferToScope makes the next
Next call able to return that child's event. Next does not close a reusable
scope by itself.

Scope's allocated control/record storage is stable; it is not the movable
Scope handle's address. Child retains its authenticated observation record and
scope-backing relation, not a whole-scope exclusive Change loan. Spawn and
Defer may coexist with those retained child relations. There is at most one
event consumer (Next or BeginNext); BeginNext reports DirectionBusy before
commitment for a second one. Its retained event-consumer partition does not
exclude admission or child completion. These are ordinary projected access and
retained-backing facts, not permission to bypass borrow checking. Finish/Abandon
cannot consume the Scope while live Child handles or an event consumer retain
it; those handles must first Join/Defer or settle/transfer their operations.
Normal reverse cleanup defers children before scope cleanup. ScopeOutcome
owns the undelivered-event backing until iteration/discharge finishes; Finish
must not return an iterator into freed scope storage.

FailFast closes admission under the gate at the first triggering child
outcome, in the same gate transition that publishes that outcome (to its
joinable record or as a queued event). Failed, Panicked and Cancelled outcomes
trigger it, except a Cancelled outcome whose reason came from a `Child.Cancel`
request that won the child's cancellation cell: the owner chose that
cancellation, so it is reported like any other outcome but closes nothing. Only after the triggering transition does
the walk make sibling cancellation observable, so no induced cancellation
outcome can be observed before the triggering outcome. The scope's stable
record array is then walked outside the gate in fixed batches.

Every initialized record has an atomic hint key field and the child's
**cancellation cell**. Each task has exactly one such cell: a Scope or ChildSet
child's cell is its record's atomic request field, and a root or a service has
its own. Every source of cancellation for the task performs one first-wins
compare-exchange from None on that cell (section 7):
- the fail-fast walk, with `ParentFailed`;
- `Child.Cancel`, with `Requested` and its origin;
- parent or shutdown propagation, with its reason;
- the expiry of the task's inherited or lexical deadline, with
  `DeadlineElapsed` (section 16).

A later request never overwrites the first, and the task observes the reason
its cell holds. The walker performs the exchange without a racy state test,
copies the record's key and notifies.
Closed forbids slot reuse until this walk finishes.
The walker retains the scope. Completion/admission/Join do not invalidate its
records. A terminal record receiving cancellation is harmless. CollectAll
continues other children. Both retain secondary errors; neither drops them.

Supervisor uses the same admission, task and containment machinery. Each
service has its concrete E and captured `Discharge[ServiceEvent[E]]`; there is
no universal boxed error. Start returns Started or unstarted Work on Capacity/
Closed; StartBudgeted takes a byte budget, and StartRequired is the required
adapter below. Stop consumes one handle, cancels and drains, then returns its
typed outcome. Unobserved secondary service outcomes go to the explicitly
selected policy. Supervisor finish drains all services; no automatic restart or
detach.

### Child cancellation and required adapters

`Child.Cancel(change self)` is request-only, Direct, infallible and idempotent.
It acts through the Child's retained observation record, never through the
reusable index or a notification key. Under that authority it performs the
record's first-wins compare-exchange with reason `Requested` and the
`Child.Cancel` origin, copies the hint key and notifies outside every gate,
exactly like one step of the fail-fast walk. A request that already holds the
record keeps its reason and origin. The child observes the request at its next
suspension point, and Direct work runs to completion. The Child must still be
joined or deferred, and a child that finished first still reports its actual
outcome. Under FailFast, a Cancelled outcome caused by `Child.Cancel` does not
close the scope (above).

The public outcome is `Cancelled(Requested)` in every case; the origin is
private record state that only the FailFast decision reads.

Four required adapters call their primitive:
- `Scope.SpawnRequired`;
- `ChildSet.SpawnRequired`;
- `Supervisor.StartRequired`;
- `BlockingExecutor.RunRequired`.

On Capacity, Closed or Disabled, an adapter registers the returned Work with
`use` and lets its ordinary verified cleanup run on the caller's lane. The Work
is never invoked or retried. The adapter then fails with
`SpawnRejected { Capacity(SpawnLimit), Closed }` or
`SubmitRejected { Capacity, Disabled }`. It captures no policy for rejected
Work. The `using` providers for the child result, or for the blocking work and
result, are selected where the Work is an argument, exactly as for the
primitive, so the per-value default selection is unchanged. A caller who needs
a different disposition uses the primitive and keeps the returned Work.

The adapters and ChildSet are ordinary generic Std code. A generic body cannot
prove Send for an unbound type parameter (BF-G1C2, SEM297), so each declaration
states the Send bound that the owner's BF-G1C2 ruling adds (`requires T: Send`),
on the outcome types it spawns with: Scope's E and ChildSet's T and E at the
type, and the adapter's own T, R or E at the function. Satisfaction is checked
from the signature at the user's call. The bound is delivered by
[GENERIC-SEND-BOUND-001](../roadmap/slices/GENERIC-SEND-BOUND-001.md); no
adapter gets a trusted role or intrinsic to bypass it.

`Child.JoinValue(take self): T fails E | ChildCancelled` maps each outcome:
- Completed(t) returns t;
- Failed(e) becomes `fail e`;
- Cancelled(reason) becomes `fail ChildCancelled { Reason: reason }`;
- Panicked(report) becomes `report.Resume()`: a Panic in the caller that keeps
  the original report.

A child's Cancelled outcome is data about another task, so adapting it leaves
the caller's own cancellation untouched, and Panic never becomes typed failure.

**Failure precedence.** An adapter propagates the first failure it observes.
In a FailFast scope that can be a consequence of an earlier trigger:
`ChildCancelled { Reason: ParentFailed }` from a cancelled sibling, or
`SpawnRejected.Closed` from a Spawn that raced the closure. The trigger's own
failure then reaches its Child handle or the scope's event policy and is never
lost, but it is not the propagated error.

Code that must report the primary failure stops admitting on Closed and
collects the owned outcomes before choosing: it joins each handle, defers them
and reads Finish's events, or uses ChildSet. MoveOnly errors cannot be shared,
so no API derives the primary failure from completion order alone.

### ChildSet: typed outcomes in completion order

`ChildSet[T,E]` is the homogeneous companion of Scope. It shares Scope's
non-generic admission, record, gate, fail-fast walk and containment core; only
its typed outcome storage and delivery differ (SB15). Its children have no
handles. `Next`, `TryNext` and `BeginNext` deliver every child's typed outcome
in completion-publication order. Create allocates the records and `capacity`
outcome slots of `ChildOutcome[T,E]` from its storage destination. Capacity
bounds live, transferring and undelivered children together.

**Transfer before publication.** A completing child's home lane takes four
steps:
1. Under the set gate, it claims its record's unique Transferring state and
   retains the set backing and its own region.
2. Outside the gate, it moves the initialized outcome from its root envelope
   into the record's preallocated slot. Unbounded or large-payload copying never
   happens under a gate (section 6).
3. It retires every root-dependent obligation and releases its region. A
   `func take` invocation cannot return a view of its consumed environment
   ([callables](../language/callables.md)), and ordinary result law forbids T
   and E from borrowing the child's frames. The admission plan carries the
   relation facts that show this independence. Work whose facts are missing or
   malformed is rejected at CodegenReady or projection (section 17); there is
   no fallback that retains the region until delivery.
4. Under the set gate, it enqueues the completed slot. For the first triggering
   outcome under FailFast, it closes admission in that same transition. If the
   set is in containment mode (below), it instead links the slot into
   containment's preallocated disposal queue through the slot's embedded link
   and copies that queue's doorbell key. After unlocking it uses only copied
   keys.

A Transferring record counts against capacity and keeps `Next` from returning
None. `Next` returns None only when no record is live, transferring or
undelivered. Finish waits for every Transferring record. Abandon is Direct and
never waits. In one set-gate transition it closes admission, switches the set
into containment mode and takes its undelivered outcomes; it then requests
cancellation of every live child through the walk. A live or Transferring
record finishes its own steps, and its step 4 reads the mode under the same
gate, so the outcome reaches containment's disposal queue rather than a
departed consumer. Containment, on the set owner's lane, disposes of each
outcome once through `outcomeDischarge` and releases the set backing after the
last record retires. Neither Finish nor Abandon steals a Transferring record's
disposition.

There is one event consumer (`Next` or `BeginNext`) at a time, exactly as for
Scope:
- `BeginNext` coexists with Spawn and with child completion;
- a second consumer reports DirectionBusy before commitment;
- Finish and Abandon cannot consume a set that a live consumer operation
  retains.

`Cancel(change self)` closes admission and requests cancellation of every live
child through the fixed-batch walk. `Finish` returns an owned collection of the
undelivered outcomes. `outcomeDischarge` disposes only of outcomes abandoned at
cleanup, on the set owner's lane.

Outcome types must prove Send, as for Scope children (SEM297); ChildSet states
it as `requires T: Send, E: Send`. A Send result does not make its provider or
allocator transferable, and a Direct, noalloc Discharge is not thereby
nonblocking.

## 9. Synchronization and channels

Std.Sync is Direct Blocking OS synchronization. Std.Runtime waits park tasks.
They share low-level audited primitives where appropriate but never switch
family according to ambient context. Runtime waiters are intrusive and FIFO;
OS mutex fairness is unspecified.

Mutex's gate protects held/poison state and a FIFO waiter list. Release hands
ownership to the oldest eligible waiter under that gate (the grant), then
notifies outside it. WithLock's action is a one-shot `func take` callback, which
the callee registers for ordinary cleanup at entry.

Cancellation, and for WithLockUntil the deadline, is observed only before the
grant commits. The waiter is then unlinked under the gate, the uninvoked
action's verified cleanup runs on the waiter's lane outside every gate, and
cancellation propagates or DeadlineElapsed returns.

Once the grant of a healthy mutex commits, the action is invoked exactly once
on the waiter's home lane. WithLock returns its R or propagates its E without
observing cancellation again; a pending request is observed at the caller's
next suspension point. Acquisition is never made non-cancellable implicitly: a
Direct callback need not terminate, and Shield already expresses a stronger
commitment.

Poison law is the same as for [Std.Sync](synchronization.md). A grant of a
poisoned mutex to WithLock or WithLockUntil never invokes the action. The
waiter releases the ownership it was granted (handing it to the next waiter
under the gate), then runs the action's cleanup outside every gate, then
Panics. Repair is the one entry that invokes its action on poisoned state.

No callback awaits or runs under the metadata gate. Panic poisons while
exclusive ownership remains, then releases, then publishes Panic. Typed failure
does not poison. NoSuspend guards and borrowed protected views remain explicit.

Semaphore grants transfer exactly one permit; cancellation before grant unlinks,
after grant returns the permit once. Permit cleanup is Direct and infallible.
`Semaphore.BeginAcquire` and `ManualResetSignal.BeginWait` are the grant-kind
split-phase forms that Select consumes. They report `OperationStartError` like
BeginReceive, without changing the source.

`Std.Sync.Once` remains Direct and Blocking, owned by
[synchronization](synchronization.md). A runtime task reaches it only through
an explicit Blocking boundary. This design adds no Runtime Once. A suspending
one-time initializer needs its own decision, covering cancellation during
initialization and retry.

Channel has positive capacity, one receiver, explicitly retained sender claims,
and caller-selected payload storage/discharge. Send owns T until enqueue
commit; Full/Closed/cancel-before-commit returns or discharges that same T.
Receive is a claim: it dequeues only when its consumer/selector successfully
commits. A notification does not reserve or discard a message. The FIFO waiter
head owns the next claim opportunity; cancelling/removing it wakes its successor.
TryReceive/direct Receive cannot bypass already-admitted receiver ordering.
Close is durable; receive returns None only after closed and drained. Last
sender close and receiver Finish settle queued payloads exactly once. User
discharge/consumer callbacks execute outside the channel gate, with a retained
payload disposition right and channel backing until all obligations retire.

## 10. ManualResetSignal without wrapping epochs

Set grants every waiter registered while unset before Set's gate transition.
Reset changes the current signaled flag; it cannot revoke those grants. A
counter comparison is insufficient because a delayed waiter can outlive a
whole counter modulus.

The signal instead holds an optional current **cohort**: a stable record with
one-way granted flag, waiter references and notification list. A waiter joining
an unset signal retains that cohort. Set marks it granted and detaches it in
constant time under the signal gate. A later Reset and wait use a fresh cohort.
Waiters test their retained cohort, so no number of intervening Set/Reset calls
can erase their grant. Set on an already-set signal has no pending cohort to
allocate or grant.

Every cohort with retained waiters is charged to at least one existing wait
registration. The global pool bound in section 2 follows: at most one active
paved signal wait per task, plus one per split-phase record. A prospective
registration reserves a candidate cohort outside the signal gate, joins an
existing cohort or installs its candidate under the gate, then returns any
unused candidate outside it. Removed registrations retain their budget owner
until any now-empty cohort has been returned. Transient candidates and return
work are charged to those registrations; they cannot exceed the bound.

Set notifies in fixed batches outside the gate. Its Direct native activation
contains a stable BroadcastCursor and a fixed key scratch array. Under the
gate the cohort records the cursor pointer; every access to both cursor and
notification list uses that same gate. Set extracts at most K keys, unlocks,
notifies, repeats. Cancel/timeout/consumption may remove waiters meanwhile.

When the last waiter releases a cohort, it performs three steps under the
signal gate, and only then returns the cohort to the pool outside the gate:
1. it clears `signal.current` if that pointer names this cohort (an
   ungranted cohort whose only waiter cancelled or timed out);
2. it nulls any registered cursor;
3. it unlinks the cohort from the signal.

A paused Set therefore sees null and never dereferences reused memory. A
later registration on the same signal installs a fresh candidate instead of
joining a pooled cohort that another signal may already own. When Set has emptied its notification list,
it clears the backpointer under the gate before returning. Any unconsumed
waiters still retain the immutable grant. No cursor outlives its Direct call.

This makes Set O(number of waiters) overall, with bounded bookkeeping regions
and no unbounded allocation. It is Direct, so a very large broadcast can occupy
its caller for a long time; that cost is explicit, not a latency guarantee.
Empty cohorts cannot accumulate behind preempted native setters. Signal
destruction requires no waiters and no active Set/Reset calls, as proved by
ordinary backing/borrow ownership.

## 11. Selection preserves losers

Two consumes heterogeneous Operation[A]/Operation[B]. Any consumes a positive
static `[Operation[T]; N]`; no dynamic array API or Three/Four family is added.
Both use existing records and static inline loser storage, so no `in:` argument
or AllocationRejected variant exists. This does not erase the input operations'
own admission failures. Each operation has one consumer/selector.

Register the selector key under each input's immutable settlement gate without
nesting gates (section 6). The home task scans cyclically from `start % N`
(N = 2 for Two), visiting each input once. The index arithmetic never
overflows: `start` is reduced first, and the wrap subtracts N instead of adding
past it. Results keep source positions: Two's First/Second and Any's array
index never move with rotation. `start` defaults to 0, and a long-running
multiplexer advances it after each winner. Completion requires terminality. Observing a
committed grant first retires its source membership/right under its settlement
gate, then requires all remaining rights to be retired. Claim performs one TryClaim, which can legitimately fail
after a stale hint. The first successful observation/claim wins. Only when the
entire scan found nothing does it read the clock and choose DeadlineElapsed.
This is an observation order, not an atomic snapshot of all devices. An input
that becomes ready after its visited position may lose to a later input.

The winner is visible immediately. The typed `DrainSet[A,B]` owns every losing
outcome or still-live operation: optional loser records for each side; the winner side is absent, both are present on a
deadline. A losing uncommitted claim or ungranted grant returns as
`Unclaimed(Operation[T])`, without cancellation and without losing FIFO
position. A terminal loser returns its outcome. An in-flight completion loser
is cancel-requested and retained until terminal. Classification occurs under
each source's owning gate; a concurrent grant falls on exactly one side of
that transition.

```rust
// Buk design declarations; payloads have ordinary linear ownership.
union LoserOutcome[T]
{
    Completed(T),
    Unclaimed(Operation[T]),
    Cancelled(CancellationReason),
    Panicked(PanicReport),
}
// Two: Finish returns (Option[LoserOutcome[A]], Option[LoserOutcome[B]]).
// Any: Finish returns [Option[LoserOutcome[T]]; N], in source-index order.
```

Finish returns outcomes; it does not silently discharge successful losing
reads/messages. TwoAndDrain returns winner plus those outcomes after waiting.
DeferTo/Abandon/shutdown use captured discharge policies because the caller has
explicitly transferred observation. Cancellation during registration removes
subscriptions and transfers all remaining consumer owners into containment.
One nonterminating loser can indefinitely delay Finish, but not winner
observation. Backing remains owned in either case.

## 12. Handles and readiness

Registration memory is in a permanent host table; native descriptors are never
used as memory addresses. Association has these states:
- Unassigned;
- Associating;
- Assigned;
- Faulted;
- Closing;
- Retiring.

Windows association precedes every overlapped request. POSIX association
precedes the first readiness sleep.

**Association protocol.** Every admitted core first holds a registration right
and a pre-reserved dispatch right. Association has its own retained right,
independent of any request that may cancel while association is in flight.

1. Under the registration gate the first request changes Unassigned to
   Associating and records the permanent event home: its task home, or the
   registration's recorded creation lane outside a task. It schedules the
   registration's embedded command on that event home after unlocking. The
   associator is the event-home driver, not an arbitrary Begin caller.
2. All requests needing association join the intrusive association queue
   under the registration gate in QueuedAtAssociation state. Direct Begin
   returns Started immediately after admission; a paved call can park. This
   list uses the settlement gate and is bounded by already-admitted cores
   (totalRegions + operationCapacity), with one reader and writer per stream.
   A Windows file core additionally reserves its blocking submission slot
   before admission. There is no unbudgeted per-handle request pool.
3. The event home performs association outside the gate: IOCP association,
   epoll ADD with the full edge-triggered read/write mask, or kqueue adding
   both read/write filters. Its native result includes exactly which native
   interests were installed, including partial failure. It publishes Assigned
   or Faulted with the captured error under the gate in constant time. If Close
   already changed state to Closing, it records the result without reopening.
4. A retained embedded service command drains at most K queued cores per
   gate acquisition. Detach transfers each dispatch right; after unlocking,
   the dispatcher rechecks cancellation/Closing/Faulted under the settlement
   gate and either settles locally or transfers to the selected submission
   owner. More queued work requeues the same command/right. The final empty
   check and service-active reset share the registration gate with enqueue,
   so neither a contender nor Close can lose its service wake.

Queue cancellation may unlink locally only while the core is still on this
registration-owned queue, under this same gate. It returns backing in T and
retires unused request rights. After detach, the dispatcher owns the right;
Cancel records intent and the dispatcher settles or hands off once. No local
cancel path retires a right already transferred to a blocking/provider queue.

Servicing is provider-specific, not permission to issue everything on the
associator thread. A readiness core becomes available to its owning consumer's
TryClaim; association never consumes bytes for a selector. Windows socket
native commands run on the long-lived event-home worker (including starts
from short-lived external native threads); Windows file calls use the
already-reserved BlockingExecutor job; Linux file calls use its chosen pool or
ring pump. No dispatcher invokes user Work/discharge on a foreign lane. Every
transfer retains the queue/issuing right until its owner finishes accessing it.

**Association failure is completion data, not start rejection.** Admission
errors remain Disabled, Capacity, RecordTooLarge, DirectionBusy, Closed and
Unsupported. After commitment, an operation returns the recorded native error
in T with its buffer; paved calls report the corresponding domain error.
Contenders and later starts on Faulted see that same native error, unless
their own cancellation already won before association committed. Completion
may be deferred; Started does not promise an already-terminal result. Close
drains the association right and queued/in-flight cores as well as native IO.

For kqueue the add change list uses EV_RECEIPT, two receipt slots and a zero
timeout. Check each receipt (EV_ERROR/data zero means successful change).
Do not let the association call consume readiness into an unprocessed local
batch. A partial/uncertain add is still a native lifetime obligation: retain
the installed-or-possibly-installed filter set, delete it on the event home,
and retire copied events before slot reuse. Faulted does not mean never added.
Only a proved no-installation path skips native deregistration. IOCP association
cannot be removed from a live handle; after request normalization/drain,
closing that native handle completes its association retirement.

Event-home ownership of retirement does not authorize blocking close on a task
worker. Socket adoption/configuration excludes positive linger timeouts for the
readiness/IOCP route. Potentially blocking file finalization uses the selected
file provider's execution boundary: Blocking/WindowsOverlapped uses its pool,
LinuxIoUring uses its dedicated pump. Each handle slot pre-reserves an embedded
close job/right in handleCapacity backing; no new public blocking-job admission
is needed at cleanup. Pool workers service public jobs and these bounded close
jobs fairly. A full public pool cannot reject cleanup, although a stuck running
job may delay it forever. The event home retains registration until the close
owner reports actual return and copied-event retirement completes.
Capture/report close errors under the target's contract; never blindly retry
close after EINTR. In particular, [Linux close](https://man7.org/linux/man-pages/man2/close.2.html)
can already have released the descriptor on failure, so retry could close a
different handle. Other targets need their own qualified close/error table.

One admitted reader and one writer may use a stream simultaneously. Additional
same-direction operations are rejected before commitment (DirectionBusy,
returning owned inputs). Runtime mutation uses a registration gate and a
retained registration right. Cross-lane notifications carry only task hints.
Close first prevents new requests, then cancels/drains outstanding requests,
deregisters on the event home and retires copied native events before reuse.
Direct Close/Abandon transfers the native handle and registration obligation
to that retained retirement path; it does not synchronously await the protocol
or free its backing. Explicit graceful Finish waits for it and reports any
domain-owned finish errors. The handle value cannot be used after transfer.

Runtime attachment requires exclusive native IO/close authority. Safe aliases
must share this registration, direction ownership and close protocol; they
cannot independently attach the same socket/open-file description elsewhere.
Adoption from foreign code must establish the corresponding treaty, including
nonblocking/overlapped modes and no concurrent raw IO, closes or mode changes.
Unverifiable adoption is rejected. In particular, a duplicate POSIX descriptor
can keep an epoll interest alive after another alias closes: deleting the
interest and draining its events precede alias release and registration reuse.
Accept reserves the child registration slot and native candidate ownership
before posting the accept. Failure/cancellation releases both only after native
drain; a successful accepted socket retains that slot until normal close.

An epoll/kqueue driver processes a native event batch on one event-home lane.
Only that lane deregisters and acknowledges retirement. A close command is
embedded in the registration and coalesced, not separately allocated. Reuse
waits until deregistration has completed, all events already copied into the
current batch have been processed/discarded, and every dispatch/request right
is gone. A batch cannot survive the retirement acknowledgment. Windows also
waits for every real IOCP packet and issuing/control right. No native event
with mutation authority is allowed to survive into reuse, even at generation
wrap. Generation checks remain a diagnostic/fast rejection, not that proof.

For edge-triggered POSIX sockets the readiness protocol has no tick:

```rust
// Mechanism pseudocode; single admitted consumer per direction.
TryRead(request):
    lock(reg.gate)
    ClearConsumableReadHint(reg)     // BEFORE attempting the syscall
    unlock(reg.gate)
    result = nonblocking_recv(request)
    if result != WouldBlock:
        if result made progress:
            RestoreOptimisticReadHintUnderGate(reg)
        return result
    lock(reg.gate)
    InstallReadWaiter(reg, currentTaskKey)
    retry = reg.readReady || reg.pendingError || reg.readClosed
    unlock(reg.gate)
    if retry: return Retry
    return CommitParkAfterTaskHintCheck()
```

The driver sets hints and copies a key under that same registration gate, then
notifies outside it. An event before clear is covered by the subsequent syscall;
an event after clear survives WouldBlock and causes retry. It cannot be erased
by a wrapping compare-after-syscall tick. Pending error is consumed once by the
owning syscall/error normalization; durable EOF is set only for the current
retained instance and is a terminal result, never a repeated empty retry.
Every new read/claim attempts the nonblocking syscall even if no hint is set;
progress restores an optimistic hint so partial consumption never requires a
new OS edge. Only WouldBlock permits parking. Spurious native readiness is
allowed. Each failed retry returns to a real wait
after consuming its hint. Process EOF only after draining bytes that precede it.

Linux uses nonblocking sockets and EPOLLET; macOS uses EV_CLEAR read/write
filters. Interest is registered once, at association, for **both** directions
(the full epoll mask, or both kqueue filters with per-change receipts). It is never
modified afterwards, and it is removed at close. epoll permits only one
registration per descriptor per instance, so adding a direction later would
need an `EPOLL_CTL_MOD` that this protocol deliberately does not have. Drivers drain their own notification source and CQ batches,
then recheck pending work before sleeping. No EPOLLONESHOT/EV_DISPATCH rearm
protocol runs in parallel. The readiness lifetime and edge-triggered cautions
follow the [epoll documentation](https://man7.org/linux/man-pages/man7/epoll.7.html).

## 13. Windows IOCP

One IOCP per execution lane receives completion events; only its lane dequeues.
Accepted handles choose a permanent event home before their first overlapped
request. Each native request carries stable OVERLAPPED storage and retained
buffers/address structures in its request core. Event completion normalizes
native status into that request, then notifies the task home. Tasks never run
inside an IOCP handler or C callback.

Completion-notification suppression is disabled. The runtime never calls
`SetFileCompletionNotificationModes` with
`FILE_SKIP_COMPLETION_PORT_ON_SUCCESS`, rejects adopted handles whose mode it
cannot establish, and uses no low-bit hEvent suppression. Issuing and packet rights are armed before the
call. Immediate success **still completes through IOCP**. ERROR_IO_PENDING
also completes there. Only a documented no-packet immediate failure publishes
locally and retires the unused packet right. A packet may arrive before the
submitting call returns; its consumer waits for the issuing right as well.
The native result table is per API, not a guessed universal BOOL rule.
[Microsoft documents the distinction between submission and completion](https://learn.microsoft.com/en-us/windows/win32/fileio/synchronous-and-asynchronous-i-o).

CancelIoEx is request-only, and ERROR_NOT_FOUND does not prove no original
completion remains. Dequeue errors with a non-null OVERLAPPED are operation
outcomes; port-level errors are different. GetQueuedCompletionStatusEx
delivers one entry per packet, and each entry is normalized individually,
never through one ambient GetLastError. `OVERLAPPED_ENTRY.Internal` is
reserved. The per-request status is recovered, with fWait=false, from that
request's own OVERLAPPED and retained original issuing handle:
- `WSAGetOverlappedResult` for Winsock requests;
- `GetOverlappedResult` for file and pipe requests.

This matters because the raw status mapping differs for sockets. For example,
a peer reset can surface as `ERROR_NETNAME_DELETED` rather than
`WSAECONNRESET`. The per-API result table names its normalization source. AcceptEx normalization
uses the listener socket that issued it. Capture GetLastError/WSAGetLastError
immediately at the relevant failure. A dequeued packet whose normalization
still reports incomplete is an invariant failure, not another completion.

Status and byte count have separate validity. WSAGetOverlappedResult does not
update lpcbTransfer on FALSE; a preinitialized zero cannot mean "no IO happened".
Use the packet's documented transfer count where that API/status defines it;
otherwise the domain error carries unknown progress. Never read undocumented
Internal fields or infer a valid sockaddr/flags/count from an error code alone.
The [Winsock result contract](https://learn.microsoft.com/en-us/windows/win32/api/winsock2/nf-winsock2-wsagetoverlappedresult)
and [IOCP batch outputs](https://learn.microsoft.com/en-us/windows/win32/api/ioapiset/nf-ioapiset-getqueuedcompletionstatusex)
are distinct evidence for those fields. Completion packet ownership and cancellation follow
[Microsoft IOCP](https://learn.microsoft.com/en-us/windows/win32/fileio/i-o-completion-ports)
and [CancelIoEx](https://learn.microsoft.com/en-us/windows/win32/api/ioapiset/nf-ioapiset-cancelioex).

| Operation | Baseline |
| --- | --- |
| Stream read | Zero-byte overlapped WSARecv readiness probe, then nonblocking recv; at most one probe per registration |
| Stream write | Completion WSASend with retained owned/stable backing; partial count is returned |
| Accept/connect | AcceptEx with receive length zero; ConnectEx; retained address/context setup and accepted socket ownership through cancellation |
| Datagram receive | Completion WSARecvFrom; buffer, flags, sockaddr and length remain live |
| Regular file | Explicit WindowsOverlapped provider, submission on provisioned BlockingExecutor, completion on IOCP |
| Console, redirected stdio, directory/DNS/foreign work | Explicit Blocking provider unless a separately qualified capability is selected |

AcceptEx's zero receive length makes acceptance independent of initial peer
data. Reserve both address areas (transport maximum plus the documented padding)
and perform SO_UPDATE_ACCEPT_CONTEXT before exposing the socket. ConnectEx uses
its required prior bind and SO_UPDATE_CONNECT_CONTEXT on success. Setup errors
are owned terminal outcomes; they close/dispose candidates through the same
retirement owner. These steps follow the [AcceptEx contract](https://learn.microsoft.com/en-us/windows/win32/api/mswsock/nf-mswsock-acceptex),
not an inferred generic "accept completed" state.

A zero-byte probe's immediate or completed error is stored and consumed exactly
once. It is not reconstructed by assuming the next recv reports it. Readiness
is only an offer; losing a read claim consumes no stream bytes.

**The probe belongs to the registration's read direction core, not to any
operation record.** That core owns the probe's OVERLAPPED, its packet right
and its stored probe error.
- A read claim waits on the probe as a readiness source. Cancelling the claim
  unlinks it and makes it terminal without waiting for the probe, so a read
  on an idle peer can always be cancelled and drained.
- A later read reuses a still-pending probe, so there is at most one probe
  per registration.
- The core pre-reserves issuing, original-packet and control rights before
  posting each probe. Only after all retire can another probe reuse OVERLAPPED.
  Close requests cancellation and waits for all three, including a packet
  received before submit returns. No new probe starts while Closing.

A user stream read with a zero-length destination completes with zero without
issuing a recv/probe and does not establish EOF. Zero returned by a positive
length stream recv establishes EOF; a zero-byte probe never does. Empty UDP
messages remain real datagrams, and receiving into zero capacity may consume
and truncate a nonempty datagram. WSAEMSGSIZE preserves truncation and the
documented initialized prefix; it never fabricates original message length or
peer metadata whose validity is unproved. Overlapped MSG_PEEK is excluded by [WSARecvFrom's contract](https://learn.microsoft.com/en-us/windows/win32/api/winsock2/nf-winsock2-wsarecvfrom).

Overlapped file submission can block despite asynchronous completion.
Microsoft documents synchronous cases for compressed and encrypted files,
file-extending writes and cache-manager saturation, in
[KB156932, "Asynchronous disk I/O appears as synchronous"](https://learn.microsoft.com/en-us/troubleshoot/windows/win32/asynchronous-disk-io-synchronous).
Its provider therefore requires configured blocking workers. Reserve both request/operation
storage and a submission-job slot before Started; rejection returns the buffer.
The submission job holds the issuing right until syscall return and cancellation
handoff, then frees its job slot. The operation retains native rights until
IOCP terminality. A disabled/full pool is explicit rejection, never inline
fallback. Cancellation marks a queued submission job; its queue owner removes
it or the dequeuing worker observes that mark before handoff. Exactly that owner
returns backing in T, retires unused rights and frees the submission slot. A
racing dequeue retains its dispatch right until this settlement; Cancel cannot
free storage still referenced by the pool queue. File flush/close and metadata operations have their own
Blocking classification; an async-looking name is no exception.

## 14. Linux files and io_uring

Socket readiness uses epoll independently of file provider selection. Regular
file readiness is not meaningful epoll async IO. The portable file provider
uses BlockingExecutor. The explicitly selected LinuxIoUring provider uses one
host-owned submission pump thread and one ring, with its own explicit stack
and ticket budget. This is a deliberate provisioned resource: potentially
blocking submission never executes on a task worker. It does not consume or
starve the generic BlockingExecutor pool.

The pump creates/enables and exclusively submits to its ring. Workers publish
request-core commands through a bounded intrusive list and coalescing eventfd.
The completion eventfd uses ordinary IORING_REGISTER_EVENTFD, not the
async-only variant. The pump polls both eventfds through its own
epoll instance, consumes CQEs and notifies task homes. No DEFER_TASKRUN,
COOP_TASKRUN, SQPOLL, IOPOLL, multishot, linked requests or skip-success CQEs in the baseline.
IOSQE_ASYNC may be used for supported file operations, but is not a proof of
nonblocking submission. Existing callable Blocking facts describe the submit
entry; no new projected SubmissionEffect axis is introduced.

For B tickets provision SQ and CQ capacity at least 2B, require NODROP, and
check the actual kernel-returned sizes/features. Each ticket covers one
single-shot original and at most one cancel command; it remains occupied until
both rights retire. The queue of accepted requests without a ticket uses their
own stable core links, bounded by totalRegions + operationCapacity. It neither
drops a completion nor cancels a whole host on transient ring pressure.

The pump serializes Queued, Staged, Accepted and Terminal submission states.
Queued cancellation settles locally with backing returned; no SQE is issued.
Staged means an SQ entry has been made visible but kernel consumption is not
yet acknowledged; it cannot be overwritten or submitted a second time.
Partial io_uring_enter consumption, EINTR and EBUSY require reconciliation of
SQ head/tail and returned accepted count. Unconsumed entries remain staged.
Cancellation is staged only after its original is accepted. It transfers the
already-reserved control right, never increments rights from zero. Original
CQE publishes the result once; cancel CQE only retires control. Either CQE may
arrive first. Not-found cancellation still has its own completion obligation.

Acquire/release access to ring head/tail follows the kernel ABI. Under the
ticket bound, CQ overflow cannot occur: B tickets produce at most 2B CQEs and
the CQ has at least 2B entries. So `IORING_SQ_CQ_OVERFLOW` and a dropped-CQE
`EBADR` are **invariant checks**, and they are part of the pump's pre-sleep
predicate. The GETEVENTS/min_complete=0 flush path is still implemented and
drained before sleep, and it is qualified by fault injection with a test-only
undersized CQ; command and CQ lists are rechecked using the same no-lost-wake handshake
as execution lanes. The pump never resumes Buk continuations or runs user
discharge. A blocked submission may indefinitely delay this file provider and
host shutdown while execution lanes remain available. NODROP alone is not a
progress rule. Registered eventfd counts are hints, not counts of CQEs to
consume. Unexpected loss/overflow outside the proved bounds is a fatal provider
invariant failure; it is never converted into completed IO with released loans.
Submission, flush and error details follow
[io_uring_enter](https://man7.org/linux/man-pages/man2/io_uring_enter.2.html),
[setup](https://man7.org/linux/man-pages/man2/io_uring_setup.2.html) and
[cancellation](https://man7.org/linux/man-pages/man7/io_uring_cancelation.7.html).

File operations use explicit offsets or a serialized cursor owner. A write
may complete partially; cancellation preserves the actual prefix/status. A
durability flush waits for all earlier relevant write CQEs before submitting
FSYNC. SQ order by itself is not write-before-flush ordering. Unsupported
kernel/features/seccomp/operation capabilities fail provider startup or explicit
admission when known before commitment. A filesystem/device rejection discovered
after submission is terminal domain error data with the buffer returned; it is
not retroactively a start rejection. No silent fallback to blocking calls on a worker. Kernel version,
filesystem and feature assumptions belong in qualification evidence.

## 15. macOS and native Thread

macOS uses kqueue/EV_CLEAR for socket readiness, EVFILT_USER for doorbells and
the common retirement protocol. Read/write filters and EOF/error data are
normalized independently; a read EOF still drains preceding bytes. Regular
files, stdio and DNS use the explicitly configured Blocking provider. Dispatch
is not a hidden scheduler. Darwin arm64 and x86_64 require separate target,
data-layout, calling convention, unwind/Panic containment, linker and native
qualification. Adding a source file is not target admission.
[Apple's kevent reference](https://developer.apple.com/library/archive/documentation/System/Conceptual/ManPages_iPhoneOS/man2/kevent.2.html)
defines the filter/EV_CLEAR boundary.

Native Thread remains a distinct structured resource. Windows uses
CreateThread/WaitForSingleObject/CloseHandle; Linux and Darwin use
pthread_create/pthread_join with target-specific opaque storage and stack
attributes. No shared fabricated pthread_t ABI. The typed start record owns
work, output and discharge until either creation failure returns Work or the
new thread commits invocation. Result and E cross back under Send rules.
Join observes exactly once then releases control storage/OS handle. Scoped
borrows remain live until all children join, including body failure/Panic.
ThreadLocal cleanup runs on the owning native thread. No safe detach, worker
killing or C-boundary unwind. Existing native Thread evidence is reused where
the contract is unchanged; new platform triples still need native tests.

## 16. Timers, deadlines and blocking jobs

Runtime deadlines measure active monotonic time excluding machine suspend:
QueryUnbiasedInterruptTimePrecise on Windows (explicitly admitted older-system
alternative QueryUnbiasedInterruptTime), CLOCK_MONOTONIC on Linux and
mach_absolute_time on Darwin. Wall time never participates. Duration conversion
checks overflow and rounds native relative waits upward. Returning from a
native timed wait rechecks the semantic clock: a deadline is never early, and
there is no portable upper bound on lateness.

Each task has one embedded indexed heap node, owned only by its home lane.
It represents the minimum *unsettled* active deadline source. Sources include
lexical cancellation deadlines and explicit operation timeout waits. Each
source has a settled bit in stable frame/task storage. On expiry the worker
settles due sources and latches lexical cancellation into the task's first-wins
cancellation cell (section 8), or marks an explicit timeout source due and
notifies. A timer does not consume a result, revoke a
grant or commit DeadlineElapsed. The resumed consumer first checks/claims its
source under the owning gate; only an unsuccessful attempt may choose timeout.
Select performs its full ordered scan before choosing timeout. Thus a grant
already committed wins even if the timer ran first. Settled sources never rearm. Shield postpones observation, not
settlement. Removing a wait, exiting a lexical scope, or completing a task
removes its contribution before storage dies. Children capture their inherited
task deadline as an immutable value; no timer callback dereferences a scope
on another lane. Timer expiry and cancellation walks are fixed batches outside
metadata gates, so deep lexical nesting cannot create an unbounded lock region.

Runtime.WithDeadline installs an explicit lexical cancellation deadline. It
commits to invoking its one-shot action once, even if already due, as Shield
does; Direct action runs to completion. An action that must do nothing when the
deadline is already due begins with `await runtime.Checkpoint()`. It checks time at entry, each real
suspension boundary and exit. The effective deadline is the earliest of the
new deadline and inherited deadlines in the same Runtime domain. Shield
masks observation, not this minimum; newly admitted children inherit the
deadline value, not their parent's task-local shield mask.
Expiry requests CancellationReason.DeadlineElapsed through the task's
first-wins cancellation cell (section 8), not a DeadlineOutcome.
If cancellation wins at exit, outcomeDischarge settles the action's returned
R/E before propagation. Exit removes the timer source but never clears an
already-latched cancellation. Children/services capture the effective deadline
at admission; they retain no pointer to the lexical action frame. Shield is
a task-level observation mask: cooperative cancellation requests latch while any
Shield action is active, including a nested WithDeadline. Inner explicit Until
timeouts still return ordinary DeadlineElapsed data. Nested shields preserve
the first pending reason; only leaving the outermost active mask observes it.
Neither API promises preemption of a Direct loop. Both have suspends always so the explicit control
boundary survives specialization of a Direct action; ordinary Direct await
erasure is unchanged. FrameBudget is a mandatory resource-exhaustion exit:
Shield cannot make an unavailable frame exist or suppress its drain.

The compiler preserves these entry policies through the single continuation
ABI: establish Shield's mask before observing cancellation; enter a committed
root/deadline action before its first cancellable boundary. An unconditional
caller-side cancellation poll before either entry would defeat these contracts.
Use authenticated control/cleanup plans and verify them source-free, never
recognize the public function's spelling. The Sprint 1 models cover an
already-cancelled caller entering Shield (P6) and a committed child cancelled
before its first turn (P4); Sprints 3 and 4 test both on the runtime.

Timer storage cannot grow with logical retry count. FakeMonotonic drives the
same heap and settlement rules with explicit time advancement. Tests separately
cover semantic ordering, conversion accuracy and platform scheduling lateness.
Clock sources and suspend behavior are owned by [Time](temporal.md).

BlockingExecutor has its own queue, threads, storage and capacity. Run accepts
Direct work and captures both uninvoked Work and result/error discharge. Queued
cancellation marks an unstarted job; only its queue/dequeue owner removes it
and transfers Work to the captured legal disposal lane. Running cancellation
is request-only and waits for its real return. Work, R, E and every provider
actually moved to a pool worker require Send and retained independent backing
(or an authenticated scoped loan through drain); NoSend/ThreadLocal captures
cannot silently cross because a call is Blocking. Invocation and uninvoked-Work
discharge race through one ownership transition, never both. A completed unobserved public
job retains capacity until its result is consumed/discharged. Provider submission
jobs whose completion only transfers to an existing request release their job
slot after issuing finishes; the native request stays retained separately.
No reentrant pool waits while holding all its job/worker credits. Blocking work
that calls back into the host follows an explicit external-completion protocol,
not a nested RuntimeHost. Unknown foreign Blocking is never inferred away by
latency measurements. Running foreign work may remain uninterruptible forever.

## 17. Compiler, projection and implementation ownership

Compiler: execution inference/specialization; retained frame and typed root
layout; task demand summaries; borrow/crossing/discharge proofs; exit-drain
states; authenticated narrow native primitives; one resume ABI and verifiers.
Std: queues, task policy, timer heap, scopes, operation state machine, waitables,
channels, selection, driver adaptation and blocking-pool policy. Sys packages
own raw target ABI. No new intrinsic merely because a Std implementation needs
a missing ordinary language capability; repair that compiler owner first.

HIR retains operation backing/consumer/producer facts and cancellation exits.
Instantiated/Specialized resolve callable execution, target set and task bytes.
Primitive elaborates one continuation route. CodegenReady rejects unresolved
Selectable dispatch, unsupported frame layout or alignment, missing drain state, illegal
crossing, unpaired producer rights and unverified LeafLock regions before LLVM.
Cleanup/borrow, `.bki` and native codegen are separate evidence layers.

Source-free contracts carry execution and existing Blocking facts, closed/open
dispatch and symbolic TaskBytes/ChainBytes with the typed root and frame sizes
and alignments when downstream-relevant, callable capture/result crossing, retained loans, discharge,
operation kind, nonescaping generative domain and containment authority.
Target layouts are recomputed/verified for the exact target; a publisher's
host stride is not copied to another ABI. Body-derived demand/layout belongs
to the digest-bound executable/async companion: private body edits invalidate
dependent admission plans, without changing PublicContractHash when the public
semantic contract is unchanged. An explicit public bound remains a public
contract. Non-generic source-free native exports also need an authenticated
async companion; absence rejects rather than guessing a finite demand.

Operation[T], Executor and IoAuthority retain the generative host relation even
where C is absent from their nominal parameter list. Hiding such a value in an
aggregate, Result or closure cannot erase its noescape/host-backing obligation.
Projection and host-exit checking traverse those relations, not just type names.
Private queue constants, OS pointers,
temporary borrow IDs and lock layout never become public projection facts.
Malformed, missing and stale safety-critical facts reject; the source-free
consumer cannot silently assume a finite demand or a nonblocking submitter.

Implement the new owning route and remove each replaced queue, per-call
hostwide-capacity route, polling/yield placeholder and trusted bridge in its
same slice. Existing production exports remain subject to SB6: design acceptance
does not authorize exporting placeholder implementations. Frame/native ABI
layout may be refined privately within these invariants; observable ownership,
failure, crossing or selection changes require a new recorded decision.

## 18. Required proof and test matrix

The A0 protocol gate (async Sprint 1, ASYNC-PROTOCOL-001) is required **before** production scheduler/operation
implementation. It turns the transitions above into executable models, named
invariant assertions, weak-memory litmus tests and mutation checks. Small SC
models supplied during review are useful counterexample checks, not completion
of A0. Architectural acceptance today freezes what must be built and proved;
it does not assert that proof or native qualification has run.

| Layer | Required evidence |
| --- | --- |
| State models | No lost wake, duplicate enqueue/disposition, freed live record, lost grant, region leak or early region reuse, resurrection or orphaned owner; logical-end checks; explicit liveness assumptions |
| Counterexample sensitivity | Broken old root order, missing issuing ref, late cancel ref, readiness tick wrap, partial-read edge loss, a stale HUP, stale mutating key, reset-revoked grant, relaxed sleep handshake, premature bump rewind, class-slack overrun, alignment-padding undercharge, queued-disposal region reuse, Child.Cancel through a stale key, an overwritten first cancellation reason, an induced cancellation published before its trigger, ChildSet publication before transfer, a region released before its outcome moved, `Next` returning None while a record transfers, Abandon or Finish stealing a transfer, Checkpoint returning without its recheck, results renumbered by rotation, a poisoned grant invoking its action, a deadline cancellation exempted from FailFast and a disposal notified through a departed consumer's key must fail ([ASYNC-PROTOCOL-001](../roadmap/slices/ASYNC-PROTOCOL-001.md) lists the 34 mutations) |
| Memory model | Release/acquire payload publication, task CAS, queue+sleep handshake, native ring barriers; at least x86_64 and ARM64 reasoning/litmus |
| Parser and semantic corpus | Accepted declarations/examples; redundant await; Direct erasure; NoSend/ThreadLocal/NoSuspend, missing budget, illegal backing transfer and wrong deadline-domain negatives |
| HIR/MIR/verifiers | Root envelope sizes; child-before-parent cleanup; exit-drain on success/failure/cancel/Panic; reject malformed authority/layout; single native resume activation |
| Projection | Source/source-free parity, malformed summaries, open dispatch, generic instantiation, cross-target layout; no source fallback |
| Deterministic runtime | FakeMonotonic, FakeIo and test-held ExternalCompleters; controllable pause at every publish/park/retire transition through the hooks of a `runtime-test` build; smallest capacities and repeated reuse |
| Native providers | Windows IOCP, Linux epoll+selected file providers, Darwin kqueue for each admitted triple; real pending IO and cancellation |
| Application pressure | Bounded server fan-out, connection churn, slow/stalled clients, high idle count, partial reads/writes, full pools, graceful shutdown and overload rejection |
| Structural performance | A ready claim needs no park or queue round trip; a nested suspending call performs no pool operation; Checkpoint with budget left does not requeue; runtime bookkeeping allocates nothing after admission (explicit application and container construction stays allowed); cancellation never releases backing before quiescence |
| Resource/performance | Allocation trace, RSS/stack/region budgets, retained completed regions and stranded pool capacity, wake/park/syscall counts, throughput and p50/p99 latency; limits recorded, no unmeasured performance guarantee |

Mandatory adversarial cases include: publication before submit returns; original
and cancel completion in both orders; cancel-before-queued-submit; dequeue while
last producer is releasing; Abandon before/after ready and quiescence; foreign
NoSend discharge rejection; full-generation wrap hints versus retained native
events; descriptor reuse in a copied event batch; clear/syscall/event/park
interleavings; signal Set/Reset with delayed waiter and paused last-waiter
reclamation; sole ungranted waiter cancel followed by cohort reuse on another
signal; key retarget of a linked claim/grant record racing source publication;
Direct Begin while the other direction is Associating, association failure
with a queued core, and cancel of a queued core; Next with only joinable
children live; root result larger than nested frames; Direct spawned work;
retained unjoined roots at full capacity; late Defer racing completion;
scope fail-fast racing Spawn and slot reuse; shielded expired deadlines; no
pending timer and a truly idle host; saturated generic blocking pool beside
io_uring; partial SQ acceptance and fault-injected CQ overflow flushing; ordered write/flush;
zero-byte stream EOF versus zero datagram; error capture before ambient error
state changes; interrupted native waits and exact native start rollback; a
budget smaller than its pool region stopping at its logical end; an Unbounded
root budget below the root envelope; a FrameBudget push failure with staged Take
arguments; a paused large ChildSet transfer against Cancel, Next, Finish,
Abandon and immediate region reuse; a FailFast trigger racing Spawn and induced
cancellation; Child.Cancel racing completion, Join and Defer, and in a FailFast
scope; WithLock cancellation and deadline racing the grant, poison before
invocation and exactly-once action cleanup; Checkpoint under Shield with a due
deadline and an exhausted budget; selection with `start` at or above N, and N
of one.

Native tests require time-bounded harness watchdogs but may not call timeout
success proof of cancellation. A stuck foreign operation test verifies retained
ownership in a child process and then terminates that process externally.
Every implementation slice names positive, negative, boundary, race, cleanup
and source-free cases and the actual tests run. Sanitizer/allocator guards and
OS handle counts supplement models; repeated stress alone proves neither
memory ordering nor absence of a rare race.

All supported claims require executed evidence on that exact OS/architecture.
The existing advanced-concurrency profile includes a Linux lane; it does not
by itself prove Darwin, ARM64 or every provider. Before a new target/provider
is marked implemented, its owning slice adds the corresponding harness lane
and receipt evidence. Missing CI hardware leaves admission blocked for that
target, while already qualified targets can publish their own bounded claims.

# ASYNC-WORKERS-001: Sprint 5, lanes, blocking work and portable IO

| Field | Value |
| --- | --- |
| Lane | M (compiler owners coordinated for crossing proofs) |
| Sprint | 5 of 8 in the [async sprint plan](../async-sprint-plan.md) |
| Minimum review tier | C |
| Pre-review | required after M1 |
| Depends on | ASYNC-WAITABLES-001; ASYNC-PROTOCOL-001 (model P1 on two lanes, model P8); native Thread start/join evidence qualified by STD-PLATFORM-001; GENERIC-SEND-BOUND-001 (`RunRequired`) |
| Unblocks | ASYNC-WINDOWS-001, ASYNC-LINUX-001, ASYNC-DARWIN-001 |
| Decisions | AT1, AT3 (placement), AT5 (`RunRequired`); SB6, SB6a, SB8, SB11, SB15 |
| Profile | advanced-concurrency |
| Status | queued |

## Goal

The portable multi-lane runtime:
- multiple fixed-home execution lanes;
- Local and Workers executors with crossing checked at admission;
- cross-lane wake-ups, measured placement, and affinity-preserving disposal;
- a real BlockingExecutor with `RunRequired`;
- the portable IO core: registration, association, retirement, close jobs,
  IoBuffer and the IoStart/IoCompletion types.

The IO core is tested with FakeIo, with the Blocking file provider on
real files. After this sprint the native backends (Sprints 6–7) add only their
OS providers.

## Entry criteria

- Sprint 4 has landed.
- Sprint 1 model P1 is clear on two lanes, and model P8 (IO) is clear.
- STD-PLATFORM-001 has landed, with its native Thread evidence on both
  platforms.
- GENERIC-SEND-BOUND-001 has landed.

## Milestones and technical design

### M1. Lanes ([machinery §1, §3, §4](../../std/runtime-machinery.md#1-what-runs))

1. **Configuration and startup.**
   - `workers > 1` requires an explicit `workerStackBytes`, checked against the
     target minimum.
   - Startup creates every lane thread and waits for each startup
     acknowledgment. On failure it stops and joins every started thread, closes
     every handle, returns the backing and discharges the uninvoked body.
2. **Executors.**
   - `runtime.Local()` keeps the caller's context and native thread.
   - `runtime.Workers()` checks crossing before admission, for captures, the
     result, the failure value and the discharge providers, and then fixes the
     home lane. No started task moves.
   - The compiler emits the crossing proof. A NoSend capture or result is
     rejected for Workers and admitted for Local.
3. **Cross-lane wake.**
   - The notifier that wins Queued enqueues on the target lane's queue and rings
     that lane's doorbell when the lane's `sleeping` flag (an SC access) is set.
   - Every recheck of a producer list takes that list's LeafLock, so an enqueue
     onto a queue that has just become empty, racing the lane going to sleep,
     is never lost.
   - **Lane wait source.** The lane waits through one private Std.Runtime
     abstraction: wait until a deadline, ring the doorbell, drain native events.
     This sprint implements it with the Sprint 2 event or eventfd. Sprints 6–7
     each add their backend behind it without editing the lane loop
     ([plan §2](../async-sprint-plan.md#2-the-eight-sprints)); it is never a
     second route.
   - A lane that stays busy still services its timers and driver events every
     turn budget, so sustained work never starves them.
4. **Placement.** The private policy is chosen by measurement over mixed CPU and
   IO workloads among live-task count, ready-queue depth and sampled two-choice.
   The choice is recorded as a named private constant with its measurements.
5. **Affinity.**
   - Disposal runs on the recorded home lane through that lane's disposal queue.
   - NoSend and ThreadLocal values never cross lanes.
   - ThreadLocal cleanup runs on its exact native thread.
6. **Shutdown.** Close admission, request cancellation everywhere, keep servicing
   timers, drivers and disposal, drain every accepted obligation, join the lanes,
   then free the backing.
7. **Cross-lane reruns.** The Sprint 3 and 4 suites (operations, scopes,
   ChildSet, services, waitables, channels, selection) run again with producers
   and consumers on different lanes.

### M2. BlockingExecutor ([machinery §16](../../std/runtime-machinery.md#16-timers-deadlines-and-blocking-jobs))

1. **Resources.** Its own job storage, threads and capacity
   (`blockingWorkers`, `blockingStackBytes`, `blockingCapacity`; all zero means
   disabled).
2. **Run.** `Run` returns `Submitted(Operation[Result[R,E]])`, or
   `Capacity`/`Disabled` with the Work. `RunRequired[R,E] … requires R: Send,
   E: Send` disposes of rejected Work by its ordinary cleanup and fails with
   `SubmitRejected`. The SB6a placeholder
   that ran work in place is deleted, and the export is restored with real
   threads.
3. **Cancellation.**
   - A queued job is marked cancelled. Its queue or dequeue owner removes it and
     hands the Work to `workDischarge` on the legal lane. Invocation and
     uninvoked-Work discharge race through one transition.
   - A running job's cancellation is a request only, and it waits for the real
     return.
4. **Crossing and capacity.**
   - Work, R, E and every provider moved to a pool thread need Send and retained
     independent backing.
   - A completed, unobserved job keeps its capacity until consumed.
   - No reentrant pool wait may hold all job credits.
5. **Provider submission jobs.** Reserved per request, and released after
   issuing. Sprints 6–7 use them.

### M3. Portable IO core ([machinery §12](../../std/runtime-machinery.md#12-handles-and-readiness))

1. **Authority and buffers.**
   - `Runtime.Io()` returns IoAuthority; there are also `SystemIo.Open` and
     `FakeIo.Create`.
   - `IoBuffer.Register` initializes its extent and provides stable backing,
     not OS pinning. It is released by `Unregister`.
2. **Registration table.** A permanent host table (`handleCapacity`, including
   closing and retired records) whose records are never addressed by
   descriptor.
3. **Association.**
   - States: Unassigned, Associating, Assigned, Faulted, Closing, Retiring.
   - The event home is recorded once.
   - An embedded association command is serviced in fixed batches.
   - Cores wait in `QueuedAtAssociation` and move to `Issuing` with an explicit
     dispatch right.
   - A Faulted association reports the same native code on every path.
   - A direct `Begin*` returns Started without suspending.
   - The associator only associates: it never executes a file submission or a
     user callback.
   - Association rights stay retained after the first queued request cancels,
     until the association completes or faults.
4. **Streams and close.**
   - One reader and one writer per stream; a second same-direction operation
     gets DirectionBusy before commitment and returns its inputs.
   - Close prevents new requests, cancels and drains outstanding ones,
     deregisters on the event home, and retires copied events before reuse.
   - Each handle reserves an embedded close job, so a full public pool cannot
     block cleanup.
5. **Types.** `IoStart[R]`, `IoCompletion[R]` and `IoTransferError[E]`:
   - a rejected start returns the original buffer;
   - every terminal completion returns the buffer with exact or unknown
     progress;
   - paved borrowed IO keeps its request core in the callee frame.
6. **Providers.**
   - `RuntimeFileProvider` validation and startup errors.
   - The `Blocking` file provider runs Std.Platform file IO on BlockingExecutor
     jobs on both operating systems.
   - `WindowsOverlapped` and `LinuxIoUring` report `Unsupported` until their
     sprint lands.
7. **FakeIo.** The public `FakeIo.Create()` authority is the one fake IO
   owner, an in-process driver with no OS access. This sprint declares its
   scripting surface in Foundation before export: association results,
   readiness, completion, partial progress and errors. Native-right timing
   pauses use the `runtime-test` hooks; there is no second fake driver.

## Out of scope

- IOCP, epoll, io_uring and kqueue backends (Sprints 6–7; Darwin is gated).
- Bounded-server dogfood (Sprint 8).

## Acceptance

1. Lanes start transactionally. A failure at each startup step rolls back
   exactly: threads joined, handles closed, backing returned, body discharged
   once.
2. Workers rejects a NoSend capture, result, failure or provider with the
   crossing diagnostic. Local admits them, and a NoSend value survives local
   suspension.
3. A started task never changes lanes. ThreadLocal cleanup runs on the exact
   native thread that created the value.
4. No lost wake-up across lanes under every interleaving of clear, publish,
   sleep and doorbell (hooks). A truly idle multi-lane host performs no wakes.
5. Notify reads the home lane only after winning the CAS, including after a
   full generation wrap.
6. Placement is measured, and the chosen policy and its data are in the sprint
   report.
7. Disposal of NoSend or ThreadLocal values happens on their home lane, even when
   the completion arrived on another lane.
8. Shutdown drains every accepted obligation. A stuck blocking job keeps
   shutdown waiting without freeing its storage, verified by process isolation.
9. The Sprint 3 and 4 suites pass with producers and consumers on different
   lanes.
10. BlockingExecutor:
    - Run returns Submitted, Capacity or Disabled with the Work;
    - `RunRequired` disposes once and fails with `SubmitRejected`;
    - a queued cancel prevents invocation and discharges once;
    - a running cancel waits for the return;
    - a completed, unobserved job keeps its capacity.
11. Blocking crossing negatives (a NoSend capture or result) are rejected. No
    blocking call runs on an execution lane.
12. Association:
    - a direct `Begin*` while the other direction is Associating returns
      Started;
    - an association failure reports the same code on every path;
    - a cancel before and after the move to Issuing settles once;
    - Close while Associating is handled.
13. A partial native installation (fake) is retired before reuse. No copied
    event mutates a reused registration, even across a generation wrap.
14. DirectionBusy returns owned inputs before commitment.
15. Close jobs are reserved, and cleanup succeeds with a full public pool.
16. IoStart returns the buffer on rejection. IoCompletion returns it on every
    terminal path. Progress is exact or unknown, never zero by default.
17. The Blocking file provider reads and writes real files on Windows and
    Linux: short reads and writes, errors with progress, and cancellation while
    queued and while running.
18. Paved borrowed IO keeps the caller's loan until drain. A borrowed buffer
    cannot escape as a movable Operation.
19. Source-free parity holds for executors, BlockingExecutor and the IO types.
20. The lane loop waits only through the wait-source abstraction, with no second
    wait route.
21. No lost wake-up when a producer enqueues onto a queue that has just become
    empty while its lane goes to sleep (hooks).
22. A lane kept busy by Checkpointing work still fires due timers and services
    driver events (FakeMonotonic and FakeIo).
23. The associator never executes a file submission or a user callback, and
    association rights stay retained after the first request cancels.
24. FakeIo's scripting surface is declared in Foundation, with a `check` case
    and source-free parity.
25. `RunRequired` is admitted under its Send bound; a non-Send R or E is
    rejected at the user's call.

## Test plan

| ID | Type | Scenario | Expected | Lanes |
| --- | --- | --- | --- | --- |
| T1 | FI | failure at each multi-lane startup step | exact rollback | both |
| T2 | COR | Workers with NoSend capture, result, failure or provider (fail); Local with the same (run) | crossing diagnostic; admitted | both |
| T3 | NAT | ThreadLocal cleanup thread identity | same native thread | Windows, Linux |
| T4 | DRT | cross-lane wake interleavings under hooks; idle multi-lane host over fake time | no lost wake; zero idle wakes | both |
| T5 | DRT | home lookup after the CAS with reduced-width generations | no wrong-lane enqueue | both |
| T6 | MEAS | placement candidates on mixed CPU and IO workloads | report with the chosen policy | Windows, Linux |
| T7 | DRT | NoSend disposal after a completion on another lane | disposed on the home lane | both |
| T8 | ISO | shutdown with a stuck blocking job | waits; storage retained; parent ends child | both |
| T9 | DRT | Sprint 3 and 4 suites, cross-lane | pass | both |
| T10 | DRT | BlockingExecutor matrix from acceptance 10 | as specified | both |
| T11 | COR fail | blocking crossing negatives | diagnostics | both |
| T12 | DRT | association races with FakeIo (acceptance 12) | as specified | both |
| T13 | DRT | partial installation, retirement and generation-wrap events | no reuse before retirement | both |
| T14 | DRT | DirectionBusy for a second reader and writer | inputs returned | both |
| T15 | FI | close with a full public pool | close job runs | both |
| T16 | COR | IoStart and IoCompletion buffer-return matrix with FakeIo | buffer always returned; progress exact or unknown | both |
| T17 | NAT | Blocking file provider on real files (acceptance 17) | as specified | Windows, Linux |
| T18 | COR | paved borrowed IO; borrowed buffer escaping as an Operation (fail) | loan kept; rejection | both |
| T19 | SF | source-free consumers | parity | both |
| T20 | STR | cross-lane notify and doorbell coalescing | one doorbell per sleep period | both |
| T21 | DRT | final-empty enqueue racing sleep (hooks) | no lost wake | both |
| T22 | DRT | busy Checkpointing lane with due timers and FakeIo events | timers fire; events serviced | both |
| T23 | DRT | associator with queued submissions and callbacks; first request cancelled during association | nothing executed by the associator; rights retained | both |
| T24 | COR | `check/async/fake-io.buk`; FakeIo source-free consumer | parses; parity | both |
| T25 | COR | `RunRequired` with Send and non-Send R and E | admitted; SEM095 at the call | both |
| T26 | UNIT | source search of the lane loop for native waits | every wait goes through the wait-source abstraction | both |

## Review surfaces

1. **Multi-lane protocols.** Crossing proofs, notify, sleep and doorbells,
   placement, affinity and shutdown.
2. **BlockingExecutor and IO core.** Job ownership, association, retirement,
   close jobs, buffers and progress.
3. **Evidence.** Cross-lane reruns, fake-driver races, native blocking IO on
   both platforms, rollback and measurements.

## Greenfield

- **Adds:** lanes, the wait-source abstraction, crossing admission,
  BlockingExecutor, the registration core, IO types, the Blocking file provider
  and FakeIo's scripting surface.
- **Deletes:** the in-place BlockingExecutor placeholder (SB6a) and the
  single-lane assumptions in the scheduler.
- Migrates the configuration callers.

## Evidence

- `std.async-core` may reach `implemented` for the portable runtime when every
  blocker outside native IO is closed by tests in this sprint and the earlier
  ones.
- Native IO claims stay with Sprints 6–8.

## Exit and stop conditions

- **Landable boundaries.** After M1 (lanes replace the single-lane scheduler)
  and after M2 (BlockingExecutor replaces the SB6a placeholder). M3 completes
  the sprint.
- A P1 or P8 counterexample, or a cross-lane race contradicting the machinery,
  stops the sprint until the contract is repaired.
- If a target cannot honor ThreadLocal same-thread cleanup, stop and record a
  target blocker; never migrate a task.

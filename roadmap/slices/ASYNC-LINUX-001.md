# ASYNC-LINUX-001: Sprint 7, Linux epoll and io_uring backend

| Field | Value |
| --- | --- |
| Lane | M |
| Sprint | 7 of 8 in the [async sprint plan](../async-sprint-plan.md); may run in parallel with Sprint 6 |
| Minimum review tier | C |
| Pre-review | required after M1 |
| Depends on | ASYNC-WORKERS-001; ASYNC-PROTOCOL-001 (model P8 and the io_uring-capable Linux lane) |
| Unblocks | STD-RUNTIME-001 |
| Decisions | AT1, AT7; SB6, SB8, SB11, SB15 |
| Profile | advanced-concurrency (the Linux cases carry `Platform=linux` and run in the pinned container) |
| Status | queued |

## Goal

The Linux x64 native provider for the portable IO core:
- edge-triggered epoll sockets on each lane, with the readiness protocol and
  event-batch retirement;
- the explicitly selected LinuxIoUring file provider: one host-owned pump
  thread and ring with a ticket budget;
- native operations as Select inputs.

It sits beside the portable Blocking file provider from Sprint 5.

## Entry criteria

- Sprint 5 has landed.
- Sprint 1 model P8 is clear.
- The Linux lane admits io_uring and records the kernel release and io_uring
  availability (Sprint 1).

## Milestones and technical design ([machinery §12, §14](../../std/runtime-machinery.md#14-linux-files-and-io_uring))

### M1. epoll sockets

1. **The epoll instance is the lane's wait source.**
   - One epoll instance per lane.
   - The lane doorbell is an eventfd registered in it, so `epoll_wait` is the
     lane's only wait source.
   - EINTR is retried after a work and time recheck.
   - The instance is implemented behind Sprint 5's wait-source abstraction;
     this sprint does not edit the lane loop (plan section 2).
2. **Registration.**
   - Nonblocking sockets are registered with `EPOLLET` and the full read/write
     mask (`EPOLLIN | EPOLLOUT | EPOLLRDHUP | EPOLLET`), with one `ADD` at
     association and never a `MOD`.
   - `DEL` happens at close, on the event home.
3. **Readiness.** Clear the consumable hint under the registration gate before
   the syscall.
   - Progress restores an optimistic hint, so a partial read never needs a new
     edge.
   - Only `EAGAIN` permits parking, after installing the waiter and rechecking.
   - A pending error is consumed once. EOF is durable for the current instance
     and is processed after the bytes before it.
4. **Retirement.**
   - Events are processed in batches on the event home.
   - Reuse waits for deregistration, the retirement of copied events in the
     current batch, and the retirement of every dispatch and request right.
   - Safe aliases share one registration. With a duplicated open-file
     description, the interest is deleted and its events drained before the
     alias is released.
   - A failing `close` is never retried.
   - Cancelling an association with queued or dequeued request cores settles
     each core once and keeps the association rights until the association
     completes or faults.

### M2. LinuxIoUring provider

1. **Pump and ring.**
   - One host-owned pump thread with its own stack (`uringStackBytes`) and one
     ring.
   - SQ and CQ are each at least 2B for B = `uringTickets`. `IORING_FEAT_NODROP`
     is required, and the kernel-returned sizes and features are checked.
   - Unsupported kernels, features or seccomp policy fail provider startup with
     `Unsupported`.
2. **Flags.** The baseline uses no SQPOLL, IOPOLL, `DEFER_TASKRUN`,
   `COOP_TASKRUN`, multishot or linked requests. `IOSQE_ASYNC` may be used but
   proves nothing about blocking.
3. **Command path.**
   - Workers publish request cores through a bounded intrusive command list
     (bounded by `totalRegions + operationCapacity`) and a coalescing eventfd.
   - The completion eventfd is registered with the ordinary
     `IORING_REGISTER_EVENTFD`.
   - The pump polls both eventfds through its own epoll instance.
4. **Tickets and states.**
   - Each ticket covers one original and at most one cancel command, and stays
     occupied until both rights retire.
   - Submission states are Queued, Staged, Accepted and Terminal.
   - A partial `io_uring_enter`, EINTR and EBUSY are reconciled against the SQ
     head and tail; unconsumed entries stay staged.
   - A queued cancellation settles locally and returns the buffer.
   - A cancel is staged only after its original is accepted.
   - Either CQE may arrive first, and a not-found cancel still completes its
     obligation.
5. **Overflow.** Under the ticket bound the CQ cannot overflow, so
   `IORING_SQ_CQ_OVERFLOW` and `EBADR` are invariant checks in the pump's
   pre-sleep predicate. The `GETEVENTS` flush path is implemented and qualified
   with a test-only undersized CQ.
6. **File semantics.**
   - Offsets are explicit, or a serialized cursor owner is used.
   - Partial writes keep their prefix.
   - `FSYNC` waits for all earlier relevant write CQEs; SQ order alone is not
     ordering.
   - A filesystem rejection after submission is terminal error data that
     returns the buffer.
   - A Blocking-provider file's close stays on that provider's boundary, never on
     the ring or an execution lane.
7. **Pump boundaries.** The pump never resumes continuations or runs user
   discharge. A blocked submission delays only this provider and shutdown,
   while lanes and timers keep running.

### M3. Select inputs and shutdown

1. **Select.** A socket read claim (readiness), write, accept, connect and an
   io_uring file operation act as Select inputs and losers. A losing read claim
   consumes no bytes.
2. **Shutdown** with a pending ring and pending sockets drains every right and
   retires every registration.

## Out of scope

- Multishot, linked chains, SQPOLL, IOPOLL and deferred taskrun.
- ARM64 Linux; it needs its own lane.
- Darwin.

## Acceptance

1. A partial read followed by a select needs no new edge.
2. The full mask is registered once, with no MOD.
3. The native association races of Sprint 5 behave the same, and a Faulted
   association reports the same code on every path.
4. EOF, error, HUP and EINTR are handled. EOF follows the bytes before it.
5. A reused descriptor during a copied batch never mutates the new registration,
   and a duplicated description's alias is retired correctly.
6. Close EINTR or error is never retried, and the descriptor is never reused
   before retirement.
7. An empty datagram and a zero-byte stream EOF are distinguished, and
   truncation is reported.
8. A saturated generic BlockingExecutor next to the io_uring pump: neither
   starves the other, and the pump owns its own stack.
9. io_uring:
   - both CQE orders;
   - queued cancellation;
   - partial enter, EINTR and EBUSY;
   - full ticket and command capacity;
   - a not-found cancel.
10. A fault-injected CQ overflow (undersized test CQ) is flushed and passes the
    invariant check.
11. Unsupported kernel features or seccomp policy fail startup with
    `Unsupported`; a post-submission filesystem rejection is terminal data that
    returns the buffer.
12. A stalled pump leaves tasks and timers responsive.
13. Prior writes complete before `FSYNC`.
14. Errors are captured before any ambient `errno` change.
15. Every native Select input behaves as a winner and as each kind of loser.
16. Shutdown drains every right, and the final descriptor counts match.
17. The receipt records the exact filesystem, provider features and kernel
    release. Source-free consumers pass.
18. Cancelling an association with queued and dequeued cores settles each core
    once, with the association rights retained until it completes or faults.
19. A Blocking-provider file closes on its provider boundary.
20. On a kernel without a required io_uring feature, every io_uring test asserts
    the `Unsupported` startup result instead of skipping, and the receipt records
    the kernel facts. LinuxIoUring is admitted only from a receipt in which the
    supported branch ran.

## Test plan

| ID | Type | Scenario | Expected | Lanes |
| --- | --- | --- | --- | --- |
| T1 | NAT | partial read without a new edge | readiness restored | Linux |
| T2 | NAT | single ADD with the full mask; no MOD (syscall trace counters) | as specified | Linux |
| T3 | NAT | association races and Faulted parity | same code | Linux |
| T4 | NAT | EOF, error, HUP and EINTR | as specified | Linux |
| T5 | NAT | descriptor reuse during a copied batch; duplicated description alias | no stale mutation | Linux |
| T6 | FI | close returning EINTR or an error | no retry; retired once | Linux |
| T7 | NAT | empty datagram, truncation, zero-byte EOF | as specified | Linux |
| T8 | NAT | saturated BlockingExecutor beside the pump | no starvation | Linux |
| T9 | NAT | io_uring CQE orders, queued cancel, partial enter, capacity | as specified | Linux |
| T10 | FI | undersized CQ forcing overflow | flushed; invariant checked | Linux |
| T11 | NAT | Unsupported startup against a post-submission rejection | as specified | Linux |
| T12 | NAT | stalled pump with timers due (FakeMonotonic driven) | tasks responsive | Linux |
| T13 | NAT | write then FSYNC ordering | as specified | Linux |
| T14 | FI | errno capture order | captured before change | Linux |
| T15 | NAT | native Select inputs | lossless losers | Linux |
| T16 | NAT | shutdown with a pending ring and sockets; descriptor counts | drained; counts match | Linux |
| T17 | SF | source-free consumer of the provider surface | parity | Linux |
| T18 | STR | syscall and wake counts for ready reads | no extra wakes | Linux |
| T19 | MEAS | socket and file throughput and p50/p99 | recorded with kernel and filesystem facts | Linux |
| T20 | NAT | association cancelled with queued and dequeued cores | each core settled once; rights retained | Linux |
| T21 | NAT | Blocking-provider file close | runs on the provider boundary | Linux |
| T22 | NAT | io_uring tests on the lane kernel | supported behavior, or `Unsupported` asserted with kernel facts | Linux |

## Review surfaces

1. **epoll protocol.** Readiness, retirement and the alias and descriptor rules,
   against the epoll and close documentation cited in machinery section 12.
2. **io_uring.** Tickets, staging, cancellation, overflow and ordering, against
   the `io_uring_enter`, `io_uring_setup` and cancellation documentation.
3. **Evidence.** Lane kernel facts, fault fixtures, Select inputs and shutdown.

## Greenfield

- **Adds:** the epoll and io_uring providers.
- **Replaces:** the lane eventfd wait with the epoll wait source, behind the
  wait-source abstraction.
- **Deletes:** every Linux path that ran blocking IO on an execution lane.

## Evidence

Records Linux x64 native evidence with its kernel release. ARM64 stays
unadmitted.

## Exit and stop conditions

- **Landable boundaries.** After M1 (epoll replaces the lane's eventfd wait)
  and after M2 (the io_uring provider). M3 completes the sprint.
- A native behavior that contradicts machinery sections 12 or 14 stops the
  sprint until the contract and the P8 model are repaired.
- If the lane kernel lacks a required io_uring feature, LinuxIoUring stays
  unadmitted with that blocker recorded, and its tests assert `Unsupported`
  (acceptance 20). epoll and the Blocking provider still land.

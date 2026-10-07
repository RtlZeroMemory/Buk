# ASYNC-WINDOWS-001: Sprint 6, Windows IOCP backend

| Field | Value |
| --- | --- |
| Lane | M |
| Sprint | 6 of 8 in the [async sprint plan](../async-sprint-plan.md); may run in parallel with Sprint 7 |
| Minimum review tier | C |
| Pre-review | required after M1 |
| Depends on | ASYNC-WORKERS-001; ASYNC-PROTOCOL-001 (model P8) |
| Unblocks | STD-RUNTIME-001 |
| Decisions | AT1, AT7; SB6, SB8, SB11, SB15 |
| Profile | advanced-concurrency (the Windows cases carry `Platform=windows`) |
| Status | queued |

## Goal

The Windows x64 native provider for the portable IO core:
- one IOCP per execution lane;
- stable request cores with packet, issuing and control rights;
- socket readiness and completion operations;
- explicit overlapped files on reserved blocking submission jobs;
- stdio and console through the Blocking provider;
- registration retirement;
- native operations as Select inputs.

It implements only the Windows backend behind Sprint 5's registration,
association and IO types.

## Entry criteria

- Sprint 5 has landed: the portable IO core, BlockingExecutor and lanes.
- Sprint 1 model P8 (IOCP rights, zero-byte probe ownership) is clear.

## Milestones and technical design ([machinery §13](../../std/runtime-machinery.md#13-windows-iocp))

### M1. Ports, association and completion

1. **The port is the lane's wait source.**
   - One IOCP per lane; only that lane dequeues it.
   - `GetQueuedCompletionStatusEx` is the lane's wait.
   - A posted control packet is the lane doorbell. It replaces the Sprint 2/5
     event, so a lane has exactly one wait source.
   - The port is implemented behind Sprint 5's wait-source abstraction; this
     sprint does not edit the lane loop (plan section 2).
2. **Association.**
   - Every handle is associated with its event home's port before its first
     overlapped request.
   - `SetFileCompletionNotificationModes` is never called with
     `FILE_SKIP_COMPLETION_PORT_ON_SUCCESS`.
   - Adopted handles whose mode cannot be established are rejected.
3. **Rights and submission.**
   - The issuing, original-packet and control rights are armed before each
     call.
   - Immediate success and `ERROR_IO_PENDING` both complete through IOCP.
   - Only a documented no-packet immediate failure publishes locally and retires
     the unused packet right.
   - A packet may arrive before the submitting call returns; its consumer waits
     for the issuing right.
   - A per-API submit-result table is maintained in the tests.
4. **Completion.**
   - Each dequeued entry is normalized individually: `WSAGetOverlappedResult`
     for Winsock and `GetOverlappedResult` for files and pipes, with
     `fWait=false`, on the original issuing handle (the listener for AcceptEx).
   - `OVERLAPPED_ENTRY.Internal` is never read.
   - Errors are captured immediately at the failing call.
   - A dequeue error with a non-null OVERLAPPED is an operation outcome; port
     errors are separate.
   - Status and count have separate validity: a failed
     `WSAGetOverlappedResult` leaves the count unknown, never zero.
5. **Cancellation.**
   - `CancelIoEx` is a request only, and `ERROR_NOT_FOUND` does not prove that
     no original packet remains.
   - The control right covers the CancelIoEx return; the original packet right
     covers the original IOCP event.

### M2. Sockets

1. **Stream read.**
   - A zero-byte `WSARecv` readiness probe, owned by the registration's read
     direction core (one per registration), then a nonblocking `recv` claim.
   - A probe error is stored and consumed once.
   - Cancelling a read claim does not wait for the probe.
   - Close cancels the probe and waits for its issuing, packet and control
     rights.
   - A zero-capacity read does no IO and does not establish EOF. A zero result
     from a positive-length `recv` establishes EOF.
2. **Stream write.** Completion-kind `WSASend` with owned or stable backing; a
   partial count is returned.
3. **Accept and connect.**
   - AcceptEx with a receive length of zero, both address areas sized, and
     `SO_UPDATE_ACCEPT_CONTEXT` before the socket is exposed. The child
     registration slot and the native candidate are reserved before posting,
     including for cancelled accepts.
   - ConnectEx after the required bind, with `SO_UPDATE_CONNECT_CONTEXT`.
   - Setup failures are owned terminal outcomes.
4. **Datagrams.** `WSARecvFrom` keeps the buffer, flags, address and length
   alive. An empty datagram is a real message. `WSAEMSGSIZE` keeps the
   truncation and the initialized prefix. No overlapped `MSG_PEEK`.
5. **Policy.**
   - Native socket commands run on the long-lived event-home lane, including
     starts from short-lived native threads.
   - Positive `SO_LINGER` is rejected on this route.

### M3. Files, stdio and Select inputs

1. **WindowsOverlapped files.**
   - The provider submits `ReadFile` and `WriteFile` on a reserved
     BlockingExecutor job (submission can block; see KB156932) and completes
     through IOCP.
   - Request storage and the job slot are reserved before Started. A full pool
     rejects and returns the buffer.
   - A queued submission job can be cancelled before it runs.
   - Offsets are explicit, and flush, close and metadata calls stay on the
     provider boundary.
2. **Blocking route.** Console, redirected stdio and DNS use the Blocking
   provider.
3. **Select.** A socket read claim, write completion, accept, datagram and file
   read act as Select inputs and losers. Completion losers return their buffer
   and prefix.
4. **Shutdown** with pending packets drains every right before freeing storage.

## Out of scope

- Linux and Darwin backends.
- ARM64 Windows; it needs its own lane.
- Bounded-server dogfood (Sprint 8).

## Acceptance

1. Immediate success yields exactly one packet; pending completes through IOCP;
   a documented no-packet failure publishes locally with its packet right
   retired.
2. A packet that arrives before submit returns waits for the issuing right, and
   no storage is freed early.
3. CancelIoEx success and not-found, raced against the original completion,
   settle once, and storage is kept until every right retires.
4. A peer reset surfaces as `ERROR_NETNAME_DELETED` through the per-entry
   normalization, and is mapped to the domain error. Errors are captured before
   any ambient error state changes.
5. A failed `WSAGetOverlappedResult` never yields a valid zero count; progress
   is unknown.
6. Zero-byte probe:
   - one probe per registration;
   - an idle-socket read cancel, then a read, then Close produce exactly one
     probe packet;
   - probe errors are consumed once.
7. Stream EOF is distinguished from an empty destination. Partial reads and
   writes report exact prefixes.
8. Datagrams: an empty datagram, a truncated datagram (`WSAEMSGSIZE`) and
   address validity behave as specified.
9. AcceptEx with no initial data, address padding, setup failures and a
   cancelled accept with its reserved slot all behave as specified. ConnectEx
   context setup works.
10. Native association races and a Faulted association report the same code on
    every path.
11. A stale handle or a copied batch never touches a reused registration.
12. Starts from short-lived native threads issue on the event-home lane.
13. Files:
    - submission runs on reserved jobs;
    - a full pool returns the buffer;
    - a queued submission job cancels before running;
    - completion arrives through IOCP;
    - the provider owns file close.
14. Positive linger is rejected.
15. Borrowed-frame IO and owned Operations drain separately and correctly.
16. Every native Select input behaves as a winner and as each kind of loser.
17. Shutdown with pending packets drains every right, and the final handle
    counts match the start.
18. Source-free consumers of the Windows provider pass.

## Test plan

| ID | Type | Scenario | Expected | Lanes |
| --- | --- | --- | --- | --- |
| T1 | NAT | submit-result table per API (immediate success, pending, no-packet failure) | one packet or local publication as tabled | Windows |
| T2 | FI | packet before submit returns, using a fixture that completes inline | issuing right respected | Windows |
| T3 | NAT | CancelIoEx success and not-found against the original completion | settle once; storage kept | Windows |
| T4 | NAT | peer reset; error capture order | `ERROR_NETNAME_DELETED` mapping; captured error | Windows |
| T5 | FI | WSAGetOverlappedResult returning FALSE with a poisoned count | unknown progress | Windows |
| T6 | NAT | zero-byte probe lifecycle (acceptance 6) | exactly one probe packet | Windows |
| T7 | NAT | EOF, empty destination, partial read and write | as specified | Windows |
| T8 | NAT | empty and truncated datagrams | as specified | Windows |
| T9 | NAT | AcceptEx and ConnectEx matrix (acceptance 9) | as specified | Windows |
| T10 | NAT | association races and Faulted parity | same code everywhere | Windows |
| T11 | NAT | handle churn with copied batches | no stale mutation | Windows |
| T12 | NAT | starts from exiting native threads | issued on the event home | Windows |
| T13 | NAT | WindowsOverlapped file matrix (acceptance 13) | as specified | Windows |
| T14 | COR fail | positive linger on a runtime socket | rejection | Windows |
| T15 | NAT | borrowed against owned IO drain | separate correct drains | Windows |
| T16 | NAT | native Select inputs (acceptance 16) | lossless losers | Windows |
| T17 | NAT | shutdown with pending packets; handle counts | drained; counts match | Windows |
| T18 | SF | source-free consumer of the provider surface | parity | Windows |
| T19 | STR | syscall and wake counts for ready reads | no extra wakes | Windows |
| T20 | MEAS | socket throughput and p50/p99 under load | recorded | Windows |

## Review surfaces

1. **IOCP protocol correctness.** Rights, normalization and cancellation against
   the Microsoft API contracts cited in machinery section 13.
2. **Socket and file semantics.** Probe ownership, accept and connect, datagrams
   and the file provider.
3. **Evidence.** Per-API tables, fault fixtures, Select inputs, shutdown and the
   platform-trait coverage.

## Greenfield

- **Adds:** the Windows provider.
- **Replaces:** the lane's event doorbell with the port's posted packet, behind
  the wait-source abstraction.
- **Deletes:** every Windows path that ran blocking IO on an execution lane, and
  every completion-suppression path.

## Evidence

Records Windows x64 native evidence only. ARM64 stays unadmitted.

## Exit and stop conditions

- **Landable boundaries.** After M1 (the port replaces the lane's event
  doorbell) and after M2 (sockets). M3 completes the sprint.
- A native behavior that contradicts machinery section 13 stops the sprint until
  the contract and the P8 model are repaired.
- An undocumented API result is never guessed: record it, and fail closed.

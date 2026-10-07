# STD-RUNTIME-001: Sprint 8, integration and qualification

| Field | Value |
| --- | --- |
| Lane | M (with lane F for `dogfood/Beacon`) |
| Sprint | 8 of 8 in the [async sprint plan](../async-sprint-plan.md) |
| Minimum review tier | C |
| Pre-review | required after M1 |
| Depends on | ASYNC-WINDOWS-001; ASYNC-LINUX-001; ASYNC-DARWIN-001 only for Darwin claims |
| Unblocks | production async/runtime claims on Windows x64 and Linux x64; Beacon |
| Decisions | AT1–AT8; SB6, SB6a, SB8, SB11, SB15 |
| Profile | advanced-concurrency |
| Status | queued |

## Goal

Prove the complete bounded runtime on real programs, then close the program:
- Beacon stage 0, a bounded server dogfood, runs on Windows and Linux;
- an opt-in runtime diagnostic snapshot explains what shutdown waits for;
- Std composition adapters land where Beacon needs them;
- the measurement report is recorded;
- the capability ledgers advance from executed evidence;
- a final greenfield audit proves that no displaced route remains.

## Entry criteria

- Sprints 6 and 7 have landed.
- Every earlier sprint's open follow-up spec is closed, or explicitly bounded
  as out of scope here.

## Milestones and technical design

### M1. Beacon stage 0 (`dogfood/Beacon`)

Beacon is a bounded TCP request/response server written in ordinary Normal Buk
on the paved surfaces:
- an accept loop owned by a Supervisor service;
- one task per connection in a Scope or ChildSet bounded by configured capacity;
- overload rejection on Capacity, never waiting admission;
- per-request `WithDeadline`;
- a ChildSet fan-out to simulated backends, with backpressure;
- a Channel to a single-owner logging or statistics service;
- a runtime Mutex and Semaphore where the design calls for them;
- graceful shutdown with Supervisor `Finish`.

It runs on both operating systems and is exercised with:
- connection churn and a high idle count;
- slow and stalled clients;
- partial reads and writes;
- a full blocking pool;
- shutdown under load.

Beacon follows the lane-F rules: pain points are recorded, and Std stand-ins go
on the adoption list of their feature slice.

### M2. Runtime diagnostic snapshot

An opt-in, bounded snapshot of runtime state:
- live tasks per lane;
- regions in use per pool;
- operations retaining backing, and their owners;
- registrations closing or retiring;
- running and queued blocking jobs;
- pending services.

It answers "what is shutdown waiting for" without unbounded allocation or any
effect on the scheduler. Its public shape is a new API: this sprint records it as
a `proposed` decision-log entry and waits for owner ratification before
exporting it.

### M3. Composition adapters (only those Beacon uses)

These are Std code over ChildSet, with no intrinsics:
- `ConcurrentMap`: a bounded Iterator adapter in completion order that holds one
  window credit per item;
- a first-success helper.

Each has a contract, tests and source-free parity. Sequential spawns never
promise atomic pair admission or root-cause preservation. An adapter that
Beacon does not use stays deferred.

### M4. Measurement, evidence and audit

1. **Measurement report.** On both lanes, for Beacon and the runtime
   microbenchmarks, record:
   - RSS;
   - regions in use, retained completed regions and stranded pool capacity;
   - wake, park and syscall counts;
   - throughput and p50/p99 latency.

   The numbers are recorded, never turned into guarantees.
2. **Ledgers.** `std.async-core`, `std.advanced-concurrency`,
   `std.bounded-n-way-selection` and the related `lang.*` rows advance only
   through `evidenceClaims` that name passing tests in this S3.
3. **Primitive inventory.** It shrinks as trusted bridges disappear.
4. **Greenfield audit.** A search proves that no trusted runtime bridge,
   polling or yield placeholder, per-call global-capacity route, Select
   allocation, silent loser discharge or uniform frame pool remains.
5. **Documentation.**
   - Runtime examples move from "future" to "admitted" where they now compile
     and run.
   - Obsolete "implementation boundary" notes are removed from
     `language/async-execution.md` and `std/runtime-async.md`.
   - The capability notes in the machinery are reconciled.

## Out of scope

- Darwin claims (ASYNC-DARWIN-001).
- ARM64 claims.
- Parallel iteration (Era 4).
- Adapters Beacon does not use.

## Acceptance

1. Beacon builds and passes its scenario suite on Windows x64 and Linux x64:
   - accept, serve, overload rejection;
   - per-request deadline;
   - fan-out with backpressure;
   - graceful shutdown with every obligation drained;
   - churn, idle connections, slow and stalled clients, partial IO.
2. Final handle, descriptor and allocation counts after shutdown equal their
   starting values.
3. The diagnostic snapshot names the exact pending owners during a stalled
   shutdown, verified in an isolated process. It allocates nothing beyond its
   bound and does not perturb scheduling (structural counters).
4. Each adapter Beacon uses meets its contract: bounded window, completion order,
   failure fused into the iterator, cancellation drain, exactly-once outcome
   disposition. Each has source-free parity.
5. The measurement report exists for both lanes, with the exact OS build, kernel,
   filesystem and compiler identity.
6. Every ledger promotion names passing tests in the receipt. Darwin and ARM64
   rows stay unadmitted.
7. The greenfield search proof is attached, and the primitive inventory lists no
   displaced bridge.
8. Documentation examples are classified, and no document claims more than the
   ledgers.

## Test plan

| ID | Type | Scenario | Expected | Lanes |
| --- | --- | --- | --- | --- |
| T1 | NAT | Beacon scenario suite (acceptance 1) | passes | Windows, Linux |
| T2 | NAT | final resource counts after shutdown | equal to start | Windows, Linux |
| T3 | ISO | diagnostic snapshot during a stalled shutdown | exact owners named | both |
| T4 | STR | snapshot cost | bounded; no scheduling change | both |
| T5 | COR and DRT | adapter contract matrix | as specified | both |
| T6 | SF | adapter and snapshot source-free consumers | parity | both |
| T7 | SOAK | Beacon under recorded-seed load for a fixed duration | no leak, crash or invariant failure (supplementary) | Windows, Linux |
| T8 | MEAS | measurement report | recorded | Windows, Linux |
| T9 | HAR | ledger claims against the receipt | admitted only with passing tests | Windows |

## Review surfaces

1. **Composition and ergonomics.** Beacon's source against the Buk code
   standards and the Runtime guidance; adapter contracts; the snapshot API
   proposal.
2. **Integrated ownership.** Shutdown, overload, deadlines and cancellation
   across the whole stack, on both platforms.
3. **Evidence and truth.** Ledger claims, the measurement report, the greenfield
   audit and documentation honesty.

## Greenfield

- **Adds:** Beacon, the diagnostic snapshot after ratification, and the adapters
  Beacon uses.
- **Deletes:** every remaining displaced runtime bridge and stand-in, with
  callers migrated.

## Evidence

This sprint promotes the runtime capability rows for Windows x64 and Linux x64
from the executed evidence of Sprints 1–8. Darwin and ARM64 stay unadmitted.

## Exit and stop conditions

- **Landable boundaries.** After M1 (Beacon), after M2 and after M3. M4 closes
  the program.
- A Beacon failure that traces to a runtime contract reopens the owning sprint's
  contract. The fix is not patched into Beacon.
- The snapshot is not exported without its ratified decision; the rest of the
  sprint still lands.

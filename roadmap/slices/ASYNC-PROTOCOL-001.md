# ASYNC-PROTOCOL-001: Sprint 1, verification foundation

| Field | Value |
| --- | --- |
| Lane | M (validation-lane edits under `tools/` coordinated with lane H) |
| Sprint | 1 of 8 in the [async sprint plan](../async-sprint-plan.md) |
| Minimum review tier | C |
| Depends on | none; may start as soon as the sprint plan lands |
| Unblocks | Sprints 2–7 (each production sprint needs its models clear) |
| Decisions | AT1, AT2–AT8; SB6, SB8, SB11, SB15 |
| Profile | advanced-concurrency (this sprint adds its strict numeric policy) |
| Status | queued |

## Goal

Build the proof and validation infrastructure that every runtime sprint relies
on, before any production scheduler or OS request code exists:
1. validation lanes that run the full suite on Windows and Linux under the
   strict numeric policy, admit io_uring in the Linux container and refuse
   silent platform skips;
2. a bounded model explorer with a calibrated relaxed-memory mode;
3. executable models of every machinery protocol, with mutation tests;
4. probes of the compiler capabilities the runtime sprints depend on;
5. parser-checked declarations;
6. an invariant-to-test map.

This sprint changes no production runtime code.

## Entry criteria

- The sprint plan and the amended machinery
  ([AT2–AT8](../../development/decision-log.md#2026-10-07-async-review-reconciliation))
  are on `origin/main`.
- The model families are those of the
  [runtime machinery](../../std/runtime-machinery.md) as amended. Earlier review
  scripts in the abandoned `async-thread-design-001` worktree are not reused as
  proof.

## Milestones and technical design

### M1. Validation lanes (`tools/`, `development/`)

1. **Strict numeric policy.** `advanced-concurrency` in
   `development/agent-workflow-profiles.json` gets `numericPolicyMode: strict`
   and the `numeric-policy` step, and the profile description in
   `development/validation-policy.md` changes with it. Every runtime sprint
   changes `lib/`, and the D5 numeric policy must gate those changes on the same
   S3 that runs Linux.
2. **io_uring in the Linux lane.** Commit a seccomp profile under `tools/docker/`
   that extends Docker's default profile with exactly `io_uring_setup`,
   `io_uring_enter` and `io_uring_register`. The Linux lane passes it with
   `--security-opt seccomp=<file>`. The lane's evidence records the kernel
   release, whether `io_uring_setup` succeeds, and the image identity.
3. **Platform-required tests.** A test with the trait `Platform=windows`,
   `Platform=linux` or `Platform=darwin` must execute and pass in its platform's
   lane. The harness lists the selected tests of each lane from the test
   assembly. A platform test that is missing from the lane's TRX, skipped or
   failed fails that lane's step (`tests` on the host, `linux-native` in the
   container).
4. **Self-tests.** One harness self-test per new refusal: missing numeric step,
   a missing seccomp argument, a missing kernel fact, a skipped platform test,
   and a platform test absent from its lane.

### M2. Explorer and memory modes (`tests/Buk.Tests/AsyncModels/`)

1. **Explorer.** Actors are explicit transition systems over shared state.
   - Search is an exhaustive depth-first enumeration of interleavings. State
     hashing and sleep sets are allowed only where they are sound for the
     checked properties.
   - Pause points sit at every lock release, publication and last-release edge.
   - Invariants are evaluated after every step.
   - A deadlock or a liveness violation is reported under the fairness
     assumptions the model declares.
   - Each run is deterministic for its seed and bounds and is identified by a
     schedule string that replays it. A counterexample is minimized to the
     shortest schedule found.
2. **Memory modes.**
   - Sequential consistency (SC).
   - A relaxed mode for atomics: release/acquire and relaxed accesses with
     per-thread views and SC fences, following the RC11 release/acquire
     fragment.
   - LeafLock regions are modeled as mutual exclusion whose release
     synchronizes with the next acquire.
3. **Calibration** comes before any protocol runs in relaxed mode:
   - store buffering (SB): its relaxed outcome is reachable without SC fences
     and unreachable with SC fences;
   - message passing (MP): release/acquire forbids reading stale payload after
     observing the flag;
   - load buffering (LB) and 2+2W follow the documented RC11 outcomes for the
     access orders used.

   The expected-outcome table is checked in next to the tests, with its
   sources.

### M3. Protocol models

Every model encodes the final protocol text, with all lifetime rights.
Capacities are one and two, with two or three actors. Generations have
reduced width, and delayed hints span a full modulus.

| Model | Protocol (machinery section) | Key invariants |
| --- | --- | --- |
| P1 Tasks | Header transitions, Notify, CommitPark, intrusive ready queue, idle-sleep and doorbell handshake on one and two lanes, home lookup after the Queued CAS (§3, §4) | no lost wake; no duplicate enqueue; no resume of a terminal or reused task; an old key never enqueues a reused region onto the wrong lane |
| P2 Regions | Pool admission, bump push/pop with exit-drain, logical end, FrameBudget exit with staged Take arguments, reclamation conditions, generation advance, late-Defer disposal link (§2, §3) | no region reuse before all five reclamation conditions; no overrun of the logical end; no pop before exit-drain; staged arguments disposed once |
| P3 Operations | Immutable settlement gate, original/issuing/control rights, DecideOnce, retarget, Abandon, TaskContained/HostContained disposal, callback before submit returns (§6) | one terminal disposition; no access after final release; no right created after terminality; stale hints harmless |
| P4 Structure | Root publication; Join/Defer/late Defer; fail-fast closure with publication in one transition, then the walk; `Child.Cancel` through the retained record; Next termination; slot reuse; ChildSet transfer, Transferring records, consumer partition, Cancel/Finish/Abandon races (§3, §8) | the trigger is observed before any induced cancellation; no slot or region reuse while referenced; Next never returns None while a record is live, transferring or undelivered; every outcome delivered or disposed once |
| P5 Waitables | Mutex FIFO grant against cancellation and deadline (commit point), poison; semaphore grant and permit return; signal cohorts (Set/Reset, delayed waiter, paused cursor, last-waiter reclamation, cohort reuse by another signal); channel claim, FIFO head, successor wake on cancel, close and drain (§9, §10) | no lost grant, permit or message; a committed grant always invokes the action exactly once; Reset never revokes a grant; no dangling cursor |
| P6 Time | Per-task timer node, settled deadline sources, Shield latch and outermost exit, due timeout against a committed grant, WithDeadline entry and exit, Checkpoint order (§3, §16) | a settled source never rearms; Shield masks only observation; a committed grant beats a due timer; Checkpoint settles deadlines, observes, charges, yields and rechecks in that order |
| P7 Selection | Rotated scan from `start % N`, per-kind classification under source gates, unclaimed losers keep FIFO and source membership, deadline only after a full scan (§11) | lossless losers; source positions preserved; no index overflow; deadline never beats a ready input in the same scan |
| P8 IO | Association states and `QueuedAtAssociation`, bounded service batches and dispatch rights; close and retirement with copied event batches; readiness edge protocol (clear before syscall, restore after progress, park only after WouldBlock); IOCP original/issuing/control rights with packet before submit returns and CancelIoEx not-found; zero-byte probe ownership; io_uring tickets (2B SQ/CQ, Queued/Staged/Accepted/Terminal, partial enter, both cancel CQE orders) (§12–§14) | no registration reuse before retirement; no lost edge; no buffer release before every native right retires; no CQ overflow under the ticket bound |

### M4. Mutations

Each mutation changes one rule. The test asserts that the explorer finds a
counterexample and that its replay fails the named invariant.

| # | Mutation | Model |
| --- | --- | --- |
| 1 | Root freed before its parent or result is read | P2, P4 |
| 2 | Bump offset rewound before exit-drain settles | P2 |
| 3 | Frame check against the physical end instead of the logical end | P2 |
| 4 | Region reused while linked on the disposal queue | P2 |
| 5 | `Child.Cancel` through a stale notification key | P4 |
| 6 | Induced sibling cancellation published before the trigger | P4 |
| 7 | ChildSet slot published before its transfer completes | P4 |
| 8 | Issuing right omitted | P3, P8 |
| 9 | Cancel right taken after terminality | P3 |
| 10 | Readiness tick that can wrap and erase an edge | P8 |
| 11 | Mutating key accepted after a generation wrap | P1, P8 |
| 12 | Reset revoking a granted cohort | P5 |
| 13 | Sleep handshake with relaxed instead of SC accesses | P1 (relaxed mode) |
| 14 | Home lane read before the Queued CAS | P1 |
| 15 | Unclaimed loser unlinked from its FIFO | P7 |
| 16 | Queue right retired before the dispatcher's handoff | P3, P8 |
| 17 | Due timer choosing timeout before a committed grant | P6 |
| 18 | WithLock observing cancellation after the grant commits | P5 |
| 19 | Checkpoint observing cancellation under an active Shield | P6 |
| 20 | Event batch retired after registration reuse | P8 |
| 21 | CQ overflow flush omitted (undersized test CQ) | P8 |
| 22 | Failed normalization's untouched count treated as zero | P8 |

### M5. Probes, declarations and the map

1. **Compiler capability probes.** For each capability below, write a program
   that passes, or record the precise upstream blocker with its owning slice:
   - Direct await elision (EXEC-ERGO-001);
   - effect polymorphism through generic callables (GENERIC-EFFECT-001);
   - retained and disjoint source relations for borrowed captures and paved
     request cores (RELATION-SOURCE-001 and the BORROW-FINISH-001 facts);
   - private-helper capsules (CAPSULE-PRIVATE-DISPATCH-001);
   - failure sets for `T fails E | ChildCancelled` (ERROR-COMPOSE-001);
   - static opaque Iterator results for `IntoEvents` and `IntoOutcomes`
     (OPAQUE-RESULT-001);
   - fixed resource-array ownership for `Select.Any`;
   - `use pending = take action;` on a generic `func take` parameter inside Std;
   - originating a Panic with an existing report (`PanicReport.Resume`).
2. **Declarations.** A `check` corpus case parses every amended Foundation async
   declaration. Each `std/runtime-async.md` example is classified as admitted
   or future syntax, with its owning slice.
3. **Invariant map.** `roadmap/assessments/async-invariant-map.md` maps every
   model invariant to the later test row that checks it natively. Machinery
   section 18 links it.

## Out of scope

- Production runtime, compiler lowering or Std runtime code (Sprints 2–8).
- Native IO execution: models only.
- Weak-memory claims for ARM64 hardware. The relaxed mode supports the
  protocols' ordering arguments; hardware evidence needs an ARM64 lane.

## Acceptance

1. `advanced-concurrency` runs the strict numeric policy. A numeric violation in
   `lib/` fails a validation under it (harness self-test).
2. The Linux lane runs with the committed seccomp profile. Its evidence records
   the kernel release and io_uring availability, and a self-test checks the
   container arguments.
3. A `Platform=` test that is missing, skipped or failed in its lane fails that
   lane's step, with one self-test for each case.
4. The explorer is deterministic for given bounds. Every counterexample replays
   from its schedule string, and minimization returns a schedule no longer than
   the original.
5. Relaxed-mode calibration reproduces the documented SB, MP, LB and 2+2W
   outcomes. The SC and relaxed modes agree on fence-free SC programs.
6. Models P1–P8 satisfy their invariants at the stated bounds: in SC, and in
   relaxed mode where the protocol uses atomics outside a LeafLock.
7. All 22 mutations are detected, each with a replayable counterexample.
8. Every model states its liveness assumptions, and its safety checks do not
   assume eventual completion.
9. Every probe is recorded as a passing program or as a named blocker with its
   owning slice. A blocker on a sprint's path is listed in that sprint's entry
   criteria.
10. The declaration corpus case passes, and every example is classified.
11. The invariant map exists, is linked from machinery section 18 and covers
    every invariant in the M3 table.
12. The models and explorer tests run in both lanes, and no production runtime
    file changes.

## Test plan

| ID | Type | Scenario | Expected | Lanes |
| --- | --- | --- | --- | --- |
| T1 | harness | profile self-test: `advanced-concurrency` without `numeric-policy`, and a seeded lib violation | refusal; validation fails | Windows |
| T2 | harness | Linux lane command and evidence self-test | seccomp argument present; kernel and io_uring facts recorded | Windows |
| T3 | harness | platform-trait self-tests: missing, skipped, failed, wrong-lane | each fails its step | Windows |
| T4 | UNIT | explorer on tiny models with known state and schedule counts | exact counts; deterministic | both |
| T5 | UNIT | replay and minimization of a seeded counterexample | same failure; shorter or equal schedule | both |
| T6 | LIT | SB, MP, LB and 2+2W calibration in both modes | outcomes match the table | both |
| T7–T14 | MOD | P1–P8 at stated bounds (SC, plus relaxed where applicable) | invariants hold | both |
| T15–T36 | MUT | mutations 1–22 | counterexample found and replayed | both |
| T37 | COR | `check/async/foundation-declarations.buk` | parses | both |
| T38 | COR or DRT | one program per probe | passes, or the blocker is recorded with its owner | both |

## Review surfaces

1. **Model fidelity.** Every transition, right and pause point matches the
   machinery text as amended. Missing rights or pauses are blocking.
2. **Memory semantics.** The relaxed mode against RC11, the calibration table
   and lock modeling.
3. **Validation lanes and adequacy.** Harness changes and self-tests, mutation
   coverage, probe honesty, and the invariant map's completeness.

## Greenfield

Adds the model explorer, the model suites, the profile step, the Linux seccomp
profile and platform-required test enforcement. It deletes nothing in
production and promotes no earlier review script. Every new test file gets a
`development/test-affinity.json` rule.

## Evidence

No capability state advances. The receipt records the model, mutation and
calibration test names and the Linux kernel facts.

## Exit and stop conditions

- A counterexample in an unmutated model stops the sprint. Repair the owning
  machinery text and add a `proposed` decision-log entry; a public-semantics
  change waits for owner ratification.
- No production sprint starts while one of its models has an open
  counterexample.
- A probe failure blocks only the sprints that need that capability. Record it
  as their entry criterion.

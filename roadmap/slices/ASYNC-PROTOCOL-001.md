# ASYNC-PROTOCOL-001: Sprint 1, verification foundation

| Field | Value |
| --- | --- |
| Lane | M (its `tools/` edits land solo; it takes over the Linux container's grant derivation from LINUX-LANE-001 in lane H) |
| Sprint | 1 of 8 in the [async sprint plan](../async-sprint-plan.md) |
| Minimum review tier | C |
| Pre-review | required after M1 |
| Depends on | none; may start as soon as the sprint plan lands, on a base whose Linux lane is green |
| Unblocks | Sprints 2–7 (each production sprint needs its models clear); the `advanced-concurrency` S3 of STD-PLATFORM-001 (after M1) |
| Decisions | AT1, AT2–AT8; SB6, SB8, SB11, SB15 |
| Profile | advanced-concurrency (this sprint adds its strict numeric policy and harness self-tests) |
| Status | queued |

## Goal

Build the proof and validation infrastructure that every runtime sprint relies
on, before any production scheduler or OS request code exists:
1. validation lanes that run the full suite on Windows and Linux under the
   strict numeric policy and the harness self-tests, derive the container's
   grants, admit io_uring in the Linux container, refuse silent platform skips
   and require the sprints' pre-review;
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
- `pwsh ./tools/buk.ps1 linux-test` passes on the sprint's base. The sprint
  report cites its evidence file. A red lane is repaired at its owners before
  M1 starts.
- The model families are those of the
  [runtime machinery](../../std/runtime-machinery.md) as amended. Earlier review
  scripts in the abandoned `async-thread-design-001` worktree are not reused as
  proof.

## Milestones and technical design

### M1. Validation lanes (`tools/`, `development/`)

1. **Strict numeric policy.** `advanced-concurrency` in
   `development/agent-workflow-profiles.json` gets `numericPolicyMode: strict`
   and the `numeric-policy` step. Every runtime sprint changes `lib/`, and the
   D5 numeric policy must gate those changes on the same S3 that runs Linux.
2. **Harness self-tests.** `advanced-concurrency` gets the `harness-self-test`
   root step, so the refusals added here run in this sprint's own receipt and
   in every later one.
3. **Container grants.** The Linux lane derives its Std authority grants
   through the `grants` route (the Std route, which takes no lock), and the
   hard-coded package list in `Invoke-LinuxLane` is deleted. This ownership
   moves here from [LINUX-LANE-001](LINUX-LANE-001.md), whose remaining scope is
   unchanged. Later sprints add Std packages without editing the lane.
4. **io_uring in the Linux lane.** Commit a seccomp profile under `tools/docker/`
   that extends Docker's default profile with exactly `io_uring_setup`,
   `io_uring_enter` and `io_uring_register`. The Linux lane passes it with
   `--security-opt seccomp=<file>`. The lane's evidence records the kernel
   release, whether `io_uring_setup` succeeds, and the image identity.
5. **Platform-required tests**, the four rules of the
   [plan](../async-sprint-plan.md#5-platform-lanes):
   - the trait `Platform=windows`, `Platform=linux` or `Platform=darwin`;
   - each lane excludes the other platforms by trait filter, and a source scan
     rejects an early-return OS guard in a Platform-tagged test;
   - the harness lists, from the test assembly, every test of the lane's own
     platform and requires each to appear in the lane's TRX as executed and
     passed (`tests` on the host, `linux-native` in the container);
   - `Platform=darwin` tests are listed in the receipt as unadmitted.

   The trait vocabulary and the new `Category=AsyncModel` are recorded in
   `development/testing-strategy.md` and `development/test-suite-mapping.md`.
6. **Required pre-review.** A slice whose spec table has a `Pre-review` field
   beginning with `required` cannot validate without `preReview` in its
   attestation. The harness reads the field from the slice's spec. The tier-B
   rule is unchanged.
7. **Validation policy.** `development/validation-policy.md` describes the new
   profile steps, the grant derivation, the platform rules and the pre-review
   rule.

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
reduced width, and delayed hints span a full modulus. For the W4 clock, each
model together with its M4 mutations is one milestone (M3.P1 to M3.P8).

| Model | Protocol (machinery section) | Key invariants |
| --- | --- | --- |
| P1 Tasks | Header transitions, Notify, CommitPark, intrusive ready queue, idle-sleep and doorbell handshake on one and two lanes, final-empty enqueue against sleep, home lookup after the Queued CAS (§3, §4) | no lost wake; no duplicate enqueue; no resume of a terminal or reused task; an old key never enqueues a reused region onto the wrong lane |
| P2 Regions | Pool admission, the alignment charge, bump push/pop with exit-drain, logical end, FrameBudget exit with staged Take arguments, reclamation conditions, generation advance, late-Defer disposal link (§2, §3) | no region reuse before all five reclamation conditions; no overrun of the logical end; padding never exceeds the charge; no pop before exit-drain; staged arguments disposed once |
| P3 Operations | Immutable settlement gate, original/issuing/control rights, DecideOnce, retarget then final release, copied hints after retarget, Abandon, TaskContained/HostContained disposal, callback before submit returns, full operation pool at admission (§2, §6) | one terminal disposition; no access after final release; no right created after terminality; stale hints harmless; a full pool rejects before commitment without changing the source |
| P4 Structure | Root publication; Join/Defer/late Defer; a committed child cancelled before its first turn; fail-fast closure with publication in one transition, then the walk; one first-wins cancellation cell per task, set by the walk, `Child.Cancel`, the parent and the task's own deadline expiry (with P6); `Child.Cancel` through the retained record, including under FailFast; Next termination; slot reuse; ChildSet transfer, Transferring records, consumer partition, Cancel/Finish/Abandon races with a paused transfer, and Abandon's containment mode read by step 4 (§3, §8) | the trigger is observed before any induced cancellation; only a `Child.Cancel` request that won the cell exempts an outcome from FailFast; the first cancellation reason is never overwritten and is the one observed; an outcome completing after Abandon reaches containment; no slot or region reuse while referenced; no region release before its outcome moved; Next never returns None while a record is live, transferring or undelivered; Abandon never waits and never steals a transfer; every outcome delivered or disposed once |
| P5 Waitables | Mutex FIFO grant against cancellation and deadline (commit point), poison and the poisoned grant; semaphore grant and permit return; signal cohorts (Set/Reset, concurrent setters, delayed waiter, paused cursor, membership withdrawal under the signal gate on observation or cancellation, last-waiter reclamation, cohort reuse by another signal); channel claim, FIFO head, successor wake on cancel, close and drain (§9, §10) | no lost grant, permit or message; a committed grant of a healthy mutex invokes the action exactly once, and a poisoned grant never invokes WithLock's action; Reset never revokes a grant; no dangling cursor or membership right |
| P6 Time | Per-task timer node, settled deadline sources, an already-cancelled caller entering Shield, Shield latch and outermost exit, due timeout against a committed grant, WithDeadline entry and exit, Checkpoint order (§3, §16) | a settled source never rearms; Shield masks only observation and still invokes its action; a committed grant beats a due timer; Checkpoint settles deadlines, observes, charges, yields and rechecks in that order |
| P7 Selection | Rotated scan from `start % N`, per-kind classification under source gates, retarget of a linked waiter while its source publishes, unclaimed losers keep FIFO and source membership, deadline only after a full scan (§11) | lossless losers; source positions preserved; no index overflow; no lost wake on retarget; deadline never beats a ready input in the same scan |
| P8 IO | Association states and `QueuedAtAssociation`, bounded service batches and dispatch rights; close and retirement with copied event batches; readiness edge protocol (clear before syscall, restore after progress, park only after WouldBlock, HUP and error consumed once); IOCP original/issuing/control rights with packet before submit returns and CancelIoEx not-found; zero-byte probe ownership; unknown progress after failed normalization; io_uring tickets (2B SQ/CQ, Queued/Staged/Accepted/Terminal, partial enter, both cancel CQE orders) (§12–§14) | no registration reuse before retirement; no lost edge; no stale event applied to a reused registration; no buffer release before every native right retires; no CQ overflow under the ticket bound |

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
| 6 | Induced sibling cancellation published before the trigger (Scope and ChildSet) | P4 |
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
| 23 | Alignment padding left out of the frame charge | P2 |
| 24 | A later cancellation request overwrites the first reason | P4 |
| 25 | ChildSet `Next` returns None while a record is Transferring | P4 |
| 26 | Abandon or Finish takes a Transferring record's disposition | P4 |
| 27 | Region released before the outcome moves into its slot | P2, P4 |
| 28 | Checkpoint returns after a yield without rechecking | P6 |
| 29 | Select results renumbered by the rotation | P7 |
| 30 | A grant of a poisoned mutex invokes the WithLock action | P5 |
| 31 | Readiness hint not restored after partial progress (partial-read edge loss) | P8 |
| 32 | A copied HUP from a retired registration closes its reused successor | P8 |
| 33 | FailFast exempts a deadline cancellation because a later `Child.Cancel` attempt set the origin | P4, P6 |
| 34 | Step 4 after Abandon notifies the departed consumer's key instead of containment | P4 |

### M5. Probes, declarations and the map

1. **Compiler capability probes.** For each capability below, write a program
   that passes, or record the precise gap with its owning slice. A prerequisite
   that another slice delivers must pass before the dependent sprint starts. A
   capability that a later sprint builds itself, marked *built by Sprint N*, is
   probed only to record its gap, and that sprint's acceptance closes it.
   - Direct await elision (EXEC-ERGO-001);
   - effect polymorphism through generic callables (GENERIC-EFFECT-001);
   - retained and disjoint source relations for borrowed captures and paved
     request cores (RELATION-SOURCE-001 and the BORROW-FINISH-001 facts);
   - private-helper capsules (CAPSULE-PRIVATE-DISPATCH-001);
   - failure sets for `T fails E | ChildCancelled` (ERROR-COMPOSE-001);
   - static opaque Iterator results for `IntoEvents` and `IntoOutcomes`
     (OPAQUE-RESULT-001);
   - the Send bound on type parameters: a generic Std body over `Scope[E]` or
     `ChildSet[T,E]` that spawns (GENERIC-SEND-BOUND-001);
   - a generic adapter that forwards its `func take` Work parameter to the spawn
     primitive, with the closure's capture crossing checked at its construction
     site;
   - fixed resource-array ownership for `Select.Any`: a taken
     `[Operation[T]; N]` consumed element by element, a
     `[Option[LoserOutcome[T]]; N]` result, and a Panic in the middle of the
     transfer;
   - `use pending = take action;` on a generic `func take` parameter inside Std;
   - originating a Panic with an existing report (`PanicReport.Resume`),
     *built by Sprint 3*;
   - a `runtime-test` build option beside the optimization profile, with a
     linked C hook fixture, *built by Sprint 2*.

   A failing prerequisite probe adds its owner to the dependent sprint's entry
   criteria and to the roadmap's cross-lane table.
2. **Declarations.** A `check` corpus case parses and binds every amended
   Foundation async declaration. A declaration whose capability is still missing
   (the Send bound before GENERIC-SEND-BOUND-001, for example) is recorded as
   that capability's probe instead. Each `std/runtime-async.md` example is
   classified as admitted or future syntax, with its owning slice.
3. **Invariant map.** `roadmap/assessments/async-invariant-map.md` maps every
   model invariant to the later test row that checks it natively. Machinery
   section 18 links it.

## Out of scope

- Production runtime, compiler lowering or Std runtime code (Sprints 2–8).
- Native IO execution: models only.
- Weak-memory claims for ARM64 hardware. The relaxed mode supports the
  protocols' ordering arguments; hardware evidence needs an ARM64 lane.
- The rest of LINUX-LANE-001 (the `linux-test` categories and filing Linux
  failures).

## Acceptance

1. `advanced-concurrency` runs the strict numeric policy and the harness
   self-tests. A numeric violation in `lib/` fails a validation under it.
2. The Linux lane derives its grants through `grants`; no package list remains
   in `Invoke-LinuxLane`. A Std package added in a fixture is granted without a
   lane edit.
3. The Linux lane runs with the committed seccomp profile, and its evidence
   records the kernel release, io_uring availability and the image identity.
4. Each platform rule refuses its seeded violation: a missing, skipped or
   failed platform test; a test of another platform run in a lane; an
   early-return OS guard in a Platform-tagged test. Darwin tests are listed as
   unadmitted in the receipt.
5. A spec that declares a required pre-review cannot validate without
   `preReview`.
6. The testing strategy and test-suite mapping record the `Platform` trait and
   `Category=AsyncModel`, and the validation policy describes the new steps.
7. The explorer is deterministic for given bounds. Every counterexample replays
   from its schedule string, and minimization returns a schedule no longer than
   the original.
8. Relaxed-mode calibration reproduces the documented SB, MP, LB and 2+2W
   outcomes. The SC and relaxed modes agree on fence-free SC programs.
9. Models P1–P8 satisfy their invariants at the stated bounds: in SC, and in
   relaxed mode where the protocol uses atomics outside a LeafLock.
10. All 34 mutations are detected, each with a replayable counterexample.
11. Every model states its liveness assumptions, and its safety checks do not
    assume eventual completion.
12. Every probe is recorded as a passing program or as a named gap with its
    owning slice. A gap owned by another slice is listed in the dependent
    sprint's entry criteria and in the roadmap's cross-lane table; a gap that a
    sprint builds itself is recorded as that sprint's deliverable.
13. The declaration corpus case passes, and every example is classified.
14. The invariant map exists, is linked from machinery section 18 and covers
    every invariant in the M3 table.
15. The models and explorer tests run in both lanes, and no production runtime
    file changes.

## Test plan

| ID | Type | Scenario | Expected | Lanes |
| --- | --- | --- | --- | --- |
| T1 | HAR | `advanced-concurrency` without `numeric-policy` or `harness-self-test`; a seeded lib violation | refusal; validation fails | Windows |
| T2 | HAR | container grants for a fixture graph with an extra Std package | granted through `grants`; no lane edit | Windows |
| T3 | HAR | Linux lane command and evidence | seccomp argument present; kernel, io_uring and image facts recorded | Windows |
| T4 | HAR | platform rules: missing, skipped, failed, wrong-lane, early-return guard, Darwin listing | each refused or listed as specified | Windows |
| T5 | HAR | spec declaring a required pre-review, attestation without `preReview` | refusal | Windows |
| T6 | UNIT | explorer on tiny models with known state and schedule counts | exact counts; deterministic | both |
| T7 | UNIT | replay and minimization of a seeded counterexample | same failure; shorter or equal schedule | both |
| T8 | LIT | SB, MP, LB and 2+2W calibration in both modes | outcomes match the table | both |
| T9–T16 | MOD | P1–P8 at stated bounds (SC, plus relaxed where applicable) | invariants hold | both |
| T17–T50 | MUT | mutations 1–34 | counterexample found and replayed | both |
| T51 | COR | `check/async/foundation-declarations.buk` | parses and binds, or the declaration is recorded as a probe | both |
| T52 | COR or DRT | one program per probe | passes, or the gap is recorded with its owner | both |

## Review surfaces

1. **Model fidelity.** Every transition, right and pause point matches the
   machinery text as amended. Missing rights or pauses are blocking.
2. **Memory semantics.** The relaxed mode against RC11, the calibration table
   and lock modeling.
3. **Validation lanes and adequacy.** Harness changes and self-tests, grant
   derivation, platform rules, mutation coverage, probe honesty, and the
   invariant map's completeness.

## Greenfield

Adds the model explorer, the model suites, the profile steps, the Linux seccomp
profile, platform-required test enforcement and required pre-review
enforcement. Deletes the hard-coded container package list (its scope leaves
LINUX-LANE-001 in this same change). It deletes nothing in production and
promotes no earlier review script. Every new test file gets a
`development/test-affinity.json` rule.

## Evidence

No capability state advances. The receipt records the model, mutation and
calibration test names, the Linux kernel facts and the unadmitted Darwin tests.

## Exit and stop conditions

- **Landable boundaries.** M1 may land alone, as a planned split. The remaining
  milestones then continue as ASYNC-PROTOCOL-002 with this text, and every other
  spec's dependency on this sprint's models or probes then means
  ASYNC-PROTOCOL-002; STD-PLATFORM-001's dependency on M1 stays here. M2 lands
  with the first M3 model. Each later model lands with its M4 mutations. M5 may
  land alone after M1.
- A counterexample in an unmutated model stops the sprint. Repair the owning
  machinery text and add a `proposed` decision-log entry; a public-semantics
  change waits for owner ratification.
- No production sprint starts while one of its models has an open
  counterexample.
- A probe failure blocks only the sprints that need that capability. Record it
  as their entry criterion.

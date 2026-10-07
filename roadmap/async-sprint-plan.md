# Async runtime sprint plan

**Accepted design, 25 September 2026 (AT1). Restructured into eight sprints on
7 October 2026 (AT2–AT8).**

Normative owners:
- [runtime machinery](../std/runtime-machinery.md) for internal protocols;
- [Runtime](../std/runtime-async.md) for public semantics;
- [async execution](../language/async-execution.md) for language law;
- [Foundation](../std/foundation-api.md) for declarations.

This plan owns the delivery order, the gates, the test taxonomy and the platform
lanes. Each sprint's spec under [slices/](slices/README.md) owns its milestones,
technical design, numbered acceptance and test plan. The amendments are recorded
in the [decision log](../development/decision-log.md#2026-10-07-async-review-reconciliation),
and their history in the [review notes](async-threading-machinery-review-notes.md).

## 1. What a sprint is

A sprint is one slice under the strict harness:
- one writer in its own worktree;
- one tier-C review set;
- one S3 receipt;
- one `land -Rebase`.

Sprints are deliberately large vertical chunks. Each is organized as ordered
milestones (M1, M2, …). The writer runs the focused tests at each milestone
checkpoint. A mid-sprint adversarial pre-review after M1 is required; the
attestation records it as `preReview`, and from Sprint 1's M1 on the harness
refuses a sprint whose spec declares it without one.

The W4 rule applies to a sprint as follows:
- the two-round cap applies to its final review;
- the twelve-hour clock applies to each milestone;
- when either trips, the completed milestones land as their own slice, and the
  rest becomes a follow-up spec.

A split lands only at a boundary that the sprint's spec marks as landable. A
landable boundary leaves one owner per mechanism: no new route sits beside the
route it replaces.

This is **not** the relaxed BA5 "borrow sprint mode": no gate is suspended.

Every sprint spec has the same sections:
- **Entry criteria.** What must have landed, and which models or probes must
  pass, before `slice-start`.
- **Milestones and technical design.** The mechanisms to build, with the exact
  machinery sections they implement and their code owners.
- **Out of scope.** What belongs to a later sprint.
- **Acceptance.** Numbered, observable criteria.
- **Test plan.** One row per test, with its type (section 4), scenario,
  expected result and lanes.
- **Review surfaces**, **Greenfield**, **Evidence**, and **Exit and stop
  conditions**.

## 2. The eight sprints

| Sprint | Slice | Scope | Hard predecessors |
| --- | --- | --- | --- |
| 1 | [ASYNC-PROTOCOL-001](slices/ASYNC-PROTOCOL-001.md) | **Verification foundation:** validation lanes (strict numeric policy, harness self-tests, derived container grants, io_uring-capable Linux lane, platform-required tests, required pre-review), model explorer with calibrated relaxed memory, models P1–P8 with 34 mutations, compiler probes, declaration fixtures, invariant map | none; a green Linux lane on its base |
| 2 | [ASYNC-FRAMES-001](slices/ASYNC-FRAMES-001.md) | **Task core:** continuation regions and TaskBytes, admission and byte budgets, LeafLock, trampoline, permanent headers and Notify, ready queue, parking and sleep, turn budget, `Yield` and `Checkpoint`, `runtime-test` builds with hooks and counters | 1; EXEC-ERGO-001; GENERIC-EFFECT-001; RELATION-SOURCE-001; ATOMIC-SUB-001 |
| 3 | [ASYNC-SCOPES-001](slices/ASYNC-SCOPES-001.md) | **Owned pending work:** Operation and ExternalCompleter settlement, containment and exit-drain, scheduled Scope and Child, `Child.Cancel`, `SpawnRequired`, `JoinValue`, `PanicReport.Resume`, ChildSet, Supervisor | 2; ERROR-COMPOSE-001; OPAQUE-RESULT-001; GENERIC-SEND-BOUND-001 |
| 4 | [ASYNC-WAITABLES-001](slices/ASYNC-WAITABLES-001.md) | **Waiting:** timers and deadline sources, WithDeadline, Shield and entry plans, runtime Mutex, Semaphore and Signal, Channel, `Select.Two`/`TwoAndDrain`/`Any` with rotation | 3; STD-TIME-001; STD-PLATFORM-001 |
| 5 | [ASYNC-WORKERS-001](slices/ASYNC-WORKERS-001.md) | **Lanes, blocking work and portable IO:** fixed-home lanes, the lane wait-source abstraction, crossing, cross-lane wake, placement, BlockingExecutor and `RunRequired`, registration and association core, IoBuffer and IO types, Blocking file provider, FakeIo | 4 |
| 6 | [ASYNC-WINDOWS-001](slices/ASYNC-WINDOWS-001.md) | **Windows IOCP backend:** ports, rights and normalization, sockets, overlapped files, native Select inputs | 5 |
| 7 | [ASYNC-LINUX-001](slices/ASYNC-LINUX-001.md) | **Linux backend:** epoll readiness and retirement, io_uring pump and tickets, native Select inputs | 5 |
| 8 | [STD-RUNTIME-001](slices/STD-RUNTIME-001.md) | **Integration:** Beacon bounded-server dogfood, diagnostic snapshot, Beacon's adapters, measurement report, ledger promotion, greenfield audit | 6; 7 |
| gated | [ASYNC-DARWIN-001](slices/ASYNC-DARWIN-001.md) | Darwin target admission and kqueue; waits for a Darwin hardware lane | 5 |

```text
1 ── 2 ── 3 ── 4 ── 5 ─┬─ 6 ─┬─ 8
                       ├─ 7 ─┘
                       └─ Darwin (gated)
```

- Sprints 6 and 7 can run in parallel with separate writers.
- Sprint 1 can start as soon as this plan lands; it is an eligible early slot-in.
  Its M1 (validation lanes) may land alone, early.
- The production sprints are Era 3, lane M.

The existing Std.Sync lock and Once callbacks become one-shot (AT4) in
[STD-PLATFORM-001](slices/STD-PLATFORM-001.md), which Sprint 4 requires.
STD-PLATFORM-001 validates with `advanced-concurrency` once Sprint 1's M1 has
landed, so its Windows and Linux claims run in its own receipt.

**Shared owner of Sprints 6 and 7.** Both replace the lane's wait source. Sprint
5 makes that one private Std.Runtime abstraction (wait until a deadline, ring
the doorbell, drain native events) with the portable event or eventfd
implementation. Sprints 6 and 7 each add their backend behind it and do not
edit the lane loop. A change to the abstraction itself lands with whichever of
the two lands first, and the other rebases onto it; `land -Rebase` then reruns
its full profile.

## 3. Definition of done (every sprint)

1. **Entry.**
   - Every hard predecessor has landed, its Sprint 1 probes pass on the base,
     and the entry criteria hold. A capability the sprint builds itself is
     probed only to record the gap, and the sprint's acceptance closes it.
   - A failing model or probe for the sprint's mechanism stops it before any
     production edit, and the exact upstream blocker is recorded.
2. **One owner.**
   - One production route per mechanism.
   - The replaced owner, its tests, configuration and docs are deleted, and
     every caller in `lib/`, `dogfood/` and `tests/` is migrated.
   - No shim, compatibility path, special-case intrinsic or weaker verifier.
   - New F# files go into the fsproj and `status/compiler-architecture.json`.
   - A new primitive needs an irreducible reason, an inventory entry and hostile
     verifier evidence.
3. **Tests.**
   - Build the [scenario matrix](../development/testing-strategy.md#required-scenario-matrix)
     and cover every test-plan row.
   - A repaired defect or new invariant gets a failing-before regression, or a
     model mutation that detects it.
   - Timeouts use FakeMonotonic and never sleep. Races use transition hooks or
     model schedules.
   - Every new test file gets a `development/test-affinity.json` rule.
4. **Platforms.**
   - The S3 profile is `advanced-concurrency`. After Sprint 1 it runs the strict
     numeric policy, the full suite on the Windows x64 host, and the full suite
     again in the pinned Linux x64 container.
   - Platform cases carry the `Platform` trait and cannot be skipped silently.
5. **Review.**
   - Tier C: three reviewers on the spec's three surfaces, each with
     `spec-alignment`, `strategic-maintainability` and `test-adequacy`.
   - The pre-review after M1 is required and recorded as `preReview`.
6. **Evidence.**
   - Ledger states and evidence IDs change only with passing tests named in the
     receipt.
   - Measurements go in the sprint report, never as guarantees.
7. **Documents.**
   - The canonical owners are updated in the same sprint for every observable
     change.
   - A contract gap is repaired at its owner, with a `proposed` decision-log
     entry. Public semantics wait for owner ratification.
8. **Stop.**
   - A confirmed model counterexample, or a native contradiction, stops the
     dependent work until the owning contract is repaired.
   - After two similar failures, trace the phase facts and change the
     hypothesis.

## 4. Test taxonomy

| Code | Type | Mechanism in this repository | Lanes |
| --- | --- | --- | --- |
| HAR | Harness self-test | A `harness-self-test` case under `tools/` that seeds a defect (a missing step, argument, kernel fact or pre-review, or a skipped platform test) and asserts the refusal | Windows host |
| MOD | Protocol model | Bounded F# explorer under `tests/Buk.Tests/AsyncModels/` (`Slice=runtime`, `Category=AsyncModel`): exhaustive schedules within stated bounds, invariants at every step, liveness only under stated fairness, replayable schedule strings | Windows, Linux |
| MUT | Model mutation | One rule changed; the test asserts a counterexample and its replay | Windows, Linux |
| LIT | Memory litmus | Relaxed-mode calibration on SB, MP, LB and 2+2W; native x64 stress is supplementary only | Windows, Linux |
| UNIT | Compiler, plan and verifier units | xUnit in `Slice=mir`, `projection` or `runtime`, with forged or malformed HIR, MIR, plans and `.bki` facts rejected at their admitting boundary with exact diagnostics | Windows, Linux |
| COR | Corpus | `tests/corpus/{run,fail,check}/async/<topic>-*.buk` with exact headers | Windows, Linux |
| DRT | Deterministic runtime | Native Buk programs run through the `RuntimeSupport` helpers with FakeMonotonic, FakeIo, test-controlled ExternalCompleters and the transition hooks of `runtime-test` builds (`Category=AdvancedConcurrency`, `Native`) | Windows, Linux |
| FI | Fault injection | Linked C fixtures replacing allocator, thread, clock or OS entry points, one fixture per OS where entry points differ | Windows, Linux |
| NAT | Native platform | Real OS backends and syscalls with the `Platform` trait | its platform |
| SF | Source-free parity | The same program against source-present and `.bki`-only dependencies; malformed, stale and hostile summaries reject | Windows, Linux |
| STR | Structural counters | `runtime-test` build counters (park, enqueue, wake, pool operation, allocation, syscall) asserted exactly | Windows, Linux |
| ISO | Process isolation | A child process runs a nonterminating foreign operation; the parent checks retained ownership, then ends it. A watchdog is never proof of cancellation | Windows, Linux |
| SOAK | Bounded stress | Recorded seeds and a fixed count; supplementary only | Windows, Linux |
| MEAS | Measurement | Recorded RSS, regions, stranded capacity, wakes, syscalls and latency; never a gate | as stated |

**Shared infrastructure, built once and reused:**
- the explorer (Sprint 1);
- `runtime-test` builds with transition hooks and structural counters
  (Sprint 2);
- process isolation (Sprint 3); fake completion is ordinary test code over the
  public `ExternalCompletion` API, with no second driver;
- FakeMonotonic deadline driving (Sprint 4);
- FakeIo, the one fake IO owner, whose scripting surface Sprint 5 declares in
  Foundation (Sprint 5).

**Test builds** ([ASYNC-FRAMES-001](slices/ASYNC-FRAMES-001.md) M3) are
selected by a `runtime-test` build option. It is separate from `--profile`, which
names only optimization levels, and it is part of the artifact and
library-cache identity. Std.Runtime marks each transition with one
compiler-owned test point. Under `runtime-test`
the point calls a hook table that a linked C fixture supplies; under every
other profile it lowers to nothing. A production build therefore contains no
hook or counter symbol, projects the same public `.bki` facts, and never links
a test-build artifact. Hooks add no exported API and are never a second
scheduling route.

## 5. Platform lanes

| Platform | Lane | What runs | Status |
| --- | --- | --- | --- |
| Windows x64 | S3 host | full suite, excluding `Platform=linux` and `Platform=darwin` | admitted |
| Linux x64 | pinned container (`linux-native` step) | full suite, excluding `Platform=windows` and `Platform=darwin`; kernel release and io_uring availability recorded | admitted once green on Sprint 1's base |
| Windows ARM64, Linux ARM64 | none | not run | unadmitted |
| Darwin arm64, x86_64 | none until a hardware lane exists | not run | unadmitted; ASYNC-DARWIN-001 gated |

From Sprint 1 on, `validate` enforces four rules, each with a harness self-test:
1. **Trait.** `Platform=windows`, `Platform=linux` or `Platform=darwin` marks a
   test that must run on that OS. Sprint 1 records the vocabulary in
   `development/testing-strategy.md` and `development/test-suite-mapping.md`.
2. **Filter, not guard.** Each lane excludes the other platforms' tests by trait
   filter. A Platform-tagged test contains no early-return OS guard; a source
   scan rejects one. Untagged tests keep today's in-body guards and claim
   nothing per platform.
3. **Executed and passed.** Every test of the lane's own platform appears in the
   lane's TRX as executed and passed. Missing, skipped and failed all fail the
   lane's step: a skip is a failure.
4. **No lane yet.** `Platform=darwin` tests have no lane. The receipt lists them
   by name as unadmitted, and no claim may cite them.

An unadmitted backend on an admitted platform, such as io_uring on a kernel
without a required feature, does not skip. Its tests assert the documented
`Unsupported` result, and the receipt records the kernel facts that selected
it. Windows x64 evidence never certifies ARM64, and the Linux container never
certifies Darwin.

## 6. Model gate (Sprint 1)

1. **Final protocols.** The models encode the final gate-based protocols of the
   machinery as amended, with every lifetime right, pause point and reclamation
   condition. A model that drops rights to run faster does not clear the gate.
2. **Bounds.**
   - Schedules are exhausted at capacities one and two, with two or three actors.
   - Pause points sit at every unlock, publication and last release.
   - Generations have reduced width, and delayed hints span a full modulus.
3. **Safety and liveness.** Safety holds without assuming completion. Liveness
   names its fairness assumptions.
4. **Memory.** The relaxed mode is calibrated before any protocol runs in it.
5. **Mutations.** Every listed mutation (34 in Sprint 1) is detected with a
   replayable schedule.
6. **Clock.** For W4, Sprint 1 counts each model of M3, with its mutations, as
   one milestone.
7. **Map.** The invariant map names the later test of every invariant.

No production sprint starts while one of its models has an open counterexample.
A counterexample changes the owning contract and the decision log first.

## 7. Native qualification (Sprints 6, 7 and gated Darwin)

**Windows:**
- true pending IOCP;
- completion before submit returns;
- immediate success packets;
- documented no-packet failures;
- CancelIoEx races;
- zero-read error against EOF;
- partial writes;
- datagram truncation and empty messages;
- handle churn;
- a saturated submission pool;
- shutdown with pending packets.

**Linux:**
- epoll partial drain without a new edge;
- descriptor reuse during a copied batch;
- EINTR, error and HUP;
- io_uring partial acceptance, both CQE orders and queued cancellation;
- NODROP overflow flushing by fault injection;
- a blocked pump with responsive timers;
- ordered write and flush.

**Darwin:**
- kevent EV_CLEAR, EOF and error;
- user doorbells;
- event retirement;
- clock conversion;
- native Thread behavior on each architecture.

**All platforms:**
- fake-clock ties;
- settled shielded deadlines;
- cross-lane notifications;
- retained NoSend and ThreadLocal cleanup;
- bounded broadcast;
- overload rejection;
- unjoined result retention;
- the fail-fast Spawn race;
- every startup rollback step;
- final handle and allocation counts.

Borrowed and owned IO are separate lifetime routes through one request core.
Qualification records the OS build, architecture, compiler and runtime schema,
provider features, filesystem and test names.

## 8. Private, fixed and unsupported

**Private and replaceable after proof and measurement:**
- the ready-queue implementation and batch sizes;
- the placement metric and tie-break;
- pool sizing advice;
- ring sizing above the minimum;
- splitting a completion cell out of a region.

**Fixed:**
- one consumer per operation;
- producer quiescence;
- home-lane affinity;
- no early backing release;
- explicit provider costs;
- task-local budget failure;
- a region's logical end;
- lossless losers;
- signal grant semantics;
- committed entry;
- trigger publication before induced cancellation.

**Unsupported:**
- safe detached tasks;
- forced thread kill;
- a hidden reactor or pool;
- a universal Future;
- unbounded scheduler allocation;
- hard real-time deadline bounds;
- migratory NoSend tasks;
- guaranteed completion of arbitrary foreign work.

io_uring excludes multishot and linked requests, SQPOLL, IOPOLL and deferred
taskrun until a revised ticket and rights model has native evidence.

## 9. Acceptance versus completion

The owner ratified the design and this plan as the common implementation
contract; that is not a proof that no gap remains. When a model, deterministic
test or native test produces a counterexample, fix the owning protocol and its
evidence first. Never weaken a verifier, guess a fallback or claim earlier
qualification. Capability ledgers advance only from the sprints' evidence.

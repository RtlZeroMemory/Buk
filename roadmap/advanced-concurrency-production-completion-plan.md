# Advanced-concurrency completion inventory — ADV-CONC-003 continuation

**AT1 reconciliation, 2026-09-25:** accepted internal protocols now live in
[Runtime machinery](../std/runtime-machinery.md), with execution ordered by
[the async implementation slices](async-threading-machinery-proposal-plan.md).
This inventory retains historical evidence and unaffected acceptance, not an
alternative protocol. Its earlier queueCapacity/per-call hostwide exhaustion,
Select allocation/silent-loser-disposal and provider assumptions are superseded
by those canonical owners. A0 is an uncompleted implementation gate, not a
qualification claim made by the design freeze.

**Scheduling update, 2026-09-06:** this file retains unfinished acceptance and
historical checkpoints. The [roadmap](roadmap.md) now owns execution order and
the [autonomous executor goal](autonomous-product-execution-goal.md) owns the
per-slice implement/review/validate/commit/push loop. CORE-EXPR-001 is already
published. Restore CORE-BASELINE-001 and the relevant resource/closure acceptance
before resuming dependent runtime breadth. Do not replay completed checkpoints or wait to
publish until this whole inventory is complete.

> **Current repair checkpoint (`ADV-CONC-003-R1`)**: Slices 0-4 are sealed by a
> verified backend-independent runtime/async plan, authenticated async companion
> identity, true borrowed closure environments, bounded affine disjointness,
> deterministic execution/solver telemetry, and an intrusive constant-time frame
> free list. `DriveExecution` is retired. This does not complete later advanced
> async/Thread/Channel slices and does not mint an S3 receipt.

**Generated**: 2026-08-30
**Estimated complexity**: Very high
**Implementation checkpoint**: `f7a3b4318a21e1be41df91a30e6fe4d3f7cd3954`
**Checkpoint commit**: `Checkpoint ADV-CONC-001 production foundation work`

Start from the actual current main/checkpoint and verify its evidence. The
recorded implementation checkpoint is historical, not a required checkout or
reset target. All unfinished ADV-CONC-001/002/003 acceptance survives the new
schedule; each new slice uses the current executor publication loop.

## Mission

Finish every unfinished requirement of `ADV-CONC-001`, and additionally make
the compiler/Std/platform/package foundation production-real:

1. finish callable semantics and the currently exposed generic ownership fault;
2. eliminate compiler workarounds, compatibility exceptions, application or
   Std shims, fake intrinsics, placeholder implementations, and test-only
   production routes;
3. move every capability that Buk can express into ordinary modular Buk Std
   source backed by real POSIX or WinAPI FFI;
4. retain compiler-owned operations only when they are irreducible language,
   safety, ABI, or code-generation semantics, with an explicit canonical owner
   and hostile verification;
5. complete deterministic packaging and the package manager as the final
   production route;
6. finish Advanced Concurrency, Rift, Weave, Beacon, Windows native evidence,
   Linux Docker evidence, review, truth reconciliation, and exactly one final
   S3 publication validation.

The result must be suitable for real software. A dogfood failure that exposes a
generic, ownership, cleanup, callable, projection, package, ABI, or platform
fault is a compiler/product defect to repair at its unique owner. It is never a
reason to weaken verification or special-case the dogfood.

## Non-negotiable production law

For every issue found:

- trace all callers and sibling paths;
- identify the canonical semantic/compiler/Std/package owner;
- implement the long-term invariant there;
- add the smallest executable regression that fails without the fix;
- delete the workaround, compatibility rule, old route, and debug residue;
- re-run the focused proof before continuing.

Forbidden outcomes include:

- verifier exemptions for a phase, function, type name, package, or dogfood;
- hard-coded numeric identities or symbol names used as semantic proof;
- accepting absent/stale owner types because a signature looks familiar;
- compiler recognition of ordinary Std methods by spelling;
- host-language implementations standing in for Buk Std functionality that Buk
  and FFI can express;
- `not Windows => Linux` target selection;
- one monolithic FFI/platform file;
- fallback to System allocation, hidden threads, hidden pools, hidden detach,
  hidden cloning, or hidden discharge;
- parallel parser, binder, HIR, MIR, projection, backend, package, ownership,
  borrow, race, or concurrency routes;
- `Legacy`, `Old`, `New`, `V2`, `Compat`, temporary dual paths, or retained
  replacements;
- diagnostics containing session-specific IDs, nearby dumps, or internal debug
  snapshots;
- marking capability truth implemented/validated before executable evidence.

## Required context

Read before editing:

- `AGENTS.md`, `AI.md`;
- `status/project-state.json`, `status/compiler-architecture.json`, all relevant
  language/Std capability ledgers;
- `roadmap/roadmap.md`, `roadmap/design-freeze.md`,
  `roadmap/borrow-checker-finishing.md`, and the Phase-8 checkpoint report;
- `language/constitution.md`, `language/source-ergonomics.md`,
  `language/modules-packages.md`, `language/borrowing.md`,
  `language/ownership.md`, `language/concurrency.md`,
  `language/async-execution.md`, `language/generics-interfaces.md`,
  `language/unsafe-ffi.md`, and `language/arrays.md` when relevant;
- `compiler/semantic-context.md`, `compiler/hir.md`, `compiler/mir.md`,
  `compiler/borrow-solver.md`, `compiler/projection-interface.md`, and
  `compiler/diagnostics.md`;
- `std/native-threading.md`, `std/synchronization.md`,
  `std/runtime-async.md`, `std/foundation-api.md`;
- `development/buk-code-standards.md`, `development/fsharp-code-standards.md`,
  `development/testing-strategy.md`, `development/validation-policy.md`,
  `development/agent-workflow.md`, `development/dogfood.md`, and
  `roadmap/history/goal-authoring.md`;
- the exact implementation and tests at the starting commit.

Use `pwsh ./tools/buk.ps1 ...` as the sole build/test/package/validation entry
point. Preserve the one-writer and one-owner laws. Use focused S0/S1 checks
while editing. Each publication slice runs one selected S3 after its tracked
content is settled and reviewed. References below to the final whole-inventory
S3 mean the advanced-concurrency closure gate; they do not defer intermediate
reviewed commits/pushes or override the current roadmap's prerequisite order.

## Captured checkpoint state

The starting commit is intentionally a WIP checkpoint, not a green milestone.

Known completed or materially advanced work includes:

- modular Windows/Linux `Std.Sys.*` packages for arguments, console,
  environment, files, process, scheduling, mutex, rwlock, threading, and time;
- split `Std.Platform` Windows/Linux source;
- `Std.Thread`, `Std.Sync`, Runtime concurrency work, bounded Channel work, and
  early Weave dogfood;
- package locks, deterministic package graph work, Linux Docker tooling, and
  platform package selection work;
- callable `noalloc` contract propagation, function-address support, projection
  cohort changes, generic structural callable specialization, and nested generic
  function-address materialization;
- MIR typed intrinsic cleanup action, concrete generic cleanup
  canonicalization, strict imported cleanup ownership, referenced-import
  pruning, and semantic cleanup protection on Panic edges;
- a new semantic `MirRetireLocal` instruction intended to represent full
  product-pattern decomposition ownership without abusing value transfers.

Known immediate red gate:

```powershell
pwsh ./tools/buk.ps1 test --filter "DisplayName~bounded Channel"
```

The last observed failure was:

```text
ConsumerVerification "MIR056 invalid storage transfer placement"
```

The failure arose after direct consuming decomposition of
`ChannelEndpoints { Sender, Receiver }` exposed that both fields moved but the
empty MustDrop aggregate was not retired before a Panic-capable call. Do not
remove the test or exempt Channel. Finish `MirRetireLocal` as an authenticated
semantic ownership operation, or replace it with a smaller coherent final
model if investigation proves another existing owner already expresses the
same invariant.

The starting commit contains temporary diagnostic amplification and must be
cleaned before settlement. At minimum inspect:

- `src/Buk.Compiler/Service.fs` for the hard-coded application/type/function ID
  debug augmentation around `Pipeline.instantiate`;
- verbose `MIR009`, `MIR013`, `MIR027`, `MIR055`, `MIR056`, and `MIR078`
  diagnostics in `src/Buk.Mir/Mir.fs`;
- every temporary compatibility or fallback branch introduced while pursuing
  generic cleanup/callable ownership.

The final diagnostic must be stable, concise, source-linked where appropriate,
and contain no session-specific identity dump.

## Governing semantic laws

Preserve all frozen laws from `ADV-CONC-001`, including:

- one typed least-fixed-point ownership/borrow/concurrency solver;
- Look / Change / Take; explicit Shared/Weak; no lifetime glyphs, runtime borrow
  counters, `Pin`, general SMT, implicit Clone, or implicit Shared;
- structured work ownership, no detached safe work, cancellation request is not
  drain, one Iterator, colorless execution, explicit `await`;
- one authenticated `.bki` public truth, one compiler pipeline, one backend;
- exact Windows x64 and Linux x64 target lanes, with unsupported targets failing
  closed before target-specific lowering;
- Normal Buk first-party source and the canonical fixed-array/SmallList/
  OwnedArray/List taxonomy;
- no hidden allocator, thread pool, resource cleanup, or platform fallback.

When Buk becomes capable of expressing a compiler-hosted capability, migrate it
to its final Buk Std owner and delete the compiler implementation in the same
coherent change. Compiler ownership is permanent only for irreducible syntax,
typing, safety proof, IR, ABI, code generation, or bootstrap trust.

## Sprint 0 — Reproduce and finish the current ownership/callable gate

**Goal**: restore a strict, buildable, focused-test-green compiler before adding
new breadth.

### Task 0.1 — Reproduce the checkpoint exactly

- Run `pwsh ./tools/buk.ps1 build` because the last diagnostic-only edit was
  checkpointed without a post-edit build receipt.
- Run the bounded Channel focused test above.
- Record the exact phase/function/block/instruction responsible for `MIR056`
  without retaining ad-hoc dumps in production diagnostics.

**Acceptance**:

- the failure is explained from source pattern through HIR, MIR, ownership
  dataflow, cleanup flow, primitive erasure, and LLVM reachability;
- no code is changed until all sibling producers/consumers of the affected MIR
  instruction are enumerated.

### Task 0.2 — Complete full-product move ownership

- Make consuming product-pattern decomposition explicitly retire the emptied
  aggregate exactly once.
- Authenticate retirement only when all fields of the exact nominal owner were
  moved on that successful path.
- Preserve partial moves, nested patterns, guards, alternate arms, failure,
  Panic, loops, cleanup registration/disarm, and source-free specialization.
- Ensure the semantic marker is removed before CodegenReady and can never reach
  LLVM emission.

**Acceptance**:

- full two-field MoveOnly/MustDrop decomposition passes across a Panic-capable
  call;
- partial field moves remain rejected or retain the correct residual obligation;
- forged `MirRetireLocal`, wrong owner type, missing field, duplicated field,
  early retirement, and post-retirement use reject;
- the bounded Channel test reaches its next real gate or passes;
- focused MIR/HIR regressions cover this without Channel-specific logic.

### Task 0.3 — Finish callables

- Close parser/binding/HIR/MIR/projection/API-diff/source-free support for
  callable effects, function addresses, closed thunks, captures, generic
  specialization, and ownership.
- Validate that a closure/function address assigned to a `noalloc`,
  `nonblocking`, `no_panic`, or `no_trap` callable actually satisfies every
  promised effect.
- Ensure nested callable types inside generic fields/cases specialize to the
  unique concrete structural callable identity.
- Ensure callback targets create and select concrete generic function
  applications; no symbolic target reaches instantiated MIR or LLVM.

**Acceptance**:

- source-present and source-free callable tests are identical;
- hostile `.bki`, HIR, and MIR callable contracts fail closed;
- the Channel discharge callback uses the public callable contract with no
  compiler spelling knowledge;
- all callable-focused tests and the bounded Channel test pass.

**Sprint validation**:

- `pwsh ./tools/buk.ps1 build`;
- focused callable, projection, MIR verifier, ownership, Shared/Weak, and
  bounded Channel tests.

## Sprint 1 — Whole-compiler production audit and de-shimming

**Goal**: inventory every compiler/Std shortcut, classify it, and remove every
non-production implementation.

### Task 1.1 — Build the executable inventory

Search implementation, tests, generated plans, projections, and first-party Buk
for at least:

```text
intrinsic shim compat compatibility legacy temporary workaround fallback
placeholder stub synthetic special-case hard-coded TODO FIXME not implemented
test-only trusted name LinkName FunctionId TypeId
```

Also inspect all compiler-known unary/binary operations, trusted Std identities,
native symbol selection, package fallbacks, generated cleanup functions, and
host-language implementations of public Std behavior.

For each finding record exactly one classification:

1. irreducible compiler primitive;
2. expressible Buk functionality to migrate to Std;
3. correctness bug/workaround to repair at the owner;
4. legitimately deferred frozen design that must remain unimplemented and
   truthfully reported.

No finding may be closed by renaming it.

### Task 1.2 — Minimize irreducible compiler primitives

For every retained compiler primitive require:

- a unique semantic owner and stable identity;
- an explicit reason ordinary Buk+FFI cannot express it;
- typed HIR/MIR representation rather than a magic source name;
- phase admission and hostile verifier tests;
- projection/ABI/backend behavior where public;
- no alternative ordinary-call route;
- a documented migration trigger if it is bootstrap-temporary.

Examples that may remain only if proven irreducible include raw language
ownership markers, checked arithmetic/control edges, ABI-level atomics, async
frame operations, and platform ABI lowering. Ordinary files, processes,
environment, console, clocks, mutexes, rwlocks, threads, scheduling, and package
behavior do not qualify merely because they were historically compiler-hosted.

### Task 1.3 — Delete workaround logic

- Remove phase exemptions, same-family cleanup compatibility, inferred matches
  by names, stale-ID acceptance, debug-only nearby searches, and unique-test
  branches.
- Restore strict exact-owner/signature/phase validation after root fixes.
- Delete obsolete generated cleanup/import artifacts when typed MIR operations
  own the semantics.
- Keep import pruning reachability-based and include function addresses,
  closures, direct invokes, static cleanups, and retained conformance bindings.

**Acceptance**:

- an auditable inventory maps every retained primitive to an owner and test;
- zero unclassified shim/workaround/placeholder findings;
- zero app/package-specific compiler behavior;
- zero compatibility route retained;
- all hostile verifier and projection tests remain strict.

**Sprint validation**:

- build plus the complete Semantics, MIR verifier, Projection, Backend, FFI,
  Native, package, and focused dogfood suites.

## Sprint 2 — Real modular WinAPI/POSIX Std implementation

**Goal**: all expressible Std/platform functionality is ordinary Buk using real
native APIs through the completed FFI.

### Task 2.1 — Audit modular platform packages

Audit and finish the feature packages, keeping one package/module family per
domain:

- `Std.Sys.Arguments`;
- `Std.Sys.Console`;
- `Std.Sys.Environment`;
- `Std.Sys.Files`;
- `Std.Sys.Process`;
- `Std.Sys.Scheduling`;
- `Std.Sys.Sync.Mutex`;
- `Std.Sys.Sync.RwLock`;
- `Std.Sys.Threading`;
- `Std.Sys.Time`;
- public composition in `Std.Platform`, `Std.Thread`, `Std.Sync`, and
  `Std.Runtime`.

Do not recreate `Std.Sys` as a monolith. Shared ABI declarations may live only
in a genuinely shared narrow owner; feature behavior remains feature-local.

### Task 2.2 — Windows vertical

- Use actual WinAPI declarations, exact scalar/handle/layout/calling-convention
  types, last-error rules, ownership, cleanup, and UTF-16 boundaries.
- Cover files/directories, process creation/wait/exit, arguments, environment,
  console I/O, monotonic/wall time, native threads, mutex/rwlock, scheduling,
  and required runtime wake primitives.
- No .NET/System.IO/System.Diagnostics implementation may stand behind public
  Buk Std behavior.

### Task 2.3 — Linux vertical

- Use actual POSIX/Linux libc/pthread declarations with exact ABI and errno
  behavior.
- Build, link, and execute inside the repository Docker lane; WSL may be used
  for focused diagnosis but Docker is required publication evidence.
- Cover the same admitted functional contract as Windows where the frozen API
  promises portability; platform-specific behavior must be explicit.

### Task 2.4 — FFI safety and source-free parity

- Ensure unsafe authority is localized at reviewed native boundaries.
- Verify cleanup, ownership-returning failure, partial initialization, handle
  invalid values, short I/O, EINTR where applicable, races, and encoding.
- Ensure every public contract survives `.bki` without dependency source.

**Acceptance**:

- real native side effects prove every domain on Windows and Linux;
- unsupported targets reject before platform lowering;
- no compiler shim or host fallback implements these APIs;
- package/module separation remains domain-based.

## Sprint 3 — Final package manager and packaging

**Goal**: one deterministic production package route from manifest to packaged
artifact and source-free consumer.

### Task 3.1 — Finish manifest and resolution semantics

- Implement the frozen `language/modules-packages.md` contract completely.
- Resolve transitive dependencies, exact versions/sources, platform overlays,
  public/private edges, features if admitted, and cycles deterministically.
- Canonicalize package identity independently of machine path.
- Reject ambiguous modules, duplicate identities, invalid target overlays,
  stale locks, graph cycles, missing files, and dependency confusion cases.

### Task 3.2 — Final lockfile behavior

- Make lock generation/update/check deterministic and atomic.
- Bind every dependency and platform selection to authenticated content/trust
  identity as designed.
- Offline locked builds must not silently resolve new content.
- Delete any resolver fallback or second package path.

### Task 3.3 — Implement packaging artifacts

- Finish `bukc package` as the one packaging entry point.
- Package the exact public projection, target companions, native link inputs,
  metadata, licenses/declared files, and reproducibility identity required by
  the frozen owner.
- Consume the artifact from a clean source-free package in both admitted target
  lanes.
- Ensure deterministic bytes or a documented deterministic content identity
  where container metadata prevents byte identity.

### Task 3.4 — Package hostile and lifecycle tests

- Cover tampering, traversal, symlink/reparse escape, case collisions,
  malformed archives, stale projection cohort, wrong target, missing native
  library, conflicting versions, and interrupted writes.
- Verify diagnostics contain stable package/module/source context.

**Acceptance**:

- no alternate resolver/loader/package route remains;
- checked-in locks are current and reproducible;
- Rift, Weave, Std, and later Beacon build through the final package route;
- clean source-free consumers run on Windows and Linux Docker.

## Sprint 4 — Reconcile and finish the original Phase-8 foundation

**Goal**: retain every unfinished `ADV-CONC-001` repair criterion before relying
on the foundation for concurrency.

Complete and adversarially prove:

- operational authenticated `Disjoint` through source/HIR/MIR/projection/local
  place mapping/the one solver;
- bounded constants, checked `usize` affine ranges, control-flow inequalities,
  canonical half-open ranges, split/chunk contracts, and demand-driven proof;
- edge/path-sensitive conditional loans across branches, failures, Panic,
  loops, backedges, and lending Iterator filters;
- discriminant-sensitive payload places, strong updates, partial move and
  reinitialization, MustDrop, failure, and Panic obligations;
- static raw-pointer provenance continuity and irreversible loss through
  unsupported/foreign/integer transforms;
- Shared/Weak control-block and payload claims, sibling strong-claim-backed
  views, final strong/final weak behavior, overflow/underflow rejection, exactly
  once observable payload cleanup, allocator capture, and source-free parity;
- solver telemetry and a bounded pathological case;
- exact target classification with unsupported triples failing closed.

**Acceptance**: all 13 corresponding foundation acceptance items from
`ADV-CONC-001` are executable and green; no concurrency-specific checker was
introduced.

## Sprint 5 — Honest Rift and permanent dogfood harness

**Goal**: restore real application pressure and one reusable product-validation
lane.

- Restore Rift as a deterministic file/directory comparison CLI with exit 0
  equal, 1 difference, 2 usage/operational failure.
- Remove synthetic feature exercises from Rift; move coverage to focused tests
  or natural dogfood.
- Finish mechanical `dogfood/*/buk.toml` discovery, one xUnit `Dogfood` trait,
  build/run coverage enforcement, source-free package builds, supported native
  execution, deterministic output, and solution/source registration checks.
- Finish Weave as a deterministic dependency-graph analyzer naturally using
  Shared/Weak, HKT constructor abstraction, sealed specialization, borrowing,
  and source-free packages. Redesign the application rather than insert
  ceremonial feature calls if any use is unnatural.

**Acceptance**: Rift and Weave are public-Std-only real applications and the
common dogfood lane detects any checked-in application without coverage.

## Sprint 6 — Advanced Concurrency language and native Thread core

**Goal**: implement canonical crossing and structured native thread ownership
through the existing solver.

- Implement/project/authenticate Send, Share, Sync, ThreadLocal, NoSend, and
  NoSuspend from real ownership/backing/field/cleanup/FFI facts; names prove
  nothing, Sync implies Share, and Shared alone implies neither.
- Implement `Thread.Scope`, scoped borrowed capture, owned `Thread.Spawn`,
  `ThreadHandle[T,E]`, consuming `Join`, Completed/Failed/Panicked, no safe
  detach, honest start failure, MustDrop handle, blocking classification, and
  source-free parity.
- Require Share+backing for immutable scoped borrow, Send for moved capture,
  authenticated Disjoint for mutable capture, and block conflicting parent
  access/rewind/reset/move until drain.
- Use real Windows native threads and the corresponding POSIX lane; preserve
  Panic cleanup/reporting and fatal Trap.

**Acceptance**: hostile crossing facts reject; native scoped/thread behavior is
executable on Windows and Linux Docker; no child can outlive its owner safely.

Slice 5 executable evidence: `ADVCONC003S5.thread-unscoped-native`,
`ADVCONC003S5.thread-scope-native`, `ADVCONC003S5.thread-crossing`,
`ADVCONC003S5.thread-panic-containment`, `ADVCONC003S5.thread-source-free`,
`ADVCONC003S5.thread-abi-identity`,
`ADVCONC003S5.thread-no-hidden-allocation`, and
`ADVCONC003S5.thread-primitive-retirement`.

## Sprint 7 — Synchronization, atomics, and lock-order analysis

**Goal**: finish the frozen blocking synchronization and atomic vertical.

- Complete Mutex/RwLock callback and guard surfaces, MoveOnly/MustDrop,
  guard-backed views, NoSend+NoSuspend, poisoning/repair/IntoInner, typed-failure
  release, read/write Panic distinction, and non-reentrant write ownership.
- Complete Once retry-after-typed-failure and recursion rejection.
- Implement only the compiler-owned AtomicValue/AtomicInteger domain with exact
  Load/Store/RMW/CompareExchange order validation and exact LLVM order; no safe
  atomic raw pointers or hidden defaults.
- Implement stable typed lock identity and call-composed source-free summaries,
  distinguishing recursion, proven cycle, possible dynamic cycle, and unknown.
- Make `buk explain concurrency`/concurrency-map consume the same facts.

**Acceptance**: native Windows/Linux synchronization tests, exact LLVM atomic
tests, hostile order tests, and lock-order positive/negative/source-free tests
all pass.

## Sprint 8 — Runtime concurrency breadth

**Goal**: deliver resource-safe runtime primitives through ordinary Buk Std and
real platform APIs.

- Finish bounded Channel Sender/Receiver, suspending Runtime Mutex, Semaphore
  and suspension-safe Permit, ManualResetSignal, cancellation races,
  deadline-domain behavior, BlockingExecutor interaction, and the minimum real
  concurrent worker topology.
- Preserve exactly one terminal ownership state in every send/receive/cancel/
  close/drain race.
- Never lose, duplicate, implicitly clone, or silently discharge an
  obligation-bearing payload.
- Do not invent a public identity system if a frozen generative-domain
  dependency is genuinely required; apply the canonical blocked rule only for
  that exact contradiction.

**Acceptance**: bounded pressure, close, last-sender, cancellation-before/
after-dequeue, worker failure/Panic, deadlines, and source-free tests are green
under repeated native execution.

## Sprint 9 — Beacon concurrency dogfood

**Goal**: add `dogfood/Beacon`, a deterministic concurrent directory manifest
and checksum analyzer.

- Implement `beacon <root> --workers N` using bounded work/result Channel and
  structured workers.
- Use Shared immutable configuration, optional Weak observer, atomic counters,
  Once initialization, and synchronization only where naturally required.
- Exercise real filesystem errors, bounded capacity, cancellation/drain,
  resource cleanup, and deterministic final sorting.

**Acceptance**:

- one and multiple workers produce byte-identical output;
- empty/nested/hostile supported paths, operational failure, pressure, worker
  failure/Panic containment, no lost/duplicate work, repeated determinism, and
  source-free public-Std-only builds pass on Windows and Linux Docker.

## Sprint 10 — Architecture, cleanup, review, and publication

**Goal**: settle one production architecture and publish only after adversarial
proof.

### Task 10.1 — Logical-owner reconciliation

- Keep Binding as orchestration/name/type binding rather than the implementation
  site for every subsystem.
- Move coherent HKT, specialization, Shared/Weak claim, crossing, callable, and
  concurrency semantics to their actual logical owners without facade-only
  splits or empty future projects.
- Keep HIR/MIR/projection autonomous and preserve the physical assembly DAG
  unless measured dependency/build pressure justifies a split.

### Task 10.2 — Zero-stale cleanup

- Remove all temporary diagnostics, instrumentation, commented code, stale
  trusted hashes, old package files, obsolete `Std.Sys`, alternate routes, and
  unused compiler primitive cases.
- Update trusted Std/projection hashes only from settled tracked source.
- Reconcile machine truth only from real implementation and evidence.

### Task 10.3 — Settled adversarial review

Perform independent read-only review lenses for:

1. compiler shim/intrinsic inventory and migration decisions;
2. callable/generic specialization and function-address closure;
3. MustDrop/product/partial-move/Panic cleanup;
4. borrow/Disjoint/range/path soundness;
5. provenance and hostile IR/projection;
6. Shared/Weak lifecycle and allocator identity;
7. crossing and structured thread lifetime;
8. Channel/cancellation ownership races;
9. locks/poison/repair/Once;
10. atomic order and LLVM mapping;
11. lock-order precision;
12. FFI ABI/error/cleanup on Windows and Linux;
13. package resolution, locking, artifact integrity, and source-free use;
14. target classification and native plans;
15. compiler allocation/performance and mega-owner growth;
16. Rift/Weave/Beacon realism;
17. Buk-source ergonomics using `development/buk-code-standards.md`;
18. stale/duplicate route search.

Classify every finding confirmed, rejected with concrete reason, duplicate, or
future frozen-design question. Fix every confirmed finding strategically and
perform targeted re-review.

### Task 10.4 — Final evidence and publication

After all changes and reviews are settled:

1. run focused checks and the selected S1 profile until green;
2. reconcile capability/project/compiler truth;
3. run exactly one final S3 `advanced-concurrency` profile on settled tracked
   content;
4. record the receipt and tracked-content identity;
5. commit the final report and evidence;
6. push clean `origin/main`.

Do not run an early S3 “to see what fails.”

## Testing strategy

- One smallest focused regression per non-trivial root fix.
- Hostile tests for every trust boundary: source, HIR, MIR, `.bki`, package,
  ABI, and native input as applicable.
- Source-present/source-free parity for every public generic, callable,
  concurrency, Std, and package contract.
- Windows x64 native execution for the admitted Windows lane.
- Linux x64 Docker build/link/run for every platform/runtime/dogfood capability.
- Repeated stress for races, but deterministic assertions and bounded runtime.
- Performance/telemetry evidence for solver, projection/package resolution,
  compile time, and representative dogfood.

## Final binary acceptance

This goal closes only when all are true:

1. every original `ADV-CONC-001` acceptance item is implemented and green;
2. full product-pattern moves, partial ownership, Panic, and cleanup are sound;
3. callables are complete across syntax, effects, generics, projection, MIR,
   LLVM, source-free use, and hostile verification;
4. every compiler shim/intrinsic/workaround finding is classified and every
   expressible or non-strategic one is removed;
5. retained compiler primitives are irreducible, typed, owned, verified, and
   tested—never recognized by ordinary Std spelling;
6. files/process/environment/arguments/console/time/scheduling/threading/
   synchronization use real modular WinAPI/POSIX FFI Buk implementations;
7. Windows native and Linux Docker lanes execute real effects;
8. unsupported targets fail closed;
9. the package manager, lockfile, packaging artifact, and source-free consumer
   route are deterministic, hostile-tested, and singular;
10. Rift is honest, the common dogfood harness is permanent, Weave is natural,
    and Beacon is deterministic;
11. crossing, native threads, locks, Once, atomics, lock-order, Channel, runtime
    synchronization, cancellation, and deadlines satisfy the frozen semantics;
12. no second parser/binder/IR/projection/backend/package/borrow/race/concurrency
    route exists;
13. no compatibility, fallback, placeholder, debug, or app-specific compiler
    path remains;
14. all confirmed adversarial findings are fixed and re-reviewed;
15. Buk-source ergonomics review has no confirmed unresolved finding;
16. machine truth matches implementation and evidence;
17. exactly one final S3 receipt exists for settled tracked content;
18. final `origin/main` is pushed and clean.

## Explicit non-scope

Do not implement unrelated future breadth unless an unavoidable already-frozen
dependency requires the smallest coherent substrate:

- general Meta or quoted-provider implementation;
- open sums or broad public generative domains;
- TZDB/globalization, SIMD, ParallelIterator/general parallel iteration;
- type lambdas without real dogfood justification;
- LTO/PGO, macOS, general deadlock theorem proving, public fences, safe atomic
  pointers, runtime borrow/provenance sanitizer, GC, or Shared cycle collection.

This non-scope never permits a fake implementation of functionality that is in
scope. Leave deferred capability truth deferred rather than simulating it.

## Risks and gotchas

- The checkpoint is broad and contains temporary diagnostic code. Remove it only
  after the underlying failure has a focused regression, or diagnosis will be
  lost without proof.
- Generic IDs differ across projections and compilations. Any fix relying on a
  numeric ID or incidental type/function name is invalid.
- Typed MIR intrinsics are not automatically forbidden, but each must pass the
  irreducibility test. Public Std behavior belongs in Buk whenever FFI makes it
  expressible.
- Import pruning must retain all semantically reachable indirect targets;
  under-retention can appear green until source-free callbacks/conformances run.
- Pattern retirement cannot collapse partial move state into whole-owner death.
  Authenticate exact full decomposition only.
- Do not update trusted hashes repeatedly during edits; settle source first.
- Do not use host Windows success as Linux evidence; Docker execution is
  mandatory.
- Do not let packaging introduce a second resolver or archive-specific semantic
  truth.

## Rollback and recovery

The published WIP checkpoint is `f7a3b4318a21e1be41df91a30e6fe4d3f7cd3954`.
Use ordinary forward fixes and small commits. Never reset away user work or
rewrite published `main`. If a slice must be abandoned, revert only its exact
commits, preserve the checkpoint, and leave machine truth unadvanced.

## Blocked rule

Do not stop because the goal is large, a test exposes another compiler defect,
package/LLVM work is inconvenient, or dogfood requires migration. Those are
the goal.

Stop as BLOCKED only after exhausting already-authorized strategic
implementations and identifying the smallest exact case where:

1. canonical owners require contradictory public semantics;
2. completion requires a genuinely new public language decision outside the
   frozen corpus; or
3. an external platform/toolchain authority prevents executable proof.

Otherwise continue repair → implementation → focused proof → review → fixes →
single S3 → evidence → commit → push.

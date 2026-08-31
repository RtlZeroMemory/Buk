# Phase 6 Async Core closure

The Phase-6 receipt validated its published tracked-content checkpoint for
`x86_64-pc-windows-msvc`; it does not validate the current tree. The
inference-first compiler and Std inputs have since reopened this capability, so
Async Core is implementation-active until its canonical containment surface is
settled and new terminal evidence exists. The sections below describe the
historical checkpoint and must not be read as current machine truth.

## Delivered surface

The language has one colorless execution dimension: `Direct`, `Suspending`, and
`Selectable`. Body execution is inferred by deterministic fixed point across
ordinary, recursive, generic, interface, Iterator, closure, and imported calls.
`await` and `await for` are explicit suspension markers over ordinary semantic
results; no Future, Task, Promise, Poll, Pin, generator, yield, or second
Iterator family exists.

HIR carries resolved execution, await, capture, crossing, and ceiling facts and
rejects forged metadata. MIR retains the five states `SemanticGeneric`,
`Instantiated`, `Specialized`, `Primitive`, and `CodegenReady`. Specialization
erases Direct awaits before primitive lowering. Suspending functions receive an
exact liveness-derived frame plan; unsafe raw views and `NoSuspendWhileLive`
values crossing a suspension are rejected. Primitive lowering emits verified
suspend points, and only verified CodegenReady MIR reaches LLVM.

`Std.Runtime` is an ordinary source-free Buk package. Its initial surface
contains `RuntimeConfig`, `RuntimeHost`, domain-typed monotonic deadlines,
`Operation`, `ExternalCompleter`, `IoBuffer`, `Scope`/`Child`,
`BlockingExecutor`, `Select`, and `DrainSet`. Owners are MoveOnly/MustDrop where
terminal observation, drain, or containment transfer is required. Operation
completion data remains data, including a result-shaped payload; typed failure
is not introduced by await.

The admitted runtime is native, explicit, bounded, and single-worker. The
authenticated suspension primitive yields with the current Windows runtime;
closed `RuntimeHost.Run` and `Scope.Spawn` work lowers through compiler-owned
typed thunk identity rather than CLR Task/ThreadPool or a user-erased callback.
Queue capacity is explicit, unsupported worker topologies diagnose, Scope
capacity rejection returns the unstarted work owner, and Direct programs do not
link the runtime package or suspension symbol.

Projection publishes inferred execution contracts and the private generic
closure needed to specialize them. A source-free A -> B -> C dependency chain,
generic closed Scope work, hostile execution mutation, and Direct specialization
are covered by executable tests. Asymmetric process-local ProjectionAuthority
remains unchanged.

## Adversarial findings fixed

- async frame instruction indexes are recomputed after cleanup expansion;
- ownership-producing MIR calls retain validated MustDrop provenance;
- imported generic type/function applications and private conformance closure
  remain concrete and source-free without exporting dependency declarations as
  the current package API;
- Direct specialization removes runtime suspension/link dependencies;
- pending Select losers are represented in the returned DrainSet;
- call-authority checking distinguishes disjoint fields, removing a temporary
  Std.Platform local that exposed compiler ceremony;
- Rift names its Kernel `From` dependency explicitly instead of relying on a
  transitive projection side effect;
- malformed HIR/MIR phase, frame, and execution facts remain rejected.

The settled production Buk source was reviewed under the mandatory
Buk-source-ergonomics lens. No forwarding catches, Future-style operation
wrappers for ordinary calls, alternate Iterator, allocator-specific `using`,
recursive resource-array cleanup, compatibility paths, or public future-phase
surface were retained.

## Evidence and measurements

- release compiler/test build: 0 warnings and 0 errors; observed incremental
  runs were 7-21 seconds depending on the changed F# owner;
- complete test suite before terminal validation: 438/438 in 23 seconds;
- focused Async suite after adversarial fixes: 23/23 in 4 seconds;
- native Runtime object observed at 3,210 bytes; representative suspending test
  object at 2,389 bytes and executable at 20,992 bytes;
- representative Direct objects were 729-1,665 bytes and executables
  3,584-4,608 bytes;
- the Direct-erasure test verifies absence of both `SwitchToThread` and
  `Buk.Std.Runtime.obj`;
- native evidence covers suspended/resumed execution, RuntimeHost containment,
  Scope/Child completion/failure/Panic/capacity, Operation completion and
  cancellation drain, deterministic Select, retained IoBuffer backing, monotonic
  deadline domain mismatch, Rift behavior, and source-free Rift compilation.

These are regression measurements, not throughput, latency, fairness, or
optimization claims.

## Nonclaims

Phase 6 does not add Supervisor/ServiceHandle, Channel, runtime locks,
Semaphore, signals, native Thread, Shared/Weak, atomics, parallel iteration,
general FFI, HKT, general meta, SIMD, LTO/PGO, broader target support, or tooling
productization. Multi-worker scheduling and broader blocking/IO adapters remain
later runtime breadth. Phase 7 C/FFI remains `designed-implement-later` and was
not started.

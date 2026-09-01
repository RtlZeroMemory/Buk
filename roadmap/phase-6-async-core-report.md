# Phase 6 Async Core closure

The Phase-6 receipt and its recorded counts validate only their published
tracked-content checkpoint for `x86_64-pc-windows-msvc`; they do not validate the
current tree. This report is reconciled to the current Slice-4 boundary: language
Async Core is implemented, while broader Std async remains implementation-active
until its canonical containment surface and terminal evidence exist.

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

`Std.Runtime` is an ordinary source-free Buk package. The current production
surface in this capability is `RuntimeConfig`, `RuntimeHost`, and cooperative
runtime yield. Later runtime declarations remain ledger-blocked and unpromoted;
their partial regressions are not production evidence. The suspending
`Scope`/`Child` route is explicitly rejected before code generation until its
owning slice replaces that declaration in place.

The admitted runtime is native, explicit, bounded, and single-worker. The
authenticated suspension primitive and closed `RuntimeHost.Run` work lower
through compiler-owned typed thunk identity rather than CLR Task/ThreadPool or
a user-erased callback. Queue and frame capacity are explicit, unsupported
worker topologies diagnose, and Direct programs do not link the runtime package
or suspension symbol.

Projection publishes inferred execution contracts and the private generic
closure needed to specialize them. Source-free generic RuntimeHost chains,
hostile execution and structural-graph mutation, and Direct specialization are
covered by executable tests. Asymmetric process-local ProjectionAuthority
remains unchanged.

## Adversarial findings fixed

- async frame instruction indexes are recomputed after cleanup expansion;
- ownership-producing MIR calls retain validated MustDrop provenance;
- imported generic type/function applications and private conformance closure
  remain concrete and source-free without exporting dependency declarations as
  the current package API;
- Direct specialization removes runtime suspension/link dependencies;
- call-authority checking distinguishes disjoint fields, removing a temporary
  Std.Platform local that exposed compiler ceremony;
- Rift names its Kernel `From` dependency explicitly instead of relying on a
  transitive projection side effect;
- malformed HIR/MIR phase, frame, and execution facts remain rejected.

The settled production Buk source was reviewed under the mandatory
Buk-source-ergonomics lens. No forwarding catches, Future-style operation
wrappers for ordinary calls, alternate Iterator, allocator-specific `using`,
recursive resource-array cleanup, or compatibility paths were introduced.
Unpromoted future-phase declarations are not counted as Slice-4 production
surface or evidence.

## Evidence and measurements

- release compiler/test build: 0 warnings and 0 errors; observed incremental
  runs were 7-21 seconds depending on the changed F# owner;
- the historical 438/438 and 23/23 counts are not current-tree validation;
- native Runtime object observed at 3,210 bytes; representative suspending test
  object at 2,389 bytes and executable at 20,992 bytes;
- representative Direct objects were 729-1,665 bytes and executables
  3,584-4,608 bytes;
- the Direct-erasure test verifies absence of both `SwitchToThread` and
  `Buk.Std.Runtime.obj`;
- current native evidence covers suspended/resumed execution, bounded
  RuntimeHost containment, capacity failure, cancellation, Panic cleanup,
  exact field-qualified rollback, Direct erasure, Rift behavior, and source-free
  Rift compilation. Later Scope/Child, operation, selection, drain, IO-buffer,
  and deadline paths are not production claims.

These are regression measurements, not throughput, latency, fairness, or
optimization claims.

## Nonclaims

Phase 6 does not add Supervisor/ServiceHandle, Channel, runtime locks,
Semaphore, signals, native Thread, Shared/Weak, atomics, parallel iteration,
HKT, general meta, SIMD, LTO/PGO, broader target support, or tooling
productization. Multi-worker scheduling and broader blocking/IO adapters remain
later runtime breadth.

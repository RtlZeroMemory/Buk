# STD-RUNTIME-001: Runtime internals and evidence

| Field | Value |
| --- | --- |
| Lane | M (Era 3) |
| Minimum review tier | C (runtime, trusted bridges) |
| Depends on | STD-PLATFORM-001; the Era 3 runtime work (waiter queues, multi-worker host) |
| Unblocks | the Channel surface, Beacon dogfood, removal of trusted runtime bridges |
| Decisions | SB6, SB6a, SB11 |
| Profile | stdlib-core |
| Status | queued (Era 3) |

## Goal

Std.Runtime's synchronization shares one mutex implementation, and every
exported Runtime API has executable evidence or is removed from the exports.

## Why now

At 45a7873 no test references `Channel`, `Sender`, `Receiver`, `Semaphore`,
`Permit`, `ManualResetSignal`, `DrainSet`, `BlockingExecutor` or
`ExternalCompleter`. `BlockingExecutor.Run` completes the work in place
instead of running it; STD-PLATFORM-001 removes it from the exports (SB6a) and
this slice implements it. `Scope.Spawn` and `RuntimeHost.Run` are trusted
runtime bridges: their Std bodies are stubs or source adapters that the compiler
lowers, and they have native evidence. SB6 requires that the public surface does
not promise behavior that does not exist.

## Scope

- Shared mutex internals for Runtime `Mutex`, `Semaphore`, `ManualResetSignal`
  and channels.
- Tests for Channel, Semaphore, Select and Signal: success, cancellation,
  capacity and ownership outcomes.
- Implement `BlockingExecutor` on a real worker and export it again (SB6a).
- Retire trusted runtime bridges whose Buk implementation lands (SB11).

## Out of scope

Supervisor and ServiceHandle breadth.

## Acceptance

- Every exported Runtime function is referenced by at least one passing test,
  or it is not exported.
- The trusted-runtime-bridges family in `status/compiler-primitives.json`
  shrinks by each bridge this slice retires.

## Tests

Native runtime tests on the admitted host.

## Std use

This slice is Std use.

## Adoption list

- `BlockingExecutor` (removed from the exports by STD-PLATFORM-001).

## Documents and ledgers to update

`std/runtime-async.md`, `std/synchronization.md`,
`status/compiler-primitives.json`, `status/stdlib-capabilities.json`.

## Flagship use

None in Era 1.

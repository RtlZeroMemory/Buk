# STD-RUNTIME-001: Runtime internals and evidence

| Field | Value |
| --- | --- |
| Lane | M (Era 3) |
| Minimum review tier | C (runtime, trusted bridges) |
| Depends on | STD-PLATFORM-001; the Era 3 runtime work (waiter queues, multi-worker host) |
| Unblocks | the Channel surface, Beacon dogfood, removal of trusted runtime bridges |
| Decisions | SB6, SB11 |
| Profile | stdlib-core |
| Status | queued (Era 3) |

## Goal

Std.Runtime's synchronization shares one mutex implementation, and every
exported Runtime API has executable evidence or is removed from the exports.

## Why now

At 45a7873 no test references `Channel`, `Sender`, `Receiver`, `Semaphore`,
`Permit`, `ManualResetSignal`, `DrainSet`, `BlockingExecutor` or
`ExternalCompleter`. `Scope.Spawn`'s body is `trap`, and
`BlockingExecutor.Run` completes the work in place instead of running it. SB6
requires that the public surface does not promise behavior that does not exist.

## Scope

- Shared mutex internals for Runtime `Mutex`, `Semaphore`, `ManualResetSignal`
  and channels.
- Tests for Channel, Semaphore, Select and Signal: success, cancellation,
  capacity and ownership outcomes.
- Placeholders (`Scope.Spawn`, `BlockingExecutor`) are either implemented or
  removed from the exports until they are (SB6).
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

- `Scope.Spawn` (trap body) and `BlockingExecutor` (in-place completion).

## Documents and ledgers to update

`std/runtime-async.md`, `std/synchronization.md`,
`status/compiler-primitives.json`, `status/stdlib-capabilities.json`.

## Flagship use

None in Era 1.

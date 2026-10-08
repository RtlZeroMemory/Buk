# STD-PLATFORM-001: honest Platform, Sync, Thread and Runtime surface

| Field | Value |
| --- | --- |
| Lane | M |
| Minimum review tier | C (Std public API, guard types) |
| Depends on | STD-SYS-001; ASYNC-PROTOCOL-001 M1 (the validation lanes, which may land alone): this slice's S3 needs its strict numeric policy and derived container grants |
| Unblocks | STD-TIME-001, ASYNC-WAITABLES-001 (one-shot callbacks), ASYNC-WORKERS-001 (native Thread evidence), STD-RUNTIME-001 |
| Decisions | SB3, SB4, SB6, SB6a, SB14, D5, AT4 |
| Profile | advanced-concurrency (strict numeric policy and the Linux lane, after ASYNC-PROTOCOL-001 M1) |
| Status | queued |

## Goal

The Platform tier (Std.Platform, Std.IO, Std.Sync, Std.Thread) exposes only
real behavior through opaque owners, is split into modules by concern, and
reuses the Memory text owners.

## Why now

Std.Platform is two 700–970 line target files that duplicate most of their
logic. OsString and Path store `List[u16]`/`List[u8]` directly instead of
reusing Memory's text owners. Guard and scope types expose fields
(`ThreadScope` has public `Capacity`, `Accepted` and `State`). The owner-static
`Path.ToOwned(view)` and `OsString.ToOwned(view)` stand in for the `ToOwned`
protocol.

## Scope

- Module split of Std.Platform by concern (paths, files, console, process,
  environment), shared modules first with minimal per-target files (SB4).
- Opaque guard, scope and resource types; no public fields (SB6).
- OsString and Path reuse Memory's text storage owners (SB14).
- `PathView` and `OsStringView` detach through `ToOwned` conformances;
  delete the static stand-ins and migrate callers, including `dogfood/Rift`.
- Remove the SB6a placeholders from the exports: `BlockingExecutor` in
  Std.Runtime, whose `Run` completes work in place.
  [ASYNC-WORKERS-001](ASYNC-WORKERS-001.md) implements it later. Trusted runtime bridges (`Scope.Spawn`, `RuntimeHost.Run`) are not
  placeholders and stay.
- Qualify the existing native Std.Sync mutex/condition/atomic foundation and
  native Thread start/join/rollback on supported Windows/Linux targets before
  ASYNC-WAITABLES-001/ASYNC-WORKERS-001 consume it. Reuse existing evidence
  where contracts are unchanged; missing behavior is repaired at these owners.
- POSIX process startup reopens closed standard descriptors 0, 1 and 2 (for
  example on `/dev/null`), so a file opened later cannot become standard input or
  output by reuse (found by STDIN-001's review); a closed standard input still
  reads as `InputError.Unavailable`, so the reopened descriptor for 0 must keep
  that answer (for example by recording the closed state at startup).
- One-shot callbacks (decision AT4). These callbacks become `func take`
  parameters, which accept `func`, `func change` and `func take` closures.
  Their types are `must_drop func take ...` (decision CE7,
  [CALLABLE-ENV-DROP-001](CALLABLE-ENV-DROP-001.md)), so a resource-owning
  closure is admitted and an unmarked closure widens:
  - `Std.Sync.Mutex.WithLock` and `Repair`;
  - `RwLock.WithRead`, `WithWrite` and `Repair`;
  - the current `Std.Runtime.Mutex.WithLock`, `WithLockUntil` and `Repair`,
    with a Look `self` receiver as the Foundation declares.

  `Once.GetOrInit` takes a `must_drop func take init` (decision CE7). The callee registers the callable
  for ordinary cleanup at entry (`use pending = take action;`) and invocation
  consumes it. That registration on a generic `func take` parameter inside Std
  is a prerequisite capability: the first AT4 corpus cases exercise it, and if
  it is missing the AT4 part stops and names its owner. ASYNC-PROTOCOL-001 M5
  probes the same capability. When poisoned access panics before invocation, the guard is
  released first and then the callable's cleanup runs. A Once that is already
  Ready cleans up the initializer without invoking it. No API gains a Discharge
  parameter. Every caller in `lib/`, `dogfood/` and `tests/` migrates. The
  runtime cancellation semantics of the runtime Mutex arrive in
  ASYNC-WAITABLES-001.
- D5 sweep and dead-code removal.
- Declare the Memory dependency in Platform, Sync, Thread and Runtime (SB3).

## Out of scope

Runtime internals and evidence (STD-RUNTIME-001); time (STD-TIME-001);
standard input (STDIN-001).

## Acceptance

- No exported field on a guard, scope or resource type in the Platform tier.
- Path and OsString round trips (lossless POSIX bytes, Windows code units)
  keep passing, including source-free consumers.
- The full suite and the Rift black-box corpus pass.
- `BlockingExecutor` is no longer exported, and no first-party code uses it.
- One-shot callbacks (AT4):
  - a lock callback that consumes a Take capture, and one that mutates a Change
    capture, both compile and run;
  - capture-free and Look-capture callbacks are unchanged;
  - poisoned access panics before invocation, releases the guard, then cleans
    up the callback's captured resource exactly once;
  - typed failure does not poison, and Panic inside the callback poisons once;
  - Repair invokes the callback on poisoned state;
  - `Once.GetOrInit` invokes its initializer only when Empty, and cleans up an
    unused one once;
  - a closure whose Take capture has no canonical cleanup is rejected at the
    call;
  - source-free consumers get the same behavior on Windows and Linux.

## Tests

Existing Platform native suites; corpus fail cases showing that guard fields
are not accessible.

For AT4:
- corpus `run` cases for consuming and mutating callbacks, Repair and Once;
- a `fail` case for a closure whose capture lacks canonical cleanup;
- native fault-injection traces of cleanup order on the poison path and
  exactly-once capture cleanup, on Windows and Linux;
- a source-free consumer case.

## Std use

This slice is Std use.

## Adoption list

- `Path.ToOwned(view)`, `OsString.ToOwned(view)` static stand-ins.
- `ThreadScope` public fields.
- `BlockingExecutor` export (SB6a).
- Repeatable `func action` lock callbacks and `func init` (AT4).

## Documents and ledgers to update

`std/platform-io.md`, `std/native-threading.md`, `std/synchronization.md`,
`std/runtime-async.md`,
`std/foundation-api.md`, `status/stdlib-capabilities.json`.

## Flagship use

None directly.

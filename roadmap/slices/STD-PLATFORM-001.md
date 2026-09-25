# STD-PLATFORM-001: honest Platform, Sync, Thread and Runtime surface

| Field | Value |
| --- | --- |
| Lane | M |
| Minimum review tier | C (Std public API, guard types) |
| Depends on | STD-SYS-001 |
| Unblocks | STD-TIME-001, STD-RUNTIME-001 |
| Decisions | SB3, SB4, SB6, SB6a, SB14, D5 |
| Profile | stdlib-core |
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

## Tests

Existing Platform native suites; corpus fail cases showing that guard fields
are not accessible.

## Std use

This slice is Std use.

## Adoption list

- `Path.ToOwned(view)`, `OsString.ToOwned(view)` static stand-ins.
- `ThreadScope` public fields.
- `BlockingExecutor` export (SB6a).

## Documents and ledgers to update

`std/platform-io.md`, `std/native-threading.md`, `std/synchronization.md`,
`std/runtime-async.md`,
`std/foundation-api.md`, `status/stdlib-capabilities.json`.

## Flagship use

None directly.

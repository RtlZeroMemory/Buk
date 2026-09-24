# STD-TIME-001: one temporal owner

| Field | Value |
| --- | --- |
| Lane | M (Era 2) |
| Minimum review tier | B |
| Depends on | STD-PLATFORM-001 |
| Unblocks | temporal APIs of [temporal](../../std/temporal.md); Runtime deadlines on one clock type |
| Decisions | SB3, SB6, D9 |
| Profile | stdlib-core |
| Status | queued (Era 2) |

## Goal

Time has one owner in the Platform tier. There is no global `Now`: wall and
monotonic clocks are explicit values passed to code that reads them. There is
one `MonotonicInstant` type, shared by Platform and Runtime.

## Why now

Std.Runtime declares its own `MonotonicInstant[C]`, `Deadline[C]` and a free
`MonotonicNow[C]()`, while Std.Sys.Time exposes raw tick functions. Two temporal
owners and an ambient reading function contradict [temporal](../../std/temporal.md)
and the charter's ban on ambient clocks.

## Scope

- One Platform owner for `Instant`, `Duration`, `MonotonicInstant` and clock
  providers, following `std/temporal.md`.
- Runtime uses the Platform types; delete its duplicates and `MonotonicNow`.
- Fake clocks for tests, as `std/testing.md` describes.

## Out of scope

Time zones and globalization (optional packages).

## Acceptance

- No exported function reads a clock without a clock value parameter.
- Runtime deadlines and Platform instants are the same type.
- Fake-clock tests run without sleeping.

## Tests

Native and corpus cases; fake-clock tests.

## Std use

Runtime deadlines migrate to the Platform types.

## Adoption list

- `Std.Runtime.MonotonicInstant`, `Deadline` and `MonotonicNow`.

## Documents and ledgers to update

`std/temporal.md`, `std/runtime-async.md`, `status/stdlib-capabilities.json`.

## Flagship use

Timing output, if the flagship reports durations.

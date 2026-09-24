# STD-SYS-001: Sys ABI base packages and target parity

| Field | Value |
| --- | --- |
| Lane | M |
| Minimum review tier | C (`lib/Std.Sys.*`, raw FFI authority) |
| Depends on | MODULES-002 (module attributes and `extern` declarations in multi-module packages; cross-lane, see the roadmap table) |
| Unblocks | STD-PLATFORM-001, SYSTEM-ALLOC-001, LINUX-LANE-001 Std coverage |
| Decisions | SB3, SB4, SB6, SB7, MD2 |
| Profile | stdlib-core |
| Status | queued |

## Goal

Every foreign function Std calls is declared once, with exact C types, in an
ABI base package (`Std.Sys.Win32`, `Std.Sys.Posix`). The per-concern
`Std.Sys.*` packages import their externs from the base, keep them internal,
and are laid out as shared modules plus minimal per-target files. The same
program behaves the same on Windows and Linux.

## Why now

Each `Std.Sys.*` package declares and exports its own externs today, often with
inexact types (`i32` where the C type is `C.Int`, `Out[i64]` for a FILETIME).
Behavior differs by target in ways a program can observe: `WallClockTicks`
returns 100 ns ticks since 1601 on Windows and nanoseconds since 1970 on Linux.
MODULES-002 lifts the restriction that keeps `extern` declarations in
single-module packages (M7), so the base packages become possible.

## Scope

- New packages `Std.Sys.Win32` and `Std.Sys.Posix`: exact C types (SC5 bridges),
  one declaration per foreign function, RawFfi authority per module (MD2), no
  policy.
- Per-concern packages import from the base, keep externs internal (no exported
  `extern` outside the base, SB6), and move target-independent logic into
  shared modules (SB4).
- Parity fixes, each with a test on both targets: one wall-clock epoch and unit,
  `YieldThread` result meaning, and `Close` behavior on handles.
- Linux tests for every per-concern package (runnable in the LINUX-LANE-001
  container where available; report honestly where not).
- Sys packages depend only on Kernel and the Sys ABI base (SB3); owned data
  belongs in the Platform tier.
- Migrate every first-party consumer in the same slice (SB7).

## Out of scope

Safe Platform APIs (STD-PLATFORM-001); the System allocator (SYSTEM-ALLOC-001).

## Acceptance

- No `export extern` outside `Std.Sys.Win32` and `Std.Sys.Posix`.
- Each foreign function has exactly one declaration.
- Wall-clock readings agree in epoch and unit across targets; the parity tests
  pass on Windows and in the Linux lane.
- The full suite passes; `std.foundation` evidence is unchanged.

## Tests

Native parity tests on both targets; a structural test listing externs per
package (until STD-LINT-001 owns the rule).

## Std use

This slice is Std use.

## Adoption list

None.

## Documents and ledgers to update

`std/package-architecture.md` (migration table), `std/platform-io.md`,
`status/compiler-architecture.json` (new owners), `status/stdlib-capabilities.json`.

## Flagship use

None directly.

# SYSTEM-ALLOC-001: the System allocator in Std

| Field | Value |
| --- | --- |
| Lane | M |
| Minimum review tier | C (allocator, process startup) |
| Depends on | STD-SYS-001 (heap externs in the ABI base); ALLOC-PROTOCOL-001 (cross-lane, see the roadmap table) |
| Unblocks | Pool and fixed allocators in Std; deleting the compiler's System allocation path |
| Decisions | SB11, SB12, D9 |
| Profile | stdlib-core |
| Status | queued |

## Goal

`System` is an ordinary Std.Memory conformance of the Kernel `Allocator`
protocol over the target heap (`HeapAlloc`/`HeapReAlloc`/`HeapFree` on Windows,
`malloc`/`realloc`/`free` on POSIX). Generated startup still hands the
System-backed process-root allocator to `Main`'s declared storage parameter
(D9); only the implementation moves from the compiler to Std.

## Lanes

This lane M slice writes `lib/Std.Memory` (`Std.Memory.Allocators`), a lane S
path, and deletes compiler code; it takes lane S's slot for that package while
it runs (see the slice README's shared-path rule).

## Why now

SB11 phase 3 implements allocators in Std. System is the allocator every
program uses, so it proves the protocol under real load.

## Scope

- `System` in `Std.Memory.Allocators`, using the ABI base externs.
- Startup binds the Std System conformance instead of the compiler family.
- Delete the compiler's System allocation path and its special cases.

## Out of scope

Arena (ARENA-001); Pool and fixed allocators.

## Acceptance

- Every existing program allocates through the Std System with identical
  behavior; alignment and zero-size requests follow the protocol contract.
- Allocation failure surfaces as `AllocError`.
- Performance of the collection benchmarks is within 5% at O2, or the
  difference is measured and accepted.

## Tests

Native allocation tests on both targets; the parity benchmarks.

## Std use

This slice is Std use.

## Adoption list

None.

## Documents and ledgers to update

`std/memory-storage.md`, `status/compiler-primitives.json`,
`status/stdlib-capabilities.json`.

## Flagship use

None directly.

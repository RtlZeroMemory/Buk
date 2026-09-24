# DEBUG-INFO-001: DWARF and PDB debug information

| Field | Value |
| --- | --- |
| Lane | C (Era 2) |
| Minimum review tier | C (LLVM backend) |
| Depends on | none across lanes |
| Unblocks | native stepping in editors (the tooling product plan), readable crash backtraces |
| Decisions | P2 |
| Profile | stdlib-core |
| Status | queued (Era 2) |

## Goal

`bukc build` can emit debug information (PDB on Windows, DWARF on Linux) that
maps machine code to Buk source lines, functions and local variables, as
[debug information](../../compiler/debug-information.md) describes.

## Why now

A native language without debug information cannot be stepped in a debugger,
and crash reports have no source locations. The strategic review lists it as a
gap; the [roadmap](../roadmap.md) keeps it as a separately coordinated backend
lane for Era 2.

## Scope

- Line tables and function scopes from the verified source maps.
- Local variables and parameters for scalars, structs and views.
- A build flag and a manifest profile setting; release builds keep the
  default.
- Linker settings for PDB and DWARF on the admitted targets.

## Out of scope

Rich value views for Runtime, generated code and optimized-code fidelity (later
tooling lanes).

## Acceptance

- A debugger stops at a breakpoint set on a Buk source line and shows locals
  (scripted with the platform debugger where available).
- Builds without the flag are byte-identical to today's.

## Tests

Native tests that inspect emitted debug sections; a scripted debugger smoke
test where the host has one.

## Std use

None.

## Adoption list

None.

## Documents and ledgers to update

`compiler/debug-information.md`, `compiler/llvm-backend.md`,
`status/language-capabilities.json`.

## Flagship use

Debugging the flagship.

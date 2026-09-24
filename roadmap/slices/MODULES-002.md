# MODULES-002: per-module namespaces and FFI in multi-module packages

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | C |
| Depends on | MODULES-001 |
| Unblocks | FLAGSHIP-001 (private helpers with the same name in different modules), splitting FFI-bearing Std packages into several files, STD-SYS-001 |
| Decisions | D10, M7, MD1, MD2 |
| Profile | stdlib-core |
| Status | queued |

## Goal

Lift the two bounded-delivery restrictions of MODULES-001 (decision M7): a
package becomes one namespace per module instead of one top-level namespace,
and multi-module packages admit module attributes and `extern` declarations.

## Why now

MODULES-001 binds a package as one unit and keys its lower phases by
declaration name, so two modules of one package cannot both declare a private
`Parse` (SEM366). The flagship needs module-private helpers with the same name
in different modules. Module attributes (`@link`) and `extern` are admitted only
in single-module packages (SEM365), which blocks splitting FFI-bearing Std
packages such as `Std.Sys.Files` into several files.

## Scope

- Per-module top-level namespaces. Name resolution in the binder is keyed by
  (module, name); a use resolves in its own module first, then among the names
  its module imports. Two modules may declare the same private or `internal`
  name; two imports of the same name into one module stay ambiguous.
- Every name-keyed table downstream of binding (function and type symbol names,
  HIR/MIR identities, LLVM symbols, projection keys, canonical-fix and explain
  outputs) uses the recorded declaring module (`BoundModule.Modules`, MD1) so
  same-named declarations stay distinct. Projected keys are already
  `<package>/<module>/...`.
- Module attributes apply to their own module. `@link(name)` associates that
  module's `extern` declarations with the manifest key.
- `extern` declarations in any member module; FFI keys `ffi/<module>/<name>`
  use the declaring module; RawFfi authority stays per exact module (MD2).
- Remove SEM365 and SEM366, update `language/modules-packages.md`, and drop the
  M7 blocker text from `lang.multi-file-packages`.

## Out of scope

Workspaces, cross-package `internal`, re-exports, glob imports.

## Acceptance

- Two modules each declare a private `Helper` and both are used; the program
  runs (corpus `run/modules-same-private-name`).
- A module importing `Helper` from another module while declaring its own
  `Helper` is rejected as ambiguous, naming both files.
- A multi-module library with an `extern` in a non-primary module and
  `raw_ffi_modules` naming only that module builds, and the extern is callable
  from a sibling module through an `internal` wrapper.
- `@link` on one module does not apply to another module's externs.
- Same-named exported declarations in two modules of a library project under
  distinct `<package>/<module>` keys and are importable by module path from a
  source and a source-free consumer.

## Documents and ledgers to update

`language/modules-packages.md`, `status/language-capabilities.json`
(`lang.multi-file-packages` blockers), `development/decision-log.md` (M7 marked
superseded by this slice).

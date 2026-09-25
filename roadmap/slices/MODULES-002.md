# MODULES-002: FFI and module attributes in multi-module packages

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | C |
| Depends on | MODULES-001 |
| Unblocks | splitting FFI-bearing Std packages into several files, STD-SYS-001 |
| Decisions | D10, M7, MD1, MD2, M9, MD5, MD7, M11 |
| Profile | stdlib-core |
| Status | landed |

## Goal

Lift restriction (2) of the bounded delivery of MODULES-001 (decision M7):
multi-module packages admit module attributes and `extern` declarations, each
applying to its own module. Fix the dependency-import miscompile found on the
way, on the existing one-namespace model.

## Why now

Module attributes (`@link`) and `extern` were admitted only in single-module
packages (SEM365), which blocks splitting FFI-bearing Std packages such as
`Std.Sys.Files` into several files (STD-SYS-001).

## Scope (after the W4 split, decision M11)

- `extern` declarations and module attributes in any member module; SEM365 is
  removed. `@link(name)` associates that module's `extern` declarations with
  the manifest key; the package's native dependencies are the union of its
  modules' links.
- An extern's FFI key (`ffi/<module>/<name>`), projected key and module key use
  its declaring module, recorded in `BoundModule.Modules.Functions`; local
  externs are recognized by that record in projection and treaty verification.
- RawFfi authority per exact module (MD2): the declaring module, and every
  module that imports a raw FFI function from a dependency or from another
  module of its package; dependency importers are matched by import path.
- Within a package, C symbols are one namespace (SEM372): externs or C exports
  of one symbol that disagree on signature, calling convention or native key are
  rejected, naming what differs. (Two C exports of one name are already one name
  declared twice, SEM366 across modules.)
- Names imported from dependencies share the package's one namespace (M9): one
  name imported from two dependency modules is rejected (SEM371). This fixes a
  pre-existing miscompile in which the binder silently bound both imports to
  the last one loaded.
- Unsafe-site identities belong to the declaring module (MD7).

## Out of scope

Per-module top-level namespaces (M7 restriction (1), SEM366), strict import
visibility and the one import owner moved to
[MODULES-NAMESPACE-001](MODULES-NAMESPACE-001.md) (decision M11). Workspaces,
cross-package `internal`, re-exports and glob imports.

## Acceptance

- A multi-module library with an `extern` in a non-primary module and
  `raw_ffi_modules` naming only that module builds, projects the extern under
  that module, and the extern is callable from a sibling module through an
  `internal` wrapper; authority on another module only is SEM236 in the
  extern's file; `@link` on another module is SEM239 in the extern's file.
- A module importing another module's extern needs its own RawFfi authority.
- One C symbol declared by two modules builds when the declarations agree
  (identical externs; an extern and a C export) and is SEM372 naming both files
  and what differs when they do not (signature, calling convention, native key;
  extern against C export).
- Importing `Helper` from two different dependency modules, by two modules or
  by one, is SEM371 naming both imports and both files (the former miscompile);
  two modules importing the same declaration build.
- An unsafe reconstruction in a non-primary module lowers and verifies under
  its declaring module.

## Delivered

- Tests: `ModulePackageTests` ("an extern in a non-primary module follows its
  own module's link and authority", "a module importing another module's extern
  needs its own RawFfi authority", "one C symbol in two modules must agree on
  its signature", "an extern and a C export of one symbol that agree build and
  link", "one name imported from two dependency modules is rejected
  naming both imports", "an unsafe site belongs to the module that declares its
  function"); corpus `fail/modules-dependency-same-name`,
  `run/modules-dependency-same-declaration`, and `fail/modules-structure`
  without the SEM365 cells.
- Pre-existing bugs found and specified:
  [RAW-RECONSTRUCTION-DIAG-001](RAW-RECONSTRUCTION-DIAG-001.md) (MIR083 raw
  reconstruction rejections surface as internal compiler errors) and
  [UNSAFE-CAPSULE-CALL-001](UNSAFE-CAPSULE-CALL-001.md) (calling an `unsafe`
  generic function fails HIR080), and [FFI-SYMBOL-LINK-001](FFI-SYMBOL-LINK-001.md)
  (a local extern disagreeing with a dependency's extern of one C symbol crashes
  with ABI011; undeclared `@link` keys and unknown module attributes are
  accepted).

## Documents and ledgers to update

`language/modules-packages.md`, `status/language-capabilities.json`
(`lang.multi-file-packages` blockers), `development/decision-log.md` (M7 part
(2) superseded; M9, MD5, MD7, M11).

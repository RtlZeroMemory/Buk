# MODULES-001: multi-file packages

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | C |
| Depends on | none |
| Unblocks | FLAGSHIP-001 (beyond one file), QUERY-DRIVER-001 (per-file parsing), Std package layout, any program over a few hundred lines |
| Decisions | D10, P2 |
| Profile | stdlib-core |
| Status | queued |

## Goal

A package is a module graph: every `.buk` file under the package root is a
member module. Executables and libraries may span any number of files.

## Why now

Every package is limited to one source file today:
`loadManifest` in `src/Buk.Project/Project.fs` returns
`PRJ015 multiple source files require the Phase-4 module/package graph`. The
flagship application and a readable Std are impossible without this.
`lib/Std.Runtime/src/runtime.buk` is already 1,241 lines in one file.

## Scope

- Source discovery: every `.buk` file under `root`, except target-specific files
  that belong to a different target (see below). The executable `entry` file
  holds `Main`; other files are ordinary member modules.
- Each file declares `module <Path>;`. Module names are unique within the
  package. Settle naming in the design gate. Recommended: the declared name is
  free, and a package-qualified identity `Package/Module` is used internally.
- Imports between modules of the same package use the module name
  (`import Accounts.Users.{UserId};`). Visibility: default module-private,
  `internal` package-wide, `export` projected through `.bki`
  (`language/modules-packages.md`).
- Declaration collection is package-wide before any body binding. Intra-package
  import cycles are allowed (recommended default; declarations are collected
  first). If the design gate rejects cycles, report a clear cycle diagnostic
  instead.
- Target-specific sources: the existing `[source.targets."<triple>"] path =`
  selects one target file. Generalize so a package may combine shared files with
  per-target files. Recommended: `[source.targets."<triple>"] paths = [...]`,
  where files listed for another target are excluded. Keep one spelling (the
  greenfield rule forbids a second route).
- Lock and identity: `sourceHash` covers every member file in deterministic
  order. The package identity changes when any member changes.
- Projection: a library's `.bki` projects exported declarations of all member
  modules with module-qualified identities. Source-free consumers import them
  unchanged.
- Diagnostics carry the correct file id for every member file. The CLI renderer
  prints paths.

## Out of scope

Workspaces and package managers, `internal` across packages, glob excludes,
generated sources (Meta).

## Design notes and known code sites

- `loadManifest` in `src/Buk.Project/Project.fs` (source-path selection; PRJ012/PRJ015/PRJ021).
- `Binding.bindPackageModuleWithWork` binds one module. It needs a package-level
  declaration table spanning modules. Look at how imported packages are resolved
  (`src/Buk.Semantics/Imports/*`) and reuse that resolution path for
  intra-package modules rather than inventing a second one.
- `CompilerSession` uses whole-program keys such as `"ParseFile:entry"`. Make
  parsing per file (keyed by path and content hash) even before QUERY-DRIVER-001.
- `PackageCompilation.fs` / `SourceFreeCompilation.fs` drivers both need the
  file list. Change them together (three drivers exist; see QUERY-DRIVER-001).

## Acceptance

- An executable with three modules (entry plus two members, one importing the
  other) builds and runs (exit 42).
- A private declaration used from another module is rejected with a
  visibility diagnostic naming both files. An `internal` declaration is
  accepted within the package and rejected from a dependent package.
- A library with two modules exports types from both. A dependent package
  consumes them, including through source-free (source-deleted, same-process)
  import.
- Duplicate module names and an unknown imported module are rejected with
  file-accurate diagnostics.
- An intra-package cycle is either accepted (recommended) or rejected with a
  cycle diagnostic, as decided in the design gate.
- Target-specific file selection works for Windows and Linux triples in one
  package with shared files.
- Output is deterministic regardless of filesystem enumeration order: same
  identity and same executable hash.
- Editing one member file changes the package identity.

## Tests

- Corpus: `tests/corpus/run/modules-*` (multi-file corpus cases need directory
  cases; extend the corpus runner to accept a directory with `buk.toml`).
- Native package tests for library + consumer; negative diagnostics.

## Documents and ledgers to update

`language/modules-packages.md` (normative discovery and naming rules),
`compiler/source-syntax.md`, `status/language-capabilities.json` (new row
`lang.multi-file-packages`), CONTEXT.md.

## Flagship use

The flagship becomes multi-file in the same publication. Split
`dogfood/Rift/src/main.buk` into at least two modules.

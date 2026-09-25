# FACTS-MODULES-001: `facts check` agrees with `build` on multi-module packages

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | B (semantic services), C if binding or module resolution changes |
| Depends on | MODULES-002 (lane order; re-check the repro after it lands) |
| Unblocks | agent tooling that trusts `facts check` on dogfood programs; a clean `grants -Manifest dogfood/bsum/buk.toml` after HARNESS-GRANTS-001 |
| Decisions | none yet |
| Profile | stdlib-core |
| Status | queued |

## Goal

`bukc facts check <buk.toml>` binds a multi-module package, including its
dependencies' target-selected sources, exactly as `bukc build` does, and exits
non-zero whenever it reports an error-severity diagnostic.

## Repro (found by IMPORT-ONCE-001 at origin/main 5cb0635 and a36f673, Windows host)

After `bukc authority grant dogfood/bsum/buk.toml Buk.Std.Kernel Buk.Std.Sys.Arguments Buk.Std.Sys.Console Buk.Std.Sys.Environment Buk.Std.Sys.Files Buk.Std.Sys.Process Buk.Std.Sys.Time`:

- `bukc build dogfood/bsum/buk.toml --out <dir>` succeeds with exit 0 and a
  working `Buk.Bsum.exe`.
- `bukc facts check dogfood/bsum/buk.toml` exits **0** and prints a
  diagnostics document with one error: `SEM010` "unknown type 'ConsoleError'",
  file `src/main.buk`, range start 658, length 12, category Semantic, stage
  `binding`. The range is the `ConsoleError` in line 18,
  `union BsumError { Console(ConsoleError), Allocation(AllocError) }`.
- The import on line 4, `import Std.Platform.{Args, ConsoleError, ErrorOutput, Output};`,
  raises no diagnostic. `src/output.buk` imports the same name.
- `ConsoleError` is exported only from Std.Platform's target-selected sources:
  `[source.targets."x86_64-pc-windows-msvc"] paths = ["src/windows.buk"]` and
  `[source.targets."x86_64-unknown-linux-gnu"] paths = ["src/linux.buk"]`,
  where `linux.buk` line 390 has `export union ConsoleError { WriteFailed }`.

## Suspected owner

The facts/semantic-services route (`SemanticOperations`, the `facts` command
through `CompilerSession`) binds dependencies differently from the build route
(`PackageCompilation`, source-free imports from compiled bundles). Two
candidates: the facts route resolves a dependency's modules without the
target-selected member files, or it binds imported type names through a second
module-name route (see the SVC017 context in the semantic services) that
MODULES-001's multi-module packages did not migrate. Greenfield: one resolution
route for both commands, not a special case for target files.

The exit code is a second defect in the same owner: an error-severity
diagnostic must give exit 1 (the CLI exit-code rule in
`compiler/services-tooling.md`: 1 for source diagnostics).

MODULES-002 (in flight) changes module name resolution. Its writer checked
the repro on the MODULES-002 candidate: it persists (SEM010 at start 729,
length 12, because MODULES-002 adds a private constant to `main.buk`; exit code
still 0). After MODULES-002, a source name resolves only through its module's
declarations, imports and the prelude, and an unimported dependency declaration
reports SEM373. Once the facts route loads Std.Platform's target-selected
members, bsum's explicit `import Std.Platform.{…ConsoleError…}` should bind.
After MODULES-002 lands, re-run the repro before starting; if it is fixed, this
slice reduces to the exit code and the agreement test.

## Acceptance

- `facts check` and `build` agree (both clean, or the same diagnostics) on
  every multi-module package in `tests/corpus/` and on `dogfood/bsum`. A
  corpus or F# test runs both routes over the multi-module corpus packages.
- A new corpus case: a two-module program that imports a type exported only
  from a dependency's target-selected source; `facts check` is clean.
- `facts check` exits 1 when it reports an error diagnostic, and 0 otherwise.

## Documents and ledgers to update

`compiler/services-tooling.md` (facts command), `status/language-capabilities.json`
evidence for multi-module packages if a row cites facts.

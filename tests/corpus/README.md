# Buk corpus tests

Each `.buk` file under this directory is one test case. The header comment at
the top of the file states what the compiler and the program must do, in the
style of LLVM `lit` or rustc UI tests. The runner is
[`CorpusTests`](../Buk.Tests/CorpusTests.fs); it finds files at run time, so a
new case needs no F# change.

## Layout

```text
tests/corpus/
  run/     programs that must build, run and meet their exit/stdout expectations
  fail/    programs that must be rejected with exactly the expected diagnostics
  check/   programs that must build; they are not run
```

Subdirectories such as `run/scalars/` are allowed. The test display name
contains the path relative to this directory, for example
`Buk.Tests.CorpusTests.corpus case(path: "run/basic-exit.buk")`. Name each file
after the one behavior it checks.

## Header

The header is the comment block before the first code line (normally
`module Main;`). Blank lines may separate its lines.

```text
// corpus: run                      run | fail | check (required, once)
// deps: Std.Kernel, Std.Platform   lib/ package directories (optional, repeatable)
// expect-exit: 42                  run only; default 42
// expect-stdout: hello             run only; repeatable, one directive per line
// expect-error: SEM117 @ 12:9      fail only; required, repeatable; "@ line:col" optional
```

- A comment whose text starts with a lowercase `key:` is a directive. Unknown
  keys, duplicate `corpus`/`expect-exit` lines, and expectations that do not
  apply to the mode fail the case, so a typo cannot drop an expectation.
  Other comment lines are free text.
- `deps` names directories under `lib/`. The runner adds each as a path
  dependency and grants resolved authority to the Std packages in their
  dependency closure, as the native test suites do.
- `expect-stdout` is exact. Each directive contributes the text after
  `expect-stdout:` minus one separating space; directives are joined with `\n`
  and no newline is added after the last one. A program that ends its output
  with a newline therefore ends the header with an empty `// expect-stdout:`.
  Without `expect-stdout` the runner does not check stdout.
- `expect-error` lists diagnostic IDs. The set of IDs the compiler reports
  must equal the set in the header, so an extra cascade diagnostic fails the
  case. With `@ line:col`, some diagnostic with that ID must start at that
  1-based line and column of this file (the file is copied verbatim, header
  included). Only source diagnostics count; an infrastructure failure fails
  the case.

## How a case runs

The runner copies the file to `src/main.buk` of a fresh package under
`.buk/test-artifacts/`, writes a `kind = "executable"` manifest, and builds it
with the in-process compiler service. `run` cases execute the program with
empty stdin in the package directory, with a two-minute limit. The package
directory is deleted when the case passes and kept when it fails; set
`BUK_KEEP_TEST_ARTIFACTS=1` to keep passing cases too.

A failing case prints the actual diagnostics (`ID @ line:col: message`), or the
exit code, stdout and stderr. Copy them into the header only when that output
is the specified behavior, not merely the current one.

## Running

```powershell
pwsh ./tools/buk.ps1 test -Filter "Category=Corpus"
pwsh ./tools/buk.ps1 test -Filter "FullyQualifiedName~CorpusTests&DisplayName~fail/"
```

# Buk corpus tests

Each `.buk` file under this directory is one test case. The header comment at
the top of the file states what the compiler and the program must do, in the
style of LLVM `lit` or rustc UI tests. The runner is
[`CorpusTests.fs`](../Buk.Tests/CorpusTests.fs); it finds files at run time, so a
new case needs no F# change. The cases run in sixteen parallel shards, the
classes `CorpusTests0` to `CorpusTests15`; each takes every sixteenth case of the
ordered case list. `CorpusHeaderTests` in the same file checks the header rules
below directly.

## Layout

```text
tests/corpus/
  run/     programs that must build, run and meet their exit/stdout expectations
  fail/    programs that must be rejected with exactly the expected diagnostics
  check/   programs that must build; they are not run
```

Subdirectories such as `run/scalars/` are allowed. The test display name
contains the path relative to this directory, for example
`Buk.Tests.CorpusTests<n>.corpus case(path: "run/basic-exit.buk")`, where `<n>`
is the case's shard. Name each file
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
- A header comment that is not an exact directive but starts like one of the
  keys `corpus`, `deps`, `expect-exit`, `expect-stdout` or `expect-error`, in
  any letter case and with `-`, `_` or spaces between or inside the words, is a
  malformed directive and fails the case: for example `// expect-exit 3`,
  `// Expect-exit: 3`, `// expect_stdout: x`, `// expect-stdout : x` or
  `/// corpus: run`. Other comment lines are free text, so free text must not
  begin with a key's words.
- Directives belong only in the header. A directive-like comment (the same
  rule, including a trailing `// …` comment after code) anywhere after the
  first code line fails the case.
- `deps` names directories under `lib/`. The runner adds each as a path
  dependency and grants resolved authority to the Std packages in their
  dependency closure, as the native test suites do.
- `expect-stdout` is exact. Each directive contributes the text after
  `expect-stdout:` minus one separating space; directives are joined with `\n`
  and no newline is added after the last one. A program that ends its output
  with a newline therefore ends the header with an empty `// expect-stdout:`.
  Without `expect-stdout` the runner does not check stdout.
- `expect-error` lists diagnostics, one line per diagnostic. The reported IDs
  must equal the header's IDs as a multiset: each ID occurs exactly as often as
  it is listed, so an extra cascade or duplicate diagnostic fails the case.
  With `@ line:col`, the expectation needs its own diagnostic with that ID
  starting at that 1-based line and column of this file (the file is copied
  verbatim, header included); two identical positioned lines need two such
  diagnostics. Only source diagnostics count; an infrastructure failure or an
  internal compiler error fails the case. The message, notes and related-span
  labels of every reported diagnostic must name source entities: text showing
  an internal identity such as `function#101` or `local #3` fails the case.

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

## Package cases

A directory that holds a `buk.toml` is one case: a multi-module package. Its
manifest must be an executable with `entry`; the header lives at the top of the
entry file. The runner copies the directory verbatim and appends `deps` to the
manifest as path dependencies, so the manifest itself declares no
`[dependencies]`. Files inside a package case are not separate cases.

`expect-error` positions may name a member file relative to the package root:
`// expect-error: SEM363 @ src/util.buk:3:5`. A position without a file names
the entry file. Name package cases `run/modules-*` or `fail/modules-*` when they
exercise the module graph.

## Running

```powershell
pwsh ./tools/buk.ps1 test -Filter "Category=Corpus"
pwsh ./tools/buk.ps1 test -Filter "FullyQualifiedName~CorpusTests&DisplayName~fail/"
```

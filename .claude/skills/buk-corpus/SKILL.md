---
name: buk-corpus
description: Write file-based Buk corpus tests (tests/corpus/**/*.buk with header expectations) for run, compile-fail and check cases, and run them. Use when adding acceptance tests for a language or Std change, reproducing a compiler bug, or turning a probe program into a regression.
---

# Buk corpus tests

The corpus is the fastest way to add a Buk-level test. You write a `.buk` file
and do not touch F#. The runner is `tests/Buk.Tests/CorpusTests.fs`. The format
is authoritative in `tests/corpus/README.md`; read it first.

## Header

```text
// corpus: run | fail | check
// deps: Std.Kernel, Std.Platform         (optional)
// expect-exit: 42                          (run; default 42)
// expect-stdout: exact line               (run; repeatable)
// expect-error: SEM117 @ 12:9             (fail; one line per diagnostic, duplicates included)
module Main;
...
```

## Guidelines

- One behavior per file. Name the file after the behavior:
  `run/value-if-join-never.buk`, `fail/discard-mustdrop.buk`.
- Put new files under `tests/corpus/{run,fail,check}/<area>/`, where `<area>` is
  the slice's topic (`scalars`, `modules`, …).
- **Fail cases pin the exact error multiset**: one `expect-error` line per
  reported diagnostic, so a duplicate or cascade diagnostic shows up as a
  failure. Add `@ line:col` at least for the primary error; each positioned
  line needs its own diagnostic at that position.
- **Directives are exact.** Write `// key: value` with a lowercase key and the
  colon right after it. A header comment that starts like a key in any other
  spelling (`// Expect-exit: 3`, `// expect_stdout: x`, `// expect-exit 3`)
  fails the case, and so does a directive-like comment after the first code
  line. Free-text header comments must not start with a key's words
  (`corpus`, `deps`, `expect exit`, `expect stdout`, `expect error`).
- Derive cases from the spec's acceptance list:
  - one positive case per rule;
  - the negative neighbor of each rule;
  - the boundary values (MIN/MAX, empty, one, many);
  - interactions with ownership exits (`use`, typed failure, Panic).
- Use `expect-stdout` once the needed Std output APIs exist. Until then,
  communicate results through the exit code (`return 42` on success, a distinct
  code per failed check).
- Numeric literals in corpus tests are free: the Std literal rule does not apply
  here.

## Run

```powershell
pwsh ./tools/buk.ps1 test -Filter "Category=Corpus"
pwsh ./tools/buk.ps1 test -Filter "FullyQualifiedName~CorpusTests&DisplayName~scalars"
```

A failing case prints the actual diagnostics (id, line:col, message), stdout and
exit code. Paste those into the header only when the new output is the
*specified* behavior.

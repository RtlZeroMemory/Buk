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
// expect-error: SEM117 @ 12:9             (fail; repeatable; the error set must match exactly)
module Main;
...
```

## Guidelines

- One behavior per file. Name the file after the behavior:
  `run/value-if-join-never.buk`, `fail/discard-mustdrop.buk`.
- Put new files under `tests/corpus/{run,fail,check}/<area>/`, where `<area>` is
  the slice's topic (`scalars`, `modules`, …).
- **Fail cases pin the exact error set**, so cascades show up as failures. Add
  `@ line:col` for the primary error.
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

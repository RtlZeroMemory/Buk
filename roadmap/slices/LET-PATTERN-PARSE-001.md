# LET-PATTERN-PARSE-001: a refutable tuple `let` pattern is a parse diagnostic, not an out-of-memory crash

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | B (parser) |
| Depends on | none |
| Unblocks | robust tooling on malformed input (LSP, formatter) |
| Decisions | LB1, P1 (correctness bugs first), DG1 |
| Profile | stdlib-core |
| Status | landed |

## Goal

The parser rejects a refutable pattern in a `let` with a located diagnostic
(DG1) instead of running out of memory.

## Why now

Found by the NESTED-EXHAUSTIVE-001 review (reviewer probe, not re-run by the
writer to spare the shared machine):
`func F(b: bool): i32 { let (x, true) = (1, b); return x; }` makes
`bukc emit hir` fail with "Fatal error 0xE0004743" / "Out of memory"; the stack
is in `Parser.parseStatement` (`src/Buk.SourceSyntax/Syntax.fs`).

## Scope

- Fix the `let` pattern statement in the parser so it terminates on every
  input; a literal inside a `let` pattern is one SYN diagnostic at the literal.
- Search the sibling statement parsers (`for` patterns) for the same loop.

## Acceptance

- The program above is one located diagnostic, exit code 1 (corpus `fail`).
- A fuzz-style corpus case with each literal kind in a `let` tuple pattern.

## Landed

Landed inside the [MATCH-LITERAL-JOIN-001](MATCH-LITERAL-JOIN-001.md) bundle
by the owner's directive (decisions LB1, MJ5). The binding statement parses any
non-name element as one pattern and reports one SYN203 at it; the tuple loop
always advances. Corpus: `tests/corpus/fail/let-patterns/` (twelve malformed
heads) and `run/let-patterns/tuple-names-bind.buk`; F#: the fragment sweep
`malformed let patterns always terminate with located diagnostics` in
`SourceSyntaxTests.fs`. The pre-fix out-of-memory was reproduced by the review
probe, not re-run, to spare the shared machine.

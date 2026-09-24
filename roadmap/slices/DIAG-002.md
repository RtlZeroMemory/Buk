# DIAG-002: diagnostics that humans and agents can act on

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (MIR/borrow reporting) |
| Depends on | the 2026-09-24 reconciliation (DIAG-001 part: path:line:col rendering, expected/found types, cascade suppression, JSON diagnostics) |
| Unblocks | DIAG-003, VERIFY-CONSOLIDATE-001 (moves the borrow check with its classification), LSP |
| Decisions | P2, DG1, DG2 |
| Profile | stdlib-core |
| Status | landed |

## Goal

Every user-caused MIR error is a user diagnostic with a source span (precise
where the producer has witnesses, the statement or function otherwise), and the
common mistakes read well. Precise witness spans for the coarse cases are
DIAG-003 work.

## Split

Split under W4 so one review round covers a coherent part. This slice owns items
1, 3, 5 and 10 below. Semantics after syntax errors, `bukc explain <code>`, the
root diagnostic source in the failure, the SVC011 structural fingerprint, builtin
qualifiers versus generic parameters and the PRJ032 attribution residuals
(formerly items 2, 4 and 6–9) moved to [DIAG-003](DIAG-003.md).

## Scope

1. **Borrow/MIR errors as user diagnostics.** Before this slice only the exact
   string `"MIR061 conflicting imported boundary relation"` was routed to user
   diagnostics (`CompilerSession.InstantiatedMir`, with a sibling copy in
   `compileSourceFreeModules`); other user errors, such as a lock guard live
   across `await`, surfaced as `infrastructure: MIR052 local #N` with exit 2 and
   no span. MIR admission now returns a `MirRejection` that its producer
   classifies by the rule that fails (decision DG1): borrow conflicts (SEM202),
   suspension crossings (SEM349), unproven crossings (SEM350), borrowed-value
   escapes (SEM351), fallible Take owner escapes (SEM352) and, as an
   Unsupported-category limitation (decision DG2), uninferred parameter
   invalidation (SEM353) are user diagnostics with exit code 1,
   located against the SemanticGeneric source map; every other failure is an
   invariant, reported as an internal compiler error with a bug-report hint
   (exit 5). The string-equality routing is gone, and the classification table
   lives in `compiler/diagnostics.md`. VERIFY-CONSOLIDATE-001 moves the borrow
   check out of the verifier together with this classification.
3. **No internal identities in messages.** Diagnostics print source names:
   SEM230 names the called function, SEM095 the interface, the type renderer
   has no `type#N` fallback, and MIR-derived diagnostics name places from their
   declaration ranges. A corpus-wide check fails any `fail` case whose
   diagnostic text shows `#<digits>`.
5. **Borrow witness notes.** Related spans carry labels ("'items' is borrowed
   here", "'first' is used later here", "'cell' is declared here"), replacing the
   boilerplate notes ("loan issue: related source span"). Human output prints
   each label at its location; the CLI JSON `related` objects carry `label`.
10. **Command-line flag tables** (deferred from the 2026-09-24 compiler review,
    finding D1). The parser's arity tables derive from `CommandLine.Flag`, and a
    test pins that every `Flag` spelling is parsed and every command-table flag
    is a `Flag` of the declared arity; the `CommandLine.fs` comment says so.

## Acceptance

- The lock-guard-across-`await` case gives a user diagnostic with a span and exit
  code 1, also inside a generic instance and for a `use` binding.
- Every user-caused MIR rule family is a user diagnostic (exit 1) naming its
  function; only invariants are internal compiler errors (exit 5).
- No message contains `#<digits>` identities (regression test over the corpus).
- A borrow conflict's related spans say what happened at each span.
- Every `CommandLine.Flag` spelling is present in the parser tables.

## Tests

Corpus `fail` cases with `@ line:col` under `tests/corpus/fail/diagnostics/`;
update the tests that asserted infrastructure output.

## Documents and ledgers to update

`compiler/diagnostics.md`, `compiler/services-tooling.md`, `tests/corpus/README.md`.

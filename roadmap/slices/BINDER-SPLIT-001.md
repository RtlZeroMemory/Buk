# BINDER-SPLIT-001: split the binder's god functions

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | B (behavior-preserving refactor) |
| Depends on | HIR-COLLAPSE-001; no L1/L2 slice in flight (it touches the same files) |
| Unblocks | parallel F# type checking, cheaper binder changes |
| Decisions | P2 |
| Profile | stdlib-core |
| Status | queued |

## Goal

Replace giant single functions with cohesive, separately compiled units:
- `BodyBinding.prepareDefinition` is 9,164 lines, with `bindExpressionCore` at
  about 5,180 lines inside it;
- 60 functions are 500 lines or longer, holding about 46% of the code.

## Scope

- Extract expression-kind binders into files grouped by concern (calls and
  members, operators and literals, control and patterns, closures, ownership
  operations) with an explicit binding context record instead of closure capture
  of a giant scope.
- Add `.fsi` signatures at the new boundaries. Measure whether F# type-checking
  parallelizes and whether reference-assembly churn drops (see REF-ASSEMBLY-001).
- Behavior-preserving: no diagnostic text or ordering changes.

## Acceptance

- The full suite is green with identical diagnostic output on the corpus.
- Build time before/after for a one-line body edit in the binder.
- No function over 800 lines remains in `Binding/`.

## Documents and ledgers to update

`status/compiler-architecture.json` (implementation groups/files),
`compiler/semantic-context.md`.

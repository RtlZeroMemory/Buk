# PRELUDE-RESULT-001: Result in the prelude

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | C (public name resolution) |
| Depends on | TEXT-CONST-001 (lane order) |
| Unblocks | ordinary `attempt` and `Result` use without a repetitive import |
| Decisions | F4, P3 |
| Profile | stdlib-core |
| Status | queued (owner-ratified design, not implemented) |

## Goal

Resolve the canonical `Std.Kernel.Result` through the prelude beside `Option`,
without an explicit import. `Result` remains ordinary success/error data;
`attempt` and `try` retain their separate failure-control rules.

## Why now

bsum imports Result solely so `attempt` can materialize typed failure. Without
the import, the compiler reports `SEM132` as if Result were unavailable rather
than providing the foundational name promised by the prelude design.

## Scope

- Add Result to the actual prelude name-resolution owner, including imported
  packages and source-free consumers. Use the one canonical Std.Kernel identity.
- Ensure `attempt` can construct its ordinary Result value without an explicit
  import; migrate redundant first-party imports where they serve only this use.
- Preserve explicit-import/local-name precedence and ambiguity diagnostics
  according to the existing prelude resolution rules.

## Out of scope

Changing Result layout, constructors, failure conversion, `try`, or Option.
DIAG-003 owns better SEM132 wording for contexts where the required Result
identity truly cannot be resolved.

## Design notes and known code sites

`language/modules-packages.md` already lists Result among designed prelude
identities. `language/failure.md` owns the distinction between Result data and
typed failure. This slice makes the promised lookup real.

## Acceptance

- A minimal package using `Result[T,E]`, `.Ok`/`.Err` in typed context and
  `attempt` compiles and runs without importing Result. A source-free consumer
  resolves the same identity.
- An explicit import of the same canonical Result remains valid and selects
  that identity. A local declaration or conflicting import follows the
  established shadowing or ambiguity rule; no second builtin Result appears.
- `attempt` still materializes a failure as data; `try` still re-enters Result
  under its existing ownership rules. Missing or malformed Result
  constructions get user diagnostics, never an internal error.

## Tests

Corpus run/fail cases for no-import use, explicit import, conflicting names
and failure/data behavior; one source-free native consumer.

## Std use

Remove imports used solely to make Result available as a foundational type.

## Adoption list

`dogfood/bsum/src/main.buk`'s explicit Result import.

## Documents and ledgers to update

`language/modules-packages.md`, `language/failure.md` only if the existing
wording needs precision, `status/language-capabilities.json` with state and
evidence only after implementation and S3.

## Flagship use

Remove bsum's workaround and pain point 16.

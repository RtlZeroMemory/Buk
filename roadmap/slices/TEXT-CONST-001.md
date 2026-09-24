# TEXT-CONST-001: StringView literal constants

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | C (language semantics and projection) |
| Depends on | MODULES-002 (lane order) |
| Unblocks | named, projected text constants; FLAGSHIP-001 column headings |
| Decisions | F2, P3 |
| Profile | stdlib-core |
| Status | queued (owner-ratified design, not implemented) |

## Goal

Admit `const Name: StringView = "literal";` at module and inherent scope. A
constant's name, visibility and projected identity follow the existing scalar
constant rules. Its value is a valid, static-backed StringView literal.

## Why now

bsum's `Heading(column)` function exists because `SEM322` rejects text
constants. F2 admits the narrow literal form without a general text evaluator.

## Scope

- Admit a string literal initializer for a `StringView` constant at module and
  inherent scope, including `export` where scalar constants allow it.
- Normalize literal escapes and UTF-8 once through the existing string-literal
  owner. Preserve static backing and exact bytes through binding, lowering,
  projection and source-free imports.
- Project an exported constant with its declaring module or inherent owner,
  visibility, type and value; reject inaccessible constants as today.
- Replace bsum's heading function with named constants where it currently
  stands in for this feature.

## Out of scope

Text concatenation, calls, interpolation, conversion or arbitrary constant
evaluation; local text constants; other view types. The current scalar
constant evaluator stays its own owner.

## Design notes and known code sites

`language/types.md` and `language/grammar.md` describe the scalar constant
subset. The existing parser admits the declaration shape, while binding and
constant normalization reject StringView. Preserve the MODULES-002
module-qualified identities in `.bki`.

## Acceptance

- Empty, ASCII, escaped and non-ASCII literals yield their exact bytes in a
  module constant and an inherent constant; repeated calls observe stable
  backing after stack reuse.
- An inherent literal constant on a generic nominal owner resolves through
  valid applied types and type aliases, retaining the nominal owner/member
  identity and exact bytes in a source-free consumer. Invalid applications and
  inaccessible owners or members receive user diagnostics.
- A source-free consumer reads an exported constant with the same bytes and
  owner; a private or internal constant cannot be accessed outside its scope.
- A nonliteral initializer (including concatenation or a call) and a string
  literal annotated as an unrelated type get user diagnostics, not an internal
  error or implicit conversion.
- Existing scalar constants and constant-cycle diagnostics retain their rules.

## Tests

Corpus run/fail cases for each admission and rejection, including a generic
inherent owner through an applied type and alias; source-free native consumer
for that owner and a static-backing regression.

## Std use

Named literal constants may replace repeated fixed text only where they
actually simplify source; no new Std API is required.

## Adoption list

`dogfood/bsum/src/output.buk`'s `Heading(column)` function and its callers.

## Documents and ledgers to update

`language/types.md`, `language/grammar.md`, `language/syntax.md`,
`compiler/projection-interface.md`, and `status/language-capabilities.json`
with state and evidence only after implementation and S3.

## Flagship use

Replace bsum's heading workaround and remove pain point 15.

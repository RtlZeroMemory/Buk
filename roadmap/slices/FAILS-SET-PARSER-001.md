# FAILS-SET-PARSER-001: Annotations after a failure set

| Field | Value |
| --- | --- |
| Lane | L1 |
| Minimum review tier | B (parser) |
| Depends on | none |
| Decisions | ERROR-COMPOSE-001 failure sets |
| Status | queued (bug stub, found by the BORROW-PRECISION-001 RESIDUALS review; not a borrow row) |

## Defect

`fails Other | E2 [noalloc]` parses the annotation list as generic arguments of the last member
`E2`, instead of as the function's annotation list after the failure set.

## Verdict

REPAIR in the parser's failure-set production. The grammar owner decides how a `[` after the
last failure-set member is read and documents it in the language reference. The defect predates
the borrow programme.

## Acceptance

- `fails A | B [noalloc]` is accepted with the annotation applied.
- A generic member such as `fails A | Wrapped[E]` still parses as a generic member.
- An ambiguous form, if the grammar keeps one, is a compile-fail case that names the fix.
- `lib/`, `dogfood/` and `tests/` are migrated if the spelling changes (SB7).

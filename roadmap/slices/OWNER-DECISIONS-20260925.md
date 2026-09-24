# OWNER-DECISIONS-20260925: record owner ratifications and queue their slices

| Field | Value |
| --- | --- |
| Lane | docs (coordinator documentation slice) |
| Minimum review tier | A |
| Depends on | none |
| Unblocks | VIEW-SELF-COPY-001's settled rule; TEXT-CONST-001, PRELUDE-RESULT-001 and GRANT-SCOPE-001 planning |
| Decisions | VS1, F2, F3, F4; Astra delegation extension |
| Profile | foundation |
| Status | landed |

## Goal

Record the owner's 25 September decisions before their implementing slices run.
This slice changes documentation and queue order only; none of the four
capabilities is implemented or evidenced here.

## Scope

- Record VS1 and ratify F2–F4 in the decision log; extend the existing
  delegated-design rule to the Astra coordinator in one line.
- Replace VIEW-SELF-COPY-001's open design gate with VS1.
- Specify TEXT-CONST-001, PRELUDE-RESULT-001 and GRANT-SCOPE-001 with
  behavioral, negative, boundary and hostile acceptance.
- Place the new specs in lanes L1 and C; verify the roadmap, slice README,
  CONTEXT and `status/project-state.json` next goals remain consistent.

## Out of scope

Compiler, Std, test and normative language changes. The implementing slices
own those changes and their executable evidence.

## Acceptance

- Every recorded decision has the owner's status and an implementing spec.
- New specs' dependencies agree with lane order and the roadmap's cross-lane
  prerequisites; links and lane next goals pass `truth`.
- No capability state or evidence ID is advanced by this docs slice.

## Tests

`pwsh ./tools/buk.ps1 check`; foundation S3. No corpus or F# tests added.

## Std use

None; documentation only.

## Adoption list

None.

## Documents and ledgers to update

`development/decision-log.md`, the four slice specs named in Scope,
`roadmap/roadmap.md` and `roadmap/slices/README.md`. Check the unchanged
`CONTEXT.md` and `status/project-state.json` next goals against both lane rows.

## Flagship use

None in this slice. TEXT-CONST-001 and PRELUDE-RESULT-001 own bsum migration.

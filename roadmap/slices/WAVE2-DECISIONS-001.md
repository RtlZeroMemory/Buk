# WAVE2-DECISIONS-001: record the owner's 25 September decisions and specify F2, F3, F4

| Field | Value |
| --- | --- |
| Lane | none (documentation slice of the wave-2 coordinator, row D) |
| Minimum review tier | A (roadmap and development Markdown only) |
| Depends on | HARNESS-DOCS-001 (lands through the documentation path it adds) |
| Unblocks | TEXT-CONST-001, PRELUDE-RESULT-001, GRANT-SCOPE-001 (their specs exist) |
| Decisions | F2, F3, F4 (ratified by the owner, 2026-09-25), PR1, the delegation rule in "How decisions are made" |
| Profile | docs |
| Status | landed |

## Goal

Put the owner's 25 September 2026 decisions on flagship findings F2, F3 and F4
into the decision log, record the extension of the design delegation to the
wave-2 coordinator, and turn the three decisions into implementation specs
placed in their lanes.

## Why now

F2, F3 and F4 were `proposed` and waited for explicit owner ratification
because they fix public semantics or a trust contract. The owner approved all
three on 25 September 2026. Until a spec exists and a lane row names it, no
writer can pick them up.

## Scope

- `development/decision-log.md`:
  - F2, F3 and F4 get the status "ratified by the owner (2026-09-25)" and their
    implementation slices. F2's slice is TEXT-CONST-001 in lane L1 (the old row
    said L2). F3's slice is GRANT-SCOPE-001 in lane C. F4's slice is
    PRELUDE-RESULT-001 in lane L1. F4 keeps its note that the SEM132 wording
    belongs to DIAG-003 item 19. The original text of each row is kept.
  - The delegation bullet in "How decisions are made" records that on
    25 September 2026 the owner extended the delegation to the wave-2 Claude
    coordinator session.
  - A new section records PR1, the coordinator's decision under the delegation
    that `attempt` materializes the canonical Std.Kernel `Result` by identity.
- Three new specs: [TEXT-CONST-001](TEXT-CONST-001.md),
  [PRELUDE-RESULT-001](PRELUDE-RESULT-001.md) and
  [GRANT-SCOPE-001](GRANT-SCOPE-001.md). Their design constraints were settled
  by the coordinator under the owner's delegation, and each spec is the record.
- Lane rows in `roadmap/roadmap.md` and `roadmap/slices/README.md`:
  - L1: MODULES-002 → TEXT-CONST-001 → PRELUDE-RESULT-001 → SYNTAX-ERGO-001 → …
  - C: VIEW-SELF-COPY-001 → FOR-FIELD-FORWARD-001 → COMPILER-CACHE-001 →
    GRANT-SCOPE-001 → DIAG-003 → …
  - There is no cross-lane prerequisite, so the cross-lane table is unchanged.
- Specs whose lane-order notes or references change: SYNTAX-ERGO-001 (now
  follows PRELUDE-RESULT-001), DIAG-003 item 19 (narrowed by PR1) and
  LOCK-PORTABLE-001 (grants bind the authority scope identity of
  GRANT-SCOPE-001, not the snapshot/build identity).
- `CONTEXT.md` where it lists what is missing and describes the grant loop. The
  first slice of every lane is unchanged, so the CONTEXT lane table and
  `status/project-state.json` `nextGoal` stay valid.

## Out of scope

- Other owner decisions of 25 September 2026: VIEW-SELF-COPY-001 records VS1,
  and HARNESS-DOCS-001 records the documentation-path rule. SB6a ratifies on its
  own schedule.
- `status/*.json`, `dogfood/` (including `dogfood/bsum/PAIN-POINTS.md`; the
  implementing slices update rows 15, 16 and 20), `language/`, `std/`,
  `compiler/`, `tools/`, `src/`, `tests/`, `lib/`.

## Acceptance

- `pwsh ./tools/buk.ps1 truth` passes: links resolve, and the lane rows,
  CONTEXT lane table and `nextGoal` agree.
- Each new spec has every template field, and its "Depends on" agrees with the
  roadmap's cross-lane table.
- The decision log rows name the correct lanes and slices and keep their
  original text.

## Tests

None beyond `truth` and the documentation checks of the `docs` profile.

## Std use

None.

## Adoption list

Empty.

## Documents and ledgers to update

The files listed under Scope.

## Flagship use

None directly. The three specs each name their bsum use (PAIN-POINTS #15, #16
and #20).

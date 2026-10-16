# BORROW-PRECISION-001 member JOINS: completion matrix

Tasks: T4.3 (the boundary-join gate, FN3 stage 1; C12, C13), the FN3 stage-2 checkpoint (BP-R94
item 2), then T4.4 for exactly the ratified classes. Base `ffe430cce`; every verdict move is
reported against it (BP-R38). Design note: [joins-design.md](joins-design.md). Gate record:
[../joins-gate.md](../joins-gate.md).

| Id | Item | Disposition | Evidence |
| --- | --- | --- | --- |
| G1 | Re-derive the boundary-inference surface from code: descriptor canonicalisation (`RelationDescriptor.create`), refinement (`refinesWith`, the equal-count rule), EL1 (`BodylessReading`) and its recursion cut | done | gate §2 G1 (`create`, `refinesWith`, `BodylessReading`) |
| G2 | Inference joins (`InferredBorrowOrigin.relationsOf` / `inferredRelations`, `MirRelationInference.publicPath`) and SCC budgets (`MirSummaryScheduler`) | done | gate §2 G2 (`relationsOf`, `publicPath`, `MirSummaryScheduler` fixed point and ceiling) |
| G3 | Every reduction-failure channel: SEM356, SEM358, SEM359, SEM410 (and SEM355/SEM357 at EL1) | done | gate §2 G3 table |
| G4 | Unspecified versus independent in every `.bki` container (descriptor codec, slots, callable types, associated relations) | done | gate §2 G4 |
| G5 | Class A, split-atom refinement: specimen set (rejected today with exact diagnostic, safety argument, unsafe twin, proposed summary and `.bki` form) and a verdict | PROVEN-FINITE, conditional on EXITS T2.12b (BP-R106) | gate §3 (round 2: callable-only scope, Owned rule, MIR079 kept, twins) |
| G6 | Class B, mixed shared/exclusive authority on one opaque path: specimens incl. `visible-pair` (43) vs its opaque collapse (SEM410), the twin `mixed-opaque-write` (must stay SEM202 under any join), and a cross-package source-free specimen | PROVEN-FINITE (B and B0) | gate §4 (round 2: SEM351 route traced, RE5 amendment, kind-for-kind keyed on writability, bodyBound obligation) |
| G7 | Class C, the EL1 recursion-cut repair: specimens and a verdict | REFUTED | gate §5; probes c01-c03, pins `recursive-type-*` |
| G8 | Coordinator addition: the soundness bundle's token-inside-aggregate shapes (j1, j2, x11, x8, n1, n3-n5, z1, z2, z4, z6 and their `-outer` valid forms; the bundle record has no z8-z10) assessed as a candidate join class | UNRESOLVED, not a join class | gate §6; existing `scratch-claim-container-token-*` pins cited |
| G9 | Specimens land as corpus pins with today's verdicts | done | round 3: 68 corpus cases (67 files + 1 package) from `.buk/jp/pins.sh`; selection run in both modes (TRX paths in the IMPLEMENTED event) |
| G10 | Gate record lists every class PROVEN-FINITE / REFUTED / UNRESOLVED; draft FN3 stage-2 row names only PROVEN-FINITE classes | done | gate §1 verdicts, §8 draft row |
| G11 | `IMPLEMENTED JOINS T4.3 <sha>`; Tier-C pre-review clear; coordinator ruling recorded | done: round 1 BLOCKED (BP-R106); round 2 rechecks left text conditions; FN3 stage 2 ratified for A, B, B0 (BP-R114) | gate §8 ratified row, §9, §10 |
| J1 | T4.4 per ratified class: caller loaning, `.bki` canonicalisation, forged-descriptor refusal, `compiler-primitives.json` entry for any new atom | open | |
| J2 | Per ratified class: specimen runs natively and under the oracle; unsafe twin rejected from source and source-free; generic, capsule and callable forms agree; failure and panic exits keep verdicts | open | |
| J3 | FN3 decision-log row edit (stage 2 ratified classes, or struck) | done | `development/decision-log.md` FN3 status (BP-R114) |
| J4 | If no class qualifies: member struck and recorded (plan §8) | not applicable: A, B and B0 ratified (BP-R114) | |
| E1 | Soundness bundle unsafe sets rerun on both compilers, every one still rejected (C33 escape sets; j1/j2, x11/x8, n1-n5, z1-z10; the bundle's corpus fail pins) | open | |
| E2 | Focused selections in Production and `BUK_VERIFY=shadow-assert`; corpus slices; matrix sample with BP-R38 moves; job-count parity where width matters | open | |
| E3 | `Slice=architecture`; `check` passing; TRX counted | open | |

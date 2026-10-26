# Absorption ledger (CO-R56: nothing silently lost)

Every open item known on 25 October 2026 and its disposition in [BORROW-FOUNDATION-001](../../slices/BORROW-FOUNDATION-001.md):
`task <id>` (its own card), `merged <id>` (part of a card), or `dropped: <reason>`. Task ids: L (LANDING), C
(CONTRACT), K (CATALOG), G (GENERATOR), V (VIEWED-STORAGE), P (PROVENANCE), X (VERIFIERS), A (GATES), R (RESIDUALS),
Q (QUALIFY). Sources: the coordinator handoff of 25 October 2026 (§4, §6), the CLOSEOUT-002 journal tail
(CO-R172..CO-R176), the CLOSEOUT-002 spec (members; the census list at landing), the integration record (end-of-merges
table, wave-8 block), the member branches, W4's inventory ([defects](findings/defects.md), [w4-defects §2](findings/w4-defects.md)).

## A. Handoff queue and in-flight work

| # | Item | Source | Kind | State 2026-10-25 | Disposition |
| --- | --- | --- | --- | --- | --- |
| A1 | C1 #17-#22 fix at `11692067a`: recheck by rev-c1-5, merge | handoff §4; journal 12:xx | soundness fix (on main unfixed) | FIXED on branch, unreviewed since bced16771 | task L-1, L-2 |
| A2 | C1 `repair/local-callee-access-in-relation-phase` (CO-R172 r2) | c1-matrix | REPAIR | open | task P-1 |
| A3 | C1 `repair/viewed-storage-one-owner` (CO-R176; `c1-viewed-storage-unify.md`) | CO-R175/176 | architecture | open, ruled in-sprint | task V-1..V-5 (placement decided: FOUNDATION-1, sprint §12 recorded decision 1 §12.1 of the sprint) |
| A4 | C1 phase 2 (CO-R68: EB(C) carrier separation; token element backing at the boundary) | CO-R63-R68 | NEW | open | task R-5 |
| A5 | C1 v70 precision loss carried with EB(C) (CO-R39) | CO-R39 | named limit | recorded | merged R-5 |
| A6 | derived-write capacity rows, N=50 refusal, uncharged scan | spec C1; census | NEW / perf | open | merged P-5 (charging), R-5 (rows) |
| A7 | C6 MIR057 on `gates-c1-i01` (binder vs MIR; second witness a11) | handoff; int row 28 | internal error | open on int | task L-3 (interaction), X-1 (one owner) |
| A8 | C6 Keep3 carried NEW (CO-R30) | CO-R30 | NEW | carried | task R-4 |
| A9 | C6 F4 MIR carrier arm reverted (CO-R50) | CO-R50 | NEW | carried | merged R-4 |
| A10 | C6 BB1 ClosureInvoke, BB2 partial move | int row 28; spec C6 | NEW | carried | task R-4 |
| A11 | C6 SEM164 / SEM120 / SEM095 rows | spec C6; census | NEW | censused | merged R-4 |
| A12 | C2 bounded-template false SEM358 (C2-introduced) | handoff update | REPAIR | open on int | task L-4 |
| A13 | C2 phase 2 (opaque-holder, BP-R257e, `lr`, `og2v`) | handoff §4 | NEW | paused | task R-3 |
| A14 | C2 DeferredOpen form (CO-R31) | CO-R31 | NEW | carried | merged R-3 |
| A15 | C2 BP-R236h defence rows; `trusted-stub-trap-body-plain-reading` | census | NEW | open | merged R-3 (the export skip arms also X-2) |
| A16 | C11-9: bp-r193/ThreadHandle MIR062, g10-rr11, receiver ordering, c1-f4, chain-view REPAIR | handoff §4 | internal error + REPAIR | WIP `56d0e9862` | task L-7; unfinished parts R-8a |
| A17 | C11 T1/T2 pins; Replace-exchange template-part MIR062 (CO-R146) | CO-R145/146 | internal error | open | merged L-7 / R-8a |
| A18 | C3 `191cbf712` recheck and merge (CO-R165) | handoff | review + merge | open | task L-5 |
| A19 | C3 named precision limits (`c3-x-*`) | int row 25 | named limit | recorded | dropped: correct rejections by design, recorded in the C3 matrix |
| A20 | C4b `693184606` recheck, merge, SummaryProduction re-pin | handoff; int row 25 | review + merge + re-pin | open | task L-6 (re-pin verdict; R-6 if deferred) |
| A21 | C4 `token-overwrite-derivation-after-overwrite` (CO-R137) | int row 22 | NEW | carried | task R-6 |
| A22 | C5 (b)/(c)/(d) callable environment facts | handoff; CO-R36/R41/R54 | NEW | paused | task R-1 (on P-4) |
| A23 | C78 phase 3 stage A (`23701a3e0`, accepts u-z1) | handoff | NEW mid-flight | WIP, never merge | task L-9 (record), R-2 (rebuilt on V-2) |
| A24 | C78 part-1 CompilerCli REPAIR (`fba1fa4b5`) | int wave-8 | REPAIR (harness) | on branch only (re-check R2 F3: not an ancestor of the integration; the `CompilerCliTests` red stands) | task L-9 (apply it as its own commit) |
| A25 | C9 IO-1 gap | int row 29 | NEW (diagnostics) | open | task R-7 |
| A26 | C9 E13 timing (CO-R61) | handoff §6 | measurement | open | task Q-4 (L-11 records the carry) |
| A27 | C10b parity sample ceiling (CO-R166) | handoff | harness (a standing wave-8 red: `BorrowParitySampleTests` above 240) | parked | task L-11 (i), Stage 0 (PARITY-CEIL3) |
| A28 | C10b forged Disjoint BKI253 arm | int row 26 | NEW (trust) | carried | merged R-8b |
| A29 | C12 nine untriaged Std alarms; steps 2/4/5 | handoff | verifier | WIP `53972e580` | task L-8 (triage, Shadow station), X-2 (Shadow/S3 gate, sinks; Production only by a later row, FOUNDATION-7 as amended) |
| A30 | C12 capsule miss as BKI253 arm (open design question) | C12 design §7 | decision | open | task X-2, whose design item (6) rules it: no BKI253 arm; an imported-capsule template miss stays MIR090 with provenance text |
| A31 | `residual/element-read-view-provenance` (C6 P3) | int row 30 | NEW | carried | merged R-4 |
| A32 | `residual/std-runtime-scope-spawn-contract-revisit` | census | Std note | carried | task R-9 (to the Std rewrite) |
| A33 | `residual/stable-shared-conformance-admits-reallocating-next` | int census moves | NEW | open | merged R-8b |
| A34 | `false-rejection/template-fixed-array-T-retention-not-inferred` | int census moves | NEW | open | merged R-6 |

## B. Before-freeze and landing items

| # | Item | Source | Disposition |
| --- | --- | --- | --- |
| B1 | two FactProducerGate ratchets | handoff §6 | task L-11 (b) |
| B2 | `git diff --check` on `gates/batch-{1,2,3}.md` | handoff §6 | merged L-11 (g) |
| B3 | the single BP-R150 golden re-capture (466 + wave-8 46) | handoff §6; int wave-8 | task L-11 (a); per-wave thereafter (14 §5) |
| B4 | ContractScheduleTests re-pin once | handoff §6 | merged L-11 (c) |
| B5 | CO-R4 split | handoff §6; int end-of-merges | task A-5 (per mechanism), A-3 |
| B6 | census-pinned docs re-pinned | spec C10; int end-of-merges | merged L-11 (d); Q-5 |
| B7 | decision-log rows owed by members | int end-of-merges | merged L-11 (f); C-4 |
| B8 | format, check, clean-checkout ledger | int end-of-merges | merged L-11 (g) |
| B9 | dated record header and gate states | spec C10 | merged L-11 (e); task Q-1 |
| B10 | pre-check | int pre-check | task L-12 |
| B11 | final Tier C review, S3, land | handoff §6 | task L-13 |
| B12 | `.buk/trash` gate pins bb1-u1/u6 retired (CO-R106/R173) | int row 28 | merged L-14 (record) |
| B13 | CLOSEOUT-002 "Census list at landing" re-derived | spec | merged L-14 |
| B14 | the Muse pre-final review (muse-orchestrator-prompt §6) | handoff §6 | dropped: Muse is stopped (CO-R169); the Stage-0 final review has three Claude surfaces (L-13) |

## C. Census, matrix and review rows

| Group | Rows | Source | Disposition |
| --- | --- | --- | --- |
| The 22 main soundness defects, state on the integration | #1-#15 fixed (19 soundness + 1 wrong-code census rows, verdict REPAIR, `openGaps = integration-executed-observation`) | w4 §2.1 | closed by Stage 0's executed observations (L-10 census steps, L-12 re-triage) |
| #16-#22 | no census row anywhere; keys proposed in `c1-matrix.md:109-143` | w4 §2.1 | task L-10 (rows added and closed by the L-1 pins) |
| Sprint-introduced soundness S-01..S-07 | fixed and merged (S-01/S-02/S-03/S-05 census rows REPAIR) | defects.md | closed by Stage 0 observations (L-12) |
| S-08 (C78 branch accepts u-z1) | never merged | defects.md | task R-2 (the rebuilt mechanism never accepts it; its cell in G-1) |
| Internal errors IE-01..IE-16 | 11 on main fixed on int; IE-11/IE-12/IE-13 sprint-introduced (IE-13 open: MIR057) | w4 §2.3 | L-3 (IE-13), L-7 (IE-12 and the Replace-exchange), X-4 (valid run twins for every one) |
| The 7 programme-owned soundness rows still `open` on main (no longer reproducing; lack reviewed twins) | `closure-take-capture-scratch-backing`, `era1-n9-list-token-for-take`, `look-indexed-element-copy-dangling-stack`, `look-indexed-element-store-sink`, `template-open-field-beside-allocation`, `template-open-item-backing-production`, `token-aggregate-sibling-allocation-backing` | w4 §2.1 | task Q-2 (twins, pins and anchors on the dated tree; G-6 pins them) |
| CLOSEOUT-002 spec census list, 47 residual rows | C1: `collect-into-list-template-iterator-backing` (closed by C2, CO-R78; verify), `element-backing-container-upper-bound`, `is-bound-payload-reborrow-backing`, `derived-write-scan-uncharged-capacity`; C10: `bki253-extension-non-result-facts`; C2: `concrete-look-source-stated-retention-read-as-access`, `source-free-undescribed-template-own-backing`, `opaque-holder-mutview-take-slot-SEM351`, `export-check-skips-non-explicit-backing`, `stated-retention-look-source-read-as-access`, `trusted-stub-trap-body-plain-reading`; C3: three `parametric-*-part-coarse` (closed on int by C3's merge); C4: `rr23/PP-04` (closed on int); C4b: `fail-exit-moved-take-input-landing-order`, `budget-ceiling-mixed-change-look-drops-contract`; C5: `FR-05`, `FR-06`, `IE-40` and its two twins; C6: `generic-return-take-list-without-visible-take-SEM120`, `BB1/fallible-take-sound-false-rejections`, `BB2/partial-move-reclaim`, `free-function-generic-cleanup-lend-SEM095`, `generic-use-policy-discharged-list-SEM164`, `keep3-aggregate-token-retention-sem174`; C7: `joins-class-d-retention-into-token-referent`; C9: twelve diagnostic rows and `explain-e13-pricing`; Std: `std-runtime-scope-spawn-contract-revisit`; three `residual/token-*` rows (closed by execution in CLOSEOUT-C, bookkeeping) | spec "Census list at landing" | C1 rows: R-5 (and P-5); C10: R-8b; C2 rows: R-3 (the two defence rows also X-2); C3 and C4 closed rows: Q-2 verifies the anchors; C4b: R-6; C5: R-1; C6: R-4; C7: R-2; C9: R-7 (E13: L-11/Q-4); Std: R-9; the three `token-*` rows: Q-2 bookkeeping |
| Integration's 7 new phase-2 NEW rows | C1 v70/vF2z (CO-R39), C2 DeferredOpen (CO-R31), BP-R257e and opaque-holder (CO-R40), C4 derivation-after-overwrite (CO-R137), C5 (b)-(d) (CO-R55), C6 Keep3 (CO-R30), ClosureInvoke, F4 carrier arm (CO-R50), FIX-1 q14v `token-from-span-local-field-read-escape-SEM351` | w4 §2.5 | R-5, R-3, R-6, R-1, R-4; FIX-1 q14v: R-5 (named there) |
| Member matrices: open / REPAIR / NEW rows | C1 2 open 8 REPAIR 4 NEW; C2 9 REPAIR 2 NEW; C4 2 named limits; C4b 1 REPAIR; C5 3 open 5 REPAIR 2 limits; C6 3 REPAIR; C78 4 open; C9 2 REPAIR; C10b 3 limits; FIX-1 8 REPAIR 2 NEW | w4 §2.5 table | REPAIR rows: fixed on the branches and merged (Q-2 verifies each anchor); open rows: as A-rows above; named limits: recorded in the dated record (Q-1) |
| Review P3s still open | rev-c6-4 doc nit (fixed at merge); rev-c1-5 F5 (import-writer matrix cell, added), F6 (`InferenceCallFacts` internal), F7 (WIP handoff untracked): done on C1; rev-c11-4 T1/T2 pins; rev-c3-2, rev-c4b-2 P3s | reports | L-1 (C1's), L-7 (C11's), L-5/L-6; any P3 the Stage-0 final review raises is a follow-up card at the head of the serial queue (P2/P3 never block, sprint §5) |
| 425 `unassigned` census rows (not programme-owned) | census.json partition counts | w5 C1 | task Q-0 (triage at S1), verified by Q-2 (owner slice or dropped with a record) |
| Named limits in force | heap-only oracle, MustDrop-walk bound, async-carrier coverage, parity scope, VC1 trust boundary, FN7 key trust, C4 derivation limit, C5 r03 `FirstOf`, C10b's three | w4 §2.5 | stated in the dated record (Q-1); the oracle limit is partly lifted by G-4's stack leg and value twins |

## D. Audit-prompt items

| # | Item | Disposition |
| --- | --- | --- |
| D1 | normative borrow-semantics specification | `compiler/borrow-contract.md` (draft, this slice); C-1, C-2 |
| D2 | one declarative operation catalog + exhaustiveness gate | K-1, K-4, K-5 |
| D3 | type-property catalog | K-2 |
| D4 | semantics-change checklist | contract §7 (this slice); C-5 |
| D5 | one viewed-storage owner | V-1..V-5 |
| D6 | MIR090 as a gate | X-2 (and L-8) |
| D7 | CO-R4 split per mechanism | A-3, A-5 |
| D8 | spec-derived generator | G-1, G-3, G-4 |
| D9 | executable reference model evaluation | G-7 (recorded: the term interpreter; MIR090 as the MIR-level reference) |
| D10 | stack and frame-read oracle coverage | G-4 (stack leg), value twins in every cell |
| D11 | seeded-defect proofs for every fixed class | G-5a/G-5b |
| D12 | S3 gates on the above | G-4, A-4, 13 §5 |
| D13 | process: design-first, reviewers given the spec, FIXED definition, wave size, task cards | 14; C-5 |

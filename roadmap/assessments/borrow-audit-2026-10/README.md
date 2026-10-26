# Borrow checker and language-semantics audit, October 2026 (BORROW-AUDIT-002)

Written 25 October 2026 by Claude Fable 5.1 (lead auditor and planner) at the owner's instruction, with seven
Fable 5.1 investigation workstreams at high effort and a two-reviewer adversarial re-check on Fable 5.1 at high effort
(the Opus 5.5 budget fallback of `00-orientation.md`, recorded in `20-reconciliation.md`). Trees: origin/main
`3cf422e1c`; the BORROW-CLOSEOUT-002 integration `c02c84907`; C1 `11692067a`; C12 `53972e580`; C78 `23701a3e0`.
Every executed claim names its probe (program, command, exit codes); every read claim names `file:line`, a
decision or ruling id, a commit or a review report. Delivered by [BORROW-FINISH-PLAN-001](../../slices/BORROW-FINISH-PLAN-001.md);
the plan is [BORROW-FOUNDATION-001](../../slices/BORROW-FOUNDATION-001.md).

> Amended 2026-10-26 (Muse re-verification, same slice): execution is serial (FOUNDATION-9), the Std code
> gate is qualification T (FOUNDATION-8 as amended), MIR090 defaults to Shadow/S3, the 22-defect record is
> gated by independent replication (LANDING L-0), and the harness strictness fixes land with the plan. The
> findings below are the audit's dated record and are unchanged; where they describe waves, the sprint spec
> §4 is operative.

## The diagnosis in five lines

1. All 22 accepted-wrong-code defects CLOSEOUT-002 found are on origin/main today (run: 41 witnesses, three trees,
   two modes); the integration fixes #1-#15 and still accepts #16-#22, whose fixes sit only on C1's main-based branch.
2. Borrow questions have no owner: of 14 the checker asks, 2 have one producer, 5 have two, 7 have three or more;
   the inference and loan layers answer "which storage does this value view" with different models; by mechanism 6 of 22
   defects are two producers disagreeing (10 by the counterfactual "one owner would have prevented it"), 8 a single
   producer's missing arm, 7 a missing fact, 1 a phase-order bug.
3. Rules are enumerations over IR forms: 88 functions enumerate operator names, 6 consult the one classifier;
   eight hand lists differ from it by 1-22 operations; 314 allowlist entries (432 arms) are fail-open by their authors' labels; the gate counts arms, never owners.
4. No layer produces programs over the escape lattice: the generator enumerates loan overlap in one frame; every
   defect was found by a human adversarial probe (writers 11, reviewers 11, tests 0).
5. No verifier is independent of inference (modes cannot disagree by construction); MIR090 is Shadow-only and does
   not yet see token writes into viewed storage.

## Documents

| Document | Content |
| --- | --- |
| [00-orientation](00-orientation.md) | the auditor's orientation, identities, probing arrangement, budget plan |
| [10-diagnosis](10-diagnosis.md) | root causes ranked with evidence; hypotheses H1-H12 as confirmed / refuted / partial; the taxonomy and what makes each class impossible or detected |
| [12-target-architecture](12-target-architecture.md) | the layering, the architecture decisions D-ARCH-1..7, the migration path, what is deleted, risks |
| [13-test-strategy](13-test-strategy.md) | the layers' roles, the axis lattice, the generator and the reference model, gates at FIXED and in S3 |
| [14-process](14-process.md) | serial execution, design-first per mechanism, the reviewer surface, the FIXED definition, task cards versus the architect |
| [15-plan-outline](15-plan-outline.md) | the decision (b) and the sprint shape before the task cards were written |
| [absorption-ledger](absorption-ledger.md) | every open item of 25 October 2026 and its disposition (CO-R56) |
| [20-reconciliation](20-reconciliation.md) | the adversarial re-check's objections: accepted, rejected with evidence, or changed |
| `compiler/borrow-contract.md` ([link](../../../compiler/borrow-contract.md)) | the draft checker contract this audit produced |

## Findings (Phase 1 workstreams; each ends with its confidence and gaps)

| Workstream | File | Charter |
| --- | --- | --- |
| W1 semantics | [w1-semantics](findings/w1-semantics.md), [w1-constructs](findings/w1-constructs.md) | A1-A5: the fact vocabulary, the type feed, the constructs, the soundness statement, 25 discrepancies; H3, H4 |
| W2 architecture | [w2-architecture](findings/w2-architecture.md) | B1, B3: the module map, the data flow, the fail-open census (the 330-row inventory is `w2-fail-open.csv` in the audit's orchestration folder); H5, H8, H9 |
| W3 fact ownership | [w3-fact-ownership](findings/w3-fact-ownership.md), [w3-producers](findings/w3-producers.md) | B2: every producer of 14 questions; H1, H2 |
| W4 defects | [w4-defects](findings/w4-defects.md), [defects](findings/defects.md) | B4, C2: the inventory and archaeology of 58 defects; convergence; H6, H7 |
| W5 testing | [w5-testing](findings/w5-testing.md), [w5-defects-coverage](findings/w5-defects-coverage.md) | C1, C3: what each layer detects; the lattice; the generator sketch; H6, H9 |
| W6 process | [w6-process](findings/w6-process.md) | D1-D3: the measured process, bottlenecks ranked, why the recommendations did not stop the class; H7, H10, H11 |
| W7 operation catalog | [w7-catalog](findings/w7-catalog.md), [w7-operation-catalog](findings/w7-operation-catalog.md) | E1 seed: IR forms, the classifier, 455 match sites, eight hand lists, the type-property seed; H2, H8 |

Probe programs, scripts and raw results stay in the ignored orchestration folder
`F:/Buk/.buk/orchestration/borrow-audit-2026-10/probes/` (W1 32 programs, W2 9, W3 16 + 6 twins, W4 41, W5 7, W7 2;
`probe.ps1` is the shared runner); GENERATOR task G-6 turns them into tracked pins.

## Adversarial re-check (Phase 3)

Reports verbatim under [opus-recheck](opus-recheck/); the reconciliation is [20-reconciliation](20-reconciliation.md).

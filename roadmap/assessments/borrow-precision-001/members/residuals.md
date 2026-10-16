# BORROW-PRECISION-001 RESIDUALS member: completion matrix

Member of [BORROW-PRECISION-001](../../../slices/BORROW-PRECISION-001.md) (T4.2, T4.5), branch
`slice/borrow-precision-residuals-001`, base `ffe430cce` (the soundness bundle tip). Design note:
[residuals-design.md](residuals-design.md). Verdict moves are reported against `ffe430cce`
(BP-R38).

States: `open`, `in-progress`, `done` (evidence named), `verdict` (REPAIR/NEW given, ruling named).

## T4.2 REPAIR versus NEW (out-of-programme census rows)

| Row | Census key(s) | Mechanism | Verdict | State |
| --- | --- | --- | --- | --- |
| R1 | `live-matrix-mark/.../g2b2/rr15b-generic-iterator-pull`, `.../rr15d-generic-iterator-first-item` | generic forwarding of a conformance's associated item relation | open | open |
| R2 | `live-matrix-mark/.../g10b2/g10b2-overwritten-in-block-valid` | flow-sensitive `storesLocalAllocation` | open | open |
| R3 | `live-matrix-mark/.../g2b3/fr03-failure-payload-take`, `.../fr03-c04-p51-stringmap-failure-payload` | caller-side failure relation | open (plan default NEW) | open |
| R4 | `.../g1c/ie40-scope-fail-span-read-after` (census owner FIELD-STORE-LOAN-001) | caller-side failure relation | open (ownership QUESTION) | open |
| R5 | `plan-disposition/Precision queue: ... (f09/FR08)`, `(i13/FR25)`, `(rr23/PP-04)` | queue rows | open | open |
| R6 | `residual/token-inside-aggregate-callee-store` (j1, j2, x11, x8, n1, n3, n4, n5 and z `-outer` twins) | caller-side retention through aggregate token fields | open (record: NEW) | open |
| R7 | `residual/token-referent-buffer-backing` (r3b) | per-allocation own-buffer backing fact | open (record: NEW) | open |
| R8 | `residual/token-allocator-or-look-claim-retained` | OD2b follow-up | open | open |
| R9 | `residual/CB1/*` (5 rows), CB1 decision row | Change input as a retention source for allocation backing | open (BP-R94 item 3: verdict + recommendation, coordinator rules) | open |
| R9a | CB1 fresh decision id and one-place rename of census keys and texts | rename | open | open |
| R9b | BP-R88 native Collect discharge test restored if CB1 lands | test | open | open |
| R10 | `precision/v11-call-result-backing-loan` (CB1's required narrowing) | `RelationDescriptor.lending` backing-only loan | open | open |
| R11 | `integration-observation/BP-R22/*` (2), `integration-observation/BP-R53/x-field-loop-view-SEM351` | owner "BORROW-PRECISION-001 (Sprint 4)" | open (ownership QUESTION) | open |

## T4.5 invalidation-event inference (DIAG-003 item 12, DG2)

| Item | Acceptance | State |
| --- | --- | --- |
| E1 | body-bearing inferred contracts carry each parameter self-event their calls cause (`InvalidatedBy(p, e(p))`) | open |
| E2 | `fail/diagnostics/undeclared-parameter-invalidation` moves to an executed run case (42 native and oracle) | open |
| E3 | unsafe caller twin: a loan used after the inferred invalidation is rejected (SEM202) | open |
| E4 | source-free callers agree (`.bki` carries the inferred event), both library modes | open |
| E5 | stated contracts still authenticate their upper bound (SEM353 for a stated contract that omits the event; bodyless/imported unchanged) | open |
| E6 | DIAG-003 item 12, DG2 and `compiler/borrow-solver.md` updated; SEM353 text scoped | open |

## Evidence (member level)

| Line | State |
| --- | --- |
| focused selections, Production and `BUK_VERIFY=shadow-assert` (TRX counted) | open |
| corpus slices of the touched owners (heavy) | open |
| borrow-matrix sample, BP-R38 moves against `ffe430cce` (heavy) | open |
| every flip: unsafe twin rejected; 42 native and under `BUK_RUNTIME_ORACLE=poison-quarantine-v1`; source-free in both modes | open |
| C33 / BP-R89-R92 unsafe probes still rejected (copied from the reviewers' folders) | open |
| job-count parity (BUK_JOBS 1, 2, 8) where width can matter | open |
| census re-pin (BP-R77) by script, `BorrowBaselineLedgerTests` | open |
| `Slice=architecture`, `check` | open |

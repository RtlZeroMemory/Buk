# BORROW-WITNESS-001 member DIAG: completion matrix

Member DIAG of [BORROW-WITNESS-001](../../../slices/BORROW-WITNESS-001.md) (Sprint 3). Base
`ffe430cce`. Scope: [DIAG-003](../../../slices/DIAG-003.md) minus items 7, 8 (WITNESS T3.5,
T3.1), 12 (Sprint 4 T4.5) and the discharged 17, 19-22, 24, 26;
[DIAG-INLINE-ORIGIN-001](../../../slices/DIAG-INLINE-ORIGIN-001.md),
[PLANNED-SITE-ORIGIN-001](../../../slices/PLANNED-SITE-ORIGIN-001.md) and
[RAW-RECONSTRUCTION-DIAG-001](../../../slices/RAW-RECONSTRUCTION-DIAG-001.md). Design note:
[diag-design.md](diag-design.md).

States: `open`, `done` (evidence named), `carried` (REPAIR/NEW verdict, owner), `obsolete`.

| Row | Item | State | Evidence / disposition |
| --- | --- | --- | --- |
| D3-1 | DIAG-003 1: semantics after syntax errors | open | |
| D3-2 | DIAG-003 2: `bukc explain <code>` (top 30, SEM202, SEM349) | open | |
| D3-3 | DIAG-003 3: root diagnostic source carried in the failure | open | |
| D3-4 | DIAG-003 4: SVC011 structural HIR fingerprint | open | |
| D3-5 | DIAG-003 5: builtin qualifier vs generic parameter (D11) | open | |
| D3-6 | DIAG-003 6: PRJ032 attribution, both shapes | open | |
| D3-9 | DIAG-003 9: SEM350 names the value and the crossing fact | open | |
| D3-10 | DIAG-003 10: SEM351 names value, store/exit and source; retention decision | open | |
| D3-11 | DIAG-003 11: SEM352 names the owner and the failing call | open | |
| D3-13 | DIAG-003 13: source-free imported-place MIR061 parity | open | |
| D3-14 | DIAG-003 14: MIR062 relation-inference failures classified | open | |
| D3-15 | DIAG-003 15: MIR061 `RecoveryProblem.set` sites classified | open | |
| D3-16 | DIAG-003 16: capture SEM202 names the closure or child | open | |
| D3-18 | DIAG-003 18: SEM095 located at the inferred call | open | |
| D3-23 | DIAG-003 23 + H-22 (DQ-01): one SEM202 per write | open | |
| D3-25 | DIAG-003 25: SEM325 cascade after SEM385 | open | |
| D3-H23 | DIAG-003 audit H-23 (DQ-02): loop-backedge view at the function header | open | |
| D3-W | DIAG-003 acceptance: every user-caused MIR rule reports witness spans | open | |
| IO-1 | DIAG-INLINE-ORIGIN 1-2: per-value origins of inline calls / panic-free ops | open | |
| IO-4 | DIAG-INLINE-ORIGIN 4: function-start fallbacks (A14 reproducer fixture) | open | |
| IO-A | DIAG-INLINE-ORIGIN acceptance: relabelled fixtures restored, no new MIR | open | |
| PS-1 | PLANNED-SITE-ORIGIN: y13, y16, y14, g10 report the scope exit | open | |
| RR-1 | RAW-RECONSTRUCTION: repro is one located SEM397, exit 1 | open | |
| RR-2 | RAW-RECONSTRUCTION: one fail case per missing proof (6) | open | |
| RR-3 | RAW-RECONSTRUCTION: run case with proved extent | open | |
| C-1 | census `internal/RAW-RECONSTRUCTION-DIAG-001` | open | |
| C-2 | census `internal/DIAG-003/item13` | open | |
| C-3 | census shared stub rows (TOTAL / DIAG / PRECISION) | open | partition asked (QUESTION 1) |
| E-1 | determinism: BUK_JOBS 1/2/8, fresh vs incremental | open | |
| E-2 | focused selections, Production and shadow-assert | open | |
| E-3 | corpus slices + borrow-matrix sample (BP-R38 moves) | open | |
| E-4 | `Slice=architecture`, `check` | open | |
| E-5 | docs: `compiler/diagnostics.md`, `compiler/services-tooling.md`, ledgers | open | |

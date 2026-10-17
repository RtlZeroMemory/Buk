# BORROW-CORE-001 T2.6d / T2.7e pathology timing (BP-R204)

- Tree: landed origin/main `6560eba588da83086d78bc394c498b0ad4fc4530` (tree `2a4e09d1`), CORE-INT worktree build.
- Window: coordinator QUIET held; run directly (not through machine.ps1), no processor cap.
- Command: `pwsh ./tools/buk.ps1 scale -Workloads pathology -PathologyGrowth -Repeat 5 -Seed 1 -SkipRust -Output .buk/int2/pathology-scale`
- Results: `results-6560eba58.json` beside this file (copy of the CORE-INT worktree's `.buk/int2/pathology-scale/results.json`); log `.buk/int2/pathology-scale.log` there.
- Base comparison: the ceilings and the Sprint 1 baseline are the gate table's own (`roadmap/assessments/borrow-baseline-001/gate-table.md`, "Chained generics" and "Large functions" rows and the per-fixture table, measured on the Sprint 1 base). No `-BaselineCompiler` rerun: no clean origin/main `6383be76b` build exists outside the coordination checkout (the temporary base worktree sits at `21750b2cb`).

## Per fixture (N = 5 each, candidate compiler)

| Fixture | Outcomes | Median ms | Min-max ms | Peak MiB median / max | Time ceiling ms | Memory ceiling MiB | Verdict |
| --- | --- | --- | --- | --- | --- | --- | --- |
| repeat-4096 | ok x5 | 1155 | 1142-1172 | 165.5 / 165.8 | 2000 | 212 | met |
| chained-1000 | ok x5 | 1721 | 1684-1832 | 209.4 / 209.7 | 2700 | 262 | met |
| chained-2000 | ok x5 | 2461 | 2428-2513 | 246.9 / 247.5 | 3800 | 310 | met |
| chained-4000 | ok x5 | 3834 | 3747-3972 | 331.0 / 337.9 | 5700 | 417 | met |
| chained-8000 | ok x5 | 7510 | 7412-7671 | 538.8 / 539.3 | 11000 | 666 | met |
| independent-1000 | ok x5 | 1258 | 1247-1476 | 184.4 / 184.6 | 2000 | 230 | met |
| independent-2000 | ok x5 | 1461 | 1443-1475 | 189.9 / 190.1 | 2400 | 246 | met |
| independent-4000 | ok x5 | 1924 | 1915-1934 | 211.6 / 211.6 | 3100 | 269 | met |
| independent-8000 | ok x5 | 3170 | 3035-3206 | 273.7 / 276.2 | 5000 | 346 | met |
| chained-generic-1000 | ok x5 | 2489 | 2472-2524 | 266.9 / 272.3 | 3900 | 345 | met |
| chained-generic-2000 | ok x5 | 4383 | 4323-4493 | 350.9 / 372.9 | 6800 | 449 | met |
| chained-generic-4000 | capacity refusal x5 (exit 4) | 6904 | 6690-6983 | 543.8 / 550.1 | 10800 (time to refusal) | 681 | met |
| chained-generic-8000 | capacity refusal x5 (exit 4) | 22807 | 22754-23324 | 1281.3 / 1304.4 | 34400 (time to refusal) | 1594 | met |

The scale runner labels any non-zero compile exit "crash". For chained-generic-4000 and -8000, all ten runs end in exit 4 with the located capacity outcome `capacity: relation-points limit 32768 exceeded at borrow-relations in function pathology/Main/function/Run (source offset 330)`. That is T2.6b's typed RelationCapacity refusal, not Sprint 1's internal BND001/CMP001 failure.

## Gate verdicts

- **T2.6d (refusal time within the C11 row):** **met.** The time to the located refusal is 6.90 s at 4k (ceiling 10.8 s) and 22.81 s at 8k (ceiling 34.4 s). Peak memory is 550 MiB (ceiling 681) and 1304 MiB (ceiling 1594). Against the Sprint 1 baseline (6.76 s and 22.84 s), the times are equal within noise.
- **T2.7e (gate-table time ceilings hold):** **met.** All 13 pathology fixtures are within their time and memory ceilings on every run. The ok fixtures stay within about 4% of their Sprint 1 medians (for example chained-8000 7510 ms against 7254 ms, chained-generic-2000 4383 ms against 4388 ms).

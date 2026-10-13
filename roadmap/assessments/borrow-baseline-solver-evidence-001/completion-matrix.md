# Solver member completion matrix

Every current execution is provisional. The complete baseline replays after
PERF-PARALLEL-001 lands; implementation is not evidence of a passing test.

| Item | Implementation | New evidence / disposition |
| --- | --- | --- |
| R8 live-field inventory, FN4 isolation | 19 live fields, 8 dead fields, all kinds in every seed | pending focused execution |
| R9 semantic sensitivity and golden | clear-only collection mutations; explicit resume-policy perturbation; dedicated golden | pending capture/1,900 sensitivities; historical fixtures unchanged |
| R10 C04 | duplicate Loans and loan/reservation exception; no-access and distinct-ID controls | pending raw execution; no fix |
| R10 C05 | dead-authority and kill-at-write raw acceptance; unrelated/live-self controls | pending raw execution; no fix |
| R10 C06 | use/kill/write same-point acceptance, after-kill rejection | pending raw execution |
| R10 C07 | own reserve-point use, activation/kill rejection | pending raw execution |
| R10 C09 | P=32,768, L=64, singleton live states/work; one-loan-over-ceiling refusal | pending raw execution; wall time is not a regression gate |
| R11 C05 kill-at-write candidate | pinned source, actual owner input and complete phase snapshots | pending experiment; no search-miss clearance |
| R11 C05 divergent-kill candidate | pinned branch replacement/join source and controls | pending experiment; invariant proof still required for unproducible |
| R12 C20 static place cleanup | taken aggregate field with write-bearing cleanup and erased suspension | pending experiment; cancellation/child runtime reach remains distinct |
| R12 C20 siblings/controls | whole-local rollback, deferred thunk, taken callable field | pending experiment; intrinsic/generic/source-free/child routes remain open if not produced |
| BR14 sole production input owner | internal extraction consumed once by solveAccesses | pending owner/diagnostic parity and existing DenseParity checks |
| Consumer records | CENSUS observation contract and exact case bindings | pending actual identities/evidence paths |
| Final review, authoritative baseline/S3 | INT owns | dependency(PERF-PARALLEL-001), not member clearance |

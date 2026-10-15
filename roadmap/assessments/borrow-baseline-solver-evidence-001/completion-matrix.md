# Solver member completion matrix

Every current execution is provisional. The complete baseline replays after
PERF-PARALLEL-001 lands; implementation is not evidence of a passing test.

| Item | Implementation | New evidence / disposition |
| --- | --- | --- |
| R8 live-field inventory, FN4 isolation | 19 live fields, 8 dead fields, all kinds in every seed | PASS in 146/146 focus; 100 seeds, all nine access cases and twelve loan kinds |
| R9 semantic sensitivity and golden | clear-only collection mutations; explicit resume-policy perturbation; dedicated golden | PASS 1,900 named semantic AND complete-hash deltas; historical fixtures unchanged; initial capture 1/1 historical only |
| R10 C04 | duplicate Loans and loan/reservation exception; no-access and distinct-ID controls | PASS two theory rows; exact KeyNotFoundException/message, DuplicateLoan control; no fix |
| R10 C05 | dead-authority and kill-at-write raw acceptance; unrelated/live-self controls | PASS two theory rows; target live and alias dead at write, empty errors; controls distinguish valid authority; no fix |
| R10 C06 | use/kill/write same-point acceptance, after-kill rejection | PASS; after-kill exactly DeadLoanUse |
| R10 C07 | own reserve-point use, activation/kill rejection | PASS; exactly ActivationWithoutReservation and DeadLoanUse |
| R10 C09 | P=32,768, L=64, singleton live states/work; one-loan-over-ceiling refusal | PASS 64 singleton states, 4,293,728 work operations; 65th loan BND001 refusal; no time gate |
| R11 C05 kill-at-write candidate | pinned source, actual owner input and complete phase snapshots | 8/8 experiment replay; write p33 has live carrier loan2; replacement kill p44; unresolved all-producer unsafe reach |
| R11 C05 divergent-kill candidate | pinned branch replacement/join source and controls | 8/8 replay; p38 joined write has live carrier loans2/10, replacement kill p43; unresolved all-producer unsafe reach |
| R11 C05 controls | live-self and overlapping-token sources | live-self admitted and matching carrier loan live; overlap control rejected MIR061 with actual raw conflicts |
| R12 C20 static place cleanup | taken aggregate field with write-bearing cleanup and erased suspension | canonical field-place cancellation action produced; Close changes receiver.Target; unresolved runtime child/overlap predicate |
| R12 C20 siblings/controls | whole-local rollback, deferred thunk, materialized callable local | whole-local/deferred plans produced; callable local has actual CodegenReady MIR051; direct field unsupported attempts retained separately |
| R12 route/control gaps | intrinsic/generic/interface/source-free and structured-child variants | erased interface phase route produced; intrinsic/generic/source-free, live-child/safe-disjoint/child-completed runtime routes unresolved; no unproducible classification |
| BR14 sole production input owner | internal extraction consumed once by solveAccesses | complete actual input/solution facts deterministic twice; independent Paranoid admission plus actual session diagnostic outcomes retained; historical parity tests pass |
| Consumer records | CENSUS observation contract and exact case bindings | 21 exact method/source/variant cases, 29 raw/stage/classification observations, two public execution anchors; fixture payload hashes additionally bound; CENSUS/INT owns ledger integration |
| Member check | coordinator-authorized `check`, no full suite/S3 | PASS at b87ce39d; 33/33 architecture-gate tests, truth/format/architecture/ten locks/scalars/diff; retained log/TRX |
| Final review, authoritative baseline/S3 | INT owns | dependency(PERF-PARALLEL-001), not member clearance |

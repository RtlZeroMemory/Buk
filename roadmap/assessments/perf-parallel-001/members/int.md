# INT: Sprint 5 integration completion matrix

Writer INT-C2 (Claude era, S5-R111; predecessors INT-C1, INT-g1/g2); worktree
`F:/Buk-worktrees/perf-parallel-001`, branch `slice/perf-parallel-001`, base
`2d5e2a3bb2a0c69fadfe7b52ebc1e71e1f47cc20`. The coordinator controls member
clearance/order, the one full pre-check, final reviews, S3, GT5 and PR78. This
matrix distinguishes current executed evidence from pending combined-tree
obligations.

All three members were cleared by independent member reviews and merged
`--no-ff` (FRONT `d0a9fd9c6`, MIR `5e02ac17b`, PARTS `6b1727aa0`; S5-R108/R109).
The combined defect INT-1 (job-dependent `mir-work` in build-level partition
parity) is fixed by the MIR owner at `9eb9f6cce` and merges here only on the
coordinator's MERGE order; until then the tip is not a candidate.

| Item | Required contract and evidence | Disposition |
| --- | --- | --- |
| First cleared BUDGET merge | Exact coordinator MERGE; `--no-ff`; preserve reviewed source; report the exact rebase target | done: merge `9e1dd3f8b76c31df3b7d66932a3a6ec544fee1fb`, no conflicts, 331 reviewed hashes equal |
| BUDGET combined qualification | Current integration build, private grants, API/config/emission/query/host/request/architecture, native/parity, corpus and exact numeric policy | done: zero build warnings/errors; grants (20); API (563), native/parity (1,579), corpus (4,819); strict work 5,344,379 / distinct 1,019,595; check (33 gates) passed |
| Later member merges | Exact human-authorized WIP consolidation for handoff, preserving owners/history; no clearance inferred | done as WIP: BUDGET a8c4b6bd, FRONT bff1bcc8, MIR e63b9c25, PARTS 6b26c0a0; superseded by the cleared merges FRONT d0a9fd9c6, MIR 5e02ac17b, PARTS 6b1727aa0 (S5-R109); INT-1 MIR fix merge pending |
| Shared ownership and schemas | One worker/flight/recorder/query owner; union registrations/decisions; reconcile final identity/coordinate/native payload/work seams | audit on `6b1727aa0`: registrations are the exact member union (0 missing, 0 resurrected, 0 duplicates); one budget/Map, one recorder, one replay owner; `fork` vs `forkSpeculative` distinct. Finding: WorkerSingleFlight has no production caller; S5-R112 deletes it after the INT-1 merge (open). Re-run after both |
| Domain publication and capacity | Current serial/jobs1/2/8 source-error, cycle, first-crossing, dropped suffix, failure/cancellation and cleanup equivalence through actual phase owners | BUDGET foundation qualified; dependency on FRONT5/MIR5/PARTS adapters |
| Jobs parity matrix | bsum, 50k and corpus, jobs1/2/8 × fresh/incremental; exact objects/executables/BKI/diagnostics/work/capacity | executed on `e84bca6c0`: corpus 4,819×3; scale CLI 15 samples×3, 0 differences; host jobs 1/8 equal outputs. Job-dependent reuse counter `bodies-bound` reported (FRONT P8). INT-2 host 50k edit regression is blocking (S5-R115); the final re-proof follows the INT-2 merge |
| Complete comparator | IncrementalParity and Scale; every full-field assertion and dependent edit/retry/revert sequence controlling | focused native/incremental proof passed; combined Scale/comparator open |
| Production numeric work | Private fresh grants then strict policy; default exact5344379 unless an attributed removal ruling | first merge exact; repeat for changed combined production |
| Native golden transition | S5-R4 CS-NATIVE2 only; exact old/new hashes and unchanged ABI/BKI/runtime/cleanup/work; one final combined recapture | open; no golden edits |
| Metadata golden transition | S5-R23/R46 complete515-row field attribution; one final combined update; no omitted production fields or weaker assertions | open; original member failures remain controlling |
| S3 tail pricing | Authentic original and current TRX composition, complete class/row census and setup costs | original55 tail rows preserved;30 incremental/22 body-reuse rows; current API/native/corpus summaries present |
| S3 test partitioning | Independent groups in separate default classes, same owning helpers/all old assertions; retain both50k sequences | done under S5-R12/R64: existing three test files; 52 complete script/package scenarios and 515 MIR comparisons retained; both50k sequences unchanged |
| S3 discovery and concurrency | Disjoint complete discovered row/group coverage; actual TRX interval overlap; same runner/framework/profile | done: current64/64, zero skips; exact52 scenario names preserved, 11 disjoint MIR groups plus one complete census; actual overlaps across all three owners; S3 wall remains pending |
| Console snapshot | S5-R64 BuildRequest process snapshot; actual host parent; no phase reads/key inputs; safe hidden default on unavailable API | done at the three existing owners; CONSOLE-CHILD-PROCESS1; focused (23) and owning/neighbor (646) proof passed |
| Console execution proof | Captured true/false; actual redirected/associated/detached/host/child behavior; no popup; exact streams/environment/error/cancellation/native neighbors | done: actual Windows observations, host snapshot/guard tests, 646 neighbors, fresh grants and strict numeric exact; checkpoint check (33 gates) passed |
| Full diagnostics | Final combined tree versus sprint base, exact complete diagnostics and attributed decided deltas only | open |
| T5.6 owner documents | Incremental compilation, LLVM backend, query engine, architecture and architecture ledger reflect actual supported end state | drafted from member matrices and source (Step 1b): stale R75/serial/single-module text replaced, new parallel/partition sections; finalise after combined proof and the S5-R112 deletion |
| Sprint report and decisions | Integration record, README/gate table, every member matrix, coordinator decisions, approved decision-log rows and ledgers | README skeleton (gate rows pending GT5, member results, deviations incl. S5-R112, measured-short rows) and coordinator-decisions.md (S5-R1..R112, generated) committed; decision-log rows await coordinator approval |
| S5-R112 flight deletion | One commit after the INT-1 merge, before the golden recapture: delete WorkerSingleFlight, its types, the cycle machinery and the flight-only tests; keep only budget members that src calls; update registrations; build, WorkerBudget tests, Slice=architecture and FRONT/MIR focused selections green; QUERY-CYCLE-RESOLUTION1 status line; README deviation | done `c8524bec4`: focused 386/413; the 27 failures are the known T2 goldens waiting for the 3.4 recapture (TRX `2c43abb1`) |
| S5-R113 decision-log rows | At Step 3.9, apply the approved rows 1-10 (see the 1d QUESTION), each only from evidence that ran. Row 1 amends to v2, keeps v1 as history and states the reason (the sliced identity changed policy coverage; v1 never reached main). Row 7 names the actual follow-up stub IDs. New PARALLEL-DEMAND1 is decided by the coordinator under the owner's delegation. The coordinator rules on the origin/main union at the end | partly done `9165ae141`: rows 2, 3, 4, 5, 7, 8 statuses from executed evidence, row 7 names PERF-MIR-IDENTITY-002 and PERF-SUBSTITUTION-001, new PARALLEL-DEMAND1 section; rows 1 and 6 follow the one recapture |
| Priced remainders | Evidence-backed REPAIR/NEW disposition and follow-up slice for each short carry; no wrong-code deferral | ten stubs `9165ae141` (PERF-MIR-COLD-001, PERF-MIR-IDENTITY-002, PERF-SUBSTITUTION-001, PERF-RECEIPT-DEDUP-001, PERF-HIR-BODY-001, PERF-FINE-READS-001, PERF-BIND-DEMAND-001, PERF-HOST-HEAP-001, PERF-PATH-001, NATIVE-IMAGE-DELAY-STATUS-001); GT5 misses add rows after the gate |
| S5-R117 pre-gate regression screen | After the INT-2/INT-3 merges, before READY INT: GT4 M2 (`-OrdinaryBuilds`) and M3 (`-OrdinaryBuilds -ViaHost`) command shapes, workloads bsum,std,scale, sizes 50000, `-Repeat 2`, heavy wrapper, no DOTNET_PROCESSOR_COUNT; every row compared with GT4's measured column; any row > 20% worse is a finding with phase attribution (real regression vs route/warm-up/Repeat artifact); indicative | open (held for the merges) |
| Roadmap/current context | Actual delivered scope, landed-through PR78 wording only at final owner-merge candidate | open |
| Final INT checkpoint | `check`, branch push, current identity and READY on settled complete tree | BUDGET43a3a867 and consoledd07a140 checkpoints complete; S3 composition owning64 passed and current check/identity are versioned in its manifest; whole INT READY open |
| One full pre-check | Only PRECHECK GO; exact shadow-assert `test -Affected -AllowFullSuite` through heavy wrapper, uncapped/no extra inner environment | not authorized; not run |
| Final review support | Fix only assigned findings with owning regression/focused checks; exact frozen identity and records | open; coordinator owns final reviewers |
| S3 and GT5 | Coordinator grants/validate outside wrapper on idle candidate; authentic receipt and quiet N5 gate | coordinator-owned; not run |

Current evidence details and exact TRX directories live in the
[integration record](../integration-record.md). Timing prices on the shared machine
are indicative; passing focused counts are not full-suite, S3 or gate clearance.

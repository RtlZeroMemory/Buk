# PERF-REDUNDANT-001: coordinator decisions

Sprint 1 of the [compiler performance plan](../../compiler-performance-plan.md)
ran as an integration wave of six members (MEAS, MIRA, MIRB, BORROW, FRONT,
NATIVE) under the Claude coordinator, 10 October 2026. The owner delegated
ambiguous choices to the coordinator ("decide what is best according to Buk
architecture long term and record that solution"). This file records every
ruling with its rationale. Rows marked **decision-log** also have a row in the
[decision log](../../../development/decision-log.md).

## Process rulings

| ID | Ruling | Rationale |
| --- | --- | --- |
| R0 | The coordinator decides ambiguous questions by the long-term architecture (plan §4: one route, stable identity, determinism, unchanged trust boundaries, greenfield) and records them here. | Owner instruction: autonomous finish. |
| R1–R4 | Members stay on base `5ee3fece`; members push branches without PRs (one sprint PR); inner loops use `DOTNET_PROCESSOR_COUNT=2`; member timing numbers are indicative (shared machine), mirWork deltas exact. | One integration point; honest evidence. |
| R5, R5' | Until MEAS landed T1.1, members measured with MEAS's fixed scale scripts (`5c8bc4cf`), uncommitted, reverted before any commit. | One owner for the measurement tools. |
| R7 | The final review of the integration branch is an adversarial round with several reviewers (owner). | Owner instruction. |
| R17 | A task whose acceptance number falls short but triggers no KILL is kept and recorded `measured-short`; `.bki` parity across processes compares the projection payload without the per-process signature envelope. | Honest evidence; signatures are per process by design. |
| R18 | Cross-member regressions: each member commits unit regressions for its own mechanism (stack tests on the CLI's real stack size); end-to-end cases needing several members are integration-only. | No red tests on member branches. |
| R32 | Long-function corpus cases kept cheap (chained 1,000; independent 8,000); longer chains covered by unit regressions and the pathology workload. | Suite time is a sprint budget. |
| R34 | Owner instruction to finish faster: per-merge checks reduced to focused selections; one final review round of three adversarial reviewers (Tier C minimum); the full pre-check runs concurrently with the review; plan §6 timing measured after landing at the plan's N (≥ 5) (decision GT1). | Owner instruction; S3 and Tier C review stay mandatory. |
| R35 (**decision-log GT1**) | Owner instructions of 2026-10-10 and 2026-10-11: Sprint 1 landed at `423a623d` by a direct fast-forward push without an S3 receipt or the Linux lane (full suite 9,308/9,308 and `check` passed on that tree); timing gates are measured after landing at N ≥ 5. Final-review record fixes: gate rows 4–6 state their evidence; independent 8,000 statements and the chained generic `use`/defer/panic shape added to PERF-VERIFY-001 T3.12; the 738 overlap units labelled attributed; plan §6 M4 uses `trx-summary`; CLEANUP-JOIN-TAKE-001 queued in lane C. | Binding documents must state the practice; no gate cell without an owner. |

## Technical rulings

| ID | Member | Ruling | Rationale |
| --- | --- | --- | --- |
| R6 | BORROW | T1.8(f) dropped (plan §10.2). | Sprint 3 deletes those certificates. |
| R8 | NATIVE | T1.11(c) inspection: `Service.buildInspected*` are thin wrappers over the one internal build with `{ Inspect = true }`; one emission per build; lazy re-emission deleted. | One route; no second pipeline. |
| R9 | MIRA | T1.5: settle the instantiate-site recompute by instrumentation; failures replayed so InvariantViolation text stays byte-identical. | Identical outputs. |
| R10, R12 | MIRB | T1.6 proceeds only if priced ≥5% and exact on 100% of the corpus; the residual scan charges one unit per visited node (T1.4's convention); one shared panic-fixpoint/prune owner; the full second run deleted; pinned cases must hold real residual sites. | One work convention proportional to work done; no re-pricing. |
| R11 | MEAS | The `std` workload regrants as separately timed setup, outside the measured sample, with a bare `bukc authority grant` that warms no store. | Measurement honesty. |
| R13, R16 | BORROW | The Provenance prefilter is kept; forged sum-case arity MIR throws at base and after (16 unchecked `List.zip` sites run before the MIR021 shape check). The fix is a verifier-ordering repair that changes MIR0xx precedence, so it moved to PERF-VERIFY-001 (task T3.11). | Verifier reordering belongs to the sprint governed by VC1; fail-closed today. |
| R14, R19 | MEAS | T1.14(b) dropped: the S3 borrow-matrix sample explains 0 of 3,005 cases, so the second compile does not exist in S3; single-compile explanation belongs to Sprint 4's query products (note in PERF-IDENTITY-001). | Every task must name a measured cost; no CLI surface Sprint 4 replaces. |
| R15 | FRONT, BORROW, MIRA | Superlinear phases found by FRONT's pricing are fixed by their owners (lexer, binder, HIR, lowering: FRONT; affine chains and borrow memos: BORROW; flow and cleanup verification: MIRA). The pathology gate applies to both statement shapes, independent and chained. | Real code chains locals; each fix at its owner. |
| R20 | MIRA | T1.5 instantiate site: reuse the precomputed applications only when no application was interned by the type phase, else recompute; both routes tested. | Exact for every input, not just observed data. |
| R21 | MIRB | `expandDefers` left unchanged (≈1.4% ceiling; Sprint 3 restructures defer expansion). | Do not optimize code the next sprint replaces. |
| R22 | MIRA | T1.5 kept although it cut 0.88% against a 2% estimate. | Implements §4.1's one-owner rule; exact. |
| R23'' (**decision-log HS5**) | MEAS | `EnableSourceControlManagerQueries=false`: compiler assemblies embed neither the commit nor SourceLink, so grant identity (MVIDs) and image identity depend on compiler sources and checkout path only; HS3 amended from same-commit to same-sources. | The commit stamp changed every MVID per commit, making grants stale on docs-only commits and breaking HS4's order; stable content identity (plan §4). |
| R24 | FRONT | T1.9 kept as measured-short (allocation −16.5%, time unchanged); HIR verification allocation moved to PERF-VERIFY-001 (task T3.10) with FRONT's attribution. | Take exact wins; move the real cost to its owner. |
| R25 | MEAS | A suspected stale-build anomaly was investigated with one bounded experiment and retracted (a measurement error); clean committed trees build deterministically. | S3 depends on reproducible rebuilds. |
| R26 | BORROW | T1.8 cuts kept although the 50k MIR chain fell only ≈1% (cuts exact); the lever (five verifications) belongs to PERF-VERIFY-001. | Same as R24. |
| R27, R27' (**decision-log FB4-OBJ**) | FRONT | T1.7 renumbers assembler-local `.Lbuk_fn_N` labels and drops private functions that only the eager requests instantiated (one in Std.Memory); no exported symbol, ABI, `.bki` payload, diagnostic or behaviour change. | GC1's intent; dense IDs leave names in Sprint 4. |
| R28 | BORROW | The affine memo API narrowed (no general `visiting`); memo rule by strongly connected components; stack-safe for chains into cycles; view memo keyed by the owner of all its inputs. | Memos keyed by exactly what they read; verifiers never crash on hostile input. |
| R29 (**decision-log LK1a**) | NATIVE | The Windows toolchain lease tuple includes the file's USN (unsettable from user mode); no journal means no tuple and a rehash on every use. | Plan K11: no timestamp trust except held revalidation; Sprint 2's long-lived host needs unforgeable revalidation. |
| R30 | integration | A base test of reachable materialization lost its strict example after T1.7; a corpus program where the filter still excludes applications replaced it. | Tests must exercise the mechanism they name. |
| R31 | MEAS | Each numeric-policy run uses its own library memo so the report is a function of its inputs. | Deterministic evidence; needed by Sprint 2's in-process host. |
| R33 | integration | The MIR049 cleanup crash MIRA found (pre-existing) gets bug slice CLEANUP-JOIN-TAKE-001; the remaining chained-statement cost (deriveBoundaryLoans ≈81% at 8,000 chained statements) becomes a priced PERF-VERIFY-001 task. | Owners: cleanup lowering; Sprint 3's dense analysis state. |

## Carried to later sprints

- PERF-VERIFY-001: T3.10 HIR verification allocation (R24); T3.11 verifier ordering (R16); chained-statement pathology (R33); defer-expansion redundancy (R21); BORROW's 50k attribution (R26).
- PERF-PRODUCTS-001: path-independent compiler images for host and store keys (R23'').
- PERF-IDENTITY-001: borrow explanation as a query over build products (R19).
- Native emission: large repeats without their own place (fields, returns, arguments) still lower through aggregates (NATIVE review F4).
- Bug slice CLEANUP-JOIN-TAKE-001 (R33).

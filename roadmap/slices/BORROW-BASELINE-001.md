# BORROW-BASELINE-001: Final Borrow Checker Sprint 0 — censuses, oracles, benchmarks

| Field | Value |
| --- | --- |
| Lane | C (with H-owned tooling items) |
| Minimum review tier | C |
| Depends on | PERF-PARALLEL-001; BORROW-FINAL-PLAN-001 (owner-approved) |
| Unblocks | BORROW-SOLVER-HARDEN-001, FUZZ-001 (borrow targets) |
| Decisions | FN1 |
| Profile | stdlib-core |
| Status | queued (proposal) |

## Goal

On the post-performance baseline, freeze the machine-readable measurements
every later Sprint is judged against — and change no compiler semantics.

## Why now / position in order

First, because every later gate cites these numbers, and because the audit
numbers predate PERF-PARALLEL-001 (C11, C32). It directly depends on
PERF-PARALLEL-001, the performance programme's last sprint; running it
earlier would freeze numbers the perf work invalidates.

## Baseline evidence

Claims C11, C27, C28, C32. Live store at audit: 10 known-failure marks (9
false-rejection, 0 wrong-code); DenseParity seeds 17 solver fields empty
(`DenseParityTests.fs:148-172`); matrix tooling admits wrong-code marks
(`tools/borrow-matrix.ps1:148-150`); no get-or-insert corpus specimen;
~92s chained-generic refusal unattributed
(`RELATION-BUDGET-CAPACITY-001.md:20-28`).

## Scope

1. **False-rejection census as a live gated ledger** (owner:
   `tests/borrow-matrix/` + a checked JSON census under
   `roadmap/assessments/borrow-baseline-001/`). Every row: pinned case,
   current diagnostic, safety argument clause, unsafe twin, owning Sprint.
   A test fails when live marks and the ledger disagree. Completion: ledger
   test green; census re-derived, not copied from the frozen qualification.
2. **Soundness-reproduction census**: C04/C05 raw probes promoted to
   regression-shaped records (expected-reject after Sprint 1), plus the
   place-cleanup-summary probe (C20) and the C05 pipeline experiment
   (kill-at-write-point / divergent twins) executed and classified.
3. **Gate hardening**: `borrow-matrix.ps1` refuses `wrong-code` and
   `internal-error` known-failure marks outright (tooling enforces the
   qualification policy). Owner: `tools/borrow-matrix.ps1` + tool tests.
4. **DenseParity field coverage**: seeded inputs populate every *live*
   solver field (affine, disjoint loans, same-authority, carriers,
   crossing, suspension, all access kinds incl. WriteThrough/Invalidate/
   Move, SyntheticPoints); the production-dead fields are seeded only if
   FN4 ratifies Wire (seeding precedes no decision). Goldens re-captured
   under a recorded delta. A permanent sensitivity test accompanies it:
   the same input solved with one field emptied must change the golden —
   a field that cannot change a golden is reported, not demonstrated once.
   Owner: `tests/Buk.Tests/DenseParityTests.fs`.
4b. **Memory-error execution oracle** (closes C27's invisible-early-free
   gap before Sprint 2): executed corpus/matrix programs run under the
   runtime storage-balance trap (`LlvmStartup.fs` `storage_leaked`) plus a
   poisoning debug allocator or sanitizer lane the Sprint selects and
   justifies; the H-08 early-free shape is a negative control that the
   oracle must catch (it passes exit-42 today). Acceptance fails if no
   oracle catches the control. Owners: corpus harness + `tools/` lane.
5. **Benchmark families**: sanctioned runs (`scale` pathology +
   chained-generic sizes) recording time, memory and solver work per family
   (loan count, chained generics, large functions, summary SCCs); attribute
   the 92s refusal to a phase or refute it on the new baseline.
6. **Diagnostic corpus snapshot**: rendered text + CLI JSON + service DTO
   for the SEM202/349/351/354/356/410 families, as the before-image for
   Sprint 9. Includes authored get-or-insert and conditional-reborrow
   probes (C28) classified accept/reject.

## Out of scope

Any verdict change (Sprint 1+); fuzz generators (FUZZ-001 — this Sprint
supplies oracles only); Std changes.

## Design notes and known code sites

Census method is stated in the Claims Register. The mark ban is a deletion
of `$MarkableClasses` entries, not a new mechanism. Benchmarks reuse
`tools/buk.ps1 scale/measure`; no new benchmark harness. Alternative
considered: relying on the frozen `residual-scope.json` — rejected, it is
dated evidence nothing keeps fresh.

## Invariants

Zero verdict changes (corpus/matrix hashes move only where item 4 records a
delta); deterministic regeneration; no census row without a pinned case.

## Acceptance

- Census ledger test fails on a deliberately stale row (negative test).
- A `known-failure: wrong-code` mark is refused by tooling (negative test).
- DenseParity sensitivity test (item 4) is green and goes red if a seeded
  field is unseeded.
- The H-08 negative control is caught by the item-4b oracle (fails before,
  by construction, and is recorded).
- Benchmark report names command, tree, median and spread per family; the
  92s claim is attributed or refuted — if neither is possible on the new
  baseline, this Sprint is **incomplete** and Sprint 1's budget item does
  not start (the rest of Sprint 1 may).
- C05/C20 experiments end in one of the pre-stated classifications in
  BORROW-SOLVER-HARDEN-001 item 2 / BORROW-EXITS-CLAIMS-001 item 3; any
  other outcome is a failed experiment, recorded as such.

## Tests

F# tool tests (`BorrowMatrixToolTests`), DenseParity goldens, corpus probes
added as run/fail cases per the corpus README, census ledger test. Commands:
`test -Filter "FullyQualifiedName~BorrowMatrixToolTests"`,
`test -Filter "FullyQualifiedName~DenseParityTests"`, `test -Affected`,
`scale -Workloads pathology` at the recorded sizes. Profile stdlib-core.

## Metrics gates

Census row count and per-Sprint ownership published; benchmark medians
become Sprint 1+'s no-regression bounds (time ×1.1, memory recorded);
accepted-program regression count = 0 by construction (no semantic change).

## Review plan

Tier C (borrow semantics adjacency + gate code): three surfaces — census
soundness arguments, tooling/gate integrity, benchmark methodology. Each
reviewer personally re-derives one census row's safety argument and one
benchmark command.

## Failure / split criteria

If a census row's safety argument fails review, the row leaves the census
(it is not a false rejection) — and the *shrinkage count* is a headline
number every later census delta is reported beside (see plan gate 2). If
the 92s cannot be reproduced or attributed, the Sprint is incomplete as
above; do not invent a cause.

## Std use

None; dogfood (`bsum`, Rift) are benchmark subjects, unchanged.

## Adoption list

None, beyond anything named under Std use above.

## Flagship use

None, beyond anything named under Std use above.

## Documents and ledgers to update

`roadmap/assessments/borrow-baseline-001/` (new), `tests/borrow-matrix/README.md`,
`development/validation-policy.md` only if the mark ban changes stated
policy (it enforces existing policy; expect none).

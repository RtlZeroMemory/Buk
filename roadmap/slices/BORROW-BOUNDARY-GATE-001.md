# BORROW-BOUNDARY-GATE-001: boundary-join research gate (no semantic change)

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C |
| Depends on | BORROW-BA11-TRANSFER-001 (landed, or split with its counter-program recorded); decision FN3 stage 1 |
| Unblocks | FN3 stage-2 ratification; BORROW-BOUNDARY-JOIN-001 |
| Decisions | FN3 (two-stage) |
| Profile | stdlib-core (probes are corpus/test additions only) |
| Status | queued (proposal) |

## Goal

Establish, with executed specimens, exactly which boundary-summary recovery
classes have a finite decidable join — the list FN3 stage 2 ratifies — and
change no compiler semantics.

## Why now / position in order

It breaks the FN3 circularity found in review: research is authorised
first (FN3 stage 1), implementation only after the owner ratifies named
classes (stage 2). After BA11 because slot completion is part of the
surface re-derived here; transitively after PERF-PARALLEL-001.

## Baseline evidence

C12/C13; the Phase-1 S4 audit file was truncated at line 147, so this gate
re-derives the full boundary-inference surface from code
(`BoundaryRelations.fs`, `MirRelationInference.fs`,
`MirSummaryScheduler.fs`, `SemanticModel.fs` EL1/callable completion,
`ProjectionEncoding.fs` relation codec).

## Scope

1. Re-derive: descriptor canonicalisation, refinement, EL1 (including the
   recursion cut at `BoundaryRelations.fs:1477-1478`), inference joins,
   SCC budgets/poison, every reduction failure channel (SEM356/358/359/410,
   unavailable-`None` causes enumerated), unspecified-vs-independent in
   every `.bki` container.
2. Per candidate class, a worked specimen set: rejected-today program with
   exact diagnostic, safety argument tied to `language/borrowing.md`,
   nearest unsafe twin, proposed summary and `.bki` form, cross-package
   (`.bki`) specimen for the opaque class (public-prefix rule,
   `borrowing.md:101-103,165-166`), failure/panic/suspension/generics
   interactions.
3. A join finiteness/decidability argument per class, or a refutation.
4. Output: a gate record under `roadmap/assessments/borrow-boundary-gate-001/`
   listing classes as PROVEN-FINITE / REFUTED / UNRESOLVED, ready for FN3
   stage-2 wording. Specimens land as corpus pins with today's verdicts.

## Out of scope

Any join implementation; any verdict change; new atoms.

## Design notes and known code sites

This is the research the audit could not finish writing (S4 truncation);
its output replaces S4 as evidence. A class whose specimens cannot be
built is REFUTED for programme purposes, not carried as folklore.

## Invariants

Zero verdict changes; every specimen's today-verdict is executed, not read.

## Acceptance

- Each candidate class ends PROVEN-FINITE (with the join definition),
  REFUTED (with the counter-specimen), or UNRESOLVED (with the missing
  experiment named) — a class with no specimen is a failed gate item.
- The opaque class is classified against the public-prefix rule with a
  cross-package specimen.
- FN3 stage-2 draft text names only PROVEN-FINITE classes.

## Tests

Corpus pins (today's verdicts), raw descriptor probes retained under the
assessment directory with commands. `test -Affected`; S3 stdlib-core.

## Metrics gates

Class count by verdict published; zero classes carried on assertion alone.

## Review plan

Tier C preliminary-style review of the gate record itself: join arguments,
specimen soundness, public-prefix classification. This review is the
evidence FN3 stage 2 cites.

## Failure / split criteria

If no class is PROVEN-FINITE, the gate still lands (it is the kill
evidence) and BORROW-BOUNDARY-JOIN-001 does not start.

## Std use

None.

## Adoption list

None.

## Flagship use

None.

## Documents and ledgers to update

Gate record (new); no capability state changes.

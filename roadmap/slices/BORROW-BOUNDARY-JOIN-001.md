# BORROW-BOUNDARY-JOIN-001: Final Borrow Checker Sprint 7 — joined boundary summaries (decision-gated)

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C |
| Depends on | BORROW-BA11-TRANSFER-001; decision FN3 ratified |
| Unblocks | BORROW-DIAG-WITNESS-001 |
| Decisions | FN3 (proposed; irreversible public semantics — explicit owner ratification required, no 48-hour default) |
| Profile | stdlib-core |
| Status | queued (proposal; research gate first) |

## Goal

Where a finite, decidable domain exists, boundary summaries join instead of
failing on shape: named SEM410/SEM356 recovery classes are accepted with
sound caller loaning.

## Why now / position in order

It is the structural precision ceiling (C12) but also the highest-risk
semantic change, so it runs after the proven small recoveries (Sprints
2–5) and the hardened contract (Sprint 1), guarded by Sprint 0's census
and FUZZ-001's oracles. Transitively after PERF-PARALLEL-001.

## Baseline evidence

C12: `refinesWith` requires `expected.Length = actual.Length` plus mutual
prefix coverage (`BoundaryRelations.fs:603-608`) — no join operation
exists; EL1 gives canonical defaults, inference gives may-join least fixed
points, neither is principal under refinement. C13: opaque mixed-authority
collapse is the SEM410 shape family (7 pins), designed Unsupported today.
EL1's recursion cut can hide a borrow existing only past a cycle
(`BoundaryRelations.fs:1477-1478`, S4 §3 — re-verify in the research gate;
the audit file for this surface was truncated).

## Scope

0. **Research gate (lands first, separately reviewable):** re-derive from
   code the full boundary-inference surface S4 could not finish writing;
   enumerate recovery classes with a worked example each (rejected today,
   safety argument, unsafe twin, `.bki` form before/after); prove or refute
   a finite join for each class. Output: the class list FN3 ratifies.
1. Implement joins only for ratified classes (owners:
   `RelationDescriptor` in `BoundaryRelations.fs`,
   `MirRelationInference`, `CallableContract` in `SemanticModel.fs`):
   candidates are split-atom refinement (one atom refining two narrower
   ones), mixed shared/exclusive on one opaque path via a two-part public
   summary, and the EL1 recursion-cut repair.
2. Caller loaning, `.bki` canonicalisation and forged-descriptor refusal
   for every new summary shape.

## Out of scope

A general lattice/principal-summary redesign (explicitly not promised);
path-sensitive branch correlation inside bodies (no finite domain shown);
new relation atoms beyond what FN3 ratifies (each needs the primitive
inventory treatment if it is one).

## Design notes and known code sites

Worked example (the FN3 default class): the opaque `P` collapsing
`Pair { A: Span from Look a; B: MutableSpan from Change s }` rejects SEM410
today while the field-visible spelling runs (`visible-pair.buk`, 43). The
sound public summary must loan `a` shared and `s` exclusive *per result
path through the opaque type's own declared places* — if the opaque type
exposes no such places, the class stays rejected and FN3 records why.
Unsafe twin: `mixed-opaque-write` (caller writes `s` while `p.B` lives)
must stay SEM202 under any join. Alternatives considered: keep same-shape
refinement (status quo — sound, rejects the classes forever); widen to
exclusive-from-all (rejected: unsound for the Look source, C13).

## Invariants

Stated contracts remain upper bounds; a joined summary never loans less
than every joined branch requires; unspecified ≠ independent everywhere,
including every `.bki` container (S4 U4 re-verified in the gate).

## Acceptance

Per ratified class: the worked example accepted and runs natively; its
unsafe twin rejected (source and source-free); a forged descriptor
claiming the joined shape without the loans refused; generic/capsule and
callable forms agree; failure/panic exits of a joining body keep verdicts;
budget exhaustion in inference fails located, never independent.

## Tests

Corpus run/fail pairs per class, `.bki`-only consumers per class, raw
descriptor join/refine unit tests, hostile descriptor tests in
`ProjectionHostileTests.fs` style, matrix additions for the new shapes.
Commands: `test -Affected`, corpus, matrix sample, S3 stdlib-core.

## Metrics gates

Census: ratified-class rows leave the census; no other row moves.
Accepted-program regressions = 0. Inference work within Sprint-0 bounds.

## Review plan

Tier C, three surfaces: join soundness (lattice argument per class),
projection/forgery, spec alignment against FN3's ratified text. The
research gate gets its own preliminary review before implementation.

## Failure / split criteria

If the gate finds no finite decidable join for a class, that class is cut
and recorded — the Sprint lands the surviving classes or, if none survive,
does not start and returns to the owner. This kill rule is the Sprint's
reason to exist; do not soften it into best-effort widening.

## Std use / Adoption list / Flagship use

Opaque Std result types with mixed backing are the consumers; name them at
the research gate. No flagship requirement.

## Documents and ledgers to update

`language/borrowing.md` (summary rules per FN3), `compiler/borrow-solver.md`,
`status/language-capabilities.json`, `status/compiler-primitives.json` if
FN3 ratifies an atom.

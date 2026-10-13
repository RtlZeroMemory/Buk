# BORROW-VERIFY-PARITY-001: Final Borrow Checker Sprint 11 — parity oracle and trust inventory

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C |
| Depends on | BORROW-DEAD-FACTS-001 landed, or FN4 refused with that outcome recorded |
| Unblocks | BORROW-FINAL-QUALIFICATION-001 |
| Decisions | FN5, FN7 |
| Profile | stdlib-core |
| Status | queued (proposal) |

## Goal

Prove, mechanically and continuously, that source and source-free
compilation agree on borrow verdicts, that forged inputs fail closed
across the whole primitive inventory, and that the trusted code base is
inventoried in one place.

## Why now / position in order

After the fact model settles (Sprint 8), so the oracle pins the final
shapes; before qualification, which consumes its results. Transitively
after PERF-PARALLEL-001.

## Baseline evidence

C23: Production trusts post-SemanticGeneric transforms (VC1); HIR checkers
mirror producers; one projection codec both ways; parity is per-feature
(~64 `.bki`-only cases) with no whole-corpus oracle; forgery tests sample
1–2 representative identities per primitive family
(`status/compiler-primitives.json`); VERIFY-CONSOLIDATE-001 item 4's MIR
half (`MirCallContracts` still re-solves) has no successor (C31); consumer
`Disjoint` minting does not inspect instantiated places (C22 hardening
note).

## Scope

1. **Whole-corpus parity oracle** (owner: test infrastructure + 
   `SourceFreeCompilation` route): every corpus library-shaped case is
   compiled from source and from `.bki`-only; verdicts and diagnostic IDs
   must agree. Runs in S3 sample or nightly per cost, with the full run
   recorded at qualification.
2. **Forgery breadth**: per-identity (not representative) forged
   HIR/MIR/descriptor tests for every borrow-relevant primitive family, or
   a registry row naming why the family cannot be forged; `.bki` relation
   mutation cases paired with the genuine-twin native run (refusal *and*
   continued correct rejection).
3. **Consumer hardening from C22 (FN7)**: instantiated-place overlap is
   checked before a descriptor `Disjoint` atom mints `DisjointLoans`, as
   FN7's recommended default states; if FN7 is ratified the other way,
   this item becomes the `borrowing.md` trust-boundary record instead —
   the decision, not this slice, chooses.
4. **Trusted-base inventory**: one document listing the TCB (admission
   owners, Production-trusted transforms, authority roots, cache reseal,
   platform), the Production/Paranoid/Shadow contract, and the
   `MirCallContracts` re-solve disposition. Any Production-only trust the
   inventory cannot justify becomes a named follow-up, not a silent row.

## Out of scope

Distribution signing / hostile-`.bki` threat model (a separate owner
decision; DIST-001 territory); changing VC1 itself unless the inventory
produces a reproduction — then it stops and returns to the owner.

## Design notes and known code sites

The parity oracle reuses the matrix twin machinery's source-free route
rather than a second pipeline (one owner). Forgery entries go through
`tryAdmit*Unchecked` probes, which verify-then-refuse by construction;
CodegenReady fingerprint equality is not counted as verifier evidence
(S6 §6) — tests must distinguish the two.

## Invariants

No verifier is weakened to make parity pass: a divergence is a bug in a
producer or a verifier, fixed at its owner or split out as its own slice.

## Acceptance

- Parity oracle green over its corpus; a deliberately introduced
  source-only fact (test fixture) is caught by it (negative control).
- Every primitive family row: forgery refused at HIR, MIR and projection
  layers, or an explicit cannot-forge argument reviewed.
- A mutated `.bki` relation byte: admission refused, genuine twin still
  runs natively and still rejects its borrow violation.
- TCB inventory reviewed against `Get-ReviewTier` C-paths: no trusted
  owner missing from both lists without a note.

## Tests

New parity test class with test-affinity rule; forgery tests beside
`ProjectionHostileTests.fs`/`MirBorrowTests.fs`; inventory is docs.
Commands: `test -Affected`, hostile filters, S3 stdlib-core (full parity
run recorded; S3 keeps the sampled form if cost requires, with the full
run as qualification evidence).

## Metrics gates

Parity divergences = 0; families without forgery evidence = 0 — a family
may instead carry a cannot-forge argument only where a decision-log row
ratifies it (count published either way); the full-vs-sampled parity form
is fixed in this spec at assignment and recorded, not chosen at landing;
oracle runtime within the budget set at assignment.

## Review plan

Tier C, three surfaces: oracle independence (does it share the bug it
tests?), forgery completeness per family, TCB honesty. Each reviewer
forges one input the suite does not already cover.

## Failure / split criteria

A real parity divergence or accepted forgery stops this Sprint and becomes
the earliest fix slice; it is never marked known-failure.

## Std use

None.

## Adoption list

None, beyond anything named under Std use above.

## Flagship use

None, beyond anything named under Std use above.

## Documents and ledgers to update

New TCB inventory under `compiler/`; `status/compiler-primitives.json`
(evidence rows), `status/compiler-architecture.json` if owners change,
`language/borrowing.md` trust-boundary text if FN7 so decides.

# FALLIBLE-JOIN-DISPOSITION-001: a fallible Take owner moved into an aggregate local publishes a disposition that did not happen

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (published ownership contract, borrow and ownership semantics) |
| Depends on | [BORROW-BASELINE-001](BORROW-BASELINE-001.md) (census, probes, T1.4 oracle) |
| Unblocks | Census rows `fallible-join/a/*` (Join(a)), confirmed by the Sprint 1 census review (final-census-r1 F1, F8) |
| Decisions | ERA1 FR2 R2-4 (the `_ = l` sibling is SEM174); BB1 stays proposed and is not implemented here |
| Profile | stdlib-core |
| Status | in progress (pre-emptive soundness slice; pre-empts per plan §8, ruling BP-R32) |

## Goal

A fallible function whose Take owner reaches a failure edge on some path without a verified
disposition is rejected with SEM174. This covers a path that moved the owner into a local
aggregate (`Holder { L: take l }`, `(take l, 0)`, a `match` producing such a value, `var`,
assignment). The compiler never publishes a disposition, such as `Committed(Eat)`, for a path
where that disposition did not happen.

## Problem

[ownership.md](../../language/ownership.md), in the paragraph starting "Every fallible operation
accepting a Take owner…", sets the rule: each such operation has one verified disposition for the
owner on every failure edge, and "An incomplete or merely assumed disposition rejects". The
binder's disposition summary (`FunctionSummaries.analyzeTake` → `analyzeParameter`) collects
dispositions as a union over the body. One structural guard, `movesIntoLocal`, makes a path that
moves the owner into a local count as incomplete. ERA1 FR2 R2-4 made `let x = l` and `_ = l` SEM174
this way (`tests/corpus/fail/control/discard-take-parameter-mixed-paths.buk`). The guard recognises
only a bare move of the parameter into the declared local, though. A move into an aggregate that
lands in a local escapes it:

```buk
func Save(v: i32, take l: List[i32], in storage: Allocator): i32 fails A
{
    if v == 0 { Eat(take l); return try FA(v); }
    let held = Holder { L: take l };
    return try FA(v);
}
```

`bukc facts failure` publishes `fallible-take-dispositions = parameter[1]=Committed(Eat)`, and the
program builds and runs (exit 42). On the second path `Eat` never runs: `l` is moved into `held`,
which is reclaimed when `try FA(v)` fails. Seven of the eight Sprint 1 reconstructions
(`roadmap/assessments/borrow-baseline-001/fallible-probes/join-a-*.buk`) are accepted this way:
struct, var, letty, assign, tuple, match and nested. p-let is rejected earlier with SEM149.

The independent HIR check (`HirCallContracts.analyzeDisposition`, HIR049) re-derives the same
union and has no incomplete-path guard at all. A HIR body that bypasses the binder would therefore
pass verification with the false disposition, while BB1 requires the binder and HIR to derive the
same complete disposition.

## Scope

- **Binder (owner).** `FunctionSummaries.analyzeParameter`: a statement that stores a value moving
  the parameter into a local is an incomplete path. This covers a declaration, an assignment or a
  field assignment, through product and tuple fields, sum cases, fixed arrays, packs, match arm
  values and block tails, as well as the bare forms already covered. The result is the existing
  SEM174 at the parameter.
- **HIR verifier.** `HirCallContracts.analyzeDisposition` applies the same rule, so HIR049 refuses a
  published disposition for such a body. This strengthens the verifier; nothing is weakened.
- Not in scope: BB1's `Reclaimed` disposition and any new disposition vocabulary. Every sound
  program newly rejected by the rule is listed in the record as a census false-rejection row, owned
  by FALLIBLE-TAKE-RECLAIM-001 / BB1.

## Acceptance

- The seven accepting reconstructions are rejected with SEM174 at the Take parameter. p-let keeps
  SEM149 + SEM174.
- Valid twins publish their genuine disposition and run natively under the T1.4 oracle:
  - `Committed(Eat)` on every path;
  - `Returned` in a failure payload, including an aggregate payload `fail`;
  - `Transferred` / `Discharged` forms already admitted.
- A source-free consumer reads the published fact of a valid twin from its `.bki`, unchanged.
- The HIR verifier rejects a forged body that carries the aggregate-local path with a published
  disposition (HIR049).
- Verdict parity against the merged base: the corpus slices this owner touches, the borrow-matrix
  sample, Std grants, and bsum/Rift/Weave. Every flip is either the defect's own shape or listed.

## Tests

- Corpus: `tests/corpus/fail/control/fallible-take-aggregate-local-mixed-paths.buk` (the
  reconstructed shapes, SEM174) and a run twin with committed or returned dispositions on every
  path.
- `MustDropUseTests`: published `TakeFailureDispositions` for the reconstructions (SEM174, no
  publication) and for the twins (exact disposition lists), plus a forged-HIR HIR049 case.
- The source-free consumer case reading the published fact.

## Review surfaces (Tier C)

1. Contract soundness: the rule matches ownership.md, every path shape is covered, and no
   disposition is published for a path where it did not happen.
2. Binder and HIR verifier agreement (BB1's "same complete disposition"), and that the verifier is
   stronger, not weaker.
3. Parity and test adequacy: flip list, valid twins under the oracle, and the source-free consumer.

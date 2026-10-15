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

After review round 1 (`join-r1`, ruling BP-R43 J1–J4), the rule is total rather than a list of
store forms.

- **Binder (owner).** `FunctionSummaries.analyzeTake` walks every move of each fallible Take
  parameter through one total classifier of bound expression forms (`ownerStep`, BA3).
  - Each move must reach a recognised disposition site:
    - a direct `take` argument (or a taken thunk capturing it) of a callee that consumes it
      (Committed or Discharged, or the callee's own published failure dispositions), when every
      non-Copy `change` argument of the call reaches a caller parameter (BP-R58; a
      disposition-Copy `change` argument cannot hold the owner, BP-R61);
    - an invocation of the owner;
    - a callback scope's environment;
    - `use` or `defer` of the bare owner;
    - a propagated failure payload (Returned);
    - an insertion into a container reached through a parameter;
    - a success return.
  - Any other move makes the path incomplete, so the parameter publishes nothing (SEM174). That
    covers a store into a local or aggregate, `use` of an aggregate, a Box, a local container, an
    aggregate call argument, a callee that may hand the owner back (directly or in a taken thunk,
    BP-R57 N1), and a call that also passes a `change` argument rooted in a caller local, where the
    callee may keep the owner (BP-R58: read from the call site, since the BA8 retention facts do
    not cover owner types).
  - A retiring `take` of a field of a single-field owner (SEM124) is a move of the owner (N5).
- **Hand-back callees (J3).** A callee whose declared result (of the template) can hold storage is
  never the owner's disposition (BB1: compiler reclaim never justifies Committed). The binder, HIR
  (`handsBack`) and MIR (`MirCallContracts.takeHandsBack`) read the same fact, so the three
  derivations agree.
- **HIR verifier.** `HirCallContracts.analyzeCalls` mirrors the rule by hand (HIR049 verifies lowering
  fidelity and forged dispositions against it, not the rule itself),
  and refuses a published `Committed` naming a hand-back callee. MIR refuses one as well (MIR057),
  and applies the hands-back, caller-local `change` and taken-field rules in its own derivation.
- **Not in scope.** BB1's `Reclaimed`, path-sensitive dispositions and a call-result identity fact
  are not implemented here (BP-R51). Each sound program newly rejected is pinned as a
  false-rejection fail case and recorded as a census row owned by FALLIBLE-TAKE-RECLAIM-001 / BB1.
- **Not in scope (open contract class, BP-R61).** Retention of the owner in caller-local storage
  through a mutable alias that is not a `change` argument (a `MutView` or `MutableSpan` passed by
  `look`, by `take` or inside a taken aggregate). It publishes a false disposition under compiler
  reclaim, not wrong code; owned by FALLIBLE-TAKE-RECLAIM-001 / BB1 and pinned in
  `run/control/fallible-take-mutable-alias-open-row`.

## Acceptance

- Every accepting Join(a) reconstruction, and every store shape the review found, is SEM174 at the
  Take parameter:
  - the 7 Join(a) reconstructions, plus the field store and the case payload;
  - the review's hidden stores: idcall, optid, usenoeat, listadd, boxcreate, wrapcall, genericcall;
  - round 3 (join-r2): thunkhold, thunkholdS, stash, smap, and the taken-field store fieldwrap.
  - p-let keeps SEM149 + SEM174.
- Valid twins publish their genuine disposition and run natively under the T1.4 oracle:
  - `Committed` on every path;
  - `Returned` in an aggregate failure payload;
  - a returned aggregate, or a hand-back callee's result, after a committing failure path;
  - a consuming callee whose result holds no storage;
  - an insertion into a `change` container, bare or inside an aggregate;
  - a callee keeping the owner in a parameter-reached `change` argument (StringMap.Add into a
    `change` map parameter, a user `Stash` into a `change` parameter);
  - a taken field consumed by a call (`Eat(take h.L)` publishes `Committed(Eat)`).
- A source-free consumer reads a valid twin's published fact from its `.bki`.
- HIR049 refuses forged bodies for every store form of the theory; MIR057 refuses an imported
  `Committed` naming a hand-back callee.
- Verdict parity against the merged base holds for the corpus, the borrow-matrix sample, Std
  grants and bsum/Rift/Weave. Every flip is the defect's own shape or a pinned false rejection.

## Tests

- Corpus fail cases (SEM174):
  - `fallible-take-aggregate-local-mixed-paths` (Join(a));
  - `fallible-take-hidden-store-mixed-paths` (J1/J3);
  - `fallible-take-retained-mixed-paths` (round 3: N1, N2, N5);
  - `fallible-take-sound-false-rejections` and `fallible-take-use-handed-back-owner` (pinned false
    rejections).
- Corpus run twins: `run/control/fallible-take-aggregate-twins` and
  `run/control/fallible-take-retained-parameter-twins`; the open row
  `run/control/fallible-take-mutable-alias-open-row`.
- `MustDropUseTests`:
  - the SEM174 theory (18 shapes);
  - exact twin dispositions;
  - the HIR049 forged-body theory (13 store forms);
  - the MIR057 imported-disposition theory (Eat admitted; Wrap and Hold refused).
- `CapsuleDispatchTests`: the source-free consumer.

## Review surfaces (Tier C)

1. Contract soundness: the rule matches ownership.md, every path shape is covered, and no
   disposition is published for a path where it did not happen.
2. Binder and HIR verifier agreement (BB1's "same complete disposition"), and that the verifier is
   stronger, not weaker.
3. Parity and test adequacy: flip list, valid twins under the oracle, and the source-free consumer.

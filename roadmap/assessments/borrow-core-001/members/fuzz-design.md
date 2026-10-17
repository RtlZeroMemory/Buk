# FUZZ (T2.14) design note

**Re-anchoring at `ef13ad251`** (spec lines are of `2d5e2a3b`). `Relations.solve` is at
`src/Buk.Mir/Relations.fs` 416; the input record at 181; `orderedLoans` at 766; the access loop at
1137 with `authorizedByCarrier` at 1160 (spec ~1141, ~1159-1170: moved a few lines, claims hold).
The `BND001` `invalidOp`s are at 466 and 479. `tryAdmit*Unchecked` are in `MirAdmission.fs` 824-855.
`.bki` relation decode is `ProjectionEncoding.decodeRelation` (2276; BKI117 canonical rows, BKI201
via `RelationDescriptor.create`, `src/Buk.Base/BoundaryRelations.fs` 287). Matrix dimensions and
`notCovered` are in `tools/generate-borrow-matrix.ps1` (44, 577). The T1.4 oracle
(`BUK_RUNTIME_ORACLE=poison-quarantine-v1`, marker `BUK_RUNTIME_ORACLE_VIOLATION_V1`) exists only on
`origin/slice/borrow-baseline-integration-001`. No cited claim flipped.

**Owning functions (all new; no compiler owner changes).**
- `tools/buk.ps1` `Invoke-Fuzz`: verified build reuse, then `dotnet test` on `Category=Fuzz` with
  `BUK_FUZZ_TARGET/SEED/CASES/SECONDS/OUTPUT/CONTROL`; writes the run record. A control run builds a
  private control image (BP-R14 1: tracked patch on a `git archive` export, cached by patch hash and tree; H08 migrates to it) and runs the same target against it.
- `tests/Buk.Tests/Fuzz*.fs`: `FuzzRelation` (generator, mutator, shrinker), `FuzzReference` (the
  independent checker), `FuzzProgram` (Buk generator over C K W X U B plus `notCovered` families,
  compiled in process through `Service`, native runs under the oracle), `FuzzBki` (genuine library,
  descriptor mutation, consumer twins), `FuzzTests` (fixed-seed facts, regression replay, soak entry).
- Data: `tests/fuzz/seeds`, `tests/fuzz/regressions` (minimised findings), `tests/fuzz/controls`.

**Data flow.** seed -> deterministic generator (System.Random(seed), ordinal order) -> case ->
production route -> oracles -> on failure: shrink (delete facts/points/statements while the same
oracle fails) -> write regression + finding record. Every run is reproducible from (target, seed,
case index, tree).

**Reference checker (independence).** Shares only the input types. Liveness: point p is live for
loan L iff some path issue ->* p ->* use visits no kill (enumerated over simple paths; inputs <= 6
points). Conflicts restated from `compiler/borrow-solver.md` and the post-T2.2 contract, not from
the solver code: loan/loan (issue ordering, overlap, exclusivity, reservations) and loan/access by
kind; write-through authorized only by a live exclusive authority containing the place.
Fragment (BP-R14 2): named in `tests/fuzz/README.md` and the gate-table row, with the unmodeled fields' weaker oracles. Before SOLVER's M1 merges, C04 throws and C05 disagrees by design; both are expected
findings that the merged M1 must clear.

**Needed from other members (BP-R12).** SOLVER: pushed M1 commit (T2.1 no-throw, T2.2 conjunct,
T2.5 record) merged on coordinator order (contract 3/4); T2.6's typed capacity failure, which the
raw oracle treats as a located error (no own budget handling). INT: T1.4 oracle and gate-table fuzz
budgets via the GO base. EXITS/TOTAL: none; any internal error a target finds is reported to the
coordinator for its owner.

**Verdict flips.** None. FUZZ changes no compiler code and no verdict. mirWork unchanged.

**Risks.** (1) Native runs dominate cost; the program target batches a case set per build and runs
through heavy.ps1. (2) Reference fragment too narrow to catch the controls: the fragment is chosen
so F7a/F7b lie inside it. (3) `notCovered` cells have no verdict model (BP-R14 3 sets their oracle). (4) A finding that is
accepted-unsound pre-empts everything (`BLOCKED`). (5) Control-image builds are full Release builds
(~minutes each); run serially.

**KILL plan.** Two failed approaches to the reference's independence or to a control's detection
stop that row with data; an inapplicable cross-target control is recorded with evidence, never
substituted. If native-oracle throughput cannot meet the gate-table soak budget, report with
measured throughput rather than lowering the budget.

**Evidence plan.** `test -Filter "Category=Fuzz"` (counted TRX); `harness-test` for the command;
each control: control image identity, patch/define hash, first-detection case and case count vs
budget, and a normal image passing the same seeds; landing soak per target through heavy.ps1;
`Slice=architecture`; `check`.

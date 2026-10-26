# BORROW-FOUNDATION-GENERATOR-001: spec-derived program generation over the escape lattice (serial S3)

| Field | Value |
| --- | --- |
| Lane | H (tests and tools) with C review for the verdict model |
| Minimum review tier | A for `tests/` and `tools/borrow-matrix.ps1`'s generator parts; C for the expected-verdict model (it states semantics) |
| Depends on | Stage 0 landed; the draft contract §2 (the rules the expected verdicts derive from) |
| Decisions | FOUNDATION-4 |
| Status | serial step S3 of [BORROW-FOUNDATION-001](BORROW-FOUNDATION-001.md); the test layer every later member's FIXED depends on |

## Goal

Add the program-producing layer that does not exist: generated families whose cells cover the axes the 22 defects
used (backing x view producer x producer multiplicity x holder x route x exit x contract state, in both library
modes), whose expected verdict is derived from the contract rather than from the compiler's acceptance, and whose
judge sees an understated contract (`wrong-contract`) as a failure. Audit evidence:
[w5-testing](../assessments/borrow-audit-2026-10/findings/w5-testing.md) (today's matrix enumerates loan overlap on
one frame-local backing; 0 of 22 defects by any layer; the design sketch in C3), [w5-defects-coverage](../assessments/borrow-audit-2026-10/findings/w5-defects-coverage.md).

## Invariant

For every cell, which storage every view views and which exit the value reaches is known by construction; the
cell's verdict follows from the contract's §2 rules (R10 token writes, R12 exits, R9 calls); a run that exits with
the correct value under an understated contract is `wrong-contract`, never `ok`.

## Task cards

### G-0: the generator design note (before G-1)
Owner: architect. The design note G-1 names ("Design note first (G-0)": the escape lattice, the header model
and the stack-oracle disposition for stack cases) is written and ruled before any generator code. Cards
G-5a/G-5b below are two landings of one card family (split at the X-2 dependency, sprint §4).
**Size** S. **Review** C.

### G-1: the `escape` family
| Field | Value |
| --- | --- |
| Member / owner role | GENERATOR / writer |
| Depends on | none |
| Size | L |
| Review tier / surface | C for the header model (semantics), A for the generator code |
| Files and functions | `tools/generate-borrow-matrix.ps1` (a second family beside the overlap family: dimensions :45-52, admissibility :299-305, `Get-Expectation` :238-249 extended with an escape model), `tools/borrow-matrix.ps1` (selection names `escape:pairs`, `escape:sample:<n>`, `escape:full`), `tests/borrow-matrix/README.md`, `tests/Buk.Tests/BorrowMatrixToolTests.fs` (determinism and header checks for the new family), a `development/test-affinity.json` rule |

**Design.** Axes and values (W5 C3): backing 4 {frame array of spans, scratch List/Box in `temp`, heap Box in
`storage`, closure capture}; producer 8 {`AsMutableSpan`, `SplitAtMut` half, `GetDisjointMut` token, `GetMutChecked`
payload, iterator `Next` token, helper-returned token (`ExclusiveBorrow` / `BackedBy` / two-source contract),
struct-field holder, Option-payload holder, Change-callee store (the caller's field written by a Change callee: #5,
WC-15)}; multiplicity 2 {one store, two-path store (value `if`, `match`,
reassignment, loop)}; route 4 {same function, helper Look/Change/Take parameter, generic `T`, library}; exit 5
{return the aggregate, fail with it, store into a Change input, read after the region ends, move-out}; library
mode 2. About 2,560 base cells, 1,500-2,000 admissible, each with one value twin (return the other aggregate, or
the sibling that writes nothing: dead storage holds 1, live 42) and the eight metamorphic twins where they
preserve the verdict. The expected verdict is a function of the cell's term: frame-local or region-local origin
reaching a return, fail or Change-input sink, or read after the region ends, rejects (`reject SEM351|SEM202|SEM329`
as the header's id set allows); a parameter origin reaching a sink is accepted only if the published contract
names it (the cell's expectation is a contract, G-2 judges it); otherwise `accept 42`. A rule the owner documents
do not settle makes the cell `unmodeled` (BP-R14): measured, never guessed. The term interpreter *is* the family's
`Get-Expectation` (W5: a few dozen lines over the term language; it shares no code with the compiler).

**Design note first (G-0).** The architect writes and rules a design note before this card starts (re-check R2
F9): the term language (backing, producer, holder, multiplicity, route, exit, contract state), one Buk program
template per producer x backing with its value twin, the interpreter's rules (the test strategy's §4) and the
`unmodeled` policy; one writer-run implements from it.

**Acceptance cells.** The family generates deterministically (seed 1 twice, byte-identical); its admissible count
is recorded; the 15 defects W5 maps to cells (#1, #3, #4, #8, #9, #10, #11, #14, #16-#22) each appear as a named
cell with the recorded reviewer witness as its reference; on the Stage-0 tree every cell is `ok`, a located
rejection as expected, or an attributed class (wrong-code 0; wrong-contract listed by G-2; `unmodeled` counted);
the a01/a02 twin pair is the generated form of #20's cell.

**Evidence.** `tools/borrow-matrix.ps1 -Selection escape:full` once (heavy: 1,500-2,000 cells x up to nine twins x
two library modes x native and oracle is 30,000-60,000 builds, 40-80 minutes at the measured 3,005 cases per 240 s;
run in a quiet window; the S3 sample stays bounded by G-4); `BorrowMatrixToolTests` green; `check`.
**Stop conditions.** The term interpreter needs a rule the contract lacks: QUESTION naming the rule and the cell,
mark `unmodeled`, continue. More than 5% of cells `unmodeled`: stop and report (the contract has a gap, not the
generator). **Done when.** The family is in the store with its README section and its tool tests.

### G-2: the `wrong-contract` judge
| Field | Value |
| --- | --- |
| Member / owner role | GENERATOR / writer |
| Depends on | G-1 (shape of the expected contract) |
| Size | M |
| Review tier / surface | A (tool) with a C read of the comparison rule |
| Files and functions | `tools/borrow-matrix.ps1` (the classifier: a new class `wrong-contract` beside `wrong-code`, `wrong-diagnostic`, `unsupported`), the runner's call of `bukc explain borrow` on the generated helper, `tests/borrow-matrix/README.md` |

**Invariant.** A generated helper's published result and retention facts cover the construction's known origins
(every parameter whose storage the helper's result views or whose Change storage it writes into); a missing source
is `wrong-contract` even when the program's run exits 42.

**Design.** The cell header carries the expected relation list (`BackedBy(result <- [p0; p1])`,
`ExclusiveBorrow(...)`, `BackedBy(change p <- [...])`); after an accepted build the runner asks `bukc explain borrow`
(the W3 probes' route; no new compiler query) and compares atom by atom with prefix and kind rules as the contract
§3 states them (a `BackedBy` covers a backing origin; an `ExclusiveBorrow` covers shared). The class is a failure
in the S3 sample like wrong-code; it is also the differential oracle between the generator's model and inference.

**Acceptance.** On main `3cf422e1c` (a detached build, read-only), the a01 cell is `wrong-contract` (contract names
`z` only); on the Stage-0 tree it is a rejection; a seeded understatement (G-5a) is `wrong-contract`. **Evidence.**
E-A; the escape family's sample. **Stop.** `explain borrow` output lacks a fact kind the comparison needs
(QUESTION to the explain owner, C9 area). **Done when.** The class exists, is documented and fires on the seed.

### G-3: the forwarding-chain and callable-contract families
Owner: writer. Forwarding chain (C12 design §6): helper depth 1-3 x projection {field, nested field, index,
generic payload} x Look/Change/Take x return/fail exit x library mode; the expected verdict is the composed contract
(the chain's facts substituted), judged by G-2; covers #13 and #15, and with a mixed-exit template (a described exit
beside a template-application exit) #7. Callable contract: callable types with {no
facts, stated `backed_by(self, x)`, `.Independent`, stated transfer} x invocation mode {func, func change, func
take} x captures {by value owner, by reference, token} x {retain into capture, return a view of a capture, fail
with a borrow}; expected verdicts from the contract R13 and CO-R9's design (cells whose semantics wait on RESIDUALS
R-1 are `unmodeled` until R-1 lands and then flip); covers #6, #11, #12 and FR-05/FR-06/IE-40. **Acceptance.**
Deterministic generation; the mapped defects as named cells; zero wrong-code on the Stage-0 tree. **Size** M.
**Review** C for the models.

### G-4: S3 integration and the oracle legs
Owner: writer (harness). The three families join the S3 sample: a pairwise set per family plus a base-seeded draw
(the same plumbing as `sample:100`), inside the four-shard budget (measure; raise shards by a decision row if the
sample exceeds 6 min); both library modes for library-route cells; the stack-oracle build (`poisonDeadFrames`, on
the Stage-0 tree) as the second leg for cross-frame cells, the heap oracle for scratch and heap backings, value twins
everywhere; the full families on demand (`escape:full`). `ModeParity`: a sampled rotation of generated cells in
Production versus Paranoid joins S3 (W5 H9: real disagreements were found only by reviewers). **Acceptance.** S3's
`tests` step runs the samples; `BorrowMatrixSampleShard*Tests` include them; timing recorded. **Size** M. **Review** A.

### G-5a: the seeded-defect runner (non-MIR090 seeds) — G-5b adds the MIR090 seeds after X-2
| Field | Value |
| --- | --- |
| Member / owner role | GENERATOR / writer (G-5b with VERIFIERS for the MIR090 seeds) |
| Depends on | G-1, G-2; the detecting gates as they land (CATALOG K-1, GATES A-1). G-5b depends on VERIFIERS X-2 and lands immediately after it (the G-5↔X-2 cycle is split here: X-2 never waits on its own seeds) |
| Size | M |
| Review tier / surface | C (test-only seams in production code) |
| Files and functions | new `tests/Buk.Tests/SeededDefectTests.fs` (`Category=SeededDefect`), a test-only seed parameter settable only from `Buk.Tests` (C12 design §6's method: never a production path), seeds per class |

**Invariant.** For every mechanism class in the audit's `defects.md`, a seed re-introduces one representative defect
and exactly one named gate detects it in the same run; a seed nobody detects fails the suite.

**Design.** Seeds, one per class: `DropScannerArm` (an operation removed from the viewed-storage rooting), `LastStoreWins` (#20),
`DropAggregateParts` (#21), `SingleExclusiveRoot` (#22): all four detected by the escape family cell and the
`wrong-contract` judge, never by MIR090, which reads the same shared map (re-check R2 F2), `DropForwardedProjection` (#15), `DropStorageBacking` (#14), `StatedEmptyForUndescribed` (#12),
`DropRetention` (#8/#13), `ClosureStoreNotApplied` (#11), `NestedTokenOuterLanding` (#9), `ElementMoveOutBacking`
(#2), `ConstructionBacking` (#1), `ExitReclaimOrder` (#3), `EmptyAccessAsNoAccess` (#19). Method per C10b:
introduce, observe the gate fire, revert, observe pass. Each seed names its gate (MIR090 / escape cell id /
catalog test / one-owner test) and its witness programs (the W4 copies).

**Acceptance.** G-5a: the suite is green on the S5 head for every non-MIR090 seed (escape/`wrong-contract`,
catalog, one-owner detectors), including a seeded viewed-storage defect caught by the escape family — the
demonstration sprint §6 G13 requires. G-5b (after X-2): the MIR090-detected seeds join and the skip list
empties at the S6 checkpoint; a seed with two detecting gates records both. **Evidence.** `test -Filter
Category=SeededDefect` in both modes. **Stop.** A seed that cannot be expressed without a production code
path: QUESTION. **Done when.** Every class has a seed and a detector.

### G-6: pins of the remaining audit and reviewer probe sets
Owner: writer. (W4's 41 witnesses are pinned earlier, by LANDING L-0 replication; G-6 does not re-pin them.)
Every other probe program becomes a tracked regression with its header and twin: W1's 32 (`probes/W1`), W2's 9,
W3's 16 plus the six exported twins, W5's 7 (de-duplicated against each other and against the L-0 pins); the five C1 reviewer sets, rev-c1-1 (169), rev-c1-2 (139) and rev-c1-3 (118) from
`F:/Buk/.buk/orchestration/borrow-closeout-002/archive/review-probes/<name>/.buk/rev/` and rev-c1-4 (38), rev-c1-5
(56 + 9 twins) from `F:/Buk/.buk/orchestration/borrow-closeout-002/archive/review-probes/rev-c1-4/.buk/rev/` and `rev-c1-5/.buk/rev/` (copied there from the live review worktrees on 25 October 2026), into
`tests/borrow-matrix/c1` or the corpus; a valid-program crash witness (#3, #8, #14) is a `run` pin whose exit code
discriminates. Headers follow `tests/corpus/README.md`; fail pins name their id set. **Acceptance.** All pins
green on the Stage-0 tree in both modes and both library modes where applicable; the W4 table's "run 1" programs
are fail pins. **Size** M. **Review** A.

### G-7: the reference model, recorded
Owner: architect. Record the evaluation (W5 C3): the term interpreter of G-1 is the executable reference for the
generated families (decidable, shares no compiler code); a MIR-level reference for arbitrary programs is MIR090 with
the shared viewed-storage map (VERIFIERS X-2, FOUNDATION-7); `FuzzReference.decide` stays the solver's reference.
Write it into `tests/borrow-matrix/README.md` and `development/testing-strategy.md` if that owner exists. **Size** S.

## Done when

G12 holds: the three families are in the store and the S3 sample, both library modes, with the `wrong-contract`
judge; every audit witness is a pin; the seeded-defect suite has a seed and a detector per class.

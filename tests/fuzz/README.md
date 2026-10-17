# Borrow fuzz targets

[BORROW-CORE-001](../../roadmap/slices/BORROW-CORE-001.md) T2.14 delivers the
`pwsh ./tools/buk.ps1 fuzz` command and three borrow targets. They guard every later sprint of
the [Final Borrow Checker plan](../../roadmap/borrow-final-plan.md).
[FUZZ-001](../../roadmap/slices/FUZZ-001.md) adds its general targets (parser, bki, mir) to the
same command.

| Target | Input | Production route | Oracles |
| --- | --- | --- | --- |
| `relation` | raw relation inputs over the kept `RelationInput` fields: generated, then mutated with hostile identities and fields outside the reference fragment | `Relations.solve` | no exception; every point-bearing error names an input point or one reported invalid; two solves are identical; inside the reference fragment, the verdict equals the independent reference's (below) |
| `borrow-program` | structure-aware Buk programs over the borrow-matrix dimensions (C K W X U B) and the matrix's `notCovered` families | `tools/borrow-matrix.ps1 run`: an in-process build, then a native run under the T1.4 poison-and-quarantine oracle | see [borrow-program](#borrow-program) |
| `bki-relation` | relation descriptor rows as a `.bki` relation section holds them: hostile structure, noncanonical spelling, damaged bytes; plus damaged copies of a genuine library `.bki` (the section seal) and re-sealed descriptor variants of it (one relation section mutated and re-sealed, so structural descriptor admission is reached) | `ProjectionCodec.decodeRelation`; source-free consumers through `Service.compilePublishedSourceFree` | no exception; an admitted descriptor satisfies the independently stated structural invariants and round-trips through the canonical encoding; the genuine twin admits and runs 42, its violating consumer is rejected (SEM202), a damaged `.bki` fails closed or admits identical code, and never admits the violation; an admitted re-sealed variant is structurally valid and its consumer runs 42 natively and in an oracle build without a violation marker, a refused one names its code |

The code lives in `tests/Buk.Tests/Fuzz*.fs` (`FuzzCore`, `FuzzReference`, `FuzzRelation`,
`FuzzBki`, `FuzzTests`). The test class `FuzzTests` (Category=Fuzz) runs:
- the reference checker's own pins;
- each target at a small fixed seed and case budget;
- every landed finding as a named regression.

The soak entries live in `FuzzSoakTests` (Category=FuzzSoak, outside the counted Category=Fuzz selection) and do nothing unless `buk.ps1 fuzz` started the process.

## The relation reference checker

`FuzzReference.decide` shares no code with `Relations.solve`, only its input types. It
enumerates paths to decide liveness: a loan is live at a point on a kill-free path from its
issue, through that point, to one of its uses. It then compares every loan pair and every
loan/access pair at every point, under the post-T2.2 write-through rule: an authority
authorizes a write only while live (an ordinary loan, also when used at the write's own point)
or active (a reservation).

**Modeled fragment** (verdicts compared):
- `Points` and `Edges`;
- shared and exclusive `Loans`, `ChangeReservations`, `LoanUses` and `LoanKills`;
- `Accesses` of kind Read, Write, WriteThrough, Move, ScopeEnd and Invalidate;
- `LoanCarriers`, `SameAuthorityLoans` and `DisjointLoans`;
- places whose projections are fields and constant indices.

**Unmodeled fields** (judged only by the weaker oracles: no exception, located errors and
determinism):
- `AffineFacts`, `SharedStrongClaims`, `SharedLoanBackings` and `SharedBackingReleases`;
- `CrossingEvidence`, `CrossingDemands`, `SuspensionDemands` and `SyntheticPoints`;
- the passive loan kinds and the Reset, Rewind and Release accesses;
- range and affine projections.

## borrow-program

A case whose matrix model defines a verdict must meet it: `reject <ids>`, `accept 42`, or
`either` on precision cells. A case of a `notCovered` family carries `expect-verdict: unmodeled
accept 42` (ruling BP-R14), so for it:
- there is no internal or unlocated error;
- verdicts and diagnostics are deterministic;
- every rejection is located;
- every acceptance runs oracle-clean natively and exits 42.

## Controls

`tests/fuzz/controls/controls.json` lists the negative controls. Each control is a tracked patch
that `fuzz -Control <name>` applies to a private `git archive` export of HEAD (roadmap/
excluded) under `.buk/fuzz/images/`. The export is built into its own outputs and cached by
(patch hash, tree). A patch that no longer applies fails the run, and no control define or flag
exists in production source.
- **Fuzz controls** must produce a finding of a `detect` kind within the case budget. The
  production image, on the same seed and cases, must not show that kind.
- **Test controls** run a test selection against the image with their environment, and must
  pass.

| Control | Target | Removes | Detects |
| --- | --- | --- | --- |
| `relation-exclusive-write` | relation | the `kind = ExclusiveLoan` disjunct of the WriteAccess arm in `Relations.solve` | reference disagreement |
| `relation-authority-liveness` | relation | the T2.2 (C05) `authorityHolds` conjunct of `authorizedByCarrier` in the WriteThroughAccess arm of `Relations.solve` (a dead alias or a merely reserved Change reservation then authorizes a carrier write) | reference disagreement |
| `bki-relation-boundary-admission` | bki-relation | the `RelationDescriptor.create` admission that `decodeRelation` reports as BKI201 | an admitted invalid descriptor |
| `h08-call-access` | runtime oracle | the callable call's summary/mode application (H-08 control (i)) | the native oracle (`RuntimeOracleTests` H08) |

The borrow-program exclusive-write control reuses the relation exclusive-write patch.

BKI117's canonical-bytes check is not a control. A noncanonical spelling of the same facts
decodes to an identical descriptor, so a fail-closed oracle cannot observe its removal.

## Soaks and findings

A soak is a recorded manual run:

```powershell
pwsh ./tools/buk.ps1 fuzz -Target relation -Cases <n> -Seconds <s> [-Seed <k>]
```

The case and time budgets come from the gate table. The run writes `fuzz-record.json`
(`buk.fuzz-record.v1`) with the command, head, tree, budgets, findings and coverage. It also
writes one `finding-*.txt` per minimised finding. A soak is `clean` only when it completed its whole case budget with no
finding; a control is `detected` only when its production replay completed with no finding of any
kind; borrow-program `twin-mismatch` and `no-verdict` cases are findings. A finding lands as a regression: a named
`FuzzTests` fact, plus the owning phase's own regression when the finding is a compiler defect.
An accepted-unsound finding is reported `BLOCKED` at once.

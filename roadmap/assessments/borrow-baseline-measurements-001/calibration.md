# Sprint 1 budget setting without a Sprint 2 generator

FN1 and [T1.2](../../slices/BORROW-BASELINE-001.md#t12-the-gate-table) require the
reviewed numeric ceilings, soak budgets and detection budgets before Sprint 2.
[T2.14](../../slices/BORROW-CORE-001.md#t214-borrow-fuzz-targets-fuzz-001-borrow-realization)
then creates the command/reference/generators and proves the applicable controls
and landing soak within those budgets. Neither clause requires Sprint 1 to
implement the future target or measure its first detection already. The earlier
member draft introduced that extra dependency; it is removed.

The smallest resolution is to price existing finite fixtures after performance
landing and let independent Sprint 1 review set **resource/effort policy** from
those real prices. Prices are measured; policy headroom, required effort and
maximum detection effort are explicit review decisions. They do not imply that
the future generator already meets them. Actual generated throughput/reference
cost, first detection and soak completion are mandatory Sprint 2 observations.
Missing numbers cannot be hidden behind the absence of a fuzz command.

## Exact current calibration selections

All commands use the existing `buk.ps1 test` entry. They are proposed for a
serialized post-performance INT window, **not executed in this research**.
Use N>=5 repetitions with frozen source/assembly/driver identities; retain each
raw TRX and the named method duration plus the full test-host interval. Test
seconds and host wall are separate. Build/setup time is separate and visible.
These commands do not invoke a fuzz target.

| ID | Supported command | Actual finite facts / limits |
| --- | --- | --- |
| R1 | `pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~DenseParityTests.baseline seeded inputs cover every live field with semantic sensitivity'` | 100 fixed five-point inputs, 19 field perturbations each: 100 base + 1,900 changed input identities. The source performs 4,000 solves because the base and each mutation are solved again for hashes. Count cases separately from solves. The 100 seeds principally shift identities, not 100 different topologies. Goldens and named expected deltas use production Relations.solve; **no independent exhaustive reference or compiler-check-removal mutant** exists here. |
| R2 | `pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~BorrowRelationTests.C05 raw dead alias authorizes write through'` | Two InlineData forms: dead authority before the write and kill at the write, plus unrelated and live-self controls. Current expected acceptance pins today's contract gap. This prices raw authority fixtures; it does not qualify removal of a conjunct that T2.2 has not added. |
| P1 | `pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~DenseParityTests.pinned borrow cases decide and charge as at the parent commit'` | The frozen t3-7 keys name 50 fail and 50 run corpus shapes plus 100 historical raw relation inputs. The source-side caseHash observes MIR admission/conflicts/work; it **does not execute those run programs natively**. Use the actual pinned keys, not a fresh sampling that silently changes the population. |
| P2 | `pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~RuntimeOracleTests.raw free then read authentic paired control|FullyQualifiedName~RuntimeOracleTests.C33 read through escaped scratch claim authentic paired control'` | ORACLE member controls pair ordinary/oracle native executions, including actual emitted storage and source scratch escape. Re-anchor after its integration. Native oracle cost/detection is real only when the named controls pass with authenticated images/objects. They do not remove the exclusive-write solver check. |
| B1 | `pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~ProjectionHostileTests.noncanonical any-source relation rows are refused at decode'` | One genuine decoded exclusive-source descriptor; five explicitly malformed row sets: source order, duplicate source, inconsistent backing order (BKI117), split exclusive facts and empty source (BKI201). Exact gate assertions identify the named structural checks. This is a codec fixture, not a source-deleted consumer or a disabled-check experiment. |
| B2 | `pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~BorrowRelationNativeTests.source-free consumers loan every source of an any-source result'` | A real source library is built, sources deleted, genuine .bki admitted and the published consumer runs 42; a violating consumer rejects SEM202. This supplies the genuine source-free/consumer sibling to B1; it does not claim B1's malformed descriptor was accepted or rejected by that same end-to-end route. |

Source owners are `DenseParityTests.fs` (relationInput, sensitivityInputs,
baseline test, frozen caseHash), `BorrowRelationTests.fs` (C05 theory),
`ProjectionHostileTests.fs` (named decode fixture),
`BorrowRelationNativeTests.fs` (named source-deleted fixture), and the ORACLE
member's `RuntimeOracleTests.fs` (paired controls). The frozen SOLVER
[every-field matrix](../borrow-baseline-solver-evidence-001/every-field-matrix.md)
already records the provisional 1,900 semantic perturbations and explicitly
makes no timing claim. Its 146/146 result is historical provisional evidence;
it is not fresh post-performance calibration.

H08 uses a separate test-only image removing callable-site CALL-ACCESS
application under BR17. A normal `RuntimeOracleTests.H08...` selection asserts
production SEM202. Its paired native branch runs only under the authentic
ORACLE control-image protocol. Neither is the future exclusive-write solver
mutant. Do not price the production-rejection branch as a paired native run or
reuse that image as T2.14 mutant clearance.

## How the final review can set every numeric cell

1. Pin a finite calibration catalog using these source/golden/descriptor/control
   identities. Publish input dimensions, case count, solve/compile/admission/
   native counts and limits separately. This is a fixed seed/control catalog,
   not a new generator or independent reference algorithm.
2. Run the supported fixed selections and the member's existing N5 source scale
   workloads on the final INT candidate. Record authentic duration/footprint
   observations where the owning route supplies them. TRX duration does not
   contain compiler CPU or peak memory; a missing raw-test footprint stays
   missing. Native compiler report peaks price compilation, not the future
   reference checker or whole fuzz process.
3. Review chooses a numeric time/memory **resource ceiling**, required completed
   case count, soak time rule and maximum cases/time to detect, informed by
   observed fixed costs, finite input bounds and the quiet host's actual
   available resources. Any headroom or effort choice is labeled policy with
   its rationale, not measured generator throughput or an inferred peak.
   Numbers still require actual final data and review; none is proposed here.
4. The table records calibration command/tree/N/spread now and identifies the
   future qualification command as T2.14's delivery obligation. Budget-setting
   observations and later qualification observations occupy distinct records.
   Numeric cells cannot wait for T2.14 or carry blanket N/A because it is absent.
5. T2.14 may reuse this catalog as frozen seeds/controls, but must add its own
   independent reference and genuine target-specific mutants, demonstrate
   first detection within the frozen cap, and complete the recorded soak under
   the native oracle. A fixed control replay is not that generated soak. A
   generator that rejects every case or misses a required control fails.

Recommended operational rule for review: the soak case budget is the required
number of completed uniquely identified attempts; the time budget is the wall
upper bound to complete them. A crash, unresolved disagreement or reaching the
time bound short of the case count fails. This is a **proposal**, not a ratified
termination rule; review must state the chosen interpretation before freeze.
Detection budgets likewise cap both first-distinguishing-case ordinal and wall
time. They are effort limits, not claims of detection already observed in S1.

## Applicability and absent evidence

| Cell/control | Evidence-backed status / smallest disposition |
| --- | --- |
| relation independent-reference cost | The current golden/hash path calls Relations.solve and the existing hostile-CFG reference is only a dominator oracle. The T2.14 independent liveness/conflict reference is absent. Use fixed raw costs as an explicit proxy for resource policy; future reference performance/correctness must qualify under the chosen ceiling. No independent-reference result is claimed. |
| relation exclusive-write mutant first detection | Fixed raw seeds include live ExclusiveLoan/WriteAccess conflicts and exact expected errors, but no disabled exclusive-write check was executed. Set its numeric effort cap in S1; actual target/reference/mutant detection qualifies in S2. Required control is not N/A. |
| relation authority-liveness mutant | Today's WriteThrough authorization lacks the T2.2 live-authority conjunct. C05 fixtures affirmatively pin current behavior. Removing a nonexistent check is currently inapplicable as an **execution observation**, not as the required future budget. Set the cap in S1 and execute the required raw mutant after T2.2. |
| borrow-program exclusive-write mutant | Ordinary source/native controls can price source/instance/oracle work. H08's CALL-ACCESS omission and raw heap/scratch faults are different faults; they cannot qualify this required mutant. Freeze an effort cap in S1 and require a production-reachable exclusive-write witness and native detection in S2. No unreachable claim or N/A replaces it. |
| borrow-program C05 mutant | T2.14 adds it only if T1.8 proves production reachability. SOLVER's settled experiment remains unresolved, not affirmatively unproducible. Record conditional activation and the unresolved carry; share the target's reviewed effort cap or state a separate numeric cap. Do not call non-detection reviewed N/A. |
| bki-relation named structural mutant | B1 names actual BKI117/BKI201 invariants and B2 supplies a genuine source-deleted consumer sibling. A removed-check image/target run is still absent. Freeze the numeric cap in S1; qualify that named structural mutant in S2. |
| cross-target / FN7 controls | Raw Relations.solve inputs do not traverse projection decoding. BKI structural mutations need not prove a producer-trusted Disjoint conclusion fact-free. The canonical target-specific matrix, not universal mutant coverage, owns applicability. Any extra cross-target N/A must name the actual missing route/check and receive review; these scope distinctions never waive each target's required control. |

If review insists that S1 numbers must be derived from actual future-generator
throughput and disabled-mutant first-detection measurements, the canonical
order has a real dependency conflict: T1.2 precedes the owners of those
mechanisms. That stronger requirement needs an explicit owner plan decision
(or an authorized minimal S1 calibration mechanism), not invented evidence,
Sprint 2 work hidden in this member, or blanket reviewed inapplicability.
